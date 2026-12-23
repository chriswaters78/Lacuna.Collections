using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 items, against a <see cref="SortedSet{T}"/> kept in step with a <see cref="Dictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class KeyedIntervalHeapSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _elements = [];
    private long[] _delays = [];
    private long[] _priorities = [];
    private long[] _newPriorities = [];
    private int _next;   // walks through the random data, so that no two rounds repeat the same changes
    private readonly KeyedIntervalHeap<int, long> _lacuna = new();
    private readonly SortedSet<(long Priority, int Element)> _net = [];
    private readonly Dictionary<int, long> _current = [];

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
            _net.Add((_priorities[i], i));
            _current.Add(i, _priorities[i]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedIntervalHeap")]
    [BenchmarkCategory("Take the lowest and the highest, and add two entries")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.TryDequeueMin(out int low, out long lowest);
            _lacuna.TryDequeueMax(out int high, out long highest);
            long up = _delays[_next++ % N], down = _delays[_next++ % N];
            _lacuna.Enqueue(low, lowest + up);
            _lacuna.Enqueue(high, highest - down);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet and Dictionary")]
    [BenchmarkCategory("Take the lowest and the highest, and add two entries")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            var low = _net.Min;
            var high = _net.Max;
            _net.Remove(low);
            _net.Remove(high);
            _current.Remove(low.Element);
            _current.Remove(high.Element);
            long up = _delays[_next++ % N], down = _delays[_next++ % N];
            _net.Add((low.Priority + up, low.Element));
            _net.Add((high.Priority - down, high.Element));
            _current.Add(low.Element, low.Priority + up);
            _current.Add(high.Element, high.Priority - down);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedIntervalHeap")]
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

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet and Dictionary")]
    [BenchmarkCategory("Change an item's priority")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int element = _elements[_next++ % N];
            _net.Remove((_current[element], element));
            _current[element] = _newPriorities[_next % N];
            _net.Add((_current[element], element));
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "KeyedIntervalHeap")]
    [BenchmarkCategory("Look up an item's priority")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetPriority(_elements[i], out long priority)) sum += priority;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet and Dictionary")]
    [BenchmarkCategory("Look up an item's priority")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_current.TryGetValue(_elements[i], out long priority)) sum += priority;
        }

        return sum;
    }
}
