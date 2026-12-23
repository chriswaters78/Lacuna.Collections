using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 pairs, four to a key, against a <see cref="SortedDictionary{TKey, TValue}"/> of lists.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class SortedMultiMapSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _keys = [];     // in the collection
    private int[] _probes = [];   // anywhere in the range of the keys
    private SortedMultiMap<int, int> _lacuna = [];
    private SortedDictionary<int, List<int>> _net = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        int[] all = BenchmarkData.DistinctEvenShuffled(random, N / 4);
        _keys = all[..BenchmarkData.Probes];
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N / 2);
        foreach (int key in all)
        {
            _net.Add(key, [0, 1, 2, 3]);
            _lacuna.AddRange(key, [0, 1, 2, 3]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedMultiMap")]
    [BenchmarkCategory("Add up one key's values")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            foreach (int value in _lacuna[_keys[i]]) sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary of lists")]
    [BenchmarkCategory("Add up one key's values")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            foreach (int value in _net[_keys[i]]) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedMultiMap")]
    [BenchmarkCategory("Add a pair and remove it")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.Add(_probes[i], -1);
            _lacuna.Remove(_probes[i], -1);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary of lists")]
    [BenchmarkCategory("Add a pair and remove it")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int key = _probes[i];
            if (!_net.TryGetValue(key, out List<int>? values)) _net.Add(key, values = []);
            values.Add(-1);
            
            values = _net[key];
            values.Remove(-1);
            if (values.Count == 0) _net.Remove(key);
        }

        return N;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedMultiMap")]
    [BenchmarkCategory("Find the first key at or after x")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetCeiling(_probes[i], out int key)) sum += key;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary of lists")]
    [BenchmarkCategory("Find the first key at or after x")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach (int key in _net.Keys)
            {
                if (key >= _probes[i])
                {
                    sum += key;
                    break;
                }
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedMultiMap")]
    [BenchmarkCategory("Count the pairs between two keys")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.CountBetween(_probes[i], _probes[i] + 200);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary of lists")]
    [BenchmarkCategory("Count the pairs between two keys")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int key, List<int> values) in _net)
            {
                if (key > _probes[i] + 200) break;
                if (key >= _probes[i]) sum += values.Count;
            }
        }

        return sum;
    }
}
