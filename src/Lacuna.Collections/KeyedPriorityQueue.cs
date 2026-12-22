using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A priority queue in which each element appears at most once, so its priority can be looked up,
/// changed and removed by the element itself as well as by handle.
/// </summary>
/// <typeparam name="TElement">The type of the elements, which act as keys.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// This is an <see cref="IndexedPriorityQueue{TElement, TPriority}"/> plus a dictionary from each
/// element to its entry's handle. The dictionary is consulted only at the API boundary, never while
/// the heap is being reordered, so keyed operations cost one hash lookup on top of the indexed
/// queue's O(log n), and the handle members cost nothing extra apart from keeping the dictionary in
/// step on removal.
/// </para>
/// <para>
/// Elements are matched with <see cref="ElementComparer"/>; their equality and hash code must not
/// change while they are queued. <see cref="Enqueue(TElement, TPriority)"/> throws for an element
/// that is already queued: use <see cref="EnqueueOrUpdate"/>, <see cref="EnqueueOrDecrease"/> or
/// <see cref="TryEnqueue"/> when it might be.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the queue.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class KeyedPriorityQueue<TElement, TPriority> : IKeyedPriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
    where TElement : notnull
{
    private readonly IndexedPriorityQueue<TElement, TPriority> _queue;
    private readonly KeyedIndex<TElement, TPriority> _index;

    #region Constructors

    /// <summary>Initializes a new, empty instance that uses the default comparers.</summary>
    public KeyedPriorityQueue()
        : this(0, null, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedPriorityQueue(int initialCapacity)
        : this(initialCapacity, null, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty instance that matches elements with the specified comparer.</summary>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public KeyedPriorityQueue(IEqualityComparer<TElement>? elementComparer)
        : this(0, null, elementComparer)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified comparers and tie policy.</summary>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <remarks>Every parameter is optional, so name the ones you need: <c>new KeyedPriorityQueue&lt;string, int&gt;(stable: true)</c>.</remarks>
    public KeyedPriorityQueue(IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false)
        : this(0, comparer, elementComparer, stable)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity, comparers and tie policy.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedPriorityQueue(int initialCapacity, IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false)
    {
        _queue = new IndexedPriorityQueue<TElement, TPriority>(initialCapacity, comparer, stable);
        _index = new KeyedIndex<TElement, TPriority>(_queue, initialCapacity, elementComparer);
    }

    /// <summary>
    /// Initializes a new instance that contains the specified elements and priorities and uses the specified
    /// comparers and tie policy. The heap is built in O(n).
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="items"/> contains the same element twice.</exception>
    public KeyedPriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false)
        : this(0, comparer, elementComparer, stable)
    {
        EnqueueRange(items);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the queue.</summary>
    public int Count => _queue.Count;

    /// <summary>Gets the number of entries the queue can hold before it grows.</summary>
    public int Capacity => _queue.Capacity;

    /// <summary>Gets the comparer that orders priorities.</summary>
    public IComparer<TPriority> Comparer => _queue.Comparer;

    /// <summary>Gets the comparer that decides whether two elements are the same key.</summary>
    public IEqualityComparer<TElement> ElementComparer => _index.Comparer;

    /// <summary>Gets whether entries with equal priorities are dequeued in the order they were enqueued.</summary>
    public bool IsStable => _queue.IsStable;

    /// <summary>Gets a collection that enumerates the queue's elements and priorities in no particular order.</summary>
    public IndexedPriorityQueue<TElement, TPriority>.UnorderedItemsCollection UnorderedItems => _queue.UnorderedItems;

    #endregion

    #region Enqueue

    /// <summary>Adds an element that is not yet queued. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>A handle that identifies the new entry until it leaves the queue.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority) => _index.Enqueue(element, priority, nameof(element));

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>Adds an element if it is not already queued. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns><see langword="true"/> if the element was added; <see langword="false"/> if it was already queued (its priority is unchanged).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(TElement element, TPriority priority) => _index.TryEnqueue(element, priority);

    /// <summary>Adds an element, or changes its priority if it is already queued. O(log n).</summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">Its new priority.</param>
    /// <returns>The handle of the element's entry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public PriorityQueueHandle EnqueueOrUpdate(TElement element, TPriority priority) => _index.EnqueueOrUpdate(element, priority);

    /// <summary>
    /// Adds an element, or lowers its priority if it is already queued with a higher one. O(log n).
    /// This is the "relax" step of Dijkstra's and A*'s algorithms.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns>
    /// <see cref="EnqueueResult.Added"/> if the element was not queued and now is; <see cref="EnqueueResult.Decreased"/>
    /// if its priority was lowered; <see cref="EnqueueResult.Unchanged"/> if it was already queued with a lower or
    /// equal priority. This queue is never bounded, so it never returns <see cref="EnqueueResult.Replaced"/> or
    /// <see cref="EnqueueResult.Rejected"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public EnqueueResult EnqueueOrDecrease(TElement element, TPriority priority) => _index.EnqueueOrDecrease(element, priority);

    /// <summary>
    /// Adds elements that are not yet queued. Into an empty queue, or when the batch is at least as
    /// large as the queue, the heap is rebuilt in O(n + m).
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice in <paramref name="items"/>. The elements before it stay queued.</exception>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items is ICollection<(TElement, TPriority)> collection)
        {
            EnsureCapacity(Count + collection.Count);
        }

        int start = _queue.Count;
        try
        {
            foreach ((TElement element, TPriority priority) in items)
            {
                _index.AddSlot(element, nameof(items)) = _queue.AppendUnordered(element, priority);
            }
        }
        finally
        {
            _queue.RestoreHeap(start);
        }
    }

    /// <summary>
    /// Adds elements that are not yet queued, all with the same priority. Into an empty queue, or when
    /// the batch is at least as large as the queue, the heap is rebuilt in O(n + m).
    /// </summary>
    /// <param name="elements">The elements to add.</param>
    /// <param name="priority">The priority of every element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice in <paramref name="elements"/>. The elements before it stay queued.</exception>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);

        if (elements is ICollection<TElement> collection)
        {
            EnsureCapacity(Count + collection.Count);
        }

        int start = _queue.Count;
        try
        {
            foreach (TElement element in elements)
            {
                _index.AddSlot(element, nameof(elements)) = _queue.AppendUnordered(element, priority);
            }
        }
        finally
        {
            _queue.RestoreHeap(start);
        }
    }

    /// <summary>
    /// Adds an element and then removes and returns the element with the lowest priority, which may
    /// be the one just added.
    /// </summary>
    /// <param name="element">An element that is not yet queued.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>The element with the lowest priority after <paramref name="element"/> was added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    public TElement EnqueueDequeue(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        if (_index.Contains(element))
        {
            ThrowHelper.ThrowDuplicateElement(nameof(element));
        }

        if (_queue.Count != 0 && _queue.RootPrecedes(priority))
        {
            return ReplaceRoot(element, priority);
        }

        return element;
    }

    /// <summary>Removes the element with the lowest priority and then adds the specified element.</summary>
    /// <param name="element">The element to add. It may be the element being removed, but no other queued element.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>The element that was removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is queued and is not the element being removed.</exception>
    public TElement DequeueEnqueue(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        PriorityQueueHandle root = _queue.PeekHandle();
        if (_index.TryGetHandle(element, out PriorityQueueHandle existing) && existing != root)
        {
            ThrowHelper.ThrowDuplicateElement(nameof(element));
        }

        return ReplaceRoot(element, priority);
    }

    #endregion

    #region Peek and dequeue

    /// <summary>Returns the element with the lowest priority without removing it. O(1).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Peek() => _queue.Peek();

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _queue.TryPeek(out element, out priority);

    /// <summary>Returns the handle of the entry with the lowest priority. O(1).</summary>
    /// <returns>The handle of the entry that <see cref="Dequeue"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekHandle() => _queue.PeekHandle();

    /// <summary>Gets the handle of the entry with the lowest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="Dequeue"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekHandle(out PriorityQueueHandle handle) => _queue.TryPeekHandle(out handle);

    /// <summary>Removes and returns the element with the lowest priority. O(log n).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Dequeue()
    {
        TElement element = _queue.Dequeue();
        _index.Forget(element);
        return element;
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_queue.TryDequeue(out element, out priority))
        {
            _index.Forget(element);
            return true;
        }

        return false;
    }

    #endregion

    #region Lookup and update by element

    /// <summary>Returns whether an element is in the queue. O(1).</summary>
    /// <param name="element">The element to look for.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Contains(TElement element) => _index.Contains(element);

    /// <summary>Gets the handle of an element's entry. O(1).</summary>
    /// <param name="element">The element to look for.</param>
    /// <param name="handle">The entry's handle, or <see langword="default"/> if the element is not queued.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool TryGetHandle(TElement element, out PriorityQueueHandle handle) => _index.TryGetHandle(element, out handle);

    /// <summary>Gets an element's priority. O(1).</summary>
    /// <param name="element">The element to look for.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the element is not queued.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool TryGetPriority(TElement element, [MaybeNullWhen(false)] out TPriority priority) => _index.TryGetPriority(element, out priority);

    /// <summary>Changes an element's priority, moving it towards the front or the back as needed. O(log n).</summary>
    /// <param name="element">A queued element.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="element"/> is not in the queue.</exception>
    public void UpdatePriority(TElement element, TPriority priority) => _index.UpdatePriority(element, priority);

    /// <summary>Removes an element, if it is queued. O(log n).</summary>
    /// <param name="element">The element to remove.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Remove(TElement element) => _index.Remove(element, out _);

    /// <summary>Removes an element, if it is queued, and returns its priority. O(log n).</summary>
    /// <param name="element">The element to remove.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if it was not queued.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Remove(TElement element, [MaybeNullWhen(false)] out TPriority priority) => _index.Remove(element, out priority);

    #endregion

    #region Handles

    /// <summary>Returns whether the entry a handle identifies is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool Contains(PriorityQueueHandle handle) => _queue.Contains(handle);

    /// <summary>Returns the element of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's element.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TElement GetElement(PriorityQueueHandle handle) => _queue.GetElement(handle);

    /// <summary>Returns the priority of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's priority.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TPriority GetPriority(PriorityQueueHandle handle) => _queue.GetPriority(handle);

    /// <summary>Gets the priority of the entry a handle identifies, if it is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="priority">The entry's priority, or <see langword="default"/> if it is not in the queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool TryGetPriority(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TPriority priority) => _queue.TryGetPriority(handle, out priority);

    /// <summary>Changes the priority of an entry, moving it towards the front or the back as needed. O(log n).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority) => _queue.UpdatePriority(handle, priority);

    /// <summary>
    /// Changes the priority of an entry only if the new priority is lower than the current one,
    /// which moves the entry towards the front. O(log n).
    /// </summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority) => _queue.TryDecreasePriority(handle, priority);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle) => _index.Remove(handle, out _, out _);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _index.Remove(handle, out element, out priority);

    #endregion

    #region Bulk operations and capacity

    /// <summary>Removes every entry that matches a predicate, then rebuilds the heap. O(n).</summary>
    /// <param name="match">Returns <see langword="true"/> for the entries to remove. It must not change the queue.</param>
    /// <returns>The number of entries removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <remarks>If <paramref name="match"/> throws, the queue is unchanged.</remarks>
    public int RemoveAll(Func<TElement, TPriority, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return _queue.RemoveAll(match, _index.ForgetCallback);
    }

    /// <inheritdoc cref="IndexedPriorityQueue{TElement, TPriority}.EnumerateOrdered"/>
    public IndexedPriorityQueue<TElement, TPriority>.OrderedItemsEnumerable EnumerateOrdered() => _queue.EnumerateOrdered();

    /// <inheritdoc cref="IndexedPriorityQueue{TElement, TPriority}.ToOrderedArray"/>
    public (TElement Element, TPriority Priority)[] ToOrderedArray() => _queue.ToOrderedArray();

    /// <summary>Removes all entries. Their handles go stale. O(n).</summary>
    public void Clear()
    {
        _queue.Clear();
        _index.Clear();
    }

    /// <summary>Ensures the queue can hold at least the specified number of entries without growing.</summary>
    /// <param name="capacity">The minimum capacity.</param>
    /// <returns>The new capacity.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public int EnsureCapacity(int capacity)
    {
        int result = _queue.EnsureCapacity(capacity);
        _index.EnsureCapacity(capacity);
        return result;
    }

    /// <summary>Releases unused storage, as <see cref="IndexedPriorityQueue{TElement, TPriority}.TrimExcess"/> and <see cref="Dictionary{TKey, TValue}.TrimExcess()"/> do.</summary>
    public void TrimExcess()
    {
        _queue.TrimExcess();
        _index.TrimExcess();
    }

    #endregion

    /// <summary>Puts a new element in the minimum's place and moves the minimum out of the index.</summary>
    private TElement ReplaceRoot(TElement element, TPriority priority)
    {
        TElement removed = _queue.ReplaceRoot(element, priority, out PriorityQueueHandle handle);
        _index.Forget(removed);
        _index.Add(element, handle);
        return removed;
    }
}
