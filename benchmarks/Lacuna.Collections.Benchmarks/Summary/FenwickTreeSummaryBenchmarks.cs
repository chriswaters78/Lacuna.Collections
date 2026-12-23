using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 numbers, against an array.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class FenwickTreeSummaryBenchmarks
{
    private const int N = 100_000;
    private long[] _array = [];
    private (int Start, int Count)[] _ranges = [];
    private int[] _positions = [];
    private FenwickTree<long> _lacuna = null!;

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

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "FenwickTree")]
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

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "FenwickTree")]
    [BenchmarkCategory("Change one number")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.Add(_positions[i], (i & 1) == 0 ? 1 : -1);
        }

        return N;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Array")]
    [BenchmarkCategory("Change one number")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _array[_positions[i]] += (i & 1) == 0 ? 1 : -1;
        }

        return N;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "FenwickTree")]
    [BenchmarkCategory("Add up a range")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.RangeSum(_ranges[i].Start, _ranges[i].Count);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Array")]
    [BenchmarkCategory("Add up a range")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += BenchmarkData.VectorSum(_array.AsSpan(_ranges[i].Start, _ranges[i].Count));
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "FenwickTree")]
    [BenchmarkCategory("Find where the running total reaches x")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.LowerBound(_positions[i] * 490L);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Array")]
    [BenchmarkCategory("Find where the running total reaches x")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            long left = _positions[i] * 490L;
            int index = 0;
            while (index < N && (left -= _array[index]) > 0) index++;
            sum += index;
        }

        return sum;
    }
}
