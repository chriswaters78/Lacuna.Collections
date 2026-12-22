using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A priority queue for integer priorities that never fall below the last priority dequeued,
/// with O(1) enqueue and priority changes and O(log C) amortized dequeue, where C is the spread of the
/// priorities in the queue.
/// </summary>
/// <typeparam name="TElement">The type of the elements.</typeparam>
/// <typeparam name="TPriority">
/// The type of the priorities: any built-in integer type, signed or unsigned, from <see cref="byte"/> to
/// <see cref="UInt128"/>, including <see cref="nint"/>, <see cref="nuint"/> and <see cref="char"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// This is the radix heap of Ahuja, Mehlhorn, Orlin and Tarjan in the form that buckets entries by the
/// highest bit in which their priority differs from the last priority dequeued. Each entry moves to a
/// lower bucket at most once per bit of the priority type, so a dequeue costs O(log C) amortized and
/// never compares more than a handful of priorities. It is the usual choice for Dijkstra's algorithm
/// with integer edge weights and for discrete event simulation.
/// </para>
/// <para>
/// The queue is <em>monotone</em>: <see cref="Enqueue(TElement, TPriority)"/>,
/// <see cref="UpdatePriority(PriorityQueueHandle, TPriority)"/>,
/// <see cref="TryDecreasePriority(PriorityQueueHandle, TPriority)"/> and the other members that add
/// or change a priority throw <see cref="ArgumentOutOfRangeException"/> for a priority below
/// <see cref="LastDequeuedPriority"/>. Dijkstra's algorithm and event simulations meet this rule
/// naturally, because a new tentative distance or event time is never earlier than the current one.
/// </para>
/// <para>
/// Entries with equal priorities are dequeued in first-in, first-out order. An entry whose priority
/// is changed counts as newly enqueued for this purpose.
/// </para>
/// <para>
/// Priorities are ordered by their numeric value, so <see cref="Comparer"/> is always
/// <see cref="Comparer{T}.Default"/>; the queue does not accept a custom comparer.
/// </para>
/// <para>
/// Each bucket stores its entries in its own array, so that finding the minimum and moving entries
/// down read memory in order. <see cref="Capacity"/> counts handle slots; bucket arrays grow as
/// needed and keep their size between uses. <see cref="TrimExcess"/> releases both.
/// </para>
/// <para>Instance members are not thread safe.</para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, LastDequeuedPriority = {LastDequeuedPriority}")]
[DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
public sealed partial class RadixHeap<TElement, TPriority> : IUpdatablePriorityQueue<TElement, TPriority>, IOrderedSnapshot<TElement, TPriority>
    where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
{
    // Layout
    // ------
    // Each entry is an Item (priority, element, slot) in one of the bucket arrays. Bucket 0 holds
    // entries whose priority equals _base; bucket i > 0 holds entries whose priority first differs
    // from _base in bit i - 1 (counting from the least significant bit). Because every priority is
    // >= _base, every entry in bucket i is lower than every entry in bucket j > i. Keeping the items
    // of a bucket together means finding the minimum and spreading a bucket out read memory in order.
    //
    // A handle names a slot in _slots, which records where its entry's item is now, plus the
    // generation the slot had when the entry was added. Free slots have Generation 0 and form a
    // singly linked list through SlotEntry.Position.
    //
    // Items are never swapped: an entry that leaves its bucket leaves a dead item behind (Slot ==
    // Dead), new items go at the end, and bucket 0 is consumed from the front. So every bucket is in
    // insertion order, which makes ties first in, first out. Dead items are dropped when a bucket is
    // spread out or compacted; compaction happens only when that frees at least half the array, so
    // it is O(1) amortized.
    //
    // Signed types need no special case: mapping p to p ^ MinValue orders two's complement values
    // as unsigned ones, and the mapping cancels out of (p ^ MinValue) ^ (base ^ MinValue) = p ^ base.

    /// <summary>The number of bits in <typeparamref name="TPriority"/>.</summary>
    private static readonly int s_width = int.CreateTruncating(TPriority.LeadingZeroCount(TPriority.Zero));

    /// <summary>One bucket per possible highest differing bit, plus bucket 0 for priorities equal to the base.</summary>
    private static readonly int s_bucketCount = s_width + 1;

    private const int NoSlot = -1;
    private const int NoPosition = -1;
    private const int Dead = -1;
    private const int DefaultBucketCapacity = 4;

    /// <summary>The widest priority type supported: <see cref="BucketMask"/> has room for 3 × 64 buckets.</summary>
    private const int MaxWidth = 128;

    private SlotEntry[] _slots;
    private readonly Bucket[] _buckets;
    private BucketMask _nonEmpty;

    /// <summary>The priority the buckets are relative to. Never above <see cref="_floor"/>.</summary>
    private TPriority _base;

    /// <summary>The lowest priority the queue accepts; see <see cref="LastDequeuedPriority"/>.</summary>
    private TPriority _floor;

    private int _count;

    /// <summary>Slots at or above this index have never been used since the last <see cref="Clear"/>.</summary>
    private int _slotsUsed;
    private int _freeList = NoSlot;

    /// <summary>
    /// When bucket 0 is empty and this is not <see cref="NoPosition"/>: the position of the first item with
    /// the lowest priority in the lowest non-empty bucket, as found by the last peek. Reset by every change.
    /// </summary>
    private int _minPosition = NoPosition;

    private uint _nextGeneration;
    private int _version;

    /// <summary>Stamped on every handle this queue issues, so it can reject handles from other queues.</summary>
    private readonly int _queueId = PriorityQueueHandle.NewQueueId();
    private UnorderedItemsCollection? _unorderedItems;

    #region Constructors

    /// <summary>Initializes a new, empty instance.</summary>
    public RadixHeap()
        : this(0)
    {
    }

    /// <summary>Initializes a new, empty instance with handle slots for the specified number of entries.</summary>
    /// <param name="initialCapacity">The number of entries the queue can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.</exception>
    public RadixHeap(int initialCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        if (s_width > MaxWidth)
        {
            throw new NotSupportedException(SR.PriorityTypeTooWide);
        }

        _slots = initialCapacity == 0 ? [] : new SlotEntry[initialCapacity];
        _buckets = new Bucket[s_bucketCount];
        _buckets.AsSpan().Fill(new Bucket { Items = [] });
        _base = TPriority.MinValue;
        _floor = TPriority.MinValue;

        // Generations are never 0, so default(PriorityQueueHandle) is never live. A handle from another
        // queue is always rejected by its queue id, so every queue can start at 1.
        _nextGeneration = 1;
    }

    /// <summary>Initializes a new instance that contains the specified elements and priorities.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public RadixHeap(IEnumerable<(TElement Element, TPriority Priority)> items)
        : this(0)
    {
        EnqueueRange(items);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the queue.</summary>
    public int Count => _count;

    /// <summary>Gets the number of entries the queue can hold before it grows.</summary>
    /// <remarks>Bucket arrays are sized separately, as entries move between buckets.</remarks>
    public int Capacity => _slots.Length;

    /// <summary>Gets the comparer that orders priorities, which is always <see cref="Comparer{T}.Default"/>.</summary>
    public IComparer<TPriority> Comparer => Comparer<TPriority>.Default;

    /// <summary>
    /// Gets the lowest priority the queue accepts: the priority of the last entry dequeued, or
    /// <typeparamref name="TPriority"/>'s <c>MinValue</c> if nothing has been dequeued since the queue was
    /// created or cleared.
    /// </summary>
    /// <remarks>
    /// Members that add an entry or change a priority throw <see cref="ArgumentOutOfRangeException"/> for
    /// a priority below this value. It rises with each dequeue, and <see cref="Clear"/> resets it.
    /// </remarks>
    public TPriority LastDequeuedPriority => _floor;

    /// <summary>Gets a collection that enumerates the entries of the queue in no particular order.</summary>
    public UnorderedItemsCollection UnorderedItems => _unorderedItems ??= new UnorderedItemsCollection(this);

    #endregion

    #region Adding

    /// <summary>Adds an element with the specified priority and returns a handle to the new entry. O(1) amortized.</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>A handle that identifies the new entry until it leaves the queue.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public PriorityQueueHandle Enqueue(TElement element, TPriority priority)
    {
        if (priority < _floor)
        {
            ThrowPriorityBelowFloor(priority, nameof(priority));
        }

        return Add(element, priority);
    }

    void IPriorityQueue<TElement, TPriority>.Enqueue(TElement element, TPriority priority) => Enqueue(element, priority);

    /// <summary>Adds a sequence of elements and priorities.</summary>
    /// <param name="items">The (element, priority) pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A priority in <paramref name="items"/> is less than <see cref="LastDequeuedPriority"/>. The pairs before it stay in the queue.
    /// </exception>
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is ICollection<(TElement, TPriority)> collection)
        {
            EnsureCapacity(_count + collection.Count);
        }

        foreach ((TElement element, TPriority priority) in items)
        {
            if (priority < _floor)
            {
                ThrowPriorityBelowFloor(priority, nameof(items));
            }

            Add(element, priority);
        }
    }

    /// <summary>Adds a sequence of elements, all with the same priority.</summary>
    /// <param name="elements">The elements to add.</param>
    /// <param name="priority">The priority of every element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (priority < _floor)
        {
            ThrowPriorityBelowFloor(priority, nameof(priority));
        }

        if (elements is ICollection<TElement> collection)
        {
            EnsureCapacity(_count + collection.Count);
        }

        foreach (TElement element in elements)
        {
            Add(element, priority);
        }
    }

    #endregion

    #region Removing the minimum

    /// <summary>Returns the element with the lowest priority without removing it.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <remarks>
    /// O(1) when the minimum is already known; otherwise this scans one bucket and remembers the result
    /// until the queue changes, so a following <see cref="Dequeue"/> does not scan it again.
    /// </remarks>
    public TElement Peek()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return MinItem().Element;
    }

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it.</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count == 0)
        {
            element = default;
            priority = default;
            return false;
        }

        ref Item item = ref MinItem();
        element = item.Element;
        priority = item.Priority;
        return true;
    }

    /// <summary>Returns the handle of the entry with the lowest priority.</summary>
    /// <returns>The handle of the entry that <see cref="Dequeue"/> would remove.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <remarks>Costs the same as <see cref="Peek"/>.</remarks>
    public PriorityQueueHandle PeekHandle()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return HandleOf(MinItem().Slot);
    }

    /// <summary>Gets the handle of the entry with the lowest priority, if the queue is not empty.</summary>
    /// <param name="handle">The handle of the entry that <see cref="Dequeue"/> would remove, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    /// <remarks>Costs the same as <see cref="Peek"/>.</remarks>
    public bool TryPeekHandle(out PriorityQueueHandle handle)
    {
        if (_count == 0)
        {
            handle = default;
            return false;
        }

        handle = HandleOf(MinItem().Slot);
        return true;
    }

    /// <summary>Removes and returns the element with the lowest priority. O(log C) amortized.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <remarks>Sets <see cref="LastDequeuedPriority"/> to the priority of the removed entry.</remarks>
    public TElement Dequeue()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return RemoveMin(out _);
    }

    /// <summary>Removes the element with the lowest priority and returns it with its priority. O(log C) amortized.</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    /// <remarks>Sets <see cref="LastDequeuedPriority"/> to the priority of the removed entry.</remarks>
    public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (_count == 0)
        {
            element = default;
            priority = default;
            return false;
        }

        element = RemoveMin(out priority);
        return true;
    }

    /// <summary>
    /// Adds an element with the specified priority, then removes and returns the element with the lowest
    /// priority. This is the same as <see cref="Enqueue(TElement, TPriority)"/> followed by
    /// <see cref="Dequeue"/>, but cheaper when the new element is the one returned.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>
    /// <paramref name="element"/> if the queue is empty or every queued priority is greater than
    /// <paramref name="priority"/>; otherwise the element with the lowest priority, which is replaced in the
    /// queue by <paramref name="element"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    /// <remarks>
    /// Ties go to the entry already in the queue, because ties are first in, first out. The new entry's
    /// handle is not returned; use <see cref="Enqueue(TElement, TPriority)"/> and <see cref="Dequeue"/> if you need it.
    /// </remarks>
    public TElement EnqueueDequeue(TElement element, TPriority priority)
    {
        if (priority < _floor)
        {
            ThrowPriorityBelowFloor(priority, nameof(priority));
        }

        if (_count == 0 || priority < MinItem().Priority)
        {
            // The new entry would come straight back out. _base stays put: it may lag behind the floor.
            _floor = priority;
            return element;
        }

        TElement result = RemoveMin(out _);
        Add(element, priority);
        return result;
    }

    /// <summary>
    /// Removes the element with the lowest priority and adds an element with the specified priority.
    /// This is the same as <see cref="Dequeue"/> followed by <see cref="Enqueue(TElement, TPriority)"/>.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>The element with the lowest priority before the call.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="priority"/> is less than the lowest priority in the queue, which is what
    /// <see cref="LastDequeuedPriority"/> becomes. The queue is left unchanged.
    /// </exception>
    /// <remarks>
    /// The new entry's handle is not returned; use <see cref="Dequeue"/> and
    /// <see cref="Enqueue(TElement, TPriority)"/> if you need it.
    /// </remarks>
    public TElement DequeueEnqueue(TElement element, TPriority priority)
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        TPriority minimum = MinItem().Priority;
        if (priority < minimum)
        {
            ThrowHelper.ThrowPriorityBelowFloor(priority, nameof(priority), minimum);
        }

        TElement result = RemoveMin(out _);
        Add(element, priority);
        return result;
    }

    /// <summary>Removes all entries and resets <see cref="LastDequeuedPriority"/>. Every handle becomes stale.</summary>
    public void Clear()
    {
        foreach (ref Bucket bucket in _buckets.AsSpan())
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<Item>())
            {
                Array.Clear(bucket.Items, bucket.Start, bucket.End - bucket.Start);
            }

            bucket.Start = 0;
            bucket.End = 0;
            bucket.Live = 0;
        }

        Array.Clear(_slots, 0, _slotsUsed);
        _nonEmpty = default;
        _count = 0;
        _slotsUsed = 0;
        _freeList = NoSlot;
        _minPosition = NoPosition;
        _base = TPriority.MinValue;
        _floor = TPriority.MinValue;
        _version++;
    }

    #endregion

    #region Handles

    /// <summary>Returns whether the entry a handle identifies is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool Contains(PriorityQueueHandle handle) =>
        handle.QueueId == _queueId &&
        (uint)handle.Slot < (uint)_slotsUsed &&
        handle.Generation != 0 &&
        _slots[handle.Slot].Generation == handle.Generation;

    /// <summary>Returns the element of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's element.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TElement GetElement(PriorityQueueHandle handle) => LiveItem(handle).Element;

    /// <summary>Returns the priority of the entry a handle identifies. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's priority.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    public TPriority GetPriority(PriorityQueueHandle handle) => LiveItem(handle).Priority;

    /// <summary>Gets the priority of the entry a handle identifies, if it is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="priority">The entry's priority, or <see langword="default"/> if it is not in the queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    public bool TryGetPriority(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (!Contains(handle))
        {
            priority = default;
            return false;
        }

        priority = ItemOf(handle.Slot).Priority;
        return true;
    }

    /// <summary>Changes the priority of an entry. O(1).</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="priority"/> is less than <see cref="LastDequeuedPriority"/>.</exception>
    /// <remarks>
    /// If the priority changes, the entry goes behind any entries that already have the new priority,
    /// as if it had just been enqueued. Setting the same priority leaves it where it is.
    /// </remarks>
    public void UpdatePriority(PriorityQueueHandle handle, TPriority priority)
    {
        ref Item item = ref LiveItem(handle);
        if (priority < _floor)
        {
            ThrowPriorityBelowFloor(priority, nameof(priority));
        }

        if (priority != item.Priority)
        {
            Move(handle.Slot, priority);
        }
    }

    /// <summary>
    /// Lowers the priority of an entry if the new priority is lower than the current one. O(1).
    /// This is the "relax" step of Dijkstra's algorithm.
    /// </summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="priority"/> is lower than the entry's priority and less than <see cref="LastDequeuedPriority"/>.
    /// </exception>
    public bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority)
    {
        ref Item item = ref LiveItem(handle);
        if (priority >= item.Priority)
        {
            return false;
        }

        if (priority < _floor)
        {
            ThrowPriorityBelowFloor(priority, nameof(priority));
        }

        Move(handle.Slot, priority);
        return true;
    }

    /// <summary>Removes the entry a handle identifies, if it is still in the queue. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    /// <remarks>Removing an entry does not change <see cref="LastDequeuedPriority"/>.</remarks>
    public bool Remove(PriorityQueueHandle handle) => Remove(handle, out _, out _);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents. O(1).</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    /// <remarks>Removing an entry does not change <see cref="LastDequeuedPriority"/>.</remarks>
    public bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (!Contains(handle))
        {
            element = default;
            priority = default;
            return false;
        }

        int slot = handle.Slot;
        ref SlotEntry entry = ref _slots[slot];
        ref Item item = ref _buckets[entry.Bucket].Items[entry.Position];
        element = item.Element;
        priority = item.Priority;
        Kill(entry.Bucket, entry.Position);
        FreeSlot(slot);
        _count--;
        _minPosition = NoPosition;
        _version++;
        return true;
    }

    #endregion

    #region Bulk operations

    /// <summary>Removes every entry that matches a predicate. O(n).</summary>
    /// <param name="match">Returns <see langword="true"/> for the entries to remove. It must not change the queue.</param>
    /// <returns>The number of entries removed. Their handles become stale.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="match"/> changed the queue.</exception>
    /// <remarks>
    /// If <paramref name="match"/> throws, the queue is unchanged. Removing entries does not change
    /// <see cref="LastDequeuedPriority"/>.
    /// </remarks>
    public int RemoveAll(Func<TElement, TPriority, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return RemoveAll(match, onRemoved: null);
    }

    /// <summary>
    /// Returns an array of the entries in the order <see cref="Dequeue"/> would remove them, without
    /// removing them. O(n log n).
    /// </summary>
    /// <returns>A new array of (element, priority) pairs, lowest priority first; equal priorities in enqueue order.</returns>
    public (TElement Element, TPriority Priority)[] ToOrderedArray()
    {
        // UnorderedItems walks each bucket in insertion order, and equal priorities share a bucket,
        // so a stable sort by priority reproduces the dequeue order exactly.
        var items = new (TElement Element, TPriority Priority)[_count];
        int i = 0;
        foreach ((TElement Element, TPriority Priority) item in UnorderedItems)
        {
            items[i++] = item;
        }

        return [.. items.OrderBy(static item => item.Priority)];
    }

    /// <summary>
    /// Removes every entry that matches <paramref name="match"/>, calling <paramref name="onRemoved"/>
    /// with each removed element. Asks the predicate about every entry before removing any.
    /// </summary>
    internal int RemoveAll(Func<TElement, TPriority, bool> match, Action<TElement>? onRemoved)
    {
        if (_count == 0)
        {
            return 0;
        }

        int[] matched = ArrayPool<int>.Shared.Rent(_count);
        try
        {
            int version = _version;
            int removed = 0;
            foreach (ref Bucket bucket in _buckets.AsSpan())
            {
                for (int position = bucket.Start; position < bucket.End; position++)
                {
                    ref Item item = ref bucket.Items[position];
                    if (item.Slot != Dead && match(item.Element, item.Priority))
                    {
                        matched[removed++] = item.Slot;
                    }

                    if (version != _version)
                    {
                        ThrowHelper.ThrowVersionChanged();
                    }
                }
            }

            for (int i = 0; i < removed; i++)
            {
                int slot = matched[i];
                ref SlotEntry entry = ref _slots[slot];
                TElement element = _buckets[entry.Bucket].Items[entry.Position].Element;
                Kill(entry.Bucket, entry.Position);
                FreeSlot(slot);
                _count--;
                onRemoved?.Invoke(element);
            }

            if (removed != 0)
            {
                _minPosition = NoPosition;
                _version++;
            }

            return removed;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(matched);
        }
    }

    #endregion

    #region Capacity

    /// <summary>Ensures the queue can hold the specified number of entries without growing its slot table.</summary>
    /// <param name="capacity">The minimum capacity.</param>
    /// <returns>The new <see cref="Capacity"/>, which is at least <paramref name="capacity"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (_slots.Length < capacity)
        {
            Grow(capacity);
            _version++;
        }

        return _slots.Length;
    }

    /// <summary>
    /// Releases unused memory: reduces <see cref="Capacity"/> to the number of slots in use, and each
    /// bucket's array to its number of entries, where that saves at least 10%.
    /// </summary>
    /// <remarks>
    /// Entries keep their storage slot for as long as they are queued, so that their handles stay valid.
    /// Only free slots after the last occupied one can be released; free slots between occupied ones are kept.
    /// </remarks>
    public void TrimExcess()
    {
        foreach (ref Bucket bucket in _buckets.AsSpan())
        {
            if (bucket.Live == 0)
            {
                bucket.Items = [];
            }
            else if (bucket.Live < (int)(bucket.Items.Length * 0.9))
            {
                Compact(ref bucket, new Item[bucket.Live]);
            }
        }

        int used = _slotsUsed;
        while (used > 0 && _slots[used - 1].Generation == 0)
        {
            used--;
        }

        if (used < (int)(_slots.Length * 0.9))
        {
            Array.Resize(ref _slots, used);
            _slotsUsed = used;

            // Rebuild the free list without the released slots, lowest slot first.
            _freeList = NoSlot;
            for (int i = used - 1; i >= 0; i--)
            {
                if (_slots[i].Generation == 0)
                {
                    _slots[i].Position = _freeList;
                    _freeList = i;
                }
            }
        }

        _minPosition = NoPosition;
        _version++;
    }

    #endregion

    #region Implementation

    /// <summary>Returns the bucket of a priority that is at least <see cref="_base"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int BucketOf(TPriority priority) =>
        s_width - int.CreateTruncating(TPriority.LeadingZeroCount(priority ^ _base));

    /// <summary>Returns a handle to the live entry in <paramref name="slot"/>.</summary>
    private PriorityQueueHandle HandleOf(int slot) => new(slot, _slots[slot].Generation, _queueId);

    /// <summary>Returns the item of a live entry.</summary>
    private ref Item ItemOf(int slot)
    {
        ref SlotEntry entry = ref _slots[slot];
        return ref _buckets[entry.Bucket].Items[entry.Position];
    }

    private PriorityQueueHandle Add(TElement element, TPriority priority)
    {
        int slot = AllocateSlot();
        int generation = NextGeneration();
        _slots[slot].Generation = generation;
        Append(BucketOf(priority), new Item(priority, element, slot));
        _count++;
        _minPosition = NoPosition;
        _version++;
        return new PriorityQueueHandle(slot, generation, _queueId);
    }

    private void Move(int slot, TPriority priority)
    {
        ref SlotEntry entry = ref _slots[slot];
        TElement element = _buckets[entry.Bucket].Items[entry.Position].Element;
        Kill(entry.Bucket, entry.Position);
        Append(BucketOf(priority), new Item(priority, element, slot));
        _minPosition = NoPosition;
        _version++;
    }

    /// <summary>Removes the first entry with the lowest priority. The queue must not be empty.</summary>
    private TElement RemoveMin(out TPriority priority)
    {
        if (_buckets[0].Live == 0)
        {
            Redistribute();
        }

        ref Bucket bucket = ref _buckets[0];
        int position = bucket.Start;
        ref Item item = ref bucket.Items[position];
        TElement element = item.Element;
        priority = item.Priority;
        int slot = item.Slot;
        Kill(0, position);
        FreeSlot(slot);
        _floor = priority;
        _count--;
        _minPosition = NoPosition;
        _version++;
        return element;
    }

    /// <summary>
    /// Moves the base up to the lowest priority in the queue and spreads the lowest non-empty bucket
    /// over the buckets below it. Afterwards bucket 0 holds every entry with the lowest priority.
    /// Bucket 0 must be empty and the queue must not be.
    /// </summary>
    private void Redistribute()
    {
        int index = LowestNonEmptyBucket();
        ref Bucket bucket = ref _buckets[index];
        Item[] items = bucket.Items;
        int start = bucket.Start;
        int end = bucket.End;
        int minPosition = _minPosition != NoPosition ? _minPosition : ScanForMinimum(index);
        _base = items[minPosition].Priority;

        // Every live item now differs from the base below bit index - 1, so each one lands in a
        // lower bucket. Copying in order keeps ties in insertion order.
        bucket.Start = 0;
        bucket.End = 0;
        bucket.Live = 0;
        _nonEmpty.Clear(index);
        for (int position = start; position < end; position++)
        {
            ref Item item = ref items[position];
            if (item.Slot != Dead)
            {
                Append(BucketOf(item.Priority), item);
            }
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<Item>())
        {
            Array.Clear(items, start, end - start);
        }

        _minPosition = NoPosition;
    }

    /// <summary>Returns the item <see cref="Dequeue"/> would remove. The queue must not be empty.</summary>
    private ref Item MinItem()
    {
        ref Bucket first = ref _buckets[0];
        if (first.Live != 0)
        {
            return ref first.Items[first.Start];
        }

        int index = LowestNonEmptyBucket();
        if (_minPosition == NoPosition)
        {
            _minPosition = ScanForMinimum(index);
        }

        return ref _buckets[index].Items[_minPosition];
    }

    /// <summary>Returns the position of the first live item, in bucket order, with the lowest priority in a bucket.</summary>
    private int ScanForMinimum(int index)
    {
        ref Bucket bucket = ref _buckets[index];
        Item[] items = bucket.Items;
        int best = bucket.Start; // always live: Kill moves Start past dead items
        TPriority bestPriority = items[best].Priority;
        for (int position = best + 1; position < bucket.End; position++)
        {
            ref Item item = ref items[position];
            if (item.Priority < bestPriority && item.Slot != Dead)
            {
                best = position;
                bestPriority = item.Priority;
            }
        }

        return best;
    }

    private int LowestNonEmptyBucket()
    {
        int index = _nonEmpty.FindFirstSet();
        Debug.Assert(index >= 0, "The queue is empty.");
        return index;
    }

    /// <summary>Adds an item at the end of a bucket and records its new position in its slot.</summary>
    private void Append(int index, in Item item)
    {
        ref Bucket bucket = ref _buckets[index];
        if (bucket.End == bucket.Items.Length)
        {
            MakeRoom(ref bucket);
        }

        int position = bucket.End++;
        bucket.Items[position] = item;
        ref SlotEntry entry = ref _slots[item.Slot];
        entry.Bucket = index;
        entry.Position = position;
        if (bucket.Live++ == 0)
        {
            _nonEmpty.Set(index);
        }
    }

    /// <summary>
    /// Makes room at the end of a full bucket: in place if at least half of it is dead items or
    /// consumed head, otherwise by moving the live items to an array twice the size.
    /// </summary>
    private void MakeRoom(ref Bucket bucket)
    {
        Item[] items = bucket.Items;
        if (items.Length != 0 && bucket.Live <= items.Length / 2)
        {
            Compact(ref bucket, items);
            return;
        }

        int length = items.Length == 0 ? DefaultBucketCapacity : 2 * items.Length;
        if ((uint)length > (uint)Array.MaxLength)
        {
            length = Math.Max(Array.MaxLength, items.Length + 1);
        }

        Compact(ref bucket, new Item[length]);
    }

    /// <summary>Copies a bucket's live items, in order, to the start of <paramref name="destination"/>.</summary>
    private void Compact(ref Bucket bucket, Item[] destination)
    {
        Item[] items = bucket.Items;
        SlotEntry[] slots = _slots;
        int write = 0;
        for (int read = bucket.Start; read < bucket.End; read++)
        {
            ref Item item = ref items[read];
            if (item.Slot == Dead)
            {
                continue;
            }

            if (write != read || !ReferenceEquals(items, destination))
            {
                destination[write] = item;
                slots[item.Slot].Position = write;
            }

            write++;
        }

        if (ReferenceEquals(items, destination) && RuntimeHelpers.IsReferenceOrContainsReferences<Item>())
        {
            Array.Clear(items, write, bucket.End - write);
        }

        bucket.Items = destination;
        bucket.Start = 0;
        bucket.End = write;
    }

    /// <summary>Marks an item dead. Dead items are skipped, and dropped when the bucket is compacted or spread out.</summary>
    private void Kill(int index, int position)
    {
        ref Bucket bucket = ref _buckets[index];
        Item[] items = bucket.Items;
        ref Item item = ref items[position];
        item.Slot = Dead;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TElement>())
        {
            item.Element = default!;
        }

        if (--bucket.Live == 0)
        {
            bucket.Start = 0;
            bucket.End = 0;
            _nonEmpty.Clear(index);
        }
        else if (position == bucket.Start)
        {
            // Keep Start on a live item, so the head of bucket 0 is always the next to dequeue.
            int start = position + 1;
            while (items[start].Slot == Dead)
            {
                start++;
            }

            bucket.Start = start;
        }
    }

    private int AllocateSlot()
    {
        int slot = _freeList;
        if (slot != NoSlot)
        {
            _freeList = _slots[slot].Position;
            return slot;
        }

        if (_slotsUsed == _slots.Length)
        {
            Grow(_slotsUsed + 1);
        }

        return _slotsUsed++;
    }

    private void FreeSlot(int slot)
    {
        ref SlotEntry entry = ref _slots[slot];
        entry.Generation = 0;
        entry.Bucket = 0;
        entry.Position = _freeList;
        _freeList = slot;
    }

    private int NextGeneration()
    {
        uint generation = _nextGeneration++;
        if (generation == 0)
        {
            generation = _nextGeneration++;
        }

        return (int)generation;
    }

    private void Grow(int minimum)
    {
        const int DefaultCapacity = 4;
        int newCapacity = _slots.Length == 0 ? DefaultCapacity : 2 * _slots.Length;
        if ((uint)newCapacity > (uint)Array.MaxLength)
        {
            newCapacity = Array.MaxLength;
        }

        newCapacity = Math.Max(newCapacity, minimum);
        Array.Resize(ref _slots, newCapacity);
    }

    private ref Item LiveItem(PriorityQueueHandle handle)
    {
        if (!Contains(handle))
        {
            ThrowHelper.ThrowInvalidHandle();
        }

        return ref ItemOf(handle.Slot);
    }

    [DoesNotReturn]
    private void ThrowPriorityBelowFloor(TPriority priority, string paramName) =>
        ThrowHelper.ThrowPriorityBelowFloor(priority, paramName, _floor);

    /// <summary>An entry as stored in a bucket. <see cref="Slot"/> is <see cref="Dead"/> once the entry has left.</summary>
    private struct Item(TPriority priority, TElement element, int slot)
    {
        public TPriority Priority = priority;
        public TElement Element = element;
        public int Slot = slot;
    }

    /// <summary>Where a handle's entry is: a live entry's bucket and position, or a free slot when <see cref="Generation"/> is 0.</summary>
    private struct SlotEntry
    {
        /// <summary>The generation of the handle issued for this entry; 0 when the slot is free.</summary>
        public int Generation;

        public int Bucket;

        /// <summary>The entry's position in its bucket, or the next free slot.</summary>
        public int Position;
    }

    /// <summary>
    /// The items in [<see cref="Start"/>, <see cref="End"/>) of <see cref="Items"/>, in insertion order,
    /// some of them dead. <see cref="Start"/> is always on a live item unless the bucket is empty.
    /// </summary>
    private struct Bucket
    {
        public Item[] Items;
        public int Start;
        public int End;
        public int Live;
    }

    /// <summary>One bit per bucket, set when the bucket has live items. 3 words cover the 129 buckets of a 128-bit type.</summary>
    [InlineArray(3)]
    private struct BucketMask
    {
        private ulong _word;

        public void Set(int bucket) => this[bucket >> 6] |= 1UL << bucket;

        public void Clear(int bucket) => this[bucket >> 6] &= ~(1UL << bucket);

        public readonly bool IsSet(int bucket) => (this[bucket >> 6] & (1UL << bucket)) != 0;

        public readonly int FindFirstSet()
        {
            for (int i = 0; i < 3; i++)
            {
                ulong word = this[i];
                if (word != 0)
                {
                    return (i << 6) + BitOperations.TrailingZeroCount(word);
                }
            }

            return -1;
        }
    }

    #endregion
}
