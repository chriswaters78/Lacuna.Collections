using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 entries, against <see cref="PriorityQueue{TElement, TPriority}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class KeyedPriorityQueueSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _elements = [];
    private long[] _delays = [];
    private long[] _priorities = [];
    private long[] _newPriorities = [];
    private int _next;   // walks through the random data, so that no two rounds repeat the same changes
    private readonly KeyedPriorityQueue<int, long> _lacuna = new();
    private readonly PriorityQueue<int, long> _net = new();

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _elements = BenchmarkData.RandomInts(random, N, N);
        _delays = BenchmarkData.RandomLongs(random, N, 1, 1_000_000);
        _priorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _newPriorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        for (int i = 0; i < N; i++)
        {
            _lacuna.Enqueue(i, _priorities[i]);
            _net.Enqueue(i, _priorities[i]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedPriorityQueue")]
    [BenchmarkCategory("Take the first entry and add a new one")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.TryDequeue(out int element, out long now);
            _lacuna.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "PriorityQueue")]
    [BenchmarkCategory("Take the first entry and add a new one")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.TryDequeue(out int element, out long now);
            _net.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedPriorityQueue")]
    [BenchmarkCategory("Change an item's priority")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int element = _elements[_next++ % N];
            _lacuna.UpdatePriority(element, _newPriorities[_next % N]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "PriorityQueue")]
    [BenchmarkCategory("Change an item's priority")]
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

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedPriorityQueue")]
    [BenchmarkCategory("Check whether an item is queued")]
    public int Lacuna3()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.Contains(_elements[i])) found++;
        }

        return found / BenchmarkData.Probes;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "PriorityQueue")]
    [BenchmarkCategory("Check whether an item is queued")]
    public int Net3()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int element, _) in _net.UnorderedItems)
            {
                if (element == _elements[i])
                {
                    found++;
                    break;
                }
            }
        }

        return found / BenchmarkData.SlowProbes;
    }
}
