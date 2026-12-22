using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A double-ended priority queue in which each element appears at most once, so entries can be
/// looked up, re-prioritized and removed by the element itself as well as by handle.
/// </summary>
/// <typeparam name="TElement">The type of the elements, which act as keys.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// This is an <see cref="IntervalHeap{TElement, TPriority}"/> plus a dictionary from each element to
/// its entry's handle, so it has both ends (<see cref="PeekMin"/>, <see cref="PeekMax"/>,
/// <see cref="DequeueMin"/>, <see cref="DequeueMax"/>), the optional size bound and stable ties, and
/// adds lookup and update by element. Keyed operations cost one hash lookup on top of the interval
/// heap's O(log n).
/// </para>
/// <para>
/// In a bounded queue, an element that is turned away or evicted leaves the dictionary too:
/// <see cref="Contains(TElement)"/> reports exactly what is queued.
/// </para>
/// <para>
/// Elements are matched with <see cref="ElementComparer"/>; their equality and hash code must not
/// change while they are queued. Instance members are not thread safe.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class KeyedIntervalHeap<TElement, TPriority> : IKeyedPriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
    where TElement : notnull
{
    private readonly IntervalHeap<TElement, TPriority> _queue;
    private readonly KeyedIndex<TElement, TPriority> _index;

    #region Constructors

    /// <summary>Initializes a new, empty, unbounded instance that uses the default comparers.</summary>
    public KeyedIntervalHeap()
        : this(0, null, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty, unbounded instance with the specified initial capacity.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedIntervalHeap(int initialCapacity)
        : this(initialCapacity, null, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty, unbounded instance that matches elements with the specified comparer.</summary>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public KeyedIntervalHeap(IEqualityComparer<TElement>? elementComparer)
        : this(comparer: null, elementComparer)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified comparers, tie policy and size bound.</summary>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable">
    /// <see langword="true"/> to break ties between equal priorities by enqueue order (FIFO at the min end,
    /// LIFO at the max end); <see langword="false"/> to leave their order unspecified.
    /// </param>
    /// <param name="maxCount">
    /// The maximum number of entries, or <see langword="null"/> for an unbounded queue. When a bounded queue is
    /// full, an enqueue evicts the highest entry or turns the new one away.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCount"/> is zero or negative.</exception>
    /// <remarks>
    /// Every parameter is optional, so name the ones you need:
    /// <c>new KeyedIntervalHeap&lt;string, int&gt;(highestFirst, stable: true, maxCount: 3)</c>.
    /// </remarks>
    public KeyedIntervalHeap(IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false, int? maxCount = null)
    {
        _queue = new IntervalHeap<TElement, TPriority>(comparer, stable, maxCount);
        _index = new KeyedIndex<TElement, TPriority>(_queue, 0, elementComparer, maxCount is null ? null : InsertBounded);
    }

    /// <summary>Initializes a new, empty, unbounded instance with the specified initial capacity, comparers and tie policy.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable">
    /// <see langword="true"/> to break ties between equal priorities by enqueue order (FIFO at the min end,
    /// LIFO at the max end); <see langword="false"/> to leave their order unspecified.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public KeyedIntervalHeap(int initialCapacity, IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false)
    {
        _queue = new IntervalHeap<TElement, TPriority>(initialCapacity, comparer, stable);
        _index = new KeyedIndex<TElement, TPriority>(_queue, initialCapacity, elementComparer);
    }

    /// <summary>
    /// Initializes a new instance that contains the specified elements and priorities and uses the specified
    /// comparers, tie policy and size bound.
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="elementComparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="stable">
    /// <see langword="true"/> to break ties between equal priorities by enqueue order (FIFO at the min end,
    /// LIFO at the max end); <see langword="false"/> to leave their order unspecified.
    /// </param>
    /// <param name="maxCount">
    /// The maximum number of entries, or <see langword="null"/> for an unbounded queue. When a bounded queue is
    /// full, an enqueue evicts the highest entry or turns the new one away.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="items"/> contains the same element twice.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCount"/> is zero or negative.</exception>
    /// <remarks>In a bounded queue, the pairs are admitted or evicted in turn, as by <see cref="Enqueue(TElement, TPriority)"/>.</remarks>
    public KeyedIntervalHeap(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority>? comparer = null, IEqualityComparer<TElement>? elementComparer = null, bool stable = false, int? maxCount = null)
        : this(comparer, elementComparer, stable, maxCount)
    {
        _index.EnqueueRange(items);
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

    /// <summary>
    /// Gets the maximum number of entries in a bounded queue, or <see langword="null"/> if the queue is unbounded.
    /// </summary>
    public int? MaxCount => _queue.MaxCount;

    /// <summary>Gets whether ties between equal priorities are broken by enqueue order.</summary>
    public bool IsStable => _queue.IsStable;

    /// <summary>Gets a collection that enumerates the queue's elements and priorities in no particular order.</summary>
    public IntervalHeap<TElement, TPriority>.UnorderedItemsCollection UnorderedItems => _queue.UnorderedItems;

    #endregion

    #region Adding

    /// <summary>Adds an element that is not yet queued. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>
    /// A handle to the new entry, or <see langword="default"/> if a full bounded queue turned it away
    /// (in which case the element is not queued).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority) => _index.Enqueue(element, priority, nameof(element));

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>
    /// Adds an element that is not yet queued and reports which entry, if any, a full bounded queue
    /// dropped to make room, as <see cref="IntervalHeap{TElement, TPriority}.EnqueueAndEvict"/> does.
    /// The dropped element leaves the element index too. O(log n).
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <param name="handle">The new entry's handle, or <see langword="default"/> if the result is <see cref="EnqueueResult.Rejected"/>.</param>
    /// <param name="evictedElement">The element evicted to make room, if the result is <see cref="EnqueueResult.Replaced"/>; otherwise <see langword="default"/>.</param>
    /// <param name="evictedPriority">Its priority, if the result is <see cref="EnqueueResult.Replaced"/>; otherwise <see langword="default"/>.</param>
    /// <returns>
    /// <see cref="EnqueueResult.Added"/> if the queue had room; <see cref="EnqueueResult.Replaced"/> if a full
    /// bounded queue evicted its highest entry for the new one; <see cref="EnqueueResult.Rejected"/> if a full
    /// bounded queue turned the new entry away.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> is already queued.</exception>
    public EnqueueResult EnqueueAndEvict(
        TElement element,
        TPriority priority,
        out PriorityQueueHandle handle,
        [MaybeNull] out TElement evictedElement,
        [MaybeNull] out TPriority evictedPriority)
    {
        if (_index.Contains(element))
        {
            ThrowHelper.ThrowDuplicateElement(nameof(element));
        }

        EnqueueResult result = _queue.EnqueueAndEvict(element, priority, out handle, out evictedElement, out evictedPriority);
        if (result != EnqueueResult.Rejected)
        {
            _index.Add(element, handle);
            if (result == EnqueueResult.Replaced)
            {
                _index.Forget(evictedElement!);
            }
        }

        return result;
    }

    /// <summary>Adds an element if it is not already queued. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns><see langword="true"/> if the element was added; <see langword="false"/> if it was already queued (its priority is unchanged) or a full bounded queue turned it away.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(TElement element, TPriority priority) => _index.TryEnqueue(element, priority);

    /// <summary>Adds an element, or changes its priority if it is already queued. O(log n).</summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">Its new priority.</param>
    /// <returns>The handle of the element's entry, or <see langword="default"/> if a full bounded queue turned a new element away.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public PriorityQueueHandle EnqueueOrUpdate(TElement element, TPriority priority) => _index.EnqueueOrUpdate(element, priority);

    /// <summary>Adds an element, or lowers its priority if it is already queued with a higher one. O(log n).</summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns>
    /// <see cref="EnqueueResult.Decreased"/> or <see cref="EnqueueResult.Unchanged"/> for an element that was
    /// already queued. For a new element, <see cref="EnqueueResult.Added"/>; or, in a full bounded queue,
    /// <see cref="EnqueueResult.Replaced"/> if the highest entry was evicted for it (and leaves the element
    /// index too) and <see cref="EnqueueResult.Rejected"/> if it was turned away.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// "Lower" is in <see cref="Comparer"/>'s order, the order in which <see cref="DequeueMin"/> removes entries.
    /// With a comparer that puts the largest value first (a leaderboard, say), this method keeps each
    /// element's best, largest value: a higher score is a "decrease".
    /// </remarks>
    public EnqueueResult EnqueueOrDecrease(TElement element, TPriority priority) => _index.EnqueueOrDecrease(element, priority);

    /// <summary>Adds elements that are not yet queued, one at a time.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice. The elements before it stay queued.</exception>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items) => _index.EnqueueRange(items);

    /// <summary>Adds elements that are not yet queued, all with the same priority, one at a time.</summary>
    /// <param name="elements">The elements to add.</param>
    /// <param name="priority">The priority of every element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>, or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentException">An element is already queued or appears twice. The elements before it stay queued.</exception>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority) => _index.EnqueueRange(elements, priority);

    #endregion

    #region Both ends

    /// <summary>Returns the element with the lowest priority without removing it. O(1).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement PeekMin() => _queue.PeekMin();

    /// <summary>Returns the element with the highest priority without removing it. O(1).</summary>
    /// <returns>The element with the highest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement PeekMax() => _queue.PeekMax();

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMin([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _queue.TryPeekMin(out element, out priority);

    /// <summary>Returns the element with the highest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMax([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => _queue.TryPeekMax(out element, out priority);

    /// <summary>Returns the handle of the entry with the lowest priority. O(1).</summary>
    /// <returns>The handle of the entry <see cref="DequeueMin"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekMinHandle() => _queue.PeekMinHandle();

    /// <summary>Returns the handle of the entry with the highest priority. O(1).</summary>
    /// <returns>The handle of the entry <see cref="DequeueMax"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekMaxHandle() => _queue.PeekMaxHandle();

    /// <summary>Gets the handle of the entry with the lowest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="DequeueMin"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMinHandle(out PriorityQueueHandle handle) => _queue.TryPeekMinHandle(out handle);

    /// <summary>Gets the handle of the entry with the highest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="DequeueMax"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMaxHandle(out PriorityQueueHandle handle) => _queue.TryPeekMaxHandle(out handle);

    /// <summary>Removes and returns the element with the lowest priority. O(log n).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement DequeueMin()
    {
        TElement element = _queue.DequeueMin();
        _index.Forget(element);
        return element;
    }

    /// <summary>Removes and returns the element with the highest priority. O(log n).</summary>
    /// <returns>The element with the highest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement DequeueMax()
    {
        TElement element = _queue.DequeueMax();
        _index.Forget(element);
        return element;
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeueMin([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_queue.TryDequeueMin(out element, out priority))
        {
            _index.Forget(element);
            return true;
        }

        return false;
    }

    /// <summary>Removes the element with the highest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeueMax([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_queue.TryDequeueMax(out element, out priority))
        {
            _index.Forget(element);
            return true;
        }

        return false;
    }

    TElement IPriorityQueue<TElement, TPriority>.Peek() => PeekMin();

    bool IPriorityQueue<TElement, TPriority>.TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => TryPeekMin(out element, out priority);

    TElement IPriorityQueue<TElement, TPriority>.Dequeue() => DequeueMin();

    bool IPriorityQueue<TElement, TPriority>.TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority) => TryDequeueMin(out element, out priority);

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

    /// <summary>Changes an element's priority, moving it towards either end as needed. O(log n).</summary>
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

    /// <summary>Changes the priority of an entry, moving it towards either end as needed. O(log n).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority) => _queue.UpdatePriority(handle, priority);

    /// <summary>Lowers the priority of an entry if the new priority is lower than the current one. O(log n).</summary>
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

    /// <summary>Returns the entries in priority order, lowest first, without removing them. O(n log n).</summary>
    /// <returns>A new array of (element, priority) pairs.</returns>
    public (TElement Element, TPriority Priority)[] ToOrderedArray() => _queue.ToOrderedArray();

    /// <summary>Removes all entries. Their handles go stale.</summary>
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

    /// <summary>Releases unused storage in the heap and the element index.</summary>
    public void TrimExcess()
    {
        _queue.TrimExcess();
        _index.TrimExcess();
    }

    #endregion

    private PriorityQueueHandle InsertBounded(TElement element, TPriority priority, out bool evicted, [MaybeNull] out TElement evictedElement)
    {
        // Only an old entry that made way for the new one needs forgetting; a new entry that was
        // turned away was never indexed.
        evicted = _queue.EnqueueAndEvict(element, priority, out PriorityQueueHandle handle, out evictedElement, out _) == EnqueueResult.Replaced;
        return handle;
    }
}
