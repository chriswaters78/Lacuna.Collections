using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 readings, about ten of them at or over the limit, against scanning a <see cref="SortedDictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class ThresholdSearchExtensionsSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _keys = [];     // in the collection
    private int[] _probes = [];   // anywhere in the range of the keys
    private const int Limit = 999_900;
    private AggregatingSortedDictionary<int, int, MaxMonoid<int>> _lacuna = [];
    private SortedDictionary<int, int> _net = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        int[] all = BenchmarkData.DistinctEvenShuffled(random, N);
        _keys = all[..BenchmarkData.Probes];
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, 2 * N);
        foreach (int key in all)
        {
            int reading = random.Next(1_000_000);
            _lacuna.Add(key, reading);
            _net.Add(key, reading);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "ThresholdSearchExtensions")]
    [BenchmarkCategory("Find the first reading over the limit after a key")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetFirstAtLeast(Limit, _probes[i], out var entry)) sum += entry.Key;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Find the first reading over the limit after a key")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int key, int reading) in _net)
            {
                if (key >= _probes[i] && reading >= Limit)
                {
                    sum += key;
                    break;
                }
            }
        }

        return sum;
    }

    [Benchmark(Description = "ThresholdSearchExtensions")]
    [BenchmarkCategory("List every reading over the limit")]
    public long Lacuna2()
    {
        long sum = 0;
        foreach ((int key, _) in _lacuna.EnumerateAtLeast(Limit)) sum += key;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "SortedDictionary")]
    [BenchmarkCategory("List every reading over the limit")]
    public long Net2()
    {
        long sum = 0;
        foreach ((int key, int reading) in _net)
        {
            if (reading >= Limit) sum += key;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "ThresholdSearchExtensions")]
    [BenchmarkCategory("Change a reading")]
    public int Lacuna3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna[_keys[i]] = 1;
            _lacuna[_keys[i]] = 2;
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Change a reading")]
    public int Net3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net[_keys[i]] = 1;
            _net[_keys[i]] = 2;
        }

        return _net.Count;
    }
}
