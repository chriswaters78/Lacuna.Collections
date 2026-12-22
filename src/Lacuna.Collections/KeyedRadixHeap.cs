using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A monotone integer priority queue in which each element appears at most once, so entries can be
/// looked up, re-prioritized and removed by the element itself as well as by handle.
/// </summary>
/// <typeparam name="TElement">The type of the elements, which act as keys.</typeparam>
/// <typeparam name="TPriority">The integer type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// This is a <see cref="RadixHeap{TElement, TPriority}"/> plus a dictionary from each element to its
/// entry's handle. Priorities follow the radix heap's rule: none may be lower than
/// <see cref="LastDequeuedPriority"/>. Dijkstra's algorithm with integer weights fits it exactly:
/// <see cref="EnqueueOrDecrease"/> is its relax step.
/// </para>
/// <para>
/// Elements are matched with <see cref="ElementComparer"/>; their equality and hash code must not
/// change while they are queued. Instance members are not thread safe.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, LastDequeuedPriority = {LastDequeuedPriority}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class KeyedRadixHeap<TElement, TPriority> : IKeyedPriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
    where TElement : notnull
    where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
{
    private readonly RadixHeap<TElement, TPriority> _queue;
    private readonly KeyedIndex<TElement, TPriority> _index;

    #region Constructors

    /// <summary>Initializes a new, empty instance that uses the default element comparer.</summary>
    public KeyedRadixHeap()
        : this(0, null)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedRadixHeap(int initialCapacity)
        : this(initialCapacity, null)
    {
    }

    /// <summary>Initializes a new, empty instance that matches elements with the specified comparer.</summary>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public KeyedRadixHeap(IEqualityComparer<TElement>? elementComparer)
        : this(0, elementComparer)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity and element comparer.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedRadixHeap(int initialCapacity, IEqualityComparer<TElement>? elementComparer)
    {
        _queue = new RadixHeap<TElement, TPriority>(initialCapacity);
        _index = new KeyedIndex<TElement, TPriority>(_queue, initialCapacity, elementComparer);
    }

    /// <summary>Initializes a new instance that contains the specified elements and priorities.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="items"/> contains the same element twice.</exception>
    public KeyedRadixHeap(IEnumerable<(TElement Element, TPriority Priority)> items)
        : this(items, null)
    {
    }

    /// <summary>Initializes a new instance that contains the specified elements and priorities and matches elements with the specified comparer.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="items"/> contains the same element twice.</exception>
    public KeyedRadixHeap(IEnumerable<(TElement Element, TPriority Priority)> items, IEqualityComparer<TElement>? elementComparer)
        : this(0, elementComparer)
    {
        _index.EnqueueRange(items);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the queue.</summary>
    public int Count => _queue.Count;

    /// <summary>Gets the number of entries the queue can hold before it grows.</summary>
    public int Capacity => _queue.Capacity;

    /// <summary>Gets the comparer that orders priorities: always <see cref="Comparer{T}.Default"/>.</summary>
    public IComparer<TPriority> Comparer => _queue.Comparer;

    /// <summary>Gets the comparer that decides whether two elements are the same key.</summary>
    public IEqualityComparer<TElement> ElementComparer => _index.Comparer;

    /// <summary>Gets the lowest priority the queue accepts: the priority most recently dequeued, or the type's minimum.</summary>
    public TPriority LastDequeuedPriority => _queue.LastDequeuedPriority;

    /// <summary>Gets a collection that enumerates the queue's elements and priorities in no particular order.</summary>
    public RadixHeap<TElement, TPriority>.UnorderedItemsCollection UnorderedItems => _queue.UnorderedItems;

    #endregion

    #region Adding

    /// <summary>Adds an element that is not yet queued. O(1) amortized.</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>A handle to the new entry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority) => _index.Enqueue(element, priority, nameof(element));

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>Adds an element if it is not already queued. O(1) amortized.</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns><see langword="true"/> if the element was added; <see langword="false"/> if it was already queued (its priority is unchanged).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public bool TryEnqueue(TElement element, TPriority priority) => _index.TryEnqueue(element, priority);

    /// <summary>Adds an element, or changes its priority if it is already queued. O(1) amortized.</summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">Its new priority.</param>
    /// <returns>The handle of the element's entry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public PriorityQueueHandle EnqueueOrUpdate(TElement element, TPriority priority) => _index.EnqueueOrUpdate(element, priority);

    /// <summary>
    /// Adds an element, or lowers its priority if it is already queued with a higher one. O(1) amortized.
    /// This is the "relax" step of Dijkstra's algorithm.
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
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public EnqueueResult EnqueueOrDecrease(TElement element, TPriority priority) => _index.EnqueueOrDecrease(element, priority);

    /// <summary>Adds elements that are not yet queued, one at a time.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice. The elements before it stay queued.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A priority is less than <see cref="LastDequeuedPriority"/>. The elements before it stay queued.</exception>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items) => _index.EnqueueRange(items);

    /// <summary>Adds elements that are not yet queued, all with the same priority, one at a time.</summary>
    /// <param name="elements">The elements to add.</param>
    /// <param name="priority">The priority of every element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice. The elements before it stay queued.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority) => _index.EnqueueRange(elements, priority);

    /// <summary>
    /// Adds an element and then removes and returns the element with the lowest priority, which may be
    /// the one just added. The same as <see cref="Enqueue"/> followed by <see cref="Dequeue"/>.
    /// </summary>
    /// <param name="element">An element that is not yet queued.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>The element with the lowest priority after <paramref name="element"/> was added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public TElement EnqueueDequeue(TElement element, TPriority priority)
    {
        Enqueue(element, priority);
        return Dequeue();
    }

    /// <summary>
    /// Removes the element with the lowest priority and then adds the specified element. The same as
    /// <see cref="Dequeue"/> followed by <see cref="Enqueue"/>, except that the queue is left unchanged
    /// if the new element could not be added.
    /// </summary>
    /// <param name="element">The element to add. It may be the element being removed, but no other queued element.</param>
    /// <param name="priority">Its priority, which must be at least the lowest priority in the queue.</param>
    /// <returns>The element that was removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is queued and is not the element being removed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than the lowest priority in the queue.</exception>
    public TElement DequeueEnqueue(TElement element, TPriority priority)
    {
        ThrowHelper.ThrowIfNull(element, nameof(element));
        if (!_queue.TryPeek(out _, out TPriority? peeked))
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        TPriority minimum = peeked;

        if (priority < minimum)
        {
            ThrowHelper.ThrowPriorityBelowFloor(priority, nameof(priority), minimum);
        }

        // Each element is queued at most once, so the element being dequeued is the only queued one allowed back in.
        if (_index.Contains(element) && !_index.Comparer.Equals(element, _queue.Peek()))
        {
            ThrowHelper.ThrowDuplicateElement(nameof(element));
        }

        TElement removed = Dequeue();
        Enqueue(element, priority);
        return removed;
    }

    #endregion

    #region Peek and dequeue

    /// <summary>Returns the element with the lowest priority without removing it.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Peek() => _queue.Peek();

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it.</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _queue.TryPeek(out element, out priority);

    /// <inheritdoc cref="RadixHeap{TElement, TPriority}.PeekHandle"/>
    public PriorityQueueHandle PeekHandle() => _queue.PeekHandle();

    /// <inheritdoc cref="RadixHeap{TElement, TPriority}.TryPeekHandle"/>
    public bool TryPeekHandle(out PriorityQueueHandle handle) => _queue.TryPeekHandle(out handle);

    /// <summary>Removes and returns the element with the lowest priority, raising <see cref="LastDequeuedPriority"/> to its priority.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Dequeue()
    {
        TElement element = _queue.Dequeue();
        _index.Forget(element);
        return element;
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority.</summary>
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

    #region By element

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

    /// <summary>Changes an element's priority. O(1) amortized.</summary>
    /// <param name="element">A queued element.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="element"/> is not in the queue.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public void UpdatePriority(TElement element, TPriority priority) => _index.UpdatePriority(element, priority);

    /// <summary>Removes an element, if it is queued.</summary>
    /// <param name="element">The element to remove.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Remove(TElement element) => _index.Remove(element, out _);

    /// <summary>Removes an element, if it is queued, and returns its priority.</summary>
    /// <param name="element">The element to remove.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if it was not queued.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Remove(TElement element, [MaybeNullWhen(false)] out TPriority priority) => _index.Remove(element, out priority);

    #endregion

    #region By handle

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

    /// <summary>Changes the priority of an entry. O(1) amortized.</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority) => _queue.UpdatePriority(handle, priority);

    /// <summary>Lowers the priority of an entry if the new priority is lower than the current one. O(1) amortized.</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority) => _queue.TryDecreasePriority(handle, priority);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle) => _index.Remove(handle, out _, out _);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _index.Remove(handle, out element, out priority);

    #endregion

    #region Bulk operations and capacity

    /// <summary>Removes every entry that matches a predicate. O(n).</summary>
    /// <param name="match">Returns <see langword="true"/> for the entries to remove. It must not change the queue.</param>
    /// <returns>The number of entries removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <remarks>If <paramref name="match"/> throws, the queue is unchanged.</remarks>
    public int RemoveAll(Func<TElement, TPriority, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return _queue.RemoveAll(match, _index.ForgetCallback);
    }

    /// <inheritdoc cref="RadixHeap{TElement, TPriority}.ToOrderedArray"/>
    public (TElement Element, TPriority Priority)[] ToOrderedArray() => _queue.ToOrderedArray();

    /// <summary>Removes all entries and resets <see cref="LastDequeuedPriority"/>. Every handle goes stale.</summary>
    public void Clear()
    {
        _queue.Clear();
        _index.Clear();
    }

    /// <summary>Ensures the queue can hold at least the specified number of entries without growing its slot table.</summary>
    /// <param name="capacity">The minimum capacity.</param>
    /// <returns>The new capacity.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public int EnsureCapacity(int capacity)
    {
        int result = _queue.EnsureCapacity(capacity);
        _index.EnsureCapacity(capacity);
        return result;
    }

    /// <summary>Releases unused storage in the heap and the element index.</summary>
    public void TrimExcess()
    {
        _queue.TrimExcess();
        _index.TrimExcess();
    }

    #endregion
}
