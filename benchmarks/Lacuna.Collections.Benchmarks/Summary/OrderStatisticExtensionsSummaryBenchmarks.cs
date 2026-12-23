using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>Weights for 10,000 different values, against walking a <see cref="SortedDictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class OrderStatisticExtensionsSummaryBenchmarks
{
    private const int N = 10_000;
    private int[] _probes = [];
    private AggregatingSortedDictionary<int, long, SumMonoid<long>> _lacuna = [];
    private SortedDictionary<int, long> _net = [];
    private long _total;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
        foreach (int key in Enumerable.Range(0, N))
        {
            long weight = random.Next(1, 1_000);
            _lacuna.Add(key, weight);
            _net.Add(key, weight);
            _total += weight;
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "OrderStatisticExtensions")]
    [BenchmarkCategory("Add weight to a value and take it away")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.AddWeight(_probes[i], 1);
            _lacuna.RemoveWeight(_probes[i], 1);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Add weight to a value and take it away")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net[_probes[i]] += 1;
            _net[_probes[i]] -= 1;
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "OrderStatisticExtensions")]
    [BenchmarkCategory("Find the median")]
    public long Lacuna2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.GetMedian();
        }

        return sum / BenchmarkData.Probes;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Find the median")]
    public long Net2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            long left = (_total + 1) / 2;
            foreach ((int key, long weight) in _net)
            {
                left -= weight;
                if (left <= 0)
                {
                    sum += key;
                    break;
                }
            }
        }

        return sum / BenchmarkData.SlowProbes;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "OrderStatisticExtensions")]
    [BenchmarkCategory("Add up the weight at or below x")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.WeightAtOrBelow(_probes[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Add up the weight at or below x")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int key, long weight) in _net)
            {
                if (key > _probes[i]) break;
                sum += weight;
            }
        }

        return sum;
    }
}
