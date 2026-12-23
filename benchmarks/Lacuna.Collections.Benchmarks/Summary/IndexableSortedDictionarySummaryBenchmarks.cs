using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 entries, against <see cref="SortedDictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class IndexableSortedDictionarySummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _keys = [];     // in the collection
    private int[] _probes = [];   // anywhere in the range of the keys
    private IndexableSortedDictionary<int, int> _lacuna = [];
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
            _lacuna.Add(key, key);
            _net.Add(key, key);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSortedDictionary")]
    [BenchmarkCategory("Look up a key")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetValue(_probes[i], out int value)) sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Look up a key")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_net.TryGetValue(_probes[i], out int value)) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSortedDictionary")]
    [BenchmarkCategory("Remove a key and add it back")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.Remove(_keys[i]);
            _lacuna.Add(_keys[i], _keys[i]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Remove a key and add it back")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Remove(_keys[i]);
            _net.Add(_keys[i], _keys[i]);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSortedDictionary")]
    [BenchmarkCategory("Find the last entry at or before a key")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetFloor(_probes[i], out var entry)) sum += entry.Value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Find the last entry at or before a key")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            int floor = 0;
            foreach ((int key, int value) in _net)
            {
                if (key > _probes[i]) break;
                floor = value;
            }
            
            sum += floor;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSortedDictionary")]
    [BenchmarkCategory("Read the entry at a position")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.GetKeyAtIndex(_probes[i] / 2);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Read the entry at a position")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += _net.ElementAt(_probes[i] / 2).Key;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSortedDictionary")]
    [BenchmarkCategory("Add up the 100 entries after a key")]
    public long Lacuna5()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            foreach ((_, int value) in _lacuna.EnumerateBetween(_probes[i], _probes[i] + 199)) sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Add up the 100 entries after a key")]
    public long Net5()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((int key, int value) in _net)
            {
                if (key > _probes[i] + 199) break;
                if (key >= _probes[i]) sum += value;
            }
        }

        return sum;
    }
}
