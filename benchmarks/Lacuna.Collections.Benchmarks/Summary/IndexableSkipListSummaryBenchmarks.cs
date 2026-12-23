using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 sorted values, against <see cref="SortedSet{T}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class IndexableSkipListSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _keys = [];     // in the collection
    private int[] _probes = [];   // anywhere in the range of the keys
    private IndexableSkipList<int> _list = null!;
    private SortedSet<int> _set = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        int[] all = BenchmarkData.DistinctEvenShuffled(random, N);
        _keys = all[..BenchmarkData.Probes];
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, 2 * N);
        _list = new(all);
        _set = new(all);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSkipList")]
    [BenchmarkCategory("Look up a value")]
    public int Lacuna1()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_list.Contains(_probes[i])) found++;
        }

        return found;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet")]
    [BenchmarkCategory("Look up a value")]
    public int Net1()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_set.Contains(_probes[i])) found++;
        }

        return found;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSkipList")]
    [BenchmarkCategory("Remove a value and add it back")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _list.Remove(_keys[i]);
            _list.Add(_keys[i]);
        }

        return _list.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedSet")]
    [BenchmarkCategory("Remove a value and add it back")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _set.Remove(_keys[i]);
            _set.Add(_keys[i]);
        }

        return _set.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSkipList")]
    [BenchmarkCategory("Read the value at a position")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _list[_probes[i] / 2];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedSet")]
    [BenchmarkCategory("Read the value at a position")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            sum += _set.ElementAt(_probes[i] / 2);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSkipList")]
    [BenchmarkCategory("Count the values below x")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _list.LowerBound(_probes[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedSet")]
    [BenchmarkCategory("Count the values below x")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            if (_probes[i] > 0) sum += _set.GetViewBetween(0, _probes[i] - 1).Count;
        }

        return sum;
    }
}
