using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 numbers, against an array.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class SegmentTreeSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _array = [];
    private (int Start, int Count)[] _ranges = [];
    private int[] _positions = [];
    private const int Limit = 999_900;   // about ten numbers reach it
    private int _next;   // a new value for every change
    private SegmentTree<int, MaxMonoid<int>> _lacuna = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _array = BenchmarkData.RandomInts(random, N, 1_000_000);
        _positions = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
        _ranges = new (int, int)[BenchmarkData.Probes];
        for (int i = 0; i < _ranges.Length; i++)
        {
            int a = random.Next(N), b = random.Next(N);
            _ranges[i] = (Math.Min(a, b), Math.Abs(a - b) + 1);
        }

        _lacuna = new(_array);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SegmentTree")]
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

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SegmentTree")]
    [BenchmarkCategory("Change one number")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna[_positions[i]] = _next++ & 0xFFFFF;
        }

        return N;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Array")]
    [BenchmarkCategory("Change one number")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _array[_positions[i]] = _next++ & 0xFFFFF;
        }

        return N;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SegmentTree")]
    [BenchmarkCategory("Find the highest in a range")]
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
    [BenchmarkCategory("Find the highest in a range")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += BenchmarkData.VectorMax(_array.AsSpan(_ranges[i].Start, _ranges[i].Count));
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SegmentTree")]
    [BenchmarkCategory("Find the next number over a limit")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.IndexOfFirstAtLeast(Limit, _positions[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Array")]
    [BenchmarkCategory("Find the next number over a limit")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            int offset = _array.AsSpan(_positions[i]).IndexOfAnyInRange(Limit, int.MaxValue);
            sum += offset < 0 ? -1 : _positions[i] + offset;
        }

        return sum;
    }
}
