namespace Lacuna.Collections.Tests;

public class KeyedIntervalHeapTests
{
    [Fact]
    public void BothEnds_KeepIndexInStep()
    {
        var queue = new KeyedIntervalHeap<string, int>();
        queue.EnqueueRange([("low", 1), ("mid", 5), ("high", 9)]);
        queue.CheckInvariants();

        Assert.Equal("low", queue.PeekMin());
        Assert.Equal("high", queue.PeekMax());
        Assert.Equal("high", queue.DequeueMax());
        Assert.False(queue.Contains("high"));
        queue.CheckInvariants();
        Assert.True(queue.TryDequeueMin(out string? element, out int priority));
        Assert.Equal(("low", 1), (element, priority));
        Assert.False(queue.Contains("low"));
        queue.CheckInvariants();
        Assert.Equal(1, queue.Count);
        Assert.True(queue.TryEnqueue("high", 0)); // can come back once dequeued
        queue.CheckInvariants();
    }

    [Fact]
    public void UpdateByElement_MovesTowardsEitherEnd()
    {
        var queue = new KeyedIntervalHeap<string, int>();
        queue.EnqueueRange(["a", "b", "c"], 5);

        queue.UpdatePriority("b", 100);
        queue.UpdatePriority("c", -1);
        queue.CheckInvariants();
        Assert.Equal("b", queue.PeekMax());
        Assert.Equal("c", queue.PeekMin());
        Assert.Equal(EnqueueResult.Decreased, queue.EnqueueOrDecrease("b", 0));
        queue.CheckInvariants();
        Assert.Equal("a", queue.PeekMax());
    }

    [Fact]
    public void Bounded_EvictedAndRejectedElements_LeaveTheIndex()
    {
        var queue = new KeyedIntervalHeap<string, int>(maxCount: 3);
        queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);
        queue.Enqueue("c", 3);

        // Better than the worst: "c" is evicted.
        PriorityQueueHandle d = queue.Enqueue("d", 0);
        Assert.False(d.IsDefault);
        Assert.False(queue.Contains("c"));
        Assert.True(queue.Contains("d"));
        queue.CheckInvariants();

        // Not better than the worst: turned away, and not indexed.
        Assert.True(queue.Enqueue("e", 50).IsDefault);
        Assert.False(queue.Contains("e"));
        queue.CheckInvariants();
        Assert.False(queue.TryEnqueue("e", 50));
        queue.CheckInvariants();
        Assert.Equal(EnqueueResult.Rejected, queue.EnqueueOrDecrease("e", 50));
        Assert.False(queue.Contains("e"));
        queue.CheckInvariants();
        Assert.True(queue.EnqueueOrUpdate("e", 60).IsDefault);
        queue.CheckInvariants();
        Assert.Equal(3, queue.Count);

        // EnqueueAndEvict reports the evicted element and drops it from the index.
        Assert.Equal(EnqueueResult.Replaced, queue.EnqueueAndEvict("f", -5, out PriorityQueueHandle f, out string? evicted, out int evictedPriority));
        Assert.False(f.IsDefault);
        Assert.Equal(("b", 2), (evicted, evictedPriority));
        Assert.False(queue.Contains("b"));
        queue.CheckInvariants();
        Assert.Throws<ArgumentException>("element", () => queue.EnqueueAndEvict("f", -9, out _, out _, out _));
        queue.CheckInvariants();

        Assert.Equal(["f", "d", "a"], queue.ToOrderedArray().Select(x => x.Element));
        Assert.Equal(3, queue.MaxCount);
    }

    [Fact]
    public void RemoveAll_KeepsIndexInStep_AndThrowingPredicateChangesNothing()
    {
        var queue = new KeyedIntervalHeap<int, int>(Enumerable.Range(0, 20).Select(i => (i, i)));
        queue.CheckInvariants();

        Assert.Throws<FormatException>(() => queue.RemoveAll((e, _) => e == 10 ? throw new FormatException() : true));
        queue.CheckInvariants();
        Assert.Equal(20, queue.Count);
        Assert.True(queue.Contains(0));

        Assert.Equal(10, queue.RemoveAll((e, _) => e % 2 == 0));
        queue.CheckInvariants();
        Assert.False(queue.Contains(0));
        Assert.True(queue.Contains(1));
        Assert.True(queue.TryEnqueue(0, 100));
        queue.CheckInvariants();
        Assert.Equal(0, queue.PeekMax());
    }

    [Fact]
    public void Bounded_EnqueueOrDecrease_ReportsEveryOutcome()
    {
        var queue = new KeyedIntervalHeap<string, int>(maxCount: 2);
        Assert.Equal(EnqueueResult.Added, queue.EnqueueOrDecrease("a", 5));
        Assert.Equal(EnqueueResult.Added, queue.EnqueueOrDecrease("b", 3));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 6));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 5));
        Assert.Equal(EnqueueResult.Decreased, queue.EnqueueOrDecrease("a", 4));
        queue.CheckInvariants();

        // Full: a new element lower than the highest ("a", 4) evicts it, and "a" leaves the index.
        Assert.Equal(EnqueueResult.Replaced, queue.EnqueueOrDecrease("c", 1));
        Assert.False(queue.Contains("a"));
        Assert.True(queue.Contains("c"));
        queue.CheckInvariants();

        // Full: a new element that is not lower than the highest ("b", 3) is turned away.
        Assert.Equal(EnqueueResult.Rejected, queue.EnqueueOrDecrease("d", 3));
        Assert.False(queue.Contains("d"));
        queue.CheckInvariants();

        // A queued element can still be decreased when the queue is full; nothing is evicted.
        Assert.Equal(EnqueueResult.Decreased, queue.EnqueueOrDecrease("b", 0));
        queue.CheckInvariants();
        Assert.Equal([("b", 0), ("c", 1)], queue.ToOrderedArray());
    }

    [Fact]
    public void ReversedComparer_DecreaseKeepsTheLargestValue()
    {
        // Highest first: "lower" in the comparer's order is a larger number, so a decrease raises the score.
        var leaderboard = new KeyedIntervalHeap<string, int>(Comparer<int>.Create((a, b) => b.CompareTo(a)), maxCount: 2);
        Assert.Equal(EnqueueResult.Added, leaderboard.EnqueueOrDecrease("a", 10));
        Assert.Equal(EnqueueResult.Unchanged, leaderboard.EnqueueOrDecrease("a", 7));
        Assert.Equal(EnqueueResult.Decreased, leaderboard.EnqueueOrDecrease("a", 12));
        Assert.Equal(EnqueueResult.Added, leaderboard.EnqueueOrDecrease("b", 8));
        Assert.Equal(EnqueueResult.Rejected, leaderboard.EnqueueOrDecrease("c", 8));
        Assert.Equal(EnqueueResult.Replaced, leaderboard.EnqueueOrDecrease("c", 9));
        leaderboard.CheckInvariants();
        Assert.Equal("a", leaderboard.PeekMin());
        Assert.Equal("c", leaderboard.PeekMax());
    }

    [Fact]
    public void Constructors_TakeStableAndMaxCountByName()
    {
        var bounded = new KeyedIntervalHeap<string, int>(maxCount: 3);
        Assert.Equal(3, bounded.MaxCount);
        Assert.False(bounded.IsStable);

        var stable = new KeyedIntervalHeap<string, int>(stable: true);
        Assert.True(stable.IsStable);
        Assert.Null(stable.MaxCount);

        var comparer = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var both = new KeyedIntervalHeap<string, int>(comparer, stable: true, maxCount: 2);
        Assert.Same(comparer, both.Comparer);
        Assert.Same(EqualityComparer<string>.Default, both.ElementComparer);
        Assert.True(both.IsStable);

        var byName = new KeyedIntervalHeap<string, int>(elementComparer: StringComparer.OrdinalIgnoreCase, maxCount: 2);
        byName.Enqueue("Alpha", 1);
        Assert.True(byName.Contains("ALPHA"));
        byName.CheckInvariants();

        var sized = new KeyedIntervalHeap<string, int>(8, stable: true);
        Assert.Equal(8, sized.Capacity);
        Assert.True(sized.IsStable);

        // A bounded queue built from items keeps the lowest, and the index holds only those.
        var fromItems = new KeyedIntervalHeap<string, int>([("a", 3), ("b", 1), ("c", 2)], maxCount: 2);
        Assert.Equal([("b", 1), ("c", 2)], fromItems.ToOrderedArray());
        Assert.False(fromItems.Contains("a"));
        fromItems.CheckInvariants();

        Assert.Throws<ArgumentOutOfRangeException>("maxCount", () => new KeyedIntervalHeap<int, int>(maxCount: 0));
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new KeyedIntervalHeap<int, int>(-1, stable: true));
        Assert.Throws<ArgumentNullException>("items", () => new KeyedIntervalHeap<int, int>((IEnumerable<(int, int)>)null!, maxCount: 2));
    }

    [Fact]
    public void ElementComparer_And_Interfaces()
    {
        IKeyedPriorityQueue<string, int> queue = new KeyedIntervalHeap<string, int>(StringComparer.OrdinalIgnoreCase);
        queue.Enqueue("Alpha", 2);
        queue.Enqueue("beta", 1);

        Assert.True(queue.Contains("ALPHA"));
        Assert.Throws<ArgumentException>("element", () => queue.Enqueue("alpha", 3));
        Assert.Equal("beta", queue.Peek());
        Assert.Equal("beta", queue.Dequeue());
        Assert.False(queue.Contains("BETA"));
        ((KeyedIntervalHeap<string, int>)queue).CheckInvariants();
    }

    [Fact]
    public void ForeignHandles_AreRejected()
    {
        var queue = new KeyedIntervalHeap<string, int>();
        var other = new KeyedIntervalHeap<string, int>();
        queue.Enqueue("a", 1);
        PriorityQueueHandle foreign = other.Enqueue("a", 1);

        Assert.False(queue.Contains(foreign));
        Assert.False(queue.Remove(foreign));
        Assert.True(queue.Contains("a"));
        queue.CheckInvariants();
        other.CheckInvariants();
    }

    [Fact]
    public void TryPeekHandles_ReturnBothEnds()
    {
        var queue = new KeyedIntervalHeap<string, int>();
        Assert.False(queue.TryPeekMinHandle(out PriorityQueueHandle none));
        Assert.True(none.IsDefault);
        Assert.False(queue.TryPeekMaxHandle(out none));
        Assert.True(none.IsDefault);

        PriorityQueueHandle low = queue.Enqueue("low", 1);
        PriorityQueueHandle high = queue.Enqueue("high", 9);
        Assert.True(queue.TryPeekMinHandle(out PriorityQueueHandle min));
        Assert.True(queue.TryPeekMaxHandle(out PriorityQueueHandle max));
        Assert.Equal((low, high), (min, max));
    }
}

public class KeyedRadixHeapTests
{
    [Fact]
    public void EnqueueOrDecrease_ReportsAddedDecreasedAndUnchanged()
    {
        var queue = new KeyedRadixHeap<string, uint>();
        Assert.Equal(EnqueueResult.Added, queue.EnqueueOrDecrease("a", 10));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 10));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 11));
        Assert.Equal(EnqueueResult.Decreased, queue.EnqueueOrDecrease("a", 4));
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("a", out uint priority));
        Assert.Equal(4u, priority);
    }

    [Fact]
    public void PeekHandle_RemoveAll_And_ToOrderedArray_KeepIndexInStep()
    {
        var queue = new KeyedRadixHeap<int, uint>();
        Assert.False(queue.TryPeekHandle(out PriorityQueueHandle none));
        Assert.True(none.IsDefault);
        Assert.Throws<InvalidOperationException>(() => queue.PeekHandle());

        queue.EnqueueRange(Enumerable.Range(0, 20).Select(i => (i, (uint)(100 - i))));
        queue.CheckInvariants();
        Assert.True(queue.TryGetHandle(19, out PriorityQueueHandle lowest));
        Assert.Equal(lowest, queue.PeekHandle());
        Assert.True(queue.TryPeekHandle(out PriorityQueueHandle peeked));
        Assert.Equal(lowest, peeked);
        queue.CheckInvariants();

        Assert.Throws<FormatException>(() => queue.RemoveAll((e, _) => e == 10 ? throw new FormatException() : true));
        queue.CheckInvariants();
        Assert.Equal(20, queue.Count);

        Assert.Equal(10, queue.RemoveAll((e, _) => e % 2 == 0));
        queue.CheckInvariants();
        Assert.False(queue.Contains(0));
        Assert.True(queue.Contains(1));
        Assert.True(queue.TryEnqueue(0, 200));
        queue.CheckInvariants();
        Assert.Equal([19, 17, 15, 13, 11, 9, 7, 5, 3, 1, 0], queue.ToOrderedArray().Select(x => x.Element));
        Assert.Throws<ArgumentNullException>("match", () => queue.RemoveAll(null!));
    }

    [Fact]
    public void Dijkstra_MatchesLazyDeletionWithPriorityQueue()
    {
        var random = new Random(5);
        int n = 2_000;
        var edges = new List<(int To, int Weight)>[n];
        for (int v = 0; v < n; v++)
        {
            edges[v] = [];
            for (int k = 0; k < 6; k++)
            {
                edges[v].Add((random.Next(n), random.Next(0, 100)));
            }
        }

        long[] expected = Enumerable.Repeat(long.MaxValue, n).ToArray();
        var bcl = new PriorityQueue<int, long>();
        expected[0] = 0;
        bcl.Enqueue(0, 0);
        while (bcl.TryDequeue(out int v, out long d))
        {
            if (d > expected[v])
            {
                continue;
            }

            foreach ((int to, int w) in edges[v])
            {
                if (d + w < expected[to])
                {
                    expected[to] = d + w;
                    bcl.Enqueue(to, d + w);
                }
            }
        }

        long[] actual = Enumerable.Repeat(long.MaxValue, n).ToArray();
        var queue = new KeyedRadixHeap<int, long>();
        actual[0] = 0;
        queue.Enqueue(0, 0);
        while (queue.TryDequeue(out int v, out long d))
        {
            foreach ((int to, int w) in edges[v])
            {
                if (d + w < actual[to])
                {
                    actual[to] = d + w;
                    queue.EnqueueOrDecrease(to, d + w);
                }
            }

            queue.CheckInvariants();
        }

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void MonotoneViolation_LeavesIndexUnchanged()
    {
        var queue = new KeyedRadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        queue.Enqueue("b", 20);
        Assert.Equal("a", queue.Dequeue());
        Assert.Equal(10u, queue.LastDequeuedPriority);
        queue.CheckInvariants();

        Assert.Throws<ArgumentOutOfRangeException>(() => queue.Enqueue("c", 5));
        Assert.False(queue.Contains("c"));
        queue.CheckInvariants();
        Assert.Throws<ArgumentOutOfRangeException>(() => queue.EnqueueOrUpdate("d", 5));
        Assert.False(queue.Contains("d"));
        queue.CheckInvariants();
        Assert.Throws<ArgumentOutOfRangeException>(() => queue.UpdatePriority("b", 5));
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("b", out uint p));
        Assert.Equal(20u, p);
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void EnqueueDequeue_And_DequeueEnqueue_KeepIndexInStep()
    {
        var queue = new KeyedRadixHeap<string, int>();
        queue.Enqueue("a", 5);
        queue.Enqueue("b", 9);

        Assert.Equal("new", queue.EnqueueDequeue("new", 1));
        Assert.False(queue.Contains("new"));
        queue.CheckInvariants();
        Assert.Equal("a", queue.EnqueueDequeue("c", 7));
        Assert.False(queue.Contains("a"));
        Assert.True(queue.Contains("c"));
        queue.CheckInvariants();

        Assert.Equal("c", queue.DequeueEnqueue("c", 30)); // the element being removed may come back
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("c", out int p));
        Assert.Equal(30, p);
        Assert.Throws<ArgumentException>("element", () => queue.DequeueEnqueue("c", 40));
        queue.CheckInvariants();
        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.DequeueEnqueue("z", 8));
        queue.CheckInvariants();
        Assert.Equal(2, queue.Count); // the failed calls changed nothing
        Assert.Throws<InvalidOperationException>(() => new KeyedRadixHeap<string, int>().DequeueEnqueue("x", 1));
    }

    [Fact]
    public void RemoveAndClear_KeepIndexInStep()
    {
        var queue = new KeyedRadixHeap<int, ulong>(Enumerable.Range(0, 10).Select(i => (i, (ulong)i)));
        queue.CheckInvariants();

        Assert.True(queue.Remove(3, out ulong p));
        Assert.Equal(3ul, p);
        Assert.False(queue.Contains(3));
        queue.CheckInvariants();
        Assert.True(queue.TryGetHandle(4, out PriorityQueueHandle h));
        Assert.True(queue.Remove(h));
        Assert.False(queue.Contains(4));
        queue.CheckInvariants();

        queue.Clear();
        queue.CheckInvariants();
        Assert.Equal(0, queue.Count);
        Assert.False(queue.Contains(0));
        Assert.True(queue.TryEnqueue(0, 0));
        queue.CheckInvariants();
    }

    [Fact]
    public void ForeignHandles_AreRejected()
    {
        var queue = new KeyedRadixHeap<string, int>();
        var other = new KeyedRadixHeap<string, int>();
        queue.Enqueue("a", 1);
        PriorityQueueHandle foreign = other.Enqueue("a", 1);

        Assert.False(queue.Contains(foreign));
        Assert.False(queue.Remove(foreign));
        Assert.True(queue.Contains("a"));
        queue.CheckInvariants();
        other.CheckInvariants();
    }
}
