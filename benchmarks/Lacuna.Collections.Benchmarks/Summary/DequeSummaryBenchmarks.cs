using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 items, against <see cref="List{T}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class DequeSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _positions = [];
    private readonly Deque<int> _lacuna = new(Enumerable.Range(0, N));
    private readonly List<int> _net = [.. Enumerable.Range(0, N)];

    [GlobalSetup]
    public void Setup()
    {
        _positions = BenchmarkData.RandomInts(BenchmarkData.NewRandom(), BenchmarkData.Probes, N);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Deque")]
    [BenchmarkCategory("Read the item at a position")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna[_positions[i]];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "List")]
    [BenchmarkCategory("Read the item at a position")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _net[_positions[i]];
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Deque")]
    [BenchmarkCategory("Add to the end and remove it")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.AddLast(i);
            _lacuna.RemoveLast();
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "List")]
    [BenchmarkCategory("Add to the end and remove it")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Add(i);
            _net.RemoveAt(_net.Count - 1);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Deque")]
    [BenchmarkCategory("Add to the front and remove it")]
    public int Lacuna3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.AddFirst(i);
            _lacuna.RemoveFirst();
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "List")]
    [BenchmarkCategory("Add to the front and remove it")]
    public int Net3()
    {
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            _net.Insert(0, i);
            _net.RemoveAt(0);
        }

        return _net.Count;
    }
}
