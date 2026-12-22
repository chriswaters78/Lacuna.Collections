using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a double-ended priority queue: a collection of elements, each with a priority, from
/// which the element with the lowest <em>or</em> the highest priority can be peeked or removed in
/// O(1) or O(log n). Entries can also be re-prioritized and removed through handles.
/// </summary>
/// <typeparam name="TElement">The type of the elements.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// The queue is an <em>interval heap</em>: an implicit binary tree stored in an array, in which each
/// node holds two entries, a low one and a high one. The low entries form a min-heap and the high
/// entries a max-heap, and every node's interval [low, high] contains the intervals of its children.
/// The lowest entry is therefore at the root's low end and the highest at its high end.
/// </para>
/// <para>
/// The <see cref="IPriorityQueue{TElement, TPriority}"/> members <c>Peek</c>, <c>Dequeue</c>,
/// <c>TryPeek</c> and <c>TryDequeue</c> are implemented explicitly and act on the low (min) end. The
/// public members name the end they act on: <see cref="PeekMin"/>, <see cref="DequeueMax"/> and so on.
/// </para>
/// <para>
/// <b>Bounded mode.</b> A queue created with a <c>maxCount</c> never holds more than that many entries.
/// When it is full, an enqueue keeps the lowest <c>maxCount</c> entries: it evicts the highest entry if
/// the new one is lower, and otherwise does not add the new one (its returned handle is then
/// <see langword="default"/>). <see cref="EnqueueAndEvict"/> reports which entry, if any, left the queue.
/// This makes the queue a "top-k smallest" filter.
/// </para>
/// <para>
/// <b>Stable mode.</b> A queue created with <c>stable: true</c> breaks ties between equal priorities by
/// the order in which entries were enqueued: the min end returns the earliest of equal entries (FIFO),
/// and the max end returns the latest. Entries are ordered by (priority, enqueue order), so
/// <see cref="DequeueMax"/> returns entries in exactly the reverse of <see cref="DequeueMin"/>'s order.
/// Changing an entry's priority keeps its original enqueue order. Without stable mode, the order of
/// equal priorities is unspecified, as with <see cref="PriorityQueue{TElement, TPriority}"/>.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators of <see cref="UnorderedItems"/> are invalidated by
/// any change to the queue.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class IntervalHeap<TElement, TPriority> : IUpdatablePriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
{
    // Layout
    // ------
    // _nodes[0.._count) is the heap. Node k of the interval heap is the pair of positions 2k (low) and
    // 2k + 1 (high); when _count is odd the last node holds a single entry, which counts as both its
    // low and its high. A heap position holds the entry's priority (so comparisons stay in one array)
    // and the index of its slot in _entries, which holds the element, the entry's current position and
    // the slot's generation. Handles name the queue, a slot and a generation. The generation changes
    // whenever a slot is freed, so a stale handle never matches a later entry in the same slot, and the
    // queue id rejects handles from other queues.
    //
    // A free slot has Position < 0 and encodes the next free slot as -(next + 2), so -1 ends the list.

    private const int MinimumGrow = 4;

    private readonly OrderComparer<TPriority> _comparer;

    /// <summary>This queue's id, recorded in every handle it issues, so handles from other queues are rejected.</summary>
    private readonly int _queueId;

    /// <summary>The maximum number of entries; <see cref="int.MaxValue"/> when the queue is unbounded.</summary>
    private readonly int _maxCount;

    /// <summary>Per-slot enqueue sequence numbers; <see langword="null"/> unless the queue is stable.</summary>
    private long[]? _sequences;

    private Node[] _nodes;
    private Entry[] _entries;
    private int _count;

    /// <summary>Slots [0, _slotCount) have been used; the free ones among them are on the free list.</summary>
    private int _slotCount;
    private int _freeSlot = -1;

    /// <summary>The generation a slot gets when it is used for the first time. Never 0.</summary>
    private int _freshGeneration;

    private long _nextSequence;
    private int _version;
    private UnorderedItemsCollection? _unorderedItems;

    #region Constructors

    /// <summary>Initializes a new, empty, unbounded instance that uses the default comparer.</summary>
    public IntervalHeap()
        : this(0, null, stable: false, int.MaxValue)
    {
    }

    /// <summary>Initializes a new, empty, unbounded instance with the specified initial capacity.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public IntervalHeap(int initialCapacity)
        : this(initialCapacity, null, stable: false, int.MaxValue)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance with the specified comparer, tie policy and size bound.
    /// </summary>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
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
    /// <c>new IntervalHeap&lt;string, decimal&gt;(stable: true, maxCount: 3)</c>. A bounded queue's storage grows
    /// on demand up to <paramref name="maxCount"/>; nothing is allocated up front.
    /// </remarks>
    public IntervalHeap(IComparer<TPriority>? comparer = null, bool stable = false, int? maxCount = null)
        : this(0, comparer, stable, ValidateMaxCount(maxCount))
    {
    }

    /// <summary>
    /// Initializes a new, empty, unbounded instance with the specified initial capacity, comparer and tie policy.
    /// </summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="stable">
    /// <see langword="true"/> to break ties between equal priorities by enqueue order (FIFO at the min end,
    /// LIFO at the max end); <see langword="false"/> to leave their order unspecified.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public IntervalHeap(int initialCapacity, IComparer<TPriority>? comparer = null, bool stable = false)
        : this(initialCapacity, comparer, stable, int.MaxValue)
    {
    }

    /// <summary>
    /// Initializes a new instance that contains the specified entries and uses the specified comparer,
    /// tie policy and size bound.
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add. In a stable queue, their order is their enqueue order.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="stable">
    /// <see langword="true"/> to break ties between equal priorities by enqueue order (FIFO at the min end,
    /// LIFO at the max end); <see langword="false"/> to leave their order unspecified.
    /// </param>
    /// <param name="maxCount">
    /// The maximum number of entries, or <see langword="null"/> for an unbounded queue. When a bounded queue is
    /// full, an enqueue evicts the highest entry or turns the new one away.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCount"/> is zero or negative.</exception>
    /// <remarks>
    /// Builds the heap in O(n). A bounded queue keeps the lowest <paramref name="maxCount"/> entries: the first
    /// <paramref name="maxCount"/> are built into a heap in O(maxCount), and each further entry costs O(log maxCount).
    /// </remarks>
    public IntervalHeap(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority>? comparer = null, bool stable = false, int? maxCount = null)
        : this(0, comparer, stable, ValidateMaxCount(maxCount))
    {
        EnqueueRange(items);
    }

    private IntervalHeap(int initialCapacity, IComparer<TPriority>? comparer, bool stable, int maxCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        _comparer = new OrderComparer<TPriority>(comparer);
        _maxCount = maxCount;
        _nodes = initialCapacity == 0 ? [] : new Node[initialCapacity];
        _entries = initialCapacity == 0 ? [] : new Entry[initialCapacity];
        _sequences = stable ? (initialCapacity == 0 ? [] : new long[initialCapacity]) : null;

        _queueId = PriorityQueueHandle.NewQueueId();
        _freshGeneration = 1;
    }

    private static int ValidateMaxCount(int? maxCount)
    {
        if (maxCount is not int bound)
        {
            return int.MaxValue;
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bound, nameof(maxCount));
        return bound;
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the queue.</summary>
    public int Count => _count;

    /// <summary>Gets the comparer that orders priorities.</summary>
    public IComparer<TPriority> Comparer => _comparer.Comparer;

    /// <summary>Gets the number of entries the queue can hold before it grows.</summary>
    public int Capacity => _nodes.Length;

    /// <summary>
    /// Gets the maximum number of entries in a bounded queue, or <see langword="null"/> if the queue is unbounded.
    /// </summary>
    public int? MaxCount => _maxCount == int.MaxValue ? null : _maxCount;

    /// <summary>Gets whether ties between equal priorities are broken by enqueue order.</summary>
    public bool IsStable => _sequences is not null;

    /// <summary>Gets a collection that enumerates the entries of the queue in no particular order.</summary>
    public UnorderedItemsCollection UnorderedItems => _unorderedItems ??= new UnorderedItemsCollection(this);

    #endregion

    #region Enqueue

    /// <summary>Adds an element with the specified priority and returns a handle to the new entry. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>
    /// A handle that identifies the new entry until it leaves the queue; or, in a bounded queue that is full
    /// and whose highest priority is lower than or equal to <paramref name="priority"/>, <see langword="default"/>,
    /// because the new entry was not added.
    /// </returns>
    /// <remarks>
    /// In a full bounded queue, adding an entry lower than the highest one evicts the highest one. Use
    /// <see cref="EnqueueAndEvict"/> to find out what was evicted.
    /// </remarks>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority)
    {
        EnqueueAndEvict(element, priority, out PriorityQueueHandle handle, out _, out _);
        return handle;
    }

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>
    /// Adds an element with the specified priority and reports what happened: whether the new entry was
    /// added, added in place of the highest entry of a full bounded queue, or turned away. O(log n).
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <param name="handle">
    /// The new entry's handle; <see langword="default"/> if the result is <see cref="EnqueueResult.Rejected"/>.
    /// </param>
    /// <param name="evictedElement">
    /// The element of the entry evicted to make room, if the result is <see cref="EnqueueResult.Replaced"/>;
    /// otherwise <see langword="default"/>.
    /// </param>
    /// <param name="evictedPriority">
    /// Its priority, if the result is <see cref="EnqueueResult.Replaced"/>; otherwise <see langword="default"/>.
    /// </param>
    /// <returns>
    /// <see cref="EnqueueResult.Added"/> if the queue had room; <see cref="EnqueueResult.Replaced"/> if a full
    /// bounded queue evicted its highest entry for the new one; <see cref="EnqueueResult.Rejected"/> if a full
    /// bounded queue turned the new entry away. An unbounded queue always returns <see cref="EnqueueResult.Added"/>.
    /// </returns>
    /// <remarks>
    /// The new entry is admitted to a full queue only if its priority is strictly lower than the highest
    /// priority. In a stable queue that is also what the enqueue order implies: a new entry is the latest,
    /// so it ranks above every existing entry of equal priority. The evicted entry's handle becomes stale.
    /// </remarks>
    public EnqueueResult EnqueueAndEvict(
        TElement element,
        TPriority priority,
        out PriorityQueueHandle handle,
        [MaybeNull] out TElement evictedElement,
        [MaybeNull] out TPriority evictedPriority)
    {
        if (_count < _maxCount)
        {
            if (_count == _nodes.Length)
            {
                Grow(_count + 1);
            }

            int slot = AllocateSlot(element);
            int position = _count++;
            _version++;
            InsertAt(position, new Node(priority, slot));
            handle = new PriorityQueueHandle(slot, _entries[slot].Generation, _queueId);
            evictedElement = default;
            evictedPriority = default;
            return EnqueueResult.Added;
        }

        int maxPosition = _count == 1 ? 0 : 1;
        Node max = _nodes[maxPosition];
        if (Compare(priority, max.Priority) >= 0)
        {
            handle = default;
            evictedElement = default;
            evictedPriority = default;
            return EnqueueResult.Rejected;
        }

        // Replace the highest entry in place: free its slot, put the new entry at its position and repair.
        evictedElement = _entries[max.Slot].Element;
        evictedPriority = max.Priority;
        FreeSlot(max.Slot);
        int newSlot = AllocateSlot(element);
        Place(maxPosition, new Node(priority, newSlot));
        _version++;
        Fix(maxPosition);
        handle = new PriorityQueueHandle(newSlot, _entries[newSlot].Generation, _queueId);
        return EnqueueResult.Replaced;
    }

    /// <summary>Adds a sequence of element and priority pairs.</summary>
    /// <param name="items">The (element, priority) pairs to add. In a stable queue, their order is their enqueue order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Into an empty queue, the entries are built into a heap in O(n) (in a bounded queue, the first
    /// <see cref="MaxCount"/> of them); otherwise each is enqueued in O(log n). Handles are not returned;
    /// call <see cref="Enqueue(TElement, TPriority)"/> for entries you need handles to. In a bounded queue,
    /// entries are admitted or evicted as by <see cref="Enqueue(TElement, TPriority)"/>.
    /// </remarks>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items is ICollection<(TElement, TPriority)> collection)
        {
            int wanted = Math.Min(collection.Count, _maxCount - _count);
            if (wanted > _nodes.Length - _count)
            {
                Grow(checked(_count + wanted));
            }
        }

        using IEnumerator<(TElement Element, TPriority Priority)> enumerator = items.GetEnumerator();
        if (_count == 0)
        {
            bool more;
            try
            {
                while ((more = enumerator.MoveNext()) && _count < _maxCount)
                {
                    AppendUnordered(enumerator.Current.Element, enumerator.Current.Priority);
                }
            }
            finally
            {
                // Restore heap order over whatever was appended, even if the enumerator throws.
                Heapify();
            }
            if (!more)
            {
                return;
            }

            // The bounded queue filled up with Current still pending.
            Enqueue(enumerator.Current.Element, enumerator.Current.Priority);
        }

        while (enumerator.MoveNext())
        {
            Enqueue(enumerator.Current.Element, enumerator.Current.Priority);
        }
    }

    /// <summary>Adds a sequence of elements, all with the same priority.</summary>
    /// <param name="elements">The elements to add. In a stable queue, their order is their enqueue order.</param>
    /// <param name="priority">The priority to give each element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Into an empty queue this is O(n); otherwise each element is enqueued in O(log n). In a full
    /// bounded queue, elements are admitted or rejected as by <see cref="Enqueue(TElement, TPriority)"/>.
    /// </remarks>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);

        if (elements is ICollection<TElement> collection)
        {
            int wanted = Math.Min(collection.Count, _maxCount - _count);
            if (wanted > _nodes.Length - _count)
            {
                Grow(checked(_count + wanted));
            }
        }

        if (_count == 0)
        {
            using IEnumerator<TElement> enumerator = elements.GetEnumerator();
            bool more;
            try
            {
                while ((more = enumerator.MoveNext()) && _count < _maxCount)
                {
                    AppendUnordered(enumerator.Current, priority);
                }
            }
            finally
            {
                // Restore heap order over whatever was appended, even if the enumerator throws.
                Heapify();
            }
            while (more)
            {
                Enqueue(enumerator.Current, priority);
                more = enumerator.MoveNext();
            }

            return;
        }

        foreach (TElement element in elements)
        {
            Enqueue(element, priority);
        }
    }

    #endregion

    #region Peek and dequeue

    /// <summary>Returns the element with the lowest priority without removing it. O(1).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement PeekMin()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _entries[_nodes[0].Slot].Element;
    }

    /// <summary>Returns the element with the highest priority without removing it. O(1).</summary>
    /// <returns>The element with the highest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement PeekMax()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _entries[_nodes[MaxPosition].Slot].Element;
    }

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMin([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryPeekAt(0, out element, out priority);

    /// <summary>Returns the element with the highest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMax([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryPeekAt(MaxPosition, out element, out priority);

    /// <summary>Removes and returns the element with the lowest priority. O(log n).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement DequeueMin()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        TElement element = _entries[_nodes[0].Slot].Element;
        RemoveAt(0);
        return element;
    }

    /// <summary>Removes and returns the element with the highest priority. O(log n).</summary>
    /// <returns>The element with the highest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement DequeueMax()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        int position = MaxPosition;
        TElement element = _entries[_nodes[position].Slot].Element;
        RemoveAt(position);
        return element;
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeueMin([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryRemoveAt(0, out element, out priority);

    /// <summary>Removes the element with the highest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeueMax([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryRemoveAt(MaxPosition, out element, out priority);

    /// <summary>Returns the handle of the entry with the lowest priority. O(1).</summary>
    /// <returns>The handle of the entry that <see cref="DequeueMin"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekMinHandle()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return HandleAt(0);
    }

    /// <summary>Returns the handle of the entry with the highest priority. O(1).</summary>
    /// <returns>The handle of the entry that <see cref="DequeueMax"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekMaxHandle()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return HandleAt(MaxPosition);
    }

    /// <summary>Gets the handle of the entry with the lowest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="DequeueMin"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMinHandle(out PriorityQueueHandle handle)
    {
        handle = _count == 0 ? default : HandleAt(0);
        return _count != 0;
    }

    /// <summary>Gets the handle of the entry with the highest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="DequeueMax"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekMaxHandle(out PriorityQueueHandle handle)
    {
        handle = _count == 0 ? default : HandleAt(MaxPosition);
        return _count != 0;
    }

    TElement IPriorityQueue<TElement, TPriority>.Peek() => PeekMin();

    bool IPriorityQueue<TElement, TPriority>.TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryPeekMin(out element, out priority);

    TElement IPriorityQueue<TElement, TPriority>.Dequeue() => DequeueMin();

    bool IPriorityQueue<TElement, TPriority>.TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        => TryDequeueMin(out element, out priority);

    #endregion

    #region Handles

    /// <summary>Returns whether the entry a handle identifies is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool Contains(PriorityQueueHandle handle) => TryGetPosition(handle, out _);

    /// <summary>Returns the element of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's element.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TElement GetElement(PriorityQueueHandle handle)
    {
        if (!TryGetPosition(handle, out _))
        {
            ThrowHelper.ThrowInvalidHandle();
        }

        return _entries[handle.Slot].Element;
    }

    /// <summary>Returns the priority of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's priority.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TPriority GetPriority(PriorityQueueHandle handle)
    {
        if (!TryGetPosition(handle, out int position))
        {
            ThrowHelper.ThrowInvalidHandle();
        }

        return _nodes[position].Priority;
    }

    /// <summary>Gets the priority of the entry a handle identifies, if it is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="priority">The entry's priority, or <see langword="default"/> if it is not in the queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool TryGetPriority(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (TryGetPosition(handle, out int position))
        {
            priority = _nodes[position].Priority;
            return true;
        }

        priority = default;
        return false;
    }

    /// <summary>Changes the priority of an entry, moving it towards either end as needed. O(log n).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <remarks>In a stable queue the entry keeps its original enqueue order among entries of equal priority.</remarks>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority)
    {
        if (!TryGetPosition(handle, out int position))
        {
            ThrowHelper.ThrowInvalidHandle();
        }

        _nodes[position].Priority = priority;
        _version++;
        Fix(position);
    }

    /// <summary>
    /// Changes the priority of an entry only if the new priority is lower than the current one, which moves
    /// the entry towards the min end. This is the "relax" step of Dijkstra's and A*'s algorithms. O(log n).
    /// </summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority)
    {
        if (!TryGetPosition(handle, out int position))
        {
            ThrowHelper.ThrowInvalidHandle();
        }

        if (Compare(priority, _nodes[position].Priority) >= 0)
        {
            return false;
        }

        _nodes[position].Priority = priority;
        _version++;
        Fix(position);
        return true;
    }

    /// <summary>Removes the entry a handle identifies, if it is still in the queue. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle)
    {
        if (!TryGetPosition(handle, out int position))
        {
            return false;
        }

        RemoveAt(position);
        return true;
    }

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (!TryGetPosition(handle, out int position))
        {
            element = default;
            priority = default;
            return false;
        }

        return TryRemoveAt(position, out element, out priority);
    }

    #endregion

    #region Bulk removal, capacity and clearing

    /// <summary>Removes every entry that matches a predicate, then rebuilds the heap. O(n).</summary>
    /// <param name="match">Returns <see langword="true"/> for the entries to remove. It must not change the queue.</param>
    /// <returns>The number of entries removed. Their handles become stale.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="match"/> changed the queue.</exception>
    /// <remarks>If <paramref name="match"/> throws, the queue is unchanged.</remarks>
    public int RemoveAll(Func<TElement, TPriority, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return RemoveAll(match, onRemoved: null);
    }

    /// <summary>
    /// Removes every entry that matches <paramref name="match"/>, calling <paramref name="onRemoved"/>
    /// with each removed element. Asks the predicate about every entry before removing any.
    /// </summary>
    internal int RemoveAll(Func<TElement, TPriority, bool> match, Action<TElement>? onRemoved)
    {
        int count = _count;
        if (count == 0)
        {
            return 0;
        }

        // Decide first, change afterwards, so a throwing predicate leaves the queue intact.
        bool[] remove = ArrayPool<bool>.Shared.Rent(count);
        try
        {
            int version = _version;
            int removed = 0;
            for (int i = 0; i < count; i++)
            {
                Node node = _nodes[i];
                if (remove[i] = match(_entries[node.Slot].Element, node.Priority))
                {
                    removed++;
                }

                if (version != _version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }
            }

            if (removed == 0)
            {
                return 0;
            }

            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                Node node = _nodes[i];
                if (remove[i])
                {
                    TElement element = _entries[node.Slot].Element;
                    FreeSlot(node.Slot);
                    onRemoved?.Invoke(element);
                }
                else
                {
                    Place(kept++, node);
                }
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
            {
                Array.Clear(_nodes, kept, count - kept);
            }

            _count = kept;
            Heapify();
            return removed;
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(remove);
        }
    }

    /// <summary>
    /// Returns an array of the entries from lowest to highest priority (the order <see cref="DequeueMin"/> would
    /// remove them), without removing them. O(n log n).
    /// </summary>
    /// <returns>A new array of (element, priority) pairs, lowest priority first. Reverse it for <see cref="DequeueMax"/>'s order.</returns>
    /// <remarks>In a stable queue, equal priorities appear in enqueue order.</remarks>
    public (TElement Element, TPriority Priority)[] ToOrderedArray()
    {
        Node[] nodes = _nodes.AsSpan(0, _count).ToArray();
        Array.Sort(nodes, CompareNodes);
        var result = new (TElement Element, TPriority Priority)[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            result[i] = (_entries[nodes[i].Slot].Element, nodes[i].Priority);
        }

        return result;
    }

    /// <summary>Removes all entries. O(n). Every outstanding handle becomes stale.</summary>
    public void Clear()
    {
        for (int i = 0; i < _count; i++)
        {
            FreeSlot(_nodes[i].Slot);
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
        {
            Array.Clear(_nodes, 0, _count);
        }

        _count = 0;
        _version++;
    }

    /// <summary>Ensures that the queue can hold at least <paramref name="capacity"/> entries without growing.</summary>
    /// <param name="capacity">The minimum capacity.</param>
    /// <returns>The new capacity, which is at least <paramref name="capacity"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (_nodes.Length < capacity)
        {
            Grow(capacity);
            _version++;
        }

        return _nodes.Length;
    }

    /// <summary>
    /// Sets the capacity to the number of entries, if that is less than 90% of the current capacity.
    /// </summary>
    /// <remarks>
    /// Storage for entries is addressed by handle, so it can shrink only down to the highest slot still in
    /// use; outstanding handles stay valid.
    /// </remarks>
    public void TrimExcess()
    {
        int threshold = (int)(_nodes.Length * 0.9);
        if (_count >= threshold)
        {
            return;
        }

        Array.Resize(ref _nodes, _count);

        int slotCount = 0;
        for (int i = 0; i < _count; i++)
        {
            slotCount = Math.Max(slotCount, _nodes[i].Slot + 1);
        }

        // Dropped slots may still be named by stale handles. Start fresh slots at a generation no lower
        // than any dropped one's, so those handles stay stale if the slots are used again.
        int freeHead = -1;
        for (int slot = _slotCount - 1; slot >= 0; slot--)
        {
            ref Entry entry = ref _entries[slot];
            if (entry.Position >= 0)
            {
                continue;
            }

            if (slot >= slotCount)
            {
                _freshGeneration = Math.Max(_freshGeneration, entry.Generation);
            }
            else
            {
                entry.Position = -(freeHead + 2);
                freeHead = slot;
            }
        }

        _freeSlot = freeHead;
        _slotCount = slotCount;
        Array.Resize(ref _entries, slotCount);
        if (_sequences is not null)
        {
            Array.Resize(ref _sequences, slotCount);
        }

        _version++;
    }

    #endregion

    #region Heap operations

    private int MaxPosition => _count == 1 ? 0 : 1;

    private PriorityQueueHandle HandleAt(int position)
    {
        int slot = _nodes[position].Slot;
        return new PriorityQueueHandle(slot, _entries[slot].Generation, _queueId);
    }

    private bool TryPeekAt(int position, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count == 0)
        {
            element = default;
            priority = default;
            return false;
        }

        Node node = _nodes[position];
        element = _entries[node.Slot].Element;
        priority = node.Priority;
        return true;
    }

    private bool TryRemoveAt(int position, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count == 0)
        {
            element = default;
            priority = default;
            return false;
        }

        Node node = _nodes[position];
        element = _entries[node.Slot].Element;
        priority = node.Priority;
        RemoveAt(position);
        return true;
    }

    private bool TryGetPosition(PriorityQueueHandle handle, out int position)
    {
        int slot = handle.Slot;
        if (handle.QueueId == _queueId && (uint)slot < (uint)_slotCount)
        {
            ref Entry entry = ref _entries[slot];
            if (entry.Generation == handle.Generation && entry.Position >= 0)
            {
                position = entry.Position;
                return true;
            }
        }

        position = -1;
        return false;
    }

    /// <summary>Takes a slot from the free list, or a new one, and stores the element in it.</summary>
    private int AllocateSlot(TElement element)
    {
        int slot;
        if (_freeSlot >= 0)
        {
            slot = _freeSlot;
            _freeSlot = -(_entries[slot].Position + 2);
        }
        else
        {
            // With no free slot, every slot in use is live, so _slotCount == _count < Capacity <= _entries.Length.
            Debug.Assert(_slotCount < _entries.Length);
            slot = _slotCount++;
            _entries[slot].Generation = _freshGeneration;
        }

        _entries[slot].Element = element;
        if (_sequences is not null)
        {
            _sequences[slot] = _nextSequence++;
        }

        return slot;
    }

    /// <summary>Retires a slot: bumps its generation so its handles go stale, and puts it on the free list.</summary>
    private void FreeSlot(int slot)
    {
        ref Entry entry = ref _entries[slot];
        entry.Generation = entry.Generation == int.MaxValue ? 1 : entry.Generation + 1;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TElement>())
        {
            entry.Element = default!;
        }

        entry.Position = -(_freeSlot + 2);
        _freeSlot = slot;
    }

    /// <summary>Grows the heap to hold at least <paramref name="minCapacity"/> entries, and the slot table with it.</summary>
    private void Grow(int minCapacity)
    {
        Debug.Assert(_nodes.Length < minCapacity);

        // Same policy as PriorityQueue<TElement, TPriority>: double, add at least MinimumGrow, cap at Array.MaxLength.
        const int GrowFactor = 2;
        int newCapacity = GrowFactor * _nodes.Length;
        if ((uint)newCapacity > (uint)Array.MaxLength)
        {
            newCapacity = Array.MaxLength;
        }

        newCapacity = Math.Max(newCapacity, _nodes.Length + MinimumGrow);
        newCapacity = Math.Min(newCapacity, Math.Max(_maxCount, minCapacity));
        newCapacity = Math.Max(newCapacity, minCapacity);

        Array.Resize(ref _nodes, newCapacity);

        // The slot table never needs more slots than the heap has positions, because free slots are
        // reused before new ones are taken.
        if (_entries.Length < newCapacity)
        {
            Array.Resize(ref _entries, newCapacity);
            if (_sequences is not null)
            {
                Array.Resize(ref _sequences, newCapacity);
            }
        }
    }

    /// <summary>Appends an entry without restoring heap order; <see cref="Heapify"/> must follow.</summary>
    private void AppendUnordered(TElement element, TPriority priority)
    {
        if (_count == _nodes.Length)
        {
            Grow(_count + 1);
        }

        int slot = AllocateSlot(element);
        Place(_count++, new Node(priority, slot));
    }

    /// <summary>Restores heap order over the whole array in O(n), bottom up.</summary>
    private void Heapify()
    {
        _version++;
        int n = _count;
        for (int i = 0; i + 1 < n; i += 2)
        {
            if (Less(_nodes[i + 1], _nodes[i]))
            {
                Swap(i, i + 1);
            }
        }

        if (n <= 2)
        {
            return;
        }

        int lastNode = (n - 1) >> 1;
        for (int k = (lastNode - 1) >> 1; k >= 0; k--)
        {
            // Every internal node is full, so its high position exists.
            TrickleDownMin(2 * k);
            TrickleDownMax((2 * k) + 1);
        }
    }

    /// <summary>Places a new entry at the new last position and moves it up to where it belongs.</summary>
    private void InsertAt(int position, Node node)
    {
        if ((position & 1) != 0)
        {
            // Completes the last node: order it against its partner, then sift up the matching heap.
            Node low = _nodes[position - 1];
            if (Less(node, low))
            {
                Place(position, low);
                SiftUpMin(position - 1, node);
            }
            else
            {
                SiftUpMax(position, node);
            }
        }
        else if (position == 0)
        {
            Place(0, node);
        }
        else
        {
            // Starts a new node, whose single entry must lie within its parent's interval.
            int parentLow = ParentLow(position);
            if (Less(node, _nodes[parentLow]))
            {
                SiftUpMin(position, node);
            }
            else if (Less(_nodes[parentLow + 1], node))
            {
                SiftUpMax(position, node);
            }
            else
            {
                Place(position, node);
            }
        }
    }

    /// <summary>Removes the entry at a position: the last entry fills the gap and is moved to where it belongs.</summary>
    private void RemoveAt(int position)
    {
        FreeSlot(_nodes[position].Slot);
        int last = --_count;
        Node moved = _nodes[last];
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
        {
            _nodes[last] = default;
        }

        _version++;
        if (position != last)
        {
            Place(position, moved);
            Fix(position);
        }
    }

    /// <summary>
    /// Restores heap order after the entry at <paramref name="position"/> was replaced or re-prioritized,
    /// with everything else in order.
    /// </summary>
    private void Fix(int position)
    {
        Node node = _nodes[position];
        int n = _count;
        if ((position & 1) == 0)
        {
            if (position > 0)
            {
                int parentLow = ParentLow(position);
                if (Less(node, _nodes[parentLow]))
                {
                    SiftUpMin(position, node);
                    return;
                }
            }

            TrickleDownMin(position);

            // The entry may have been swapped into a high position, or be (or end up as) the single entry
            // of the last node; either way it may exceed its parent's high.
            int end = _entries[node.Slot].Position;
            if ((end & 1) != 0 || end + 1 >= n)
            {
                SiftUpMax(end, node);
            }
        }
        else
        {
            if (position > 1)
            {
                int parentHigh = ParentLow(position - 1) + 1;
                if (Less(_nodes[parentHigh], node))
                {
                    SiftUpMax(position, node);
                    return;
                }
            }

            TrickleDownMax(position);

            // The entry may have been swapped into a low position, where it may be below its parent's low.
            int end = _entries[node.Slot].Position;
            if ((end & 1) == 0)
            {
                SiftUpMin(end, node);
            }
        }
    }

    /// <summary>Moves <paramref name="node"/> up the min-heap from low position <paramref name="position"/>, filling the hole as it goes.</summary>
    private void SiftUpMin(int position, Node node)
    {
        while (position > 0)
        {
            int parent = ParentLow(position);
            Node parentNode = _nodes[parent];
            if (!Less(node, parentNode))
            {
                break;
            }

            Place(position, parentNode);
            position = parent;
        }

        Place(position, node);
    }

    /// <summary>
    /// Moves <paramref name="node"/> up the max-heap from <paramref name="position"/>, a high position or the
    /// single entry of the last node, filling the hole as it goes.
    /// </summary>
    private void SiftUpMax(int position, Node node)
    {
        while (position > 1)
        {
            int parent = ParentLow(position & ~1) + 1;
            Node parentNode = _nodes[parent];
            if (!Less(parentNode, node))
            {
                break;
            }

            Place(position, parentNode);
            position = parent;
        }

        Place(position, node);
    }

    /// <summary>
    /// Moves the entry at low position <paramref name="position"/> down the min-heap. On the way, a node whose
    /// low exceeds its high swaps them, and the smaller entry carries on down.
    /// </summary>
    private void TrickleDownMin(int position)
    {
        uint n = (uint)_count;
        while (true)
        {
            if ((uint)(position + 1) < n && Less(_nodes[position + 1], _nodes[position]))
            {
                Swap(position, position + 1);
            }

            // Children of node k = position / 2 are nodes 2k + 1 and 2k + 2, with lows at 2p + 2 and 2p + 4.
            int child = (2 * position) + 2;
            if ((uint)child >= n)
            {
                return;
            }

            if ((uint)(child + 2) < n && Less(_nodes[child + 2], _nodes[child]))
            {
                child += 2;
            }

            if (!Less(_nodes[child], _nodes[position]))
            {
                return;
            }

            Swap(position, child);
            position = child;
        }
    }

    /// <summary>
    /// Moves the entry at high position <paramref name="position"/> down the max-heap. On the way, a node whose
    /// high is below its low swaps them, and the larger entry carries on down. A child node with a single
    /// entry counts that entry as its high.
    /// </summary>
    private void TrickleDownMax(int position)
    {
        uint n = (uint)_count;
        while (true)
        {
            if (Less(_nodes[position], _nodes[position - 1]))
            {
                Swap(position - 1, position);
            }

            // Children of node k = position / 2 have highs at 2p + 1 and 2p + 3 (lows one before each).
            int first = (2 * position) + 1;
            if ((uint)(first - 1) >= n)
            {
                return;
            }

            int child = (uint)first < n ? first : first - 1;
            int second = first + 2;
            if ((uint)(second - 1) < n)
            {
                int other = (uint)second < n ? second : second - 1;
                if (Less(_nodes[child], _nodes[other]))
                {
                    child = other;
                }
            }

            if (!Less(_nodes[position], _nodes[child]))
            {
                return;
            }

            Swap(position, child);
            if ((child & 1) == 0)
            {
                return; // a single entry: the last position, with nothing below
            }

            position = child;
        }
    }

    /// <summary>Returns the low position of the parent of the node that contains <paramref name="position"/> (which must not be in the root).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ParentLow(int position) => (((position >> 1) - 1) >> 1) << 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Place(int position, Node node)
    {
        _nodes[position] = node;
        _entries[node.Slot].Position = position;
    }

    private void Swap(int i, int j)
    {
        Node a = _nodes[i];
        Node b = _nodes[j];
        Place(i, b);
        Place(j, a);
    }

    /// <summary>Returns whether <paramref name="a"/> ranks before <paramref name="b"/>: by priority, then (if stable) by enqueue order.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Less(in Node a, in Node b)
    {
        int c = Compare(a.Priority, b.Priority);
        if (c != 0)
        {
            return c < 0;
        }

        return _sequences is { } sequences && sequences[a.Slot] < sequences[b.Slot];
    }

    private int CompareNodes(Node a, Node b)
    {
        int c = Compare(a.Priority, b.Priority);
        if (c == 0 && _sequences is { } sequences)
        {
            c = sequences[a.Slot].CompareTo(sequences[b.Slot]);
        }

        return c;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Compare(TPriority x, TPriority y) =>
        _comparer.Compare(x, y);

    #endregion

    /// <summary>A heap position: the entry's priority and the slot that holds the rest of it.</summary>
    [DebuggerDisplay("{Priority} @ slot {Slot}")]
    private struct Node(TPriority priority, int slot)
    {
        public TPriority Priority = priority;
        public readonly int Slot = slot;
    }

    /// <summary>A slot: the entry's element, its heap position (or the free-list link) and the slot's generation.</summary>
    private struct Entry
    {
        public TElement Element;
        public int Position;
        public int Generation;
    }
}
