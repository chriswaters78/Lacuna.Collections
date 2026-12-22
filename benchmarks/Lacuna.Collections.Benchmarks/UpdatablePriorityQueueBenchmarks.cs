using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// The six queues that implement IUpdatablePriorityQueue (IndexedPriorityQueue, KeyedPriorityQueue, IntervalHeap,
// KeyedIntervalHeap, RadixHeap and KeyedRadixHeap) run the same workloads against the BCL PriorityQueue. The loops
// and the per-queue adapters are in Shared/PriorityQueueHarness.cs. Elements are ints, priorities longs.

/// <summary>What the position index costs: enqueue N random priorities, then dequeue them all.</summary>
public class UpdatablePriorityQueueThroughputBenchmarks
{
    [Params(1_000, 100_000)]
    public int N { get; set; }

    private int[] _priorities = [];

    [GlobalSetup]
    public void Setup() => _priorities = BenchmarkData.RandomInts(BenchmarkData.NewRandom(), N);

    [Benchmark(Baseline = true, Description = "PriorityQueue")]
    public long Bcl() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new BclQueue(new()), _priorities);

    [Benchmark(Description = "IndexedPriorityQueue")]
    public long Indexed() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new IndexedQueue(new()), _priorities);

    [Benchmark(Description = "IndexedPriorityQueue (stable)")]
    public long IndexedStable() =>
        PriorityQueueWorkloads.EnqueueThenDequeueAll(new IndexedQueue(new(stable: true)), _priorities);

    [Benchmark(Description = "KeyedPriorityQueue")]
    public long Keyed() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new KeyedQueue(new()), _priorities);

    [Benchmark(Description = "IntervalHeap")]
    public long IntervalHeap() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new IntervalHeapQueue(new()), _priorities);

    [Benchmark(Description = "KeyedIntervalHeap")]
    public long KeyedIntervalHeap() =>
        PriorityQueueWorkloads.EnqueueThenDequeueAll(new KeyedIntervalHeapQueue(new()), _priorities);

    [Benchmark(Description = "RadixHeap")]
    public long RadixHeap() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new RadixHeapQueue(new()), _priorities);

    [Benchmark(Description = "KeyedRadixHeap")]
    public long KeyedRadixHeap() => PriorityQueueWorkloads.EnqueueThenDequeueAll(new KeyedRadixHeapQueue(new()), _priorities);
}

/// <summary>
/// Dijkstra's algorithm from vertex 0 on a random sparse graph: each vertex has an edge to the next and 7 to random
/// vertices, with integer weights uniform in [0, MaxWeight]. The BCL queue has no decrease-key, so it uses lazy
/// deletion (enqueue duplicates, skip stale entries). The handle-based queues relax through a handle per vertex;
/// the keyed queues call <c>EnqueueOrDecrease</c>. The radix heap also runs with lazy deletion, which suits it.
/// </summary>
/// <remarks>
/// Every benchmark returns the sum of the distances, which <see cref="Setup"/> checks are equal. Queues are
/// created inside the benchmark, so their allocations are counted.
/// </remarks>
public class UpdatablePriorityQueueDijkstraBenchmarks
{
    private const int RandomEdgesPerVertex = 7;

    private DijkstraGraph _graph = null!;

    [Params(10_000, 1_000_000)]
    public int Vertices { get; set; }

    [Params(100, 1_000_000)]
    public int MaxWeight { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _graph = DijkstraGraph.CreateRandom(Vertices, RandomEdgesPerVertex, MaxWeight);

        long expected = BclLazy();
        long[] results =
            [Indexed(), Keyed(), IntervalHeap(), KeyedIntervalHeap(), RadixHeap(), RadixHeapLazy(), KeyedRadixHeap()];
        if (results.Any(r => r != expected))
        {
            throw new InvalidOperationException("The queues disagree about the shortest paths.");
        }
    }

    [Benchmark(Baseline = true, Description = "PriorityQueue (lazy deletion)")]
    public long BclLazy() => PriorityQueueWorkloads.DijkstraLazy(_graph, 0, new BclQueue(new()));

    [Benchmark(Description = "IndexedPriorityQueue")]
    public long Indexed() =>
        PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new IndexedQueue(new(), new PriorityQueueHandle[Vertices]));

    [Benchmark(Description = "KeyedPriorityQueue")]
    public long Keyed() => PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new KeyedQueue(new()));

    [Benchmark(Description = "IntervalHeap")]
    public long IntervalHeap() =>
        PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new IntervalHeapQueue(new(), new PriorityQueueHandle[Vertices]));

    [Benchmark(Description = "KeyedIntervalHeap")]
    public long KeyedIntervalHeap() => PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new KeyedIntervalHeapQueue(new()));

    [Benchmark(Description = "RadixHeap")]
    public long RadixHeap() =>
        PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new RadixHeapQueue(new(), new PriorityQueueHandle[Vertices]));

    [Benchmark(Description = "RadixHeap (lazy deletion)")]
    public long RadixHeapLazy() => PriorityQueueWorkloads.DijkstraLazy(_graph, 0, new RadixHeapQueue(new()));

    [Benchmark(Description = "KeyedRadixHeap")]
    public long KeyedRadixHeap() => PriorityQueueWorkloads.DijkstraDecreaseKey(_graph, 0, new KeyedRadixHeapQueue(new()));
}

/// <summary>
/// A timer queue holding N timers. Each of 1,000 steps reschedules one random timer and fires the earliest,
/// re-arming it. The BCL options are lazy deletion with a version stamp per timer, or
/// <see cref="PriorityQueue{TElement, TPriority}.Remove"/> (a linear scan) and Enqueue. Every queue is created with
/// capacity N, and building it is part of the time.
/// </summary>
public class UpdatablePriorityQueueTimerBenchmarks
{
    private const int Steps = 1_000;

    [Params(1_000, 100_000)]
    public int N { get; set; }

    private long[] _initial = [];
    private int[] _rescheduled = [];
    private long[] _delays = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _initial = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _rescheduled = BenchmarkData.RandomInts(random, Steps, N);
        _delays = BenchmarkData.RandomLongs(random, Steps, 1, 1_000_000);
    }

    [Benchmark(Baseline = true, Description = "PriorityQueue (lazy deletion)")]
    public long BclLazy() => Run(new BclLazyQueue(new(N), new int[N]));

    [Benchmark(Description = "PriorityQueue.Remove + Enqueue")]
    public long BclRemove() => Run(new BclQueue(new(N)));

    [Benchmark(Description = "IndexedPriorityQueue")]
    public long Indexed() => Run(new IndexedQueue(new(N), new PriorityQueueHandle[N]));

    [Benchmark(Description = "KeyedPriorityQueue")]
    public long Keyed() => Run(new KeyedQueue(new(N)));

    [Benchmark(Description = "IntervalHeap")]
    public long IntervalHeap() => Run(new IntervalHeapQueue(new(N), new PriorityQueueHandle[N]));

    [Benchmark(Description = "KeyedIntervalHeap")]
    public long KeyedIntervalHeap() => Run(new KeyedIntervalHeapQueue(new(N)));

    [Benchmark(Description = "RadixHeap")]
    public long RadixHeap() => Run(new RadixHeapQueue(new(N), new PriorityQueueHandle[N]));

    [Benchmark(Description = "KeyedRadixHeap")]
    public long KeyedRadixHeap() => Run(new KeyedRadixHeapQueue(new(N)));

    private long Run<TQueue>(TQueue queue)
        where TQueue : struct, IRescheduleAdapter =>
        PriorityQueueWorkloads.RescheduleTimers(queue, _initial, _rescheduled, _delays);
}
