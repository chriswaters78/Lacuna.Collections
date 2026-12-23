using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>The last 1,000 items, against <see cref="Queue{T}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class CircularBufferSummaryBenchmarks
{
    private const int N = 1_000;
    private int[] _positions = [];
    private readonly CircularBuffer<int> _lacuna = new(N);
    private readonly Queue<int> _net = new(N);

    [GlobalSetup]
    public void Setup()
    {
        _positions = BenchmarkData.RandomInts(BenchmarkData.NewRandom(), BenchmarkData.Probes, N);
        for (int i = 0; i < N; i++)
        {
            _lacuna.AddLast(i);
            _net.Enqueue(i);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "CircularBuffer")]
    [BenchmarkCategory("Add an item and drop the oldest")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.AddLast(i);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Queue")]
    [BenchmarkCategory("Add an item and drop the oldest")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Dequeue();
            _net.Enqueue(i);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "CircularBuffer")]
    [BenchmarkCategory("Read the newest item")]
    public long Lacuna2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna[^1];
        }

        return sum / BenchmarkData.Probes;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Queue")]
    [BenchmarkCategory("Read the newest item")]
    public long Net2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += _net.Last();
        }

        return sum / BenchmarkData.SlowProbes;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "CircularBuffer")]
    [BenchmarkCategory("Read the item at a position")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna[_positions[i]];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Queue")]
    [BenchmarkCategory("Read the item at a position")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _net.ElementAt(_positions[i]);
        }

        return sum;
    }
}
