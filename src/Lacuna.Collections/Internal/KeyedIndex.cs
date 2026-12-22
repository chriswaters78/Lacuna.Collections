using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Adds a new entry to the queue behind a <see cref="KeyedIndex{TElement, TPriority}"/>.
/// </summary>
/// <returns>The new entry's handle, or <see langword="default"/> if a bounded queue turned the entry away.</returns>
/// <param name="element">The element, which is not yet queued.</param>
/// <param name="priority">Its priority.</param>
/// <param name="evicted"><see langword="true"/> if a bounded queue dropped another entry to make room.</param>
/// <param name="evictedElement">The dropped entry's element, when <paramref name="evicted"/> is <see langword="true"/>.</param>
internal delegate PriorityQueueHandle KeyedInsert<TElement, TPriority>(
    TElement element,
    TPriority priority,
    out bool evicted,
    [MaybeNull] out TElement evictedElement);

/// <summary>
/// The keyed layer shared by the keyed queues: a dictionary from each queued element to its entry's
/// handle, kept in step with an <see cref="IUpdatablePriorityQueue{TElement, TPriority}"/>.
/// </summary>
/// <remarks>
/// <para>
/// A keyed queue owns one of these and its underlying queue, and routes every change through here
/// (or calls <see cref="Forget"/> after removing an entry from the queue itself), so the dictionary
/// holds exactly the queued elements. The dictionary is only touched at the API boundary; the
/// queue's own reordering never sees it.
/// </para>
/// <para>
/// New entries go through a <see cref="KeyedInsert{TElement, TPriority}"/> so a bounded queue can turn
/// an entry away or evict another one; either way the dictionary follows.
/// </para>
/// </remarks>
internal sealed partial class KeyedIndex<TElement, TPriority>
    where TElement : notnull
{
    private readonly IUpdatablePriorityQueue<TElement, TPriority> _queue;
    private readonly Dictionary<TElement, PriorityQueueHandle> _handles;
    private readonly KeyedInsert<TElement, TPriority> _insert;
    private Action<TElement>? _forget;

    public KeyedIndex(
        IUpdatablePriorityQueue<TElement, TPriority> queue,
        int capacity,
        IEqualityComparer<TElement>? comparer,
        KeyedInsert<TElement, TPriority>? insert = null)
    {
        _queue = queue;
        _handles = new Dictionary<TElement, PriorityQueueHandle>(capacity, comparer);
        _insert = insert ?? InsertUnbounded;
    }

    public IEqualityComparer<TElement> Comparer => _handles.Comparer;

    #region Adding

    /// <summary>Adds an element that is not yet queued.</summary>
    /// <exception cref="ArgumentException">The element is already queued.</exception>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority, string paramName)
    {
        Insert(ref AddSlot(element, paramName), element, priority, out PriorityQueueHandle handle);
        return handle;
    }

    /// <summary>
    /// Adds an element that is not yet queued and returns a reference to its handle in the dictionary,
    /// for a caller that adds the entry to the queue itself (a bulk append, for example). Write the
    /// handle through the reference before anything else changes the index.
    /// </summary>
    /// <exception cref="ArgumentNullException">The element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The element is already queued.</exception>
    public ref PriorityQueueHandle AddSlot(TElement element, string paramName)
    {
        ThrowHelper.ThrowIfNull(element, paramName);
        ref PriorityQueueHandle handle = ref CollectionsMarshal.GetValueRefOrAddDefault(_handles, element, out bool exists);
        if (exists)
        {
            ThrowHelper.ThrowDuplicateElement(paramName);
        }

        return ref handle;
    }

    /// <summary>Adds an element if it is not already queued. Returns whether it is now queued as a new entry.</summary>
    public bool TryEnqueue(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        ref PriorityQueueHandle handle = ref CollectionsMarshal.GetValueRefOrAddDefault(_handles, element, out bool exists);
        return !exists && Insert(ref handle, element, priority, out _) != EnqueueResult.Rejected;
    }

    /// <summary>Adds an element, or changes its priority if it is already queued.</summary>
    public PriorityQueueHandle EnqueueOrUpdate(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        ref PriorityQueueHandle handle = ref CollectionsMarshal.GetValueRefOrAddDefault(_handles, element, out bool exists);
        if (exists)
        {
            _queue.UpdatePriority(handle, priority);
            return handle;
        }

        Insert(ref handle, element, priority, out PriorityQueueHandle added);
        return added;
    }

    /// <summary>Adds an element, or lowers its priority if it is already queued with a higher one.</summary>
    public EnqueueResult EnqueueOrDecrease(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        ref PriorityQueueHandle handle = ref CollectionsMarshal.GetValueRefOrAddDefault(_handles, element, out bool exists);
        if (exists)
        {
            return _queue.TryDecreasePriority(handle, priority) ? EnqueueResult.Decreased : EnqueueResult.Unchanged;
        }

        return Insert(ref handle, element, priority, out _);
    }

    /// <summary>Adds each pair in turn. If one fails, the pairs before it stay queued.</summary>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach ((TElement element, TPriority priority) in items)
        {
            Enqueue(element, priority, nameof(items));
        }
    }

    /// <summary>Adds each element in turn, all with one priority. If one fails, the elements before it stay queued.</summary>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);
        foreach (TElement element in elements)
        {
            Enqueue(element, priority, nameof(elements));
        }
    }

    /// <summary>
    /// Records an entry the queue already holds. For callers that add to the queue themselves, such as
    /// a bounded queue's enqueue-and-evict; the element must not be in the index yet.
    /// </summary>
    public void Add(TElement element, PriorityQueueHandle handle) => _handles.Add(element, handle);

    #endregion

    #region Lookup, update and removal

    public bool Contains(TElement element)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        return _handles.ContainsKey(element);
    }

    public bool TryGetHandle(TElement element, out PriorityQueueHandle handle)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        return _handles.TryGetValue(element, out handle);
    }

    public bool TryGetPriority(TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        if (_handles.TryGetValue(element, out PriorityQueueHandle handle))
        {
            priority = _queue.GetPriority(handle);
            return true;
        }

        priority = default;
        return false;
    }

    /// <exception cref="KeyNotFoundException">The element is not queued.</exception>
    public void UpdatePriority(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        if (!_handles.TryGetValue(element, out PriorityQueueHandle handle))
        {
            ThrowHelper.ThrowElementNotQueued(element);
        }

        _queue.UpdatePriority(handle, priority);
    }

    public bool Remove(TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        if (_handles.Remove(element, out PriorityQueueHandle handle))
        {
            return _queue.Remove(handle, out _, out priority);
        }

        priority = default;
        return false;
    }

    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_queue.Remove(handle, out element, out priority))
        {
            _handles.Remove(element);
            return true;
        }

        return false;
    }

    /// <summary>Drops an element the caller has just removed from the queue (dequeued, for example).</summary>
    public void Forget(TElement element) => _handles.Remove(element);

    /// <summary>
    /// <see cref="Forget"/> as a delegate, created once, for a queue's internal
    /// <c>RemoveAll(match, onRemoved)</c> to call with each element it removes.
    /// </summary>
    public Action<TElement> ForgetCallback => _forget ??= Forget;

    public void Clear() => _handles.Clear();

    public void EnsureCapacity(int capacity) => _handles.EnsureCapacity(capacity);

    public void TrimExcess() => _handles.TrimExcess();

    #endregion

    /// <summary>
    /// Adds a new entry for an element whose dictionary slot (<paramref name="slot"/>) was just created.
    /// Takes the element back out of the dictionary if the queue refuses it or throws.
    /// </summary>
    /// <returns><see cref="EnqueueResult.Added"/>, <see cref="EnqueueResult.Replaced"/> or <see cref="EnqueueResult.Rejected"/>.</returns>
    private EnqueueResult Insert(ref PriorityQueueHandle slot, TElement element, TPriority priority, out PriorityQueueHandle handle)
    {
        bool evicted;
        TElement? evictedElement;
        try
        {
            handle = _insert(element, priority, out evicted, out evictedElement);
        }
        catch
        {
            _handles.Remove(element);
            throw;
        }

        if (handle.IsDefault)
        {
            _handles.Remove(element);
            return EnqueueResult.Rejected;
        }

        // Write through the slot reference before anything else changes the dictionary.
        slot = handle;
        if (evicted)
        {
            _handles.Remove(evictedElement!);
            return EnqueueResult.Replaced;
        }

        return EnqueueResult.Added;
    }

    private PriorityQueueHandle InsertUnbounded(TElement element, TPriority priority, out bool evicted, [MaybeNull] out TElement evictedElement)
    {
        evicted = false;
        evictedElement = default;
        return _queue.Enqueue(element, priority);
    }
}
