namespace Lacuna.Collections.Tests;

public class KeyedPriorityQueueTests
{
    [Fact]
    public void Enqueue_RejectsDuplicates()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        queue.Enqueue("a", 1);

        Assert.Throws<ArgumentException>("element", () => queue.Enqueue("a", 2));
        Assert.False(queue.TryEnqueue("a", 0));
        queue.CheckInvariants();
        Assert.Equal(1, queue.Count);
        Assert.True(queue.TryGetPriority("a", out int p));
        Assert.Equal(1, p);
    }

    [Fact]
    public void NullElements_AreRejected()
    {
        var queue = new KeyedPriorityQueue<string, int>();

        Assert.Throws<ArgumentNullException>("element", () => queue.Enqueue(null!, 1));
        Assert.Throws<ArgumentNullException>("element", () => queue.Contains((string)null!));
        Assert.Throws<ArgumentNullException>("items", () => queue.EnqueueRange([(null!, 1)]));
        queue.CheckInvariants();
    }

    [Fact]
    public void EnqueueOrUpdate_AddsThenUpdates()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        PriorityQueueHandle first = queue.EnqueueOrUpdate("a", 5);
        queue.EnqueueOrUpdate("b", 3);
        PriorityQueueHandle second = queue.EnqueueOrUpdate("a", 1);
        queue.CheckInvariants();

        Assert.Equal(first, second);
        Assert.Equal(2, queue.Count);
        Assert.Equal("a", queue.Dequeue());
        Assert.False(queue.Contains("a"));
        queue.CheckInvariants();
    }

    [Fact]
    public void Constructors_TakeStableByName()
    {
        var stable = new KeyedPriorityQueue<string, int>(stable: true);
        Assert.True(stable.IsStable);
        Assert.Same(Comparer<int>.Default, stable.Comparer);

        var byName = new KeyedPriorityQueue<string, int>(elementComparer: StringComparer.OrdinalIgnoreCase, stable: true);
        byName.Enqueue("Alpha", 1);
        Assert.True(byName.Contains("ALPHA"));
        Assert.True(byName.IsStable);
        byName.CheckInvariants();

        var sized = new KeyedPriorityQueue<string, int>(8, stable: true);
        Assert.True(sized.IsStable);

        var fromItems = new KeyedPriorityQueue<string, int>([("a", 1), ("b", 1), ("c", 1)], stable: true);
        fromItems.CheckInvariants();
        Assert.Equal(["a", "b", "c"], fromItems.ToOrderedArray().Select(x => x.Element));
        Assert.False(new KeyedPriorityQueue<string, int>([("a", 1)]).IsStable);
    }

    [Fact]
    public void EnqueueOrDecrease_OnlyLowers()
    {
        var queue = new KeyedPriorityQueue<string, int>();

        Assert.Equal(EnqueueResult.Added, queue.EnqueueOrDecrease("a", 5));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 7));
        Assert.Equal(EnqueueResult.Unchanged, queue.EnqueueOrDecrease("a", 5));
        Assert.Equal(EnqueueResult.Decreased, queue.EnqueueOrDecrease("a", 2));
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("a", out int p));
        Assert.Equal(2, p);
    }

    [Fact]
    public void UpdatePriority_ByElement()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);

        queue.UpdatePriority("a", 3);
        Assert.Equal("b", queue.Peek());
        Assert.Throws<KeyNotFoundException>(() => queue.UpdatePriority("zzz", 0));
        queue.CheckInvariants();
    }

    [Fact]
    public void Remove_ByElement_And_ByHandle_KeepIndexInStep()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        queue.Enqueue("a", 1);
        PriorityQueueHandle b = queue.Enqueue("b", 2);
        queue.Enqueue("c", 3);

        Assert.True(queue.Remove("a", out int pa));
        Assert.Equal(1, pa);
        Assert.False(queue.Remove("a"));
        queue.CheckInvariants();

        Assert.True(queue.Remove(b));
        Assert.False(queue.Contains("b"));
        queue.CheckInvariants();
        Assert.True(queue.TryEnqueue("b", 0)); // the element can come back once removed
        queue.CheckInvariants();

        Assert.Equal(["b", "c"], Drain(queue));
    }

    [Fact]
    public void Handles_And_Elements_Agree()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        PriorityQueueHandle h = queue.Enqueue("a", 4);

        Assert.True(queue.TryGetHandle("a", out PriorityQueueHandle found));
        Assert.Equal(h, found);
        Assert.Equal("a", queue.GetElement(h));
        Assert.True(queue.TryDecreasePriority(h, 1));
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("a", out int p));
        Assert.Equal(1, p);

        queue.Dequeue();
        Assert.False(queue.TryGetHandle("a", out _));
        Assert.False(queue.Contains(h));
        queue.CheckInvariants();
    }

    [Fact]
    public void ElementComparer_IsUsed()
    {
        var queue = new KeyedPriorityQueue<string, int>(StringComparer.OrdinalIgnoreCase);
        queue.Enqueue("Alpha", 1);

        Assert.True(queue.Contains("ALPHA"));
        Assert.False(queue.TryEnqueue("alpha", 2));
        queue.CheckInvariants();
        Assert.Same(StringComparer.OrdinalIgnoreCase, queue.ElementComparer);
    }

    [Fact]
    public void EnqueueDequeue_And_DequeueEnqueue_UpdateIndex()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        queue.Enqueue("low", 1);
        queue.Enqueue("high", 9);

        Assert.Equal("new", queue.EnqueueDequeue("new", 0)); // would come out first, so it is not added
        Assert.False(queue.Contains("new"));
        queue.CheckInvariants();

        Assert.Equal("low", queue.EnqueueDequeue("mid", 5));
        Assert.False(queue.Contains("low"));
        Assert.True(queue.Contains("mid"));
        queue.CheckInvariants();
        Assert.Throws<ArgumentException>("element", () => queue.EnqueueDequeue("mid", 5));
        queue.CheckInvariants();

        Assert.Equal("mid", queue.DequeueEnqueue("mid", 20)); // re-adding the element being removed is allowed
        queue.CheckInvariants();
        Assert.True(queue.TryGetPriority("mid", out int p));
        Assert.Equal(20, p);
        Assert.Throws<ArgumentException>("element", () => queue.DequeueEnqueue("mid", 1));
        queue.CheckInvariants();

        Assert.Equal(["high", "mid"], Drain(queue));
    }

    [Fact]
    public void EnqueueRange_RejectsDuplicates_InBatch()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        Assert.Throws<ArgumentException>("items", () => queue.EnqueueRange([("a", 1), ("b", 2), ("a", 3)]));

        // The elements before the duplicate stay queued, and the queue is consistent.
        queue.CheckInvariants();
        Assert.Equal(2, queue.Count);
        Assert.Equal(["a", "b"], Drain(queue));
    }

    [Fact]
    public void EnqueueRange_SamePriority_IndexesEveryElement()
    {
        var queue = new KeyedPriorityQueue<string, int>();
        queue.Enqueue("z", 0);
        queue.EnqueueRange(["a", "b", "c"], 5);

        Assert.True(queue.Contains("b"));
        queue.CheckInvariants();
        Assert.Throws<ArgumentException>("elements", () => queue.EnqueueRange(["d", "a"], 1));
        Assert.True(queue.Contains("d"));
        queue.CheckInvariants();
        string[] drained = Drain(queue);
        Assert.Equal(["z", "d"], drained[..2]);
        Assert.Equal(["a", "b", "c"], drained[2..].Order());
    }

    [Fact]
    public void RemoveAll_And_Clear_KeepIndexInStep()
    {
        var queue = new KeyedPriorityQueue<int, int>(Enumerable.Range(0, 20).Select(i => (i, i)));
        queue.CheckInvariants();

        Assert.Equal(10, queue.RemoveAll((e, _) => e % 2 == 0));
        queue.CheckInvariants();
        Assert.False(queue.Contains(0));
        Assert.True(queue.Contains(1));
        Assert.True(queue.TryEnqueue(0, -1));
        Assert.Equal(0, queue.Peek());
        queue.CheckInvariants();

        queue.Clear();
        queue.CheckInvariants();
        Assert.Equal(0, queue.Count);
        Assert.False(queue.Contains(1));
        Assert.True(queue.TryEnqueue(1, 1));
        queue.CheckInvariants();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Dijkstra_MatchesLazyDeletionWithPriorityQueue(int seed)
    {
        var random = new Random(seed);
        int n = 500;
        var edges = new List<(int To, int Weight)>[n];
        for (int v = 0; v < n; v++)
        {
            edges[v] = [];
            for (int k = 0; k < 6; k++)
            {
                edges[v].Add((random.Next(n), random.Next(1, 100)));
            }
        }

        Assert.Equal(LazyDijkstra(edges), KeyedDijkstra(edges));
    }

    private static long[] KeyedDijkstra(List<(int To, int Weight)>[] edges)
    {
        long[] dist = Enumerable.Repeat(long.MaxValue, edges.Length).ToArray();
        var queue = new KeyedPriorityQueue<int, long>();
        dist[0] = 0;
        queue.Enqueue(0, 0);
        while (queue.TryDequeue(out int v, out long d))
        {
            foreach ((int to, int w) in edges[v])
            {
                long candidate = d + w;
                if (candidate < dist[to])
                {
                    dist[to] = candidate;
                    queue.EnqueueOrDecrease(to, candidate);
                }
            }

            queue.CheckInvariants();
        }

        return dist;
    }

    private static long[] LazyDijkstra(List<(int To, int Weight)>[] edges)
    {
        long[] dist = Enumerable.Repeat(long.MaxValue, edges.Length).ToArray();
        var queue = new PriorityQueue<int, long>();
        dist[0] = 0;
        queue.Enqueue(0, 0);
        while (queue.TryDequeue(out int v, out long d))
        {
            if (d > dist[v])
            {
                continue;
            }

            foreach ((int to, int w) in edges[v])
            {
                long candidate = d + w;
                if (candidate < dist[to])
                {
                    dist[to] = candidate;
                    queue.Enqueue(to, candidate);
                }
            }
        }

        return dist;
    }

    private static string[] Drain(KeyedPriorityQueue<string, int> queue)
    {
        var result = new List<string>();
        while (queue.TryDequeue(out string? e, out _))
        {
            queue.CheckInvariants();
            result.Add(e);
        }

        return [.. result];
    }
}
