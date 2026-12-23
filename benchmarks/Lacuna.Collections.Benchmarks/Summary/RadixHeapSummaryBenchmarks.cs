using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>A million entries, against <see cref="PriorityQueue{TElement, TPriority}"/>. Priorities are whole numbers that only go up.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class RadixHeapSummaryBenchmarks
{
    private const int N = 1_000_000;
    private int[] _elements = [];
    private long[] _delays = [];
    private long[] _priorities = [];
    private long[] _newPriorities = [];
    private int _next;   // walks through the random data, so that no two rounds repeat the same changes
    private readonly PriorityQueueHandle[] _handles = new PriorityQueueHandle[N];
    private DijkstraGraph _graph = null!;
    private readonly RadixHeap<int, long> _lacuna = new();
    private readonly PriorityQueue<int, long> _net = new();

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _elements = BenchmarkData.RandomInts(random, N, N);
        _delays = BenchmarkData.RandomLongs(random, N, 1, 1_000_000);
        _priorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _newPriorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _graph = DijkstraGraph.CreateRandom(N, randomEdgesPerVertex: 7, maxWeight: 100);
        for (int i = 0; i < N; i++)
        {
            _handles[i] = _lacuna.Enqueue(i, _priorities[i]);
            _net.Enqueue(i, _priorities[i]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixHeap")]
    [BenchmarkCategory("Take the next event and add a later one")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.TryDequeue(out int element, out long now);
            _handles[element] = _lacuna.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "PriorityQueue")]
    [BenchmarkCategory("Take the next event and add a later one")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.TryDequeue(out int element, out long now);
            _net.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixHeap")]
    [BenchmarkCategory("Change when an event happens")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int element = _elements[_next++ % N];
            _lacuna.UpdatePriority(_handles[element], _newPriorities[_next % N]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "PriorityQueue")]
    [BenchmarkCategory("Change when an event happens")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            int element = _elements[_next++ % N];
            _net.Remove(element, out _, out _);
            _net.Enqueue(element, _newPriorities[_next % N]);
        }

        return _net.Count;
    }

    [Benchmark(Description = "RadixHeap")]
    [BenchmarkCategory("Shortest paths on a map with a million points")]
    public long Lacuna3()
    {
        return PriorityQueueWorkloads.DijkstraLazy(_graph, 0, new RadixHeapQueue(new()));
    }

    [Benchmark(Baseline = true, Description = "PriorityQueue")]
    [BenchmarkCategory("Shortest paths on a map with a million points")]
    public long Net3()
    {
        return PriorityQueueWorkloads.DijkstraLazy(_graph, 0, new BclQueue(new()));
    }
}
