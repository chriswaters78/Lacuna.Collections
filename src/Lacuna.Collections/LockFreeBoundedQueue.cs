using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A first-in, first-out queue of fixed capacity that any number of threads can enqueue to and dequeue from at
/// once, without locks and without allocating.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// <para>
/// This is Dmitry Vyukov's bounded multi-producer, multi-consumer ring, the design inside each segment of
/// <see cref="System.Collections.Concurrent.ConcurrentQueue{T}"/>. Every slot carries a stamp that says whose turn
/// it is: the enqueue for one position, or the dequeue. A thread claims a position by compare-and-swap on the
/// tail (to enqueue) or the head (to dequeue), then writes or reads the slot and passes the turn on with the
/// stamp. The head and tail are on separate cache lines. The capacity is exactly what you ask for: a position
/// packs a lap number above the slot index, so moving to the next slot needs no division.
/// </para>
/// <para>
/// <b>Thread safety and linearizability.</b> Every member is thread safe. <see cref="TryEnqueue"/>,
/// <see cref="TryDequeue"/>, <see cref="TryPeek"/>, <see cref="TryDequeueRange"/> and <see cref="IsEmpty"/> are
/// linearizable: each takes effect at one instant between its call and its return, including when it returns
/// <see langword="false"/>. So a <see langword="false"/> from <see cref="TryDequeue"/> means the queue really was
/// empty at some instant during the call, and one from <see cref="TryEnqueue"/> means it really was full.
/// <see cref="Count"/> is not linearizable: it is exact when no operation is in flight, and otherwise it can be too
/// high, but not too low.
/// </para>
/// <para>
/// <b>Progress.</b> No member takes a lock, blocks, or allocates. A thread that loses the race for a position
/// retries at the next one. Its loss means another thread won, so the queue as a whole always makes progress.
/// </para>
/// <para>
/// <b>When a call waits.</b> A call can wait when another thread has claimed its slot but not yet written it:
/// <list type="bullet">
/// <item><description>an enqueue that has claimed a position but not yet stored its item, or</description></item>
/// <item><description>a dequeue that has claimed one but not yet read the item and freed the slot.</description></item>
/// </list>
/// That operation is already in flight, so the call spins, then yields, until it finishes; it never waits for
/// space or items. <c>ConcurrentQueue</c> and crossbeam's <c>ArrayQueue</c> wait in the same way. A thread suspended
/// in the middle of an operation therefore holds up the threads that reach its slot. In the strict sense of the
/// term, where no thread ever waits for another, the queue is lock-free only between such moments. The library's
/// <c>LockFree</c> prefix promises that no lock is ever taken, which this queue keeps.
/// </para>
/// <para>
/// <b>What the wait costs.</b> Measured on a 16-core machine with 4 to 64 threads all enqueuing and dequeuing, the
/// slowest 0.1% of calls took 26–94 µs. A strictly lock-free bounded queue (an SCQ ring, measured for comparison)
/// kept them to about 1 µs.
/// </para>
/// <para>
/// <b>Why it is accepted.</b> That strictly lock-free queue had a third to a fifth of this one's throughput. It also
/// had no <see cref="TryPeek"/> and no atomic <see cref="TryDequeueRange"/>, and its "full" answers weren't exact.
/// Here, answering "empty" or "full" without the wait would make those answers wrong while the other thread is in
/// flight; with it, every answer is linearizable.
/// </para>
/// <para>
/// <b>Single producer, single consumer.</b> The constructor that takes <c>singleProducerSingleConsumer</c> accepts
/// a promise that one thread at a time enqueues and one at a time dequeues, like
/// <see cref="System.Threading.Channels.ChannelOptions.SingleWriter"/> and
/// <see cref="System.Threading.Channels.ChannelOptions.SingleReader"/> together. The head and tail then move by plain
/// writes instead of compare-and-swap, and a slot's stamp alone says whether it holds an item, so neither side ever
/// waits for the other: <see cref="TryEnqueue"/>,
/// <see cref="TryDequeue"/> and <see cref="TryDequeueRange"/> make one pass and return. <see cref="TryPeek"/>,
/// <see cref="IsEmpty"/> and <see cref="Count"/> may still be called on any thread. Breaking the promise is a bug:
/// items can be lost or returned twice. A call that finds a slot in a state the promise rules out throws
/// <see cref="InvalidOperationException"/>, but the queue doesn't check every call, and after a broken promise its
/// contents are undefined.
/// </para>
/// <para>
/// <b>No waiting for space or items.</b> <see cref="TryEnqueue"/> returns <see langword="false"/> when the queue
/// is full, and <see cref="TryDequeue"/> when it is empty. To wait for either, use
/// <see cref="System.Threading.Channels.Channel"/>.
/// </para>
/// <para>
/// <b>No enumeration.</b> A consistent view of a ring that other threads are dequeuing from would need
/// <c>ConcurrentQueue</c>'s trick of preserving dequeued slots, which costs every user throughput. So the queue
/// doesn't implement <see cref="IEnumerable{T}"/> or
/// <see cref="System.Collections.Concurrent.IProducerConsumerCollection{T}"/>.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, Capacity = {Capacity}")]
[DebuggerTypeProxy(typeof(LockFreeBoundedQueueDebugView<>))]
public sealed partial class LockFreeBoundedQueue<T>
{
    // Positions
    // ---------
    // A position is lap * _lapSize + index, where _lapSize is the smallest power of two above the capacity
    // (crossbeam's ArrayQueue). The next position after index Capacity - 1 is index 0 of the next lap. The
    // head and tail only grow; a long lasts for at least 2^62 operations.
    //
    // Stamps
    // ------
    // Slot i's stamp is the position whose turn it is:
    //   - p:            free, waiting for the enqueue at position p;
    //   - p + 1:        holds the item enqueued at p, waiting for the dequeue at p;
    //   - p + _lapSize: freed by the dequeue at p, waiting for the enqueue at the same index one lap on.
    // Because _lapSize > Capacity >= index + 1, the three never coincide, so even a capacity of 1 works (Vyukov's
    // original stamps need at least 2 slots).
    // With one producer and one consumer there is a fourth, for the head's slot only:
    //   - Clearing(p):  the dequeue at p has read the item and is clearing the slot. It is negative, so it is never one
    //                   of the others. The slot isn't free yet: to the producer the queue is still full, and a peek or
    //                   IsEmpty waits. By default a dequeue moves the head before it clears the slot, and a peek checks
    //                   the head again after reading the item, so it needs no such stamp.
    //
    // An enqueue reads the tail t and the stamp of its slot:
    //   - stamp == t:                  claim t by compare-and-swap on the tail, write, stamp t + 1;
    //   - stamp == t + 1 - _lapSize:   the slot still holds the previous lap's item. Full if the head is that
    //                                  item's position; otherwise its dequeue is in flight, so wait;
    //   - otherwise:                   the tail has moved on (or the previous lap's enqueue is in flight); reload.
    // A dequeue mirrors it with the head h: stamp == h + 1 means ready; stamp == h means not written, so empty
    // if the tail is h, otherwise an enqueue is in flight and it waits.

    private readonly Slot[] _slots;

    /// <summary>The distance between the same index in consecutive laps: a power of two above the capacity.</summary>
    private readonly long _lapSize;

    /// <summary>log2 of <see cref="_lapSize"/>.</summary>
    private readonly int _lapShift;

    private PaddedHeadAndTail _headAndTail;

    /// <summary>
    /// One thread at a time enqueues and one dequeues. The tail and head move by plain writes, and an operation takes
    /// effect when it writes the stamp, so neither side ever waits for the other. An enqueue moves the tail before that
    /// and a dequeue moves the head after it, so that <see cref="Count"/> is never too low.
    /// </summary>
    private readonly bool _single;

    /// <summary>The largest capacity: the largest array length .NET allows.</summary>
    public static int MaxCapacity => Array.MaxLength;

    /// <summary>Initializes an empty queue that holds at most <paramref name="capacity"/> items.</summary>
    /// <param name="capacity">The most items the queue holds. Storage for all of them is allocated now.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="capacity"/> is less than 1 or greater than <see cref="MaxCapacity"/>.
    /// </exception>
    public LockFreeBoundedQueue(int capacity)
        : this(capacity, singleProducerSingleConsumer: false)
    {
    }

    /// <summary>
    /// Initializes an empty queue that holds at most <paramref name="capacity"/> items, optionally for one producer
    /// and one consumer.
    /// </summary>
    /// <param name="capacity">The most items the queue holds. Storage for all of them is allocated now.</param>
    /// <param name="singleProducerSingleConsumer">
    /// A promise that no two calls to <see cref="TryEnqueue"/> will ever overlap, and no two calls to
    /// <see cref="TryDequeue"/> or <see cref="TryDequeueRange"/> will: one thread enqueues and one dequeues, or
    /// threads take turns on a side with a happens-before edge between them (a lock, an <c>await</c>, a handoff). The
    /// queue then moves its head and tail by plain writes instead of compare-and-swap, and those three methods never
    /// wait: each makes one pass and returns.
    /// </param>
    /// <remarks>
    /// <para>
    /// <see cref="TryPeek"/>, <see cref="IsEmpty"/> and <see cref="Count"/> stay safe on any thread at any time, and
    /// every operation stays linearizable while the promise is kept.
    /// </para>
    /// <para>
    /// <b>Breaking the promise is a bug.</b> Overlapping calls on one side can lose items or return one twice. A call
    /// that finds a slot in a state the promise rules out throws <see cref="InvalidOperationException"/>; in testing,
    /// every run that broke the promise for 100 ms threw, after losing or repeating up to a few items. The queue
    /// doesn't check every call, though, and once the promise has been broken its contents are undefined. No call
    /// hangs: with the promise, neither side has anything to wait for.
    /// </para>
    /// <para>
    /// There is no mode for a single producer or a single consumer alone. Both were built and measured: each ran at
    /// 0.4–0.7× of the default queue in the workloads it was for, so the default queue is the faster choice there.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="capacity"/> is less than 1 or greater than <see cref="MaxCapacity"/>.
    /// </exception>
    public LockFreeBoundedQueue(int capacity, bool singleProducerSingleConsumer)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, MaxCapacity);

        _slots = new Slot[capacity];
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i].Stamp = i;
        }

        _lapSize = (long)BitOperations.RoundUpToPowerOf2((ulong)capacity + 1);
        _lapShift = BitOperations.Log2((ulong)_lapSize);
        _single = singleProducerSingleConsumer;
    }

    /// <summary>Whether the queue was created for one producer and one consumer at a time.</summary>
    /// <remarks>Wait-free; doesn't allocate.</remarks>
    public bool IsSingleProducerSingleConsumer => _single;

    /// <summary>The most items the queue holds. Fixed when the queue is created.</summary>
    /// <remarks>Wait-free; doesn't allocate.</remarks>
    public int Capacity => _slots.Length;

    /// <summary>
    /// The number of items in the queue: exact when no operation is in flight. Otherwise it can be too high, but not too
    /// low.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tail position less the head position, read one after the other and clamped to
    /// [0, <see cref="Capacity"/>]. Not linearizable: while other threads enqueue and dequeue, the two reads can
    /// straddle their operations, and an item counts from when its enqueue takes effect, or just before, until its
    /// dequeue does, or just after. Use it for monitoring. To act on the queue's contents, use <see cref="TryDequeue"/> or
    /// <see cref="TryPeek"/>, whose answers are exact.
    /// </para>
    /// <para>Wait-free (two reads); doesn't allocate.</para>
    /// </remarks>
    public int Count
    {
        get
        {
            long head = Volatile.Read(ref _headAndTail.Head);
            long tail = Volatile.Read(ref _headAndTail.Tail);
            return (int)Math.Clamp(Sequence(tail) - Sequence(head), 0, _slots.Length);
        }
    }

    /// <summary>Whether the queue is empty.</summary>
    /// <remarks>
    /// <para>
    /// Linearizable, and agrees with <see cref="TryDequeue"/>: <see langword="true"/> means there was an instant
    /// during the call when a dequeue would have found nothing. An item whose enqueue is still in flight doesn't
    /// count until the enqueue finishes.
    /// </para>
    /// <para>
    /// Can wait: if another thread has claimed the front slot to enqueue but not yet written it, this waits until it
    /// has (see the remarks on the type). With one producer and one consumer that never happens, but this can wait
    /// the few instructions between the consumer starting to clear the front slot and moving the head. Otherwise lock-free.
    /// Doesn't allocate. Safe on any thread in either mode.
    /// </para>
    /// </remarks>
    public bool IsEmpty
    {
        get
        {
            Backoff backoff = default;
            while (true)
            {
                long head = Volatile.Read(ref _headAndTail.Head);
                long stamp = Volatile.Read(ref SlotAt(head).Stamp);
                if (stamp == head + 1)
                {
                    // The item at the head was there while the head was still at it.
                    if (Volatile.Read(ref _headAndTail.Head) == head)
                    {
                        return false;
                    }

                    backoff.Spin();
                }
                else if (stamp == head)
                {
                    ConcurrencyHooks.Point();
                    if (NoEnqueueInFlightAt(head))
                    {
                        return true;
                    }

                    backoff.Snooze();   // the enqueue at the head is in flight
                }
                else
                {
                    WaitOrRetry(ref _headAndTail.Head, head, ref backoff);
                }
            }
        }
    }

    /// <summary>Adds an item at the back of the queue, unless the queue is full.</summary>
    /// <param name="item">The item to add.</param>
    /// <returns>
    /// <see langword="true"/> if the item was added; <see langword="false"/> if the queue was full, in which case
    /// nothing changed.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Linearizable. A <see langword="false"/> result means there was an instant during the call when the queue
    /// held <see cref="Capacity"/> items.
    /// </para>
    /// <para>
    /// Can wait: if another thread has claimed the slot this enqueue needs, to dequeue the item in it, but not yet
    /// freed it, this waits until it has (see the remarks on the type). Otherwise lock-free. With one producer and one
    /// consumer it never waits: one pass, plain writes, wait-free. Doesn't allocate.
    /// </para>
    /// </remarks>
    public bool TryEnqueue(T item)
    {
        if (_single)
        {
            return TryEnqueueSingle(item);
        }

        Backoff backoff = default;
        long tail = Volatile.Read(ref _headAndTail.Tail);
        while (true)
        {
            ConcurrencyHooks.Point();
            ref Slot slot = ref SlotAt(tail);
            long stamp = Volatile.Read(ref slot.Stamp);
            if (stamp == tail)
            {
                long seen = Interlocked.CompareExchange(ref _headAndTail.Tail, Next(tail), tail);
                if (seen == tail)
                {
                    ConcurrencyHooks.Point();
                    slot.Item = item;
                    Volatile.Write(ref slot.Stamp, tail + 1);
                    return true;
                }

                tail = seen;
                backoff.Spin();
            }
            else if (stamp + _lapSize == tail + 1)
            {
                // The slot holds the previous lap's item. If the head is still there, the queue is full: the
                // tail can't move past this slot until that item's dequeue frees it, which needs the head to
                // have moved first.
                ConcurrencyHooks.Point();
                if (Volatile.Read(ref _headAndTail.Head) + _lapSize == tail)
                {
                    return false;
                }

                backoff.Snooze();   // that item's dequeue is in flight
                tail = Volatile.Read(ref _headAndTail.Tail);
            }
            else
            {
                // Another enqueue claimed this position, or the previous lap's enqueue here is in flight.
                tail = WaitOrRetry(ref _headAndTail.Tail, tail, ref backoff);
            }
        }
    }

    /// <summary>Removes and returns the item at the front of the queue, if there is one.</summary>
    /// <param name="item">The item removed, or the default value of <typeparamref name="T"/> if the queue was empty.</param>
    /// <returns><see langword="true"/> if an item was removed; <see langword="false"/> if the queue was empty.</returns>
    /// <remarks>
    /// <para>
    /// Linearizable. A <see langword="false"/> result means there was an instant during the call when the queue
    /// was empty. Each producer's items come out in the order it enqueued them.
    /// </para>
    /// <para>
    /// Can wait: if another thread has claimed the front slot to enqueue but not yet written it, this waits until it
    /// has (see the remarks on the type). Otherwise lock-free. With one producer and one consumer it never waits: one
    /// pass, plain writes, wait-free. Doesn't allocate. The slot is cleared if <typeparamref name="T"/>
    /// holds references, so the queue doesn't keep a dequeued item alive.
    /// </para>
    /// </remarks>
    public bool TryDequeue([MaybeNullWhen(false)] out T item)
    {
        if (_single)
        {
            return TryDequeueSingle(out item);
        }

        Backoff backoff = default;
        long head = Volatile.Read(ref _headAndTail.Head);
        while (true)
        {
            ConcurrencyHooks.Point();
            ref Slot slot = ref SlotAt(head);
            long stamp = Volatile.Read(ref slot.Stamp);
            if (stamp == head + 1)
            {
                long seen = Interlocked.CompareExchange(ref _headAndTail.Head, Next(head), head);
                if (seen == head)
                {
                    ConcurrencyHooks.Point();
                    item = Release(ref slot, head);
                    return true;
                }

                head = seen;
                backoff.Spin();
            }
            else if (stamp == head)
            {
                // Nothing written here yet. Empty if no enqueue has claimed this position: the head can't have
                // moved on, because it can only pass a written slot.
                ConcurrencyHooks.Point();
                if (NoEnqueueInFlightAt(head))
                {
                    item = default;
                    return false;
                }

                backoff.Snooze();   // the enqueue at this position is in flight
                head = Volatile.Read(ref _headAndTail.Head);
            }
            else
            {
                // Another dequeue took this position, or the previous lap's dequeue here is in flight.
                head = WaitOrRetry(ref _headAndTail.Head, head, ref backoff);
            }
        }
    }

    /// <summary>Returns the item at the front of the queue without removing it, if there is one.</summary>
    /// <param name="item">The front item, or the default value of <typeparamref name="T"/> if the queue was empty.</param>
    /// <returns><see langword="true"/> if there was an item; <see langword="false"/> if the queue was empty.</returns>
    /// <remarks>
    /// <para>
    /// Linearizable: the item returned was at the front at some instant during the call. Another thread may
    /// dequeue it at any moment after that, so don't assume the next <see cref="TryDequeue"/> returns it.
    /// </para>
    /// <para>
    /// Can wait: if another thread has claimed the front slot to enqueue but not yet written it, this waits until it
    /// has (see the remarks on the type). With one producer and one consumer that never happens, but this can wait
    /// the few instructions between the consumer starting to clear the front slot and moving the head. Otherwise lock-free.
    /// Doesn't allocate. It reads the item, then checks that neither the slot's stamp nor the head has changed, and retries
    /// if either has, so it never returns an item that was being overwritten. Safe on any thread in either mode.
    /// </para>
    /// </remarks>
    public bool TryPeek([MaybeNullWhen(false)] out T item)
    {
        Backoff backoff = default;
        while (true)
        {
            long head = Volatile.Read(ref _headAndTail.Head);
            ref Slot slot = ref SlotAt(head);
            long stamp = Volatile.Read(ref slot.Stamp);
            if (stamp == head + 1)
            {
                ConcurrencyHooks.Point();
                T value = slot.Item;

                // Order the read of the item before the second reads of the stamp and the head. If neither has
                // changed, no dequeue had started to clear this item, so none of it was cleared or overwritten when it
                // was read. A dequeue claims the item by moving the head, a full fence, before it clears it; a single
                // consumer instead changes the stamp first (see ReleaseHeadSingle).
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref slot.Stamp) == stamp && Volatile.Read(ref _headAndTail.Head) == head)
                {
                    item = value;
                    return true;
                }

                backoff.Spin();
            }
            else if (stamp == head)
            {
                ConcurrencyHooks.Point();
                if (NoEnqueueInFlightAt(head))
                {
                    item = default;
                    return false;
                }

                backoff.Snooze();   // the enqueue at the head is in flight
            }
            else
            {
                WaitOrRetry(ref _headAndTail.Head, head, ref backoff);
            }
        }
    }

    /// <summary>
    /// Removes items from the front of the queue into <paramref name="destination"/>, up to its length, in one
    /// step, and returns how many.
    /// </summary>
    /// <param name="destination">Where to put the items, front first.</param>
    /// <returns>
    /// The number of items removed: 0 if the queue was empty (or <paramref name="destination"/> is empty), and
    /// otherwise between 1 and <paramref name="destination"/>'s length.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Linearizable as one operation: the items it returns were the first ones in the queue at one instant, and
    /// were removed together, so no other dequeue can take an item from the middle of them. It takes the run of
    /// items at the front whose enqueues have finished, up to the destination's length, with one compare-and-swap
    /// on the head. When no other operation is in flight that is min(length, <see cref="Count"/>); while an
    /// enqueue is in flight it stops at that enqueue's position, so it may return fewer items than
    /// <see cref="Count"/> suggests, but never 0 while the queue holds a finished item.
    /// </para>
    /// <para>
    /// Can wait: if another thread has claimed the front slot to enqueue but not yet written it, this waits until it
    /// has (see the remarks on the type). Otherwise lock-free. With one producer and one consumer it never waits: one
    /// pass, wait-free. Doesn't allocate. One compare-and-swap for the whole batch (with one producer and one
    /// consumer, a plain write), so taking 32 items costs much less
    /// than 32 calls to <see cref="TryDequeue"/>.
    /// </para>
    /// </remarks>
    public int TryDequeueRange(Span<T> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        if (_single)
        {
            return TryDequeueRangeSingle(destination);
        }

        Backoff backoff = default;
        long head = Volatile.Read(ref _headAndTail.Head);
        while (true)
        {
            ConcurrencyHooks.Point();

            // Count the finished items from the head. Each slot checked holds the item enqueued at its position,
            // and only the dequeue that moves the head past it can change it, so they stay ready until the
            // compare-and-swap below. A batch never wraps onto its own first slot: that slot's stamp is a lap
            // behind the position it would be checked for.
            int ready = 0;
            long end = head;
            while (ready < destination.Length && Volatile.Read(ref SlotAt(end).Stamp) == end + 1)
            {
                ready++;
                end = Next(end);
            }

            if (ready > 0)
            {
                long seen = Interlocked.CompareExchange(ref _headAndTail.Head, end, head);
                if (seen == head)
                {
                    ConcurrencyHooks.Point();
                    long position = head;
                    for (int i = 0; i < ready; i++)
                    {
                        destination[i] = Release(ref SlotAt(position), position);
                        position = Next(position);
                    }

                    return ready;
                }

                head = seen;
                backoff.Spin();
                continue;
            }

            long stamp = Volatile.Read(ref SlotAt(head).Stamp);
            if (stamp == head)
            {
                ConcurrencyHooks.Point();
                if (NoEnqueueInFlightAt(head))
                {
                    return 0;
                }

                backoff.Snooze();   // the enqueue at the head is in flight
            }
            else if (stamp != head + 1)     // otherwise the item has been written since: take it
            {
                head = WaitOrRetry(ref _headAndTail.Head, head, ref backoff);
                continue;
            }

            head = Volatile.Read(ref _headAndTail.Head);
        }
    }

    /// <summary>
    /// <see cref="TryEnqueue"/> with one producer and one consumer. The tail is this thread's alone, so there's nothing
    /// to claim: it moves the tail, writes the item, and publishes it with the stamp. One pass, no waiting: the slot is
    /// free for this position, or still holds the previous lap's item, which the single consumer hasn't freed (it may be
    /// clearing it), so the queue is full.
    /// </summary>
    /// <remarks>
    /// The enqueue takes effect at the stamp. The tail moves first only for <see cref="Count"/>, the one other reader of
    /// it: an item that a dequeue or a peek can see is then always counted. The write barrier keeps the item behind the
    /// read of the stamp that freed the slot, for every other thread. Without it .NET doesn't promise that a peek which
    /// reads part of this item also sees that the slot was freed, and it could return parts of two items. The barrier
    /// needs no instruction on x64; on ARM64 it is a fence.
    /// </remarks>
    private bool TryEnqueueSingle(T item)
    {
        long tail = Volatile.Read(ref _headAndTail.Tail);
        ConcurrencyHooks.Point();
        ref Slot slot = ref SlotAt(tail);
        long stamp = Volatile.Read(ref slot.Stamp);
        if (stamp == tail)
        {
            Volatile.Write(ref _headAndTail.Tail, Next(tail));
            Volatile.WriteBarrier();
            ConcurrencyHooks.Point();
            slot.Item = item;
            Volatile.Write(ref slot.Stamp, tail + 1);
            return true;
        }

        if (stamp + _lapSize == tail + 1 || stamp == Clearing(tail - _lapSize))
        {
            return false;
        }

        // Only this thread writes stamps for positions at the tail. Anything else means another thread enqueued.
        throw new InvalidOperationException(SR.SingleProducerBroken);
    }

    /// <summary>
    /// <see cref="TryDequeue"/> with one producer and one consumer. It reads the item and frees the slot, and only then
    /// moves the head. One pass, no waiting: the slot holds this position's item, or none has been published there, so the
    /// queue is empty: a single producer's enqueue takes effect only when it publishes, even if it has moved the tail.
    /// </summary>
    private bool TryDequeueSingle([MaybeNullWhen(false)] out T item)
    {
        long head = Volatile.Read(ref _headAndTail.Head);
        ConcurrencyHooks.Point();
        ref Slot slot = ref SlotAt(head);
        long stamp = Volatile.Read(ref slot.Stamp);
        if (stamp == head + 1)
        {
            item = ReleaseHeadSingle(ref slot, head);
            ConcurrencyHooks.Point();
            Volatile.Write(ref _headAndTail.Head, Next(head));
            return true;
        }

        if (stamp == head)
        {
            item = default;
            return false;
        }

        // Only this thread frees slots at the head. Anything else means another thread dequeued.
        throw new InvalidOperationException(SR.SingleConsumerBroken);
    }

    /// <summary>
    /// <see cref="TryDequeueRange"/> with one producer and one consumer. It frees the batch's slots with the head's
    /// slot last, then moves the head. The batch takes effect when the head's slot is freed: the producer can't reach
    /// the others first, since the tail can't pass the head's slot until it is free. Nor can a peek, since the head
    /// goes from the first slot of the batch to the one after its last, so only the head's slot is marked while it is
    /// cleared.
    /// </summary>
    private int TryDequeueRangeSingle(Span<T> destination)
    {
        long head = Volatile.Read(ref _headAndTail.Head);
        ConcurrencyHooks.Point();
        int ready = 0;
        long end = head;
        while (ready < destination.Length && Volatile.Read(ref SlotAt(end).Stamp) == end + 1)
        {
            ready++;
            end = Next(end);
        }

        if (ready == 0)
        {
            long stamp = Volatile.Read(ref SlotAt(head).Stamp);
            if (stamp == head || stamp == head + 1)
            {
                return 0;           // empty when counted (or written since, after this call's instant)
            }

            throw new InvalidOperationException(SR.SingleConsumerBroken);
        }

        long position = Next(head);
        for (int i = 1; i < ready; i++)
        {
            destination[i] = Release(ref SlotAt(position), position);
            position = Next(position);
        }

        ConcurrencyHooks.Point();
        destination[0] = ReleaseHeadSingle(ref SlotAt(head), head);
        ConcurrencyHooks.Point();
        Volatile.Write(ref _headAndTail.Head, end);
        return ready;
    }

    /// <summary>
    /// Whether the queue is empty, given that the slot at <paramref name="head"/> hasn't been written: true unless an
    /// enqueue has claimed that position and not yet written it. A single producer claims nothing: its item joins the
    /// queue when it writes the stamp, wherever the tail is.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool NoEnqueueInFlightAt(long head) => _single || Volatile.Read(ref _headAndTail.Tail) == head;

    /// <summary>
    /// What a call does when the slot at the head or tail it read has a stamp of neither this lap's enqueue nor its
    /// dequeue. It spins briefly, then looks at that end again. Either it has moved on, so another thread won the race
    /// and the call retries; or it hasn't, so an operation a lap behind (or the single consumer's dequeue) has still to
    /// finish with the slot, and the call yields the processor to it.
    /// </summary>
    /// <returns>The head or tail, to retry with.</returns>
    /// <remarks>
    /// The head and tail only grow, so one that still has the value read before the stamp had it when the stamp was read:
    /// the operation really was in flight then. A thread that lost a race never yields here. It spins before it looks, not
    /// after, so that a thread that lost reads the contended head or tail only once, for the retry.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long WaitOrRetry(ref long end, long seen, ref Backoff backoff)
    {
        backoff.Spin();
        long now = Volatile.Read(ref end);
        if (now == seen)
        {
            backoff.Snooze();
            now = Volatile.Read(ref end);
        }

        return now;
    }

    /// <summary>Reads the item out of a slot this thread has claimed for dequeuing, clears it, and frees the slot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T Release(ref Slot slot, long position)
    {
        T item = slot.Item;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            slot.Item = default!;
        }

        Volatile.Write(ref slot.Stamp, position + _lapSize);
        return item;
    }

    /// <summary>
    /// <see cref="Release"/> for the head's slot with one producer and one consumer, where the head still points at the
    /// slot, so a peek may be reading it. It marks the slot <see cref="Clearing"/> before it clears it.
    /// </summary>
    /// <remarks>
    /// The write barrier keeps the mark ahead of the clear for other threads, and the peek's own fence keeps its read of
    /// the item ahead of its second read of the stamp. So a peek that read any part of the cleared slot then finds the
    /// mark or a later stamp, and retries. The barrier is what's needed: a release write of the mark would order only
    /// what comes before it. It costs nothing on x64, where stores aren't reordered, and a store-store fence on ARM64;
    /// the dequeue stays wait-free, with no interlocked operation.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T ReleaseHeadSingle(ref Slot slot, long position)
    {
        T item = slot.Item;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            Volatile.Write(ref slot.Stamp, Clearing(position));
            Volatile.WriteBarrier();
            ConcurrencyHooks.Point();
            slot.Item = default!;
        }

        Volatile.Write(ref slot.Stamp, position + _lapSize);
        return item;
    }

    /// <summary>
    /// The stamp of the head's slot while a single consumer's dequeue at <paramref name="position"/> clears it: the
    /// position with the sign bit set. (For the enqueue at a position of the first lap, which has no lap before it, the
    /// result is a number no slot ever has.)
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Clearing(long position) => position | long.MinValue;

    /// <summary>The slot of a position. Every position's index is below the capacity, so no bounds check is needed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref Slot SlotAt(long position)
    {
        nuint index = (nuint)(position & (_lapSize - 1));
        Debug.Assert(index < (nuint)_slots.Length);
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_slots), index);
    }

    /// <summary>The position after <paramref name="position"/>: the next index, or index 0 of the next lap.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long Next(long position) =>
        (position & (_lapSize - 1)) + 1 < _slots.Length ? position + 1 : (position & ~(_lapSize - 1)) + _lapSize;

    /// <summary>The number of positions before <paramref name="position"/>: lap × capacity + index.</summary>
    private long Sequence(long position) => ((position >> _lapShift) * _slots.Length) + (position & (_lapSize - 1));

    /// <summary>An item and the stamp that says whose turn the slot is.</summary>
    private struct Slot
    {
        public long Stamp;
        public T Item;
    }
}
