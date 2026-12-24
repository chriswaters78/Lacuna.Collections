using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeQueue<T>
{
    /// <summary>What a segment's dequeue found.</summary>
    private enum Taken
    {
        /// <summary>An item.</summary>
        Item,

        /// <summary>No item: the queue was empty at an instant during the call.</summary>
        Empty,

        /// <summary>Every position in the segment has been taken by a dequeue: go on to the next segment.</summary>
        Exhausted,
    }

    /// <summary>
    /// One segment of the queue: an array of cells, each used once, whose head and tail positions move by
    /// fetch-and-add.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Positions.</b> The head and tail only grow, by <see cref="Interlocked.Increment(ref long)"/>, which never
    /// fails, so every enqueue gets a position of its own, and so does every dequeue. Fetch-and-add can take either
    /// past the end; a position at or past the end means the segment is full (for an enqueue) or used up (for a
    /// dequeue), and the queue moves on to the next segment.
    /// </para>
    /// <para>
    /// <b>Cells.</b> Each cell holds a state (empty, ready, taken or skipped) and an item, and is written by one
    /// enqueue and read by one dequeue, ever: no cell is reused, so neither needs a compare-and-swap. The enqueue at
    /// position <c>p</c> writes the item and marks the cell ready; the dequeue at <c>p</c> waits until it is, reads
    /// the item, and marks it taken.
    /// </para>
    /// <para>
    /// <b>A dequeue past the tail.</b> A dequeue whose position <c>h</c> is at or past the tail has no enqueue to
    /// wait for, and mustn't leave <c>h</c> for a later enqueue, which nobody would dequeue. It moves the tail from
    /// <c>t</c> to <c>h + 1</c> by compare-and-swap, so no enqueue can get a position in <c>[t, h]</c>, marks those
    /// cells skipped so the dequeues waiting at them move on, and answers "empty": when it took <c>h</c>, every
    /// position before the tail belonged to a dequeue. (By the compare-and-swap, an enqueue may have put an item in the
    /// next segment.) If the compare-and-swap fails, an enqueue may have taken <c>h</c>, so it looks again.
    /// </para>
    /// </remarks>
    private sealed class Segment
    {
        private const int Empty = 0;
        private const int Ready = 1;
        private const int Consumed = 2;
        private const int Skipped = 3;

        private readonly Cell[] _cells;
        private readonly int _maxSize;
        private PaddedHeadAndTail _headAndTail;

        /// <summary>
        /// Set by a peek or snapshot before it reads the head: from then on, a dequeue leaves its item in its cell, so
        /// a reader that saw the cell ready never reads an item the dequeue has cleared. Without it, the clear could
        /// become visible before the state that says the item is taken. <see cref="System.Collections.Concurrent.ConcurrentQueue{T}"/> does the same.
        /// </summary>
        private bool _preserved;

        /// <summary>
        /// The next segment, set once: by the enqueue at the middle position, so that it is usually there before this
        /// one fills, or else (that one is late, or had no memory for it) by the first enqueue to find this one full.
        /// </summary>
        internal Segment? Next;

        /// <summary>An empty segment of <paramref name="size"/> cells, whose successors double up to <paramref name="maxSize"/>.</summary>
        internal Segment(int size, int maxSize)
        {
            _cells = new Cell[size];
            _maxSize = maxSize;
        }

        /// <summary>A segment holding <paramref name="item"/>, to follow a full one.</summary>
        internal Segment(int size, int maxSize, T item)
            : this(size, maxSize)
        {
            _cells[0].Item = item;
            _cells[0].State = Ready;
            _headAndTail.Tail = 1;
        }

        internal int Size => _cells.Length;

        /// <summary>The size of the segment that follows this one.</summary>
        internal int NextSize => (int)Math.Min(2L * _cells.Length, _maxSize);

        internal long Head => Volatile.Read(ref _headAndTail.Head);

        /// <summary>The tail, which fetch-and-add can take past <see cref="Size"/>.</summary>
        internal long Tail => Volatile.Read(ref _headAndTail.Tail);

        /// <summary>Adds <paramref name="item"/> at the tail; <see langword="false"/> if the segment is full.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryEnqueue(T item)
        {
            long t = Interlocked.Increment(ref _headAndTail.Tail) - 1;
            if (t >= _cells.Length)
            {
                return false;
            }

            ConcurrencyHooks.Point();
            ref Cell cell = ref _cells[t];
            cell.Item = item;
            Volatile.Write(ref cell.State, Ready);
            if (t == _cells.Length >> 1)
            {
                // Link the next segment now, while one thread does it, rather than when the segment fills and every
                // enqueue that finds it full makes one.
                TryLinkNext();
            }

            return true;
        }

        /// <summary>
        /// Links an empty next segment if there is none, or does nothing if there is no memory for one. The enqueue that
        /// calls this has added its item already, so it mustn't throw; the first one to find the segment full will make
        /// the next, before it adds anything.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TryLinkNext()
        {
            try
            {
                ConcurrencyHooks.AllocationPoint();
                Interlocked.CompareExchange(ref Next, new Segment(NextSize, _maxSize), null);
            }
            catch (OutOfMemoryException)
            {
            }
        }

        /// <summary>Removes the item at the head, or says why it couldn't.</summary>
        internal Taken TryDequeue(out T item)
        {
            while (true)
            {
                // Don't take a position when the segment is used up or empty: past the tail, it would only have to be
                // skipped.
                long head = Volatile.Read(ref _headAndTail.Head);
                if (head >= _cells.Length)
                {
                    item = default!;
                    return Taken.Exhausted;
                }

                if (Volatile.Read(ref _headAndTail.Tail) <= head)
                {
                    item = default!;
                    return Taken.Empty;
                }

                ConcurrencyHooks.Point();
                long h = Interlocked.Increment(ref _headAndTail.Head) - 1;
                if (h >= _cells.Length)
                {
                    item = default!;
                    return Taken.Exhausted;
                }

                ConcurrencyHooks.Point();
                ref Cell cell = ref _cells[h];
                Backoff backoff = default;
                while (true)
                {
                    int state = Volatile.Read(ref cell.State);
                    if (state == Ready)
                    {
                        item = cell.Item;
                        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && !Volatile.Read(ref _preserved))
                        {
                            cell.Item = default!;   // let the item be collected
                        }

                        Volatile.Write(ref cell.State, Consumed);
                        return Taken.Item;
                    }

                    if (state == Skipped)
                    {
                        // A dequeue further on found the queue empty after we took h, and skipped h for us.
                        item = default!;
                        return Taken.Empty;
                    }

                    long tail = Volatile.Read(ref _headAndTail.Tail);
                    if (tail > h)
                    {
                        // The enqueue at h, or a dequeue skipping h, is in flight. Position h is ours, so an exception
                        // here would lose its item.
                        backoff.SnoozeThroughInterrupts();
                        continue;
                    }

                    ConcurrencyHooks.Point();
                    if (Interlocked.CompareExchange(ref _headAndTail.Tail, h + 1, tail) == tail)
                    {
                        for (long p = tail; p <= h; p++)
                        {
                            Volatile.Write(ref _cells[p].State, Skipped);
                        }

                        item = default!;
                        return Taken.Empty;
                    }
                }
            }
        }

        /// <summary>Finds the item at the head without removing it, or says why it couldn't.</summary>
        internal Taken TryPeek(out T item)
        {
            Preserve();
            Taken found = FindHead(out long position);
            item = found == Taken.Item ? _cells[position].Item : default!;   // not cleared: see _preserved
            return found;
        }

        /// <summary>
        /// Finds the position of the item at the head, or says why there is none. Reads the cells' states and never
        /// an item, so on its own it needs no <see cref="Preserve"/>: a dequeue may clear the item at any moment.
        /// </summary>
        internal Taken FindHead(out long position)
        {
            Backoff backoff = default;
            position = Head;
            while (true)
            {
                position = Math.Max(position, Head);
                if (position >= _cells.Length)
                {
                    return Taken.Exhausted;
                }

                int state = Volatile.Read(ref _cells[position].State);
                if (state == Ready)
                {
                    return Taken.Item;
                }

                if (state != Empty)
                {
                    position++;             // taken or skipped
                    continue;
                }

                if (Tail <= position)
                {
                    return Taken.Empty;     // no enqueue has this position yet
                }

                backoff.Snooze();           // the enqueue at this position is in flight
            }
        }

        /// <summary>
        /// Calls <paramref name="visit"/> for each ready item from the head to the tail, in order. Weakly consistent:
        /// an item dequeued or enqueued while it runs may or may not be visited; none is visited twice.
        /// </summary>
        internal void ForEach<TState>(ref TState state, Visitor<TState> visit)
        {
            Preserve();
            long end = Math.Min(Tail, _cells.Length);
            for (long position = Head; position < end; position++)
            {
                ref Cell cell = ref _cells[position];
                if (Volatile.Read(ref cell.State) == Ready)
                {
                    visit(ref state, cell.Item);
                }
            }
        }

        /// <summary>
        /// The positions enqueues have taken and dequeues haven't: the items in the segment once no operation is in
        /// flight.
        /// </summary>
        /// <remarks>
        /// Reads the head on both sides of the tail. Every position from the second head to the tail was in the queue when
        /// the tail was read. If there is none, the head tells whether that is an answer: if it hadn't moved, the segment had
        /// no item when the tail was read; if it had, an item may have come and gone unseen, so it looks again. With one
        /// read of each, a queue that is never empty could count 0 (tail first), or an empty one 1, for a position that a
        /// dequeue past the tail took in between (head first).
        /// </remarks>
        internal int Length
        {
            get
            {
                long head = Head;
                while (head < _cells.Length)
                {
                    ConcurrencyHooks.Point();
                    long tail = Math.Min(Tail, _cells.Length);
                    ConcurrencyHooks.Point();
                    long after = Head;
                    if (after < tail)
                    {
                        return (int)(tail - after);
                    }

                    if (after == head)
                    {
                        return 0;
                    }

                    head = after;
                }

                return 0;   // used up
            }
        }

        /// <summary>
        /// Stops dequeues clearing cells. The fence orders the flag before the caller's read of the head: a dequeue
        /// either took its position before that read, so the caller never looks at its cell, or reads the flag after
        /// its fetch-and-add and leaves the item.
        /// </summary>
        private void Preserve()
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && !Volatile.Read(ref _preserved))
            {
                Volatile.Write(ref _preserved, true);
                Interlocked.MemoryBarrier();
            }
        }

        /// <summary>Checks a quiescent segment. Returns the number of items it holds.</summary>
        internal int CheckInvariants(bool isLast)
        {
            long head = Head;
            long tail = Tail;
            long end = Math.Min(tail, _cells.Length);
            Invariant.Require(isLast || tail >= _cells.Length >> 1, Name, "a segment was linked before its middle was reached");
            int items = 0;
            for (long position = 0; position < _cells.Length; position++)
            {
                int state = _cells[position].State;
                if (position < Math.Min(head, end))
                {
                    Invariant.Require(state is Consumed or Skipped, Name, "a cell before the head wasn't dequeued or skipped");
                }
                else if (position < end)
                {
                    Invariant.Require(state is Ready or Skipped, Name, "a cell between the head and the tail isn't ready");
                    items += state == Ready ? 1 : 0;
                }
                else
                {
                    Invariant.Require(state is Empty or Skipped, Name, "a cell past the tail was written");
                }
            }

            return items;
        }

        private struct Cell
        {
            public int State;
            public T Item;
        }
    }

    /// <summary>Called with each item of a snapshot.</summary>
    private delegate void Visitor<TState>(ref TState state, T item);
}
