using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// An unbounded first-in, first-out queue that any number of threads can enqueue to and dequeue from at once,
/// without locks, with the API of <see cref="ConcurrentQueue{T}"/>.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// <para>
/// <b>Design.</b> A linked list of segments, each an array of cells whose head and tail positions move by
/// fetch-and-add (<see cref="Interlocked.Increment(ref long)"/>), which never fails. <see cref="ConcurrentQueue{T}"/>
/// moves them by compare-and-swap, and under contention most threads lose and retry. Here every enqueue and every
/// dequeue gets a position of its own in one step and works on that cell alone. Each cell is used once, so an
/// enqueue needs only that one atomic step; a full segment is followed by a new one, linked Michael–Scott style. The
/// idea is that of LCRQ and LPRQ (fetch-and-add rings) and of the "infinite array" of Kotlin's channels and
/// FAAArrayQueue, whose cells are never reused.
/// </para>
/// <para>
/// <b>Thread safety and linearizability.</b> Every member is thread safe. <see cref="Enqueue"/>,
/// <see cref="TryDequeue"/>, <see cref="TryPeek"/> and <see cref="IsEmpty"/> are linearizable: each takes effect at
/// one instant during the call, so a <see langword="false"/> from <see cref="TryDequeue"/> means the queue was empty
/// at that instant. <see cref="Count"/>, <see cref="ToArray"/>, <see cref="CopyTo"/>, enumeration and
/// <see cref="Clear"/> are not: they are exact when no other operation is in flight, and weakly consistent
/// otherwise, as described on each.
/// </para>
/// <para>
/// <b>Spreads.</b> While other threads use the queue, write <c>[one, .. queue.ToArray()]</c>, not <c>[one, .. queue]</c>, in a
/// collection expression: the compiler reads <see cref="Count"/> first and copies the items second, and if the two
/// disagree it throws or leaves empty items at the end.
/// </para>
/// <para>
/// <b>Progress.</b> No member takes a lock or blocks, and <see cref="Enqueue"/> never waits. A dequeue or peek can
/// wait for another thread's operation that is already in flight (see below). Apart from that, a thread retries
/// only because another thread made progress.
/// </para>
/// <para>
/// <b>When a call waits.</b> An enqueue takes its position, then writes the item and marks the cell ready: a few
/// instructions. A <see cref="TryDequeue"/>, <see cref="TryPeek"/> or <see cref="IsEmpty"/> that reaches the cell in
/// between spins, then yields, until the enqueue finishes. A dequeue whose cell another dequeue is skipping (because
/// that one found the queue empty) waits the same way for the cell to be marked. None of them ever waits for items:
/// an empty queue answers <see langword="false"/> at once. A thread preempted in the middle of an enqueue therefore
/// holds up the dequeue that reaches its cell. Measured with 64 threads on 16 processors, all enqueuing and
/// dequeuing, that made the slowest 0.1% of calls take 2.7 ms, against 160 µs for <see cref="ConcurrentQueue{T}"/>;
/// with no more threads than processors they took under 4 µs (<see cref="ConcurrentQueue{T}"/>: 160 µs).
/// <see cref="ConcurrentQueue{T}"/> waits in the same way for an enqueue in flight. A strictly lock-free queue avoids
/// the wait by letting the dequeue close the cell to the late enqueue by compare-and-swap; built and measured here,
/// that second atomic step on every enqueue cost a quarter of single-thread throughput. The library's
/// <c>LockFree</c> prefix promises only that no lock is ever taken, which this queue keeps.
/// </para>
/// <para>
/// <b>Memory.</b> Cells aren't reused, so the queue allocates a new segment of 1,024 cells (each the item plus
/// 4 bytes, padded) for every 1,024 items enqueued: about 16 bytes per <see cref="long"/> item, where
/// <see cref="ConcurrentQueue{T}"/> reuses its segments while they don't fill. That makes an enqueue followed at once
/// by a dequeue, on one thread, about 40% slower than <see cref="ConcurrentQueue{T}"/>'s. A segment is collected once
/// every thread has moved past it. A new queue starts with a segment of 32 cells; segments double in size up to
/// 1,024. A dequeue clears its cell when <typeparamref name="T"/> holds references, unless <see cref="TryPeek"/>
/// or a snapshot has read that segment: then its items stay referenced until the whole segment is collected, as in
/// <see cref="ConcurrentQueue{T}"/>. <see cref="IsEmpty"/> and <see cref="Count"/> don't have that effect.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class LockFreeQueue<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
{
    private const int FirstSegmentSize = 32;
    private const int DefaultMaxSegmentSize = 1024;

    private readonly int _maxSegmentSize;
    private Segment _head;
    private Segment _tail;

    /// <summary>Initializes an empty queue.</summary>
    /// <remarks>Allocates a segment of 32 cells.</remarks>
    public LockFreeQueue()
        : this(DefaultMaxSegmentSize)
    {
    }

    /// <summary>Initializes a queue holding the items of <paramref name="collection"/>, in order.</summary>
    /// <param name="collection">The items, the first of which is dequeued first.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public LockFreeQueue(IEnumerable<T> collection)
        : this(DefaultMaxSegmentSize)
    {
        ArgumentNullException.ThrowIfNull(collection);
        foreach (T item in collection)
        {
            Enqueue(item);
        }
    }

    /// <summary>An empty queue whose segments grow to <paramref name="maxSegmentSize"/> cells: tests use tiny ones.</summary>
    internal LockFreeQueue(int maxSegmentSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSegmentSize, 1);
        _maxSegmentSize = maxSegmentSize;
        _head = _tail = new Segment(Math.Min(FirstSegmentSize, maxSegmentSize), maxSegmentSize);
    }

    /// <summary>The number of items in the queue: exact when no operation is in flight.</summary>
    /// <remarks>
    /// Not linearizable: it reads each segment's head and tail positions, one segment after the other, so while other
    /// threads enqueue and dequeue it can miss items or count ones that were never all present at one instant, and it
    /// counts an item whose enqueue has taken its position but not yet written it. But 0 means that the queue was empty at
    /// an instant during the call, and any other number that it had an item at one.
    /// <see cref="ConcurrentQueue{T}.Count"/> rereads until it gets a consistent answer. O(segments): one segment per 1,024
    /// items. Never waits, but rereads a segment that looks empty if a dequeue has completed there meanwhile. Doesn't
    /// allocate. Use <see cref="IsEmpty"/> to test for emptiness.
    /// </remarks>
    public int Count
    {
        get
        {
            int count = 0;
            for (Segment? segment = Volatile.Read(ref _head); segment is not null; segment = Volatile.Read(ref segment.Next))
            {
                count += segment.Length;
            }

            return count;
        }
    }

    /// <summary>Whether the queue is empty.</summary>
    /// <remarks>
    /// Linearizable. Lock-free, except that it waits as <see cref="TryPeek"/> does. Doesn't allocate. Unlike
    /// <see cref="TryPeek"/>, it reads no item, so it doesn't keep dequeued items in memory.
    /// </remarks>
    public bool IsEmpty
    {
        get
        {
            Segment? segment = Volatile.Read(ref _head);
            while (true)
            {
                switch (segment.FindHead(out _))
                {
                    case Taken.Item:
                        return false;
                    case Taken.Empty:
                        return true;
                }

                segment = Volatile.Read(ref segment.Next);
                if (segment is null)
                {
                    return true;
                }
            }
        }
    }

    bool ICollection.IsSynchronized => false;

    /// <summary>Not supported, as with <see cref="ConcurrentQueue{T}"/>: the queue has no lock to share.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    object ICollection.SyncRoot => throw new NotSupportedException(SR.SyncRootNotSupported);

    /// <summary>Adds an item at the tail.</summary>
    /// <param name="item">The item; <see langword="null"/> is allowed.</param>
    /// <remarks>
    /// Linearizable. Lock-free, and never waits for another thread. Doesn't allocate, except for the enqueue that
    /// finds the tail segment full and links the next one (once every 1,024 items, about 16 KB for
    /// <see cref="long"/> items). If it throws <see cref="OutOfMemoryException"/>, the item hasn't been added.
    /// </remarks>
    public void Enqueue(T item)
    {
        Segment segment = Volatile.Read(ref _tail);
        if (segment.TryEnqueue(item))
        {
            return;
        }

        EnqueueSlow(item, segment);
    }

    /// <summary>Removes the item at the head, if there is one.</summary>
    /// <param name="result">The item, if the queue wasn't empty.</param>
    /// <returns><see langword="false"/> if the queue was empty.</returns>
    /// <remarks>
    /// Linearizable: <see langword="false"/> means the queue was empty at an instant during the call. Lock-free,
    /// except that it can wait for an operation in flight at its cell (see the class remarks). Doesn't allocate.
    /// </remarks>
    public bool TryDequeue([MaybeNullWhen(false)] out T result)
    {
        while (true)
        {
            Segment segment = Volatile.Read(ref _head);
            switch (segment.TryDequeue(out result))
            {
                case Taken.Item:
                    return true;
                case Taken.Empty:
                    return false;
            }

            // Every position in the segment went to a dequeue. Unless there's a next segment, the queue is empty:
            // its items are being taken by those dequeues, and the enqueue that will link the next one hasn't.
            Segment? next = Volatile.Read(ref segment.Next);
            if (next is null)
            {
                return false;
            }

            // Keep the head from passing the tail, as a Michael–Scott dequeue does: move the tail along first.
            Interlocked.CompareExchange(ref _tail, next, segment);
            Interlocked.CompareExchange(ref _head, next, segment);
        }
    }

    /// <summary>Returns the item at the head without removing it, if there is one.</summary>
    /// <param name="result">The item, if the queue wasn't empty.</param>
    /// <returns><see langword="false"/> if the queue was empty.</returns>
    /// <remarks>
    /// Linearizable. Lock-free, except that it waits for an enqueue in flight at the head (see the class remarks).
    /// Doesn't allocate.
    /// </remarks>
    public bool TryPeek([MaybeNullWhen(false)] out T result)
    {
        Segment? segment = Volatile.Read(ref _head);
        while (true)
        {
            switch (segment.TryPeek(out result))
            {
                case Taken.Item:
                    return true;
                case Taken.Empty:
                    return false;
            }

            segment = Volatile.Read(ref segment.Next);
            if (segment is null)
            {
                return false;
            }
        }
    }

    /// <summary>Removes every item.</summary>
    /// <remarks>
    /// Not atomic, unlike <see cref="ConcurrentQueue{T}.Clear"/>: it dequeues until the queue is empty, so items
    /// enqueued while it runs may or may not be removed, and another thread can dequeue some of the items first.
    /// O(n). Lock-free, waiting as <see cref="TryDequeue"/> does. Doesn't allocate.
    /// </remarks>
    public void Clear()
    {
        while (TryDequeue(out _))
        {
        }
    }

    /// <summary>Copies the items to a new array, head first.</summary>
    /// <remarks>
    /// Exact when no operation is in flight. Otherwise weakly consistent: it reads the segments cell by cell, so an
    /// item enqueued or dequeued meanwhile may or may not appear, but none appears twice and the order is the
    /// queue's. Lock-free; never waits. Allocates the array.
    /// </remarks>
    public T[] ToArray()
    {
        var items = new List<T>(Count);
        for (Segment? segment = Volatile.Read(ref _head); segment is not null; segment = Volatile.Read(ref segment.Next))
        {
            segment.ForEach(ref items, static (ref List<T> list, T item) => list.Add(item));
        }

        return [.. items];
    }

    /// <summary>Copies the items to <paramref name="array"/>, head first, starting at <paramref name="index"/>.</summary>
    /// <param name="array">The destination.</param>
    /// <param name="index">Where in <paramref name="array"/> to put the first item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    /// <exception cref="ArgumentException">The items don't fit.</exception>
    /// <remarks>As consistent as <see cref="ToArray"/>, which it calls.</remarks>
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        T[] items = ToArray();
        CollectionHelpers.ValidateCopyToArguments(items.Length, array, index);
        items.CopyTo(array, index);
    }

    void ICollection.CopyTo(Array array, int index)
    {
        T[] items = ToArray();
        CollectionHelpers.CopyTo(items, items.Length, array, index);
    }

    /// <summary>Enumerates the items, head first.</summary>
    /// <remarks>As consistent as <see cref="ToArray"/>, which it calls. Never throws while others change the queue.</remarks>
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    bool IProducerConsumerCollection<T>.TryAdd(T item)
    {
        Enqueue(item);
        return true;
    }

    bool IProducerConsumerCollection<T>.TryTake([MaybeNullWhen(false)] out T item) => TryDequeue(out item);

    private void EnqueueSlow(T item, Segment segment)
    {
        Segment? fresh = null;
        while (true)
        {
            // The segment is full, and the enqueue at its middle hasn't linked the next one yet: link one that already
            // holds the item. If another thread links one first, keep ours for the next attempt; the item isn't in it
            // until it is linked.
            Segment? next = Volatile.Read(ref segment.Next);
            if (next is null)
            {
                if (fresh is null)
                {
                    ConcurrencyHooks.AllocationPoint();
                    fresh = new Segment(segment.NextSize, _maxSegmentSize, item);
                }

                ConcurrencyHooks.Point();
                next = Interlocked.CompareExchange(ref segment.Next, fresh, null);
                if (next is null)
                {
                    Interlocked.CompareExchange(ref _tail, fresh, segment);
                    return;
                }
            }

            Interlocked.CompareExchange(ref _tail, next, segment);
            segment = next;
            if (segment.TryEnqueue(item))
            {
                return;
            }
        }
    }
}
