using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeQueue<T>
{
    private const string Name = "Lock-free queue";

    /// <summary>The number of segments from the head segment to the last: for tests of segment changes.</summary>
    internal int SegmentCount
    {
        get
        {
            int segments = 0;
            for (Segment? segment = Volatile.Read(ref _head); segment is not null; segment = Volatile.Read(ref segment.Next))
            {
                segments++;
            }

            return segments;
        }
    }

    /// <summary>The size of each segment from the head segment to the last.</summary>
    internal int[] SegmentSizes()
    {
        var sizes = new List<int>();
        for (Segment? segment = Volatile.Read(ref _head); segment is not null; segment = Volatile.Read(ref segment.Next))
        {
            sizes.Add(segment.Size);
        }

        return [.. sizes];
    }

    /// <summary>
    /// Checks the queue's structure; call it only when no operation is in flight. Every segment but the last is
    /// linked no earlier than its middle, the tail segment is the last or is followed only by an empty one, every cell between a head and a tail holds an item, and the count
    /// agrees with the cells.
    /// </summary>
    internal void CheckInvariants()
    {
        Segment head = Volatile.Read(ref _head);
        Segment tail = Volatile.Read(ref _tail);
        int items = 0;
        bool sawTail = false;
        for (Segment? segment = head; segment is not null; segment = segment.Next)
        {
            Invariant.Require(segment.Size <= _maxSegmentSize, Name, "a segment is larger than the largest size");
            sawTail |= segment == tail;
            items += segment.CheckInvariants(isLast: segment.Next is null);
        }

        Invariant.Require(sawTail, Name, "the tail segment isn't reachable from the head segment");
        Segment? after = tail.Next;
        Invariant.Require(after is null || (after.Tail == 0 && after.Next is null), Name, "the tail segment has items or segments after it");
        Invariant.Require(items == Count, Name, "Count disagrees with the cells");
    }
}
