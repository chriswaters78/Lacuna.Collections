using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>A million values, 10,000 of them different, against a <see cref="SortedDictionary{TKey, TValue}"/> of counts.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class SortedBagSummaryBenchmarks
{
    private const int N = 1_000_000;
    private const int Distinct = 10_000;
    private int[] _probes = [];
    private SortedBag<int> _bag = null!;
    private SortedDictionary<int, long> _counts = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, Distinct);
        _bag = new SortedBag<int>();
        _counts = [];
        foreach (int value in BenchmarkData.RandomInts(random, N, Distinct))
        {
            _bag.Add(value);
            _counts[value] = _counts.GetValueOrDefault(value) + 1;
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedBag")]
    [BenchmarkCategory("Add a value and remove it")]
    public long Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _bag.Add(_probes[i]);
            _bag.Remove(_probes[i]);
        }

        return _bag.TotalCount;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Add a value and remove it")]
    public long Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int value = _probes[i];
            _counts.TryGetValue(value, out long count);
            _counts[value] = count + 1;
            count = _counts[value] - 1;
            if (count == 0) _counts.Remove(value);
            else _counts[value] = count;
        }

        return N;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedBag")]
    [BenchmarkCategory("Count how often a value occurs")]
    public long Lacuna2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _bag.CountOf(_probes[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Count how often a value occurs")]
    public long Net2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_counts.TryGetValue(_probes[i], out long count)) sum += count;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedBag")]
    [BenchmarkCategory("Find the median")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _bag.GetMedian();
        }

        return sum / BenchmarkData.Probes;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Find the median")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            long toSkip = (N + 1) / 2;
            foreach ((int value, long count) in _counts)
            {
                toSkip -= count;
                if (toSkip <= 0)
                {
                    sum += value;
                    break;
                }
            }
        }

        return sum / BenchmarkData.SlowProbes;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedBag")]
    [BenchmarkCategory("Count the values below x")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _bag.CountBelow(_probes[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Count the values below x")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int value, long count) in _counts)
            {
                if (value >= _probes[i]) break;
                sum += count;
            }
        }

        return sum;
    }
}
