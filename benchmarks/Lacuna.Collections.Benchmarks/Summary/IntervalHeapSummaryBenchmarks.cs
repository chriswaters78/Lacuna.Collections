using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 entries, against <see cref="SortedSet{T}"/> for both ends and <see cref="PriorityQueue{TElement, TPriority}"/> for one.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class IntervalHeapSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _elements = [];
    private long[] _delays = [];
    private long[] _priorities = [];
    private long[] _newPriorities = [];
    private int _next;   // walks through the random data, so that no two rounds repeat the same changes
    private const int Kept = 100;
    private long[] _stream = [];
    private readonly PriorityQueueHandle[] _handles = new PriorityQueueHandle[N];
    private readonly IntervalHeap<int, long> _lacuna = new();
    private readonly SortedSet<(long Priority, int Element)> _net = [];
    private readonly long[] _current = new long[N];   // the set needs the old priority to find an entry
    private readonly IntervalHeap<int, long> _oneEnd = new();
    private readonly PriorityQueue<int, long> _netOneEnd = new();

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _elements = BenchmarkData.RandomInts(random, N, N);
        _delays = BenchmarkData.RandomLongs(random, N, 1, 1_000_000);
        _priorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _newPriorities = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        _stream = BenchmarkData.RandomLongs(random, 1_000_000, 0, long.MaxValue);
        for (int i = 0; i < N; i++)
        {
            _handles[i] = _lacuna.Enqueue(i, _priorities[i]);
            _net.Add((_priorities[i], i));
            _current[i] = _priorities[i];
            _oneEnd.Enqueue(i, _priorities[i]);
            _netOneEnd.Enqueue(i, _priorities[i]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalHeap")]
    [BenchmarkCategory("Take the lowest and the highest, and add two entries")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.TryDequeueMin(out int low, out long lowest);
            _lacuna.TryDequeueMax(out int high, out long highest);
            long up = _delays[_next++ % N], down = _delays[_next++ % N];
            _handles[low] = _lacuna.Enqueue(low, lowest + up);
            _handles[high] = _lacuna.Enqueue(high, highest - down);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet")]
    [BenchmarkCategory("Take the lowest and the highest, and add two entries")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            var low = _net.Min;
            var high = _net.Max;
            _net.Remove(low);
            _net.Remove(high);
            long up = _delays[_next++ % N], down = _delays[_next++ % N];
            _net.Add((low.Priority + up, low.Element));
            _net.Add((high.Priority - down, high.Element));
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalHeap")]
    [BenchmarkCategory("Change an entry's priority")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int element = _elements[_next++ % N];
            _lacuna.UpdatePriority(_handles[element], _newPriorities[_next % N]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet")]
    [BenchmarkCategory("Change an entry's priority")]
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

    [Benchmark(Description = "IntervalHeap")]
    [BenchmarkCategory("Keep the lowest 100 of a million values")]
    public long Lacuna3()
    {
        var lowest = new IntervalHeap<int, long>(maxCount: Kept);
        for (int i = 0; i < _stream.Length; i++) lowest.Enqueue(i, _stream[i]);
        lowest.TryPeekMax(out _, out long worst);
        return worst;
    }

    [Benchmark(Baseline = true, Description = "PriorityQueue")]
    [BenchmarkCategory("Keep the lowest 100 of a million values")]
    public long Net3()
    {
        // The usual trick: a queue of the kept values with the highest first, so that it comes out when a lower one goes in.
        var lowest = new PriorityQueue<int, long>(Comparer<long>.Create(static (a, b) => b.CompareTo(a)));
        for (int i = 0; i < _stream.Length; i++)
        {
            if (lowest.Count < Kept) lowest.Enqueue(i, _stream[i]);
            else lowest.EnqueueDequeue(i, _stream[i]);
        }

        lowest.TryPeek(out _, out long worst);
        return worst;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalHeap")]
    [BenchmarkCategory("Take only the lowest, and add a new entry")]
    public int Lacuna4()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _oneEnd.TryDequeueMin(out int element, out long now);
            _oneEnd.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _oneEnd.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "PriorityQueue")]
    [BenchmarkCategory("Take only the lowest, and add a new entry")]
    public int Net4()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _netOneEnd.TryDequeue(out int element, out long now);
            _netOneEnd.Enqueue(element, now + _delays[_next++ % N]);
        }

        return _netOneEnd.Count;
    }
}
