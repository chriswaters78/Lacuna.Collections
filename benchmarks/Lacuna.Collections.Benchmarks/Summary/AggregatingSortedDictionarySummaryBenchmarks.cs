using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 entries, against <see cref="SortedDictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class AggregatingSortedDictionarySummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _keys = [];     // in the collection
    private int[] _probes = [];   // anywhere in the range of the keys
    private AggregatingSortedDictionary<int, long, SumMonoid<long>> _lacuna = [];
    private SortedDictionary<int, long> _net = [];
    private long _next;   // a new value for every change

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

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AggregatingSortedDictionary")]
    [BenchmarkCategory("Look up a key")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetValue(_probes[i], out long value)) sum += value;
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
            if (_net.TryGetValue(_probes[i], out long value)) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AggregatingSortedDictionary")]
    [BenchmarkCategory("Change a value")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna[_keys[i]] = _next++;
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary")]
    [BenchmarkCategory("Change a value")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net[_keys[i]] = _next++;
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AggregatingSortedDictionary")]
    [BenchmarkCategory("Remove a key and add it back")]
    public int Lacuna3()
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
    public int Net3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Remove(_keys[i]);
            _net.Add(_keys[i], _keys[i]);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AggregatingSortedDictionary")]
    [BenchmarkCategory("Add up the values between two keys")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            (int from, int to) = Ordered(i);
            sum += _lacuna.AggregateBetween(from, to);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedDictionary")]
    [BenchmarkCategory("Add up the values between two keys")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            (int from, int to) = Ordered(i);
            foreach ((int key, long value) in _net)
            {
                if (key > to) break;
                if (key >= from) sum += value;
            }
        }

        return sum;
    }

    [Benchmark(Description = "AggregatingSortedDictionary")]
    [BenchmarkCategory("Add up every value")]
    public long Lacuna5()
    {
        return _lacuna.Aggregate();
    }

    [Benchmark(Baseline = true, Description = "SortedDictionary")]
    [BenchmarkCategory("Add up every value")]
    public long Net5()
    {
        long sum = 0;
        foreach ((_, long value) in _net) sum += value;
        return sum;
    }

    private (int From, int To) Ordered(int i)
    {
        int a = _probes[i], b = _probes[BenchmarkData.Probes - 1 - i];
        return a <= b ? (a, b) : (b, a);
    }
}
