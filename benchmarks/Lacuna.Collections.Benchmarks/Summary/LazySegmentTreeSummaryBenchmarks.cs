using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 numbers, against an array.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class LazySegmentTreeSummaryBenchmarks
{
    private const int N = 100_000;
    private long[] _array = [];
    private (int Start, int Count)[] _ranges = [];
    private int[] _positions = [];
    private LazySegmentTree<long, long, RangeAddMin<long>> _lacuna = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _array = BenchmarkData.RandomLongs(random, N, 0, 1_000);
        _positions = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
        _ranges = new (int, int)[BenchmarkData.Probes];
        for (int i = 0; i < _ranges.Length; i++)
        {
            int a = random.Next(N), b = random.Next(N);
            _ranges[i] = (Math.Min(a, b), Math.Abs(a - b) + 1);
        }

        _lacuna = new(_array);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "LazySegmentTree")]
    [BenchmarkCategory("Read one number")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna[_positions[i]];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Array")]
    [BenchmarkCategory("Read one number")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _array[_positions[i]];
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "LazySegmentTree")]
    [BenchmarkCategory("Add to every number in a range")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.Apply(_ranges[i].Start, _ranges[i].Count, (i & 1) == 0 ? 1 : -1);
        }

        return N;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Array")]
    [BenchmarkCategory("Add to every number in a range")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            BenchmarkData.VectorAdd(_array.AsSpan(_ranges[i].Start, _ranges[i].Count), (i & 1) == 0 ? 1 : -1);
        }

        return N;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "LazySegmentTree")]
    [BenchmarkCategory("Find the lowest in a range")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.Aggregate(_ranges[i].Start, _ranges[i].Count);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Array")]
    [BenchmarkCategory("Find the lowest in a range")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += BenchmarkData.VectorMin(_array.AsSpan(_ranges[i].Start, _ranges[i].Count));
        }

        return sum;
    }
}
