using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A priority queue whose entries can be re-prioritized and removed in O(log n) through the
/// <see cref="PriorityQueueHandle"/> returned when they were added.
/// </summary>
/// <typeparam name="TElement">The type of the elements.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// This is the array-backed 4-ary min-heap that <see cref="PriorityQueue{TElement, TPriority}"/>
/// uses, with a position index added. Each entry lives in a slot that records where the entry
/// sits in the heap, so a handle (the issuing queue's id, a slot number and a generation) finds the entry in O(1) and
/// <see cref="UpdatePriority(PriorityQueueHandle, TPriority)"/> and
/// <see cref="Remove(PriorityQueueHandle)"/> only need to restore the heap from that point.
/// <see cref="PriorityQueue{TElement, TPriority}.Remove"/> needs a linear search instead, and
/// <see cref="PriorityQueue{TElement, TPriority}"/> cannot change a priority at all.
/// </para>
/// <para>
/// Every member of <see cref="PriorityQueue{TElement, TPriority}"/> has a counterpart with the same
/// name, parameters and behaviour, so this type can replace it, except
/// <see cref="PriorityQueue{TElement, TPriority}.Remove"/>, which finds an entry by a linear search for
/// its element: remove by handle instead, or use <see cref="KeyedPriorityQueue{TElement, TPriority}"/>
/// to remove by element in O(log n). "Lowest" means first according to <see cref="Comparer"/>.
/// </para>
/// <para>
/// By default, entries with equal priorities come out in no particular order, as in
/// <see cref="PriorityQueue{TElement, TPriority}"/>. Pass <see langword="true"/> for <c>stable</c>
/// to have them come out in the order they were enqueued; changing an entry's priority keeps its
/// place in that order.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the queue.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class IndexedPriorityQueue<TElement, TPriority> : IUpdatablePriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
{
    private const int Log2Arity = 2;
    private const int Arity = 1 << Log2Arity;

    // Layout
    // ------
    // _nodes is the heap: (priority, slot) pairs in 4-ary heap order, so a sift compares
    // priorities without leaving the array. _slots holds what does not move: the element, the
    // enqueue sequence number, the entry's current heap index and the generation handles must
    // match. A sift writes each moved node's new index back to its slot.
    //
    // Slots in [0, _slotCount) are either live (HeapIndex >= 0) or on the free list, in which case
    // HeapIndex encodes the next free slot (see EncodeFree). A slot's generation changes every time
    // its entry leaves the queue, so handles to that entry go stale and stay stale when the slot is
    // reused. Generations are never 0, so default(PriorityQueueHandle) is never live.

    private Node[] _nodes;
    private Slot[] _slots;
    private int _count;
    private int _slotCount;
    private int _freeSlot = -1;
    private int _newSlotGeneration = 1;
    private long _nextSequence;
    private int _version;

    /// <summary><see langword="null"/> when <typeparamref name="TPriority"/> is a value type ordered by the default comparer, so calls can be devirtualized.</summary>
    private readonly OrderComparer<TPriority> _comparer;
    private readonly bool _stable;

    /// <summary>Stamped on every handle this queue issues, so it can reject handles from other queues.</summary>
    private readonly int _queueId = PriorityQueueHandle.NewQueueId();
    private UnorderedItemsCollection? _unorderedItems;

    private struct Node
    {
        public TPriority Priority;
        public int Slot;
    }

    private struct Slot
    {
        public TElement Element;
        public long Sequence;
        public int HeapIndex;
        public int Generation;
    }

    #region Constructors

    /// <summary>Initializes a new, empty instance that uses the default comparer.</summary>
    public IndexedPriorityQueue()
        : this(0, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public IndexedPriorityQueue(int initialCapacity)
        : this(initialCapacity, null, stable: false)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified comparer and tie policy.</summary>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <remarks>Both parameters are optional, so name the one you need: <c>new IndexedPriorityQueue&lt;string, int&gt;(stable: true)</c>.</remarks>
    public IndexedPriorityQueue(IComparer<TPriority>? comparer = null, bool stable = false)
        : this(0, comparer, stable)
    {
    }

    /// <summary>Initializes a new, empty instance with the specified initial capacity, comparer and tie policy.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public IndexedPriorityQueue(int initialCapacity, IComparer<TPriority>? comparer = null, bool stable = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        _nodes = initialCapacity == 0 ? [] : new Node[initialCapacity];
        _slots = initialCapacity == 0 ? [] : new Slot[initialCapacity];
        _comparer = new OrderComparer<TPriority>(comparer);
        _stable = stable;
    }

    /// <summary>
    /// Initializes a new instance that contains the specified elements and priorities and uses the
    /// specified comparer and tie policy. The heap is built in O(n). With <paramref name="stable"/>,
    /// the items count as enqueued in the order <paramref name="items"/> yields them.
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <param name="comparer">The comparer to order priorities with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="stable"><see langword="true"/> to dequeue entries with equal priorities in the order they were enqueued.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public IndexedPriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority>? comparer = null, bool stable = false)
        : this(0, comparer, stable)
    {
        EnqueueRange(items);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the queue.</summary>
    public int Count => _count;

    /// <summary>Gets the number of entries the queue can hold before it grows.</summary>
    public int Capacity => _nodes.Length;

    /// <summary>Gets the comparer that orders priorities.</summary>
    public IComparer<TPriority> Comparer => _comparer.Comparer;

    /// <summary>Gets whether entries with equal priorities are dequeued in the order they were enqueued.</summary>
    public bool IsStable => _stable;

    /// <summary>Gets a collection that enumerates the queue's elements and priorities in no particular order.</summary>
    public UnorderedItemsCollection UnorderedItems => _unorderedItems ??= new UnorderedItemsCollection(this);

    #endregion

    #region Enqueue

    /// <summary>Adds an element with the specified priority and returns a handle to the new entry. O(log n).</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>A handle that identifies the new entry until it leaves the queue.</returns>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority)
    {
        int index = _count;
        if (index == _nodes.Length)
        {
            GrowNodes(index + 1);
        }

        int slot = AllocateSlot(element);
        _count = index + 1;
        MoveUp(new Node { Priority = priority, Slot = slot }, index);
        _version++;
        return new PriorityQueueHandle(slot, _slots[slot].Generation, _queueId);
    }

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>
    /// Adds the specified elements with their priorities. Into an empty queue, or when the batch
    /// is at least as large as the queue, the heap is rebuilt in O(n + m); otherwise each new
    /// entry is sifted into place.
    /// </summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <remarks>Use <see cref="Enqueue(TElement, TPriority)"/> when you need the entries' handles.</remarks>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items is ICollection<(TElement, TPriority)> collection)
        {
            EnsureCapacity(_count + collection.Count);
        }

        int start = _count;
        try
        {
            foreach ((TElement element, TPriority priority) in items)
            {
                AppendUnordered(element, priority);
            }
        }
        finally
        {
            RestoreHeap(start);
        }
    }

    /// <summary>
    /// Adds the specified elements, all with the same priority. Into an empty queue, or when the
    /// batch is at least as large as the queue, the heap is rebuilt in O(n + m); otherwise each new
    /// entry is sifted into place.
    /// </summary>
    /// <param name="elements">The elements to add.</param>
    /// <param name="priority">The priority of every element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>.</exception>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);

        if (elements is ICollection<TElement> collection)
        {
            EnsureCapacity(_count + collection.Count);
        }

        int start = _count;
        try
        {
            foreach (TElement element in elements)
            {
                AppendUnordered(element, priority);
            }
        }
        finally
        {
            RestoreHeap(start);
        }
    }

    /// <summary>
    /// Adds an element and then removes and returns the element with the lowest priority, which may
    /// be the one just added. Faster than <see cref="Enqueue(TElement, TPriority)"/> followed by
    /// <see cref="Dequeue"/>.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>The element with the lowest priority after <paramref name="element"/> was added.</returns>
    /// <remarks>
    /// If <paramref name="element"/> itself is returned, the queue is unchanged. Otherwise the new
    /// entry takes the old minimum's place; use <see cref="Enqueue(TElement, TPriority)"/> and
    /// <see cref="Dequeue"/> if you need its handle.
    /// </remarks>
    public TElement EnqueueDequeue(TElement element, TPriority priority)
    {
        if (_count != 0 && RootPrecedes(priority))
        {
            return ReplaceRoot(element, priority, out _);
        }

        return element;
    }

    /// <summary>
    /// Removes the element with the lowest priority and then adds the specified element. Faster than
    /// <see cref="Dequeue"/> followed by <see cref="Enqueue(TElement, TPriority)"/>.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">Its priority.</param>
    /// <returns>The element that was removed.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement DequeueEnqueue(TElement element, TPriority priority)
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return ReplaceRoot(element, priority, out _);
    }

    #endregion

    #region Peek and dequeue

    /// <summary>Returns the element with the lowest priority without removing it. O(1).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Peek()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _slots[_nodes[0].Slot].Element;
    }

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it. O(1).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count != 0)
        {
            ref Node root = ref _nodes[0];
            element = _slots[root.Slot].Element;
            priority = root.Priority;
            return true;
        }

        element = default;
        priority = default;
        return false;
    }

    /// <summary>Returns the handle of the entry with the lowest priority. O(1).</summary>
    /// <returns>The handle of the entry that <see cref="Dequeue"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public PriorityQueueHandle PeekHandle()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return HandleOf(_nodes[0].Slot);
    }

    /// <summary>Gets the handle of the entry with the lowest priority, if the queue is not empty. O(1).</summary>
    /// <param name="handle">The handle of the entry that <see cref="Dequeue"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeekHandle(out PriorityQueueHandle handle)
    {
        if (_count != 0)
        {
            handle = HandleOf(_nodes[0].Slot);
            return true;
        }

        handle = default;
        return false;
    }

    /// <summary>Removes and returns the element with the lowest priority. O(log n).</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    public TElement Dequeue()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        int slot = _nodes[0].Slot;
        TElement element = _slots[slot].Element;
        RemoveAtIndex(0);
        FreeSlot(slot);
        return element;
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority. O(log n).</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count != 0)
        {
            Node root = _nodes[0];
            element = _slots[root.Slot].Element;
            priority = root.Priority;
            RemoveAtIndex(0);
            FreeSlot(root.Slot);
            return true;
        }

        element = default;
        priority = default;
        return false;
    }

    #endregion

    #region Handles

    /// <summary>Returns whether the entry a handle identifies is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool Contains(PriorityQueueHandle handle) => GetHeapIndex(handle) >= 0;

    /// <summary>Returns the element of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's element.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TElement GetElement(PriorityQueueHandle handle)
    {
        if (GetHeapIndex(handle) < 0)
        {
            ThrowHelper.ThrowInvalidHandle(nameof(handle));
        }

        return _slots[handle.Slot].Element;
    }

    /// <summary>Returns the priority of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's priority.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TPriority GetPriority(PriorityQueueHandle handle)
    {
        int index = GetHeapIndex(handle);
        if (index < 0)
        {
            ThrowHelper.ThrowInvalidHandle(nameof(handle));
        }

        return _nodes[index].Priority;
    }

    /// <summary>Gets the priority of the entry a handle identifies, if it is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="priority">The entry's priority, or <see langword="default"/> if it is not in the queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool TryGetPriority(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TPriority priority)
    {
        int index = GetHeapIndex(handle);
        if (index >= 0)
        {
            priority = _nodes[index].Priority;
            return true;
        }

        priority = default;
        return false;
    }

    /// <summary>Changes the priority of an entry, moving it towards the front or the back as needed. O(log n).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority)
    {
        int index = GetHeapIndex(handle);
        if (index < 0)
        {
            ThrowHelper.ThrowInvalidHandle(nameof(handle));
        }

        Node node = _nodes[index];
        int order = ComparePriorities(priority, node.Priority);
        node.Priority = priority;
        if (order < 0)
        {
            MoveUp(node, index);
        }
        else if (order > 0)
        {
            MoveDown(node, index);
        }
        else
        {
            _nodes[index] = node;
        }

        _version++;
    }

    /// <summary>
    /// Changes the priority of an entry only if the new priority is lower than the current one,
    /// which moves the entry towards the front. O(log n).
    /// </summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority)
    {
        int index = GetHeapIndex(handle);
        if (index < 0)
        {
            ThrowHelper.ThrowInvalidHandle(nameof(handle));
        }

        Node node = _nodes[index];
        if (ComparePriorities(priority, node.Priority) >= 0)
        {
            return false;
        }

        node.Priority = priority;
        MoveUp(node, index);
        _version++;
        return true;
    }

    /// <summary>Removes the entry a handle identifies, if it is still in the queue. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle) => Remove(handle, out _, out _);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents. O(log n).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        int index = GetHeapIndex(handle);
        if (index < 0)
        {
            element = default;
            priority = default;
            return false;
        }

        element = _slots[handle.Slot].Element;
        priority = _nodes[index].Priority;
        RemoveAtIndex(index);
        FreeSlot(handle.Slot);
        return true;
    }

    #endregion

    #region Bulk removal and capacity

    /// <summary>Removes every entry that matches a predicate, then rebuilds the heap. O(n).</summary>
    /// <param name="match">Returns <see langword="true"/> for the entries to remove. It must not change the queue.</param>
    /// <returns>The number of entries removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <remarks>If <paramref name="match"/> throws, the queue is unchanged.</remarks>
    public int RemoveAll(Func<TElement, TPriority, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return RemoveAll(match, onRemoved: null);
    }

    /// <summary>Removes all entries. Their handles go stale. O(n).</summary>
    public void Clear()
    {
        if (_count == 0)
        {
            return;
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
        {
            Array.Clear(_nodes, 0, _count);
        }

        Slot[] slots = _slots;
        int free = -1;
        for (int i = _slotCount - 1; i >= 0; i--)
        {
            ref Slot s = ref slots[i];
            if (s.HeapIndex >= 0)
            {
                s.Generation = NextGeneration(s.Generation);
                if (RuntimeHelpers.IsReferenceOrContainsReferences<TElement>())
                {
                    s.Element = default!;
                }
            }

            s.HeapIndex = EncodeFree(free);
            free = i;
        }

        _freeSlot = free;
        _count = 0;
        _version++;
    }

    /// <summary>Ensures the queue can hold at least the specified number of entries without growing.</summary>
    /// <param name="capacity">The minimum capacity.</param>
    /// <returns>The new capacity.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (_nodes.Length < capacity)
        {
            GrowNodes(capacity);
        }

        if (_slots.Length < capacity)
        {
            GrowSlots(capacity);
        }

        return _nodes.Length;
    }

    /// <summary>
    /// Sets the capacity to the number of entries, if that is less than 90% of the current capacity.
    /// Slot storage shrinks only down to the highest slot still in use, because live handles refer to slots by number.
    /// </summary>
    public void TrimExcess()
    {
        int threshold = (int)(_nodes.Length * 0.9);
        if (_count >= threshold)
        {
            return;
        }

        Array.Resize(ref _nodes, _count);

        // Drop free slots above the highest live one. A slot that is dropped and later recreated must
        // not accept handles issued for its earlier entries, so new slots start above every dropped generation.
        Slot[] slots = _slots;
        int newSlotCount = _slotCount;
        while (newSlotCount > 0 && slots[newSlotCount - 1].HeapIndex < 0)
        {
            newSlotCount--;
            _newSlotGeneration = Math.Max(_newSlotGeneration, NextGeneration(slots[newSlotCount].Generation));
        }

        int free = -1;
        for (int i = newSlotCount - 1; i >= 0; i--)
        {
            if (slots[i].HeapIndex < 0)
            {
                slots[i].HeapIndex = EncodeFree(free);
                free = i;
            }
        }

        _freeSlot = free;
        _slotCount = newSlotCount;
        Array.Resize(ref _slots, newSlotCount);
        _version++;
    }

    #endregion

    #region Internals shared with KeyedPriorityQueue

    /// <summary>Returns whether the current minimum would be dequeued before a new entry with the given priority.</summary>
    internal bool RootPrecedes(TPriority priority)
    {
        Debug.Assert(_count != 0);
        int order = ComparePriorities(_nodes[0].Priority, priority);

        // A new entry is always the latest, so in stable mode the root also wins a tie.
        return _stable ? order <= 0 : order < 0;
    }

    /// <summary>Replaces the minimum with a new entry in its slot. The old minimum's handles go stale.</summary>
    internal TElement ReplaceRoot(TElement element, TPriority priority, out PriorityQueueHandle handle)
    {
        Debug.Assert(_count != 0);
        int slot = _nodes[0].Slot;
        ref Slot s = ref _slots[slot];
        TElement removed = s.Element;
        s.Generation = NextGeneration(s.Generation);
        s.Element = element;
        s.Sequence = _nextSequence++;
        MoveDown(new Node { Priority = priority, Slot = slot }, 0);
        _version++;
        handle = new PriorityQueueHandle(slot, s.Generation, _queueId);
        return removed;
    }

    /// <summary>Adds an entry at the end of the heap without restoring heap order; call <see cref="RestoreHeap"/> afterwards.</summary>
    internal PriorityQueueHandle AppendUnordered(TElement element, TPriority priority)
    {
        int index = _count;
        if (index == _nodes.Length)
        {
            GrowNodes(index + 1);
        }

        int slot = AllocateSlot(element);
        _nodes[index] = new Node { Priority = priority, Slot = slot };
        _slots[slot].HeapIndex = index;
        _count = index + 1;
        return new PriorityQueueHandle(slot, _slots[slot].Generation, _queueId);
    }

    /// <summary>Restores heap order after entries were appended from <paramref name="start"/> on.</summary>
    internal void RestoreHeap(int start)
    {
        int added = _count - start;
        if (added == 0)
        {
            return;
        }

        if (added >= start)
        {
            Heapify();
        }
        else
        {
            // Sifting up only touches ancestors, which all sit before index i, so the prefix [0, i] is a heap after each step.
            Node[] nodes = _nodes;
            for (int i = start; i < _count; i++)
            {
                MoveUp(nodes[i], i);
            }
        }

        _version++;
    }

    internal int RemoveAll(Func<TElement, TPriority, bool> match, Action<TElement>? onRemoved)
    {
        int count = _count;
        if (count == 0)
        {
            return 0;
        }

        // Ask the predicate about every entry before changing anything, so an exception leaves the queue as it was.
        bool[] remove = ArrayPool<bool>.Shared.Rent(count);
        int removed = 0;
        try
        {
            int version = _version;
            Node[] nodes = _nodes;
            for (int i = 0; i < count; i++)
            {
                bool matched = match(_slots[nodes[i].Slot].Element, nodes[i].Priority);
                remove[i] = matched;
                removed += matched ? 1 : 0;
            }

            if (version != _version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (removed == 0)
            {
                return 0;
            }

            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                Node node = nodes[i];
                if (remove[i])
                {
                    onRemoved?.Invoke(_slots[node.Slot].Element);
                    FreeSlot(node.Slot);
                }
                else
                {
                    nodes[kept++] = node;
                }
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
            {
                Array.Clear(nodes, kept, count - kept);
            }

            _count = kept;
            Heapify();
            _version++;
            return removed;
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(remove);
        }
    }

    #endregion

    #region Heap operations

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ComparePriorities(TPriority x, TPriority y) =>
        _comparer.Compare(x, y);

    /// <summary>Returns whether <paramref name="a"/> should be dequeued before <paramref name="b"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Precedes(in Node a, in Node b)
    {
        int order = ComparePriorities(a.Priority, b.Priority);
        if (order != 0 || !_stable)
        {
            return order < 0;
        }

        return _slots[a.Slot].Sequence < _slots[b.Slot].Sequence;
    }

    private void MoveUp(Node node, int index)
    {
        Node[] nodes = _nodes;
        Slot[] slots = _slots;

        while (index > 0)
        {
            int parentIndex = (index - 1) >> Log2Arity;
            Node parent = nodes[parentIndex];
            if (!Precedes(node, parent))
            {
                break;
            }

            nodes[index] = parent;
            slots[parent.Slot].HeapIndex = index;
            index = parentIndex;
        }

        nodes[index] = node;
        slots[node.Slot].HeapIndex = index;
    }

    private void MoveDown(Node node, int index)
    {
        Node[] nodes = _nodes;
        Slot[] slots = _slots;
        int size = _count;

        int childIndex;
        while ((childIndex = (index << Log2Arity) + 1) < size)
        {
            Node minChild = nodes[childIndex];
            int minChildIndex = childIndex;
            int childIndexUpperBound = Math.Min(childIndex + Arity, size);
            while (++childIndex < childIndexUpperBound)
            {
                Node next = nodes[childIndex];
                if (Precedes(next, minChild))
                {
                    minChild = next;
                    minChildIndex = childIndex;
                }
            }

            if (!Precedes(minChild, node))
            {
                break;
            }

            nodes[index] = minChild;
            slots[minChild.Slot].HeapIndex = index;
            index = minChildIndex;
        }

        nodes[index] = node;
        slots[node.Slot].HeapIndex = index;
    }

    private void Heapify()
    {
        Node[] nodes = _nodes;
        Slot[] slots = _slots;
        int count = _count;

        // MoveDown records positions only for nodes it moves, so record everyone's first.
        for (int i = 0; i < count; i++)
        {
            slots[nodes[i].Slot].HeapIndex = i;
        }

        for (int i = (count - 2) >> Log2Arity; i >= 0; i--)
        {
            MoveDown(nodes[i], i);
        }
    }

    /// <summary>Removes the node at a heap index and restores heap order. The caller frees its slot.</summary>
    private void RemoveAtIndex(int index)
    {
        Node[] nodes = _nodes;
        int lastIndex = --_count;

        if (index < lastIndex)
        {
            Node last = nodes[lastIndex];
            if (index > 0 && Precedes(last, nodes[(index - 1) >> Log2Arity]))
            {
                MoveUp(last, index);
            }
            else
            {
                MoveDown(last, index);
            }
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPriority>())
        {
            nodes[lastIndex] = default;
        }

        _version++;
    }

    #endregion

    #region Slots

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetHeapIndex(PriorityQueueHandle handle)
    {
        int slot = handle.Slot;
        if (handle.QueueId == _queueId && (uint)slot < (uint)_slotCount)
        {
            ref Slot s = ref _slots[slot];
            if (s.Generation == handle.Generation)
            {
                return s.HeapIndex;
            }
        }

        return -1;
    }

    private PriorityQueueHandle HandleOf(int slot) => new(slot, _slots[slot].Generation, _queueId);

    private int AllocateSlot(TElement element)
    {
        int slot = _freeSlot;
        if (slot >= 0)
        {
            _freeSlot = DecodeFree(_slots[slot].HeapIndex);
        }
        else
        {
            slot = _slotCount;
            if (slot == _slots.Length)
            {
                GrowSlots(slot + 1);
            }

            _slots[slot].Generation = _newSlotGeneration;
            _slotCount = slot + 1;
        }

        ref Slot s = ref _slots[slot];
        s.Element = element;
        s.Sequence = _nextSequence++;
        return slot;
    }

    private void FreeSlot(int slot)
    {
        ref Slot s = ref _slots[slot];
        s.Generation = NextGeneration(s.Generation);
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TElement>())
        {
            s.Element = default!;
        }

        s.HeapIndex = EncodeFree(_freeSlot);
        _freeSlot = slot;
    }

    /// <summary>Generations count up and skip 0, which is reserved for <see langword="default"/> handles.</summary>
    private static int NextGeneration(int generation)
    {
        int next = unchecked(generation + 1);
        return next == 0 ? 1 : next;
    }

    /// <summary>Encodes a free-list link (-1 for none) as a negative heap index: -1 → -1, k → -2 - k.</summary>
    private static int EncodeFree(int nextFree) => nextFree < 0 ? -1 : -2 - nextFree;

    private static int DecodeFree(int heapIndex) => heapIndex == -1 ? -1 : -2 - heapIndex;

    private void GrowNodes(int minCapacity) => Array.Resize(ref _nodes, NewCapacity(_nodes.Length, minCapacity));

    private void GrowSlots(int minCapacity) => Array.Resize(ref _slots, NewCapacity(_slots.Length, minCapacity));

    private static int NewCapacity(int current, int minCapacity)
    {
        const int GrowFactor = 2;
        const int MinimumGrow = 4;

        int newCapacity = GrowFactor * current;
        if ((uint)newCapacity > (uint)Array.MaxLength)
        {
            newCapacity = Array.MaxLength;
        }

        newCapacity = Math.Max(newCapacity, current + MinimumGrow);
        return Math.Max(newCapacity, minCapacity);
    }

    #endregion
}
