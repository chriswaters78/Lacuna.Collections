using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// IndexableSkipList<int> against SortedSet<int> (the baseline) and a List<int> kept sorted with BinarySearch.
// Data: N distinct even values in random order (SortedKeysBenchmarkBase); about half of the value probes hit.

/// <summary>Building a sorted collection from N unsorted values.</summary>
public class IndexableSkipListConstructionBenchmarks : SortedKeysBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateKeys();

    [Benchmark(Description = "IndexableSkipList(collection)")]
    public IndexableSkipList<int> SkipList() => new(Keys);

    [Benchmark(Baseline = true, Description = "SortedSet(collection)")]
    public SortedSet<int> SortedSet() => new(Keys);

    [Benchmark(Description = "List + Sort")]
    public List<int> SortedList() => SortedListOfKeys();
}

/// <summary>Adding N unsorted values one at a time.</summary>
public class IndexableSkipListAddBenchmarks : SortedKeysBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateKeys();

    [Benchmark(Description = "IndexableSkipList.Add")]
    public IndexableSkipList<int> SkipList()
    {
        var list = new IndexableSkipList<int>();
        foreach (int value in Keys) list.Add(value);
        return list;
    }

    [Benchmark(Baseline = true, Description = "SortedSet.Add")]
    public SortedSet<int> SortedSet()
    {
        var set = new SortedSet<int>();
        foreach (int value in Keys) set.Add(value);
        return set;
    }

    [Benchmark(Description = "List BinarySearch + Insert")]
    public List<int> SortedList()
    {
        var list = new List<int>();
        foreach (int value in Keys)
        {
            int index = list.BinarySearch(value);
            list.Insert(index < 0 ? ~index : index, value);
        }

        return list;
    }
}

/// <summary>
/// Queries on a collection of N elements; times are per query. Where <see cref="SortedSet{T}"/> has no direct
/// operation it uses the usual workaround, which is O(n), so it averages over fewer probes.
/// </summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class IndexableSkipListQueryBenchmarks : SortedKeysBenchmarkBase
{
    private const int PageSize = 20;

    private IndexableSkipList<int> _skipList = null!;
    private SortedSet<int> _sortedSet = null!;
    private List<int> _list = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateKeys();
        _skipList = new IndexableSkipList<int>(Keys);
        _sortedSet = new SortedSet<int>(Keys);
        _list = SortedListOfKeys();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Contains: IndexableSkipList")]
    [BenchmarkCategory("Contains")]
    public int ContainsSkipList()
    {
        int hits = 0;
        foreach (int value in ProbeKeys) if (_skipList.Contains(value)) hits++;
        return hits;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Contains: SortedSet")]
    [BenchmarkCategory("Contains")]
    public int ContainsSortedSet()
    {
        int hits = 0;
        foreach (int value in ProbeKeys) if (_sortedSet.Contains(value)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Contains: List.BinarySearch")]
    [BenchmarkCategory("Contains")]
    public int ContainsList()
    {
        int hits = 0;
        foreach (int value in ProbeKeys) if (_list.BinarySearch(value) >= 0) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "this[i]: IndexableSkipList")]
    [BenchmarkCategory("Index")]
    public long IndexSkipList()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes) sum += _skipList[index];
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "this[i]: SortedSet.ElementAt")]
    [BenchmarkCategory("Index")]
    public long IndexSortedSet()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++) sum += _sortedSet.ElementAt(ProbeIndexes[p]);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "this[i]: List")]
    [BenchmarkCategory("Index")]
    public long IndexList()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes) sum += _list[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Rank: IndexableSkipList.LowerBound")]
    [BenchmarkCategory("Rank")]
    public long RankSkipList()
    {
        long sum = 0;
        foreach (int value in ProbeKeys) sum += _skipList.LowerBound(value);
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Rank: SortedSet.GetViewBetween.Count")]
    [BenchmarkCategory("Rank")]
    public long RankSortedSet()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++)
        {
            int value = ProbeKeys[p];
            sum += value == 0 ? 0 : _sortedSet.GetViewBetween(int.MinValue, value - 1).Count;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Rank: List.BinarySearch")]
    [BenchmarkCategory("Rank")]
    public long RankList()
    {
        long sum = 0;
        foreach (int value in ProbeKeys)
        {
            int index = _list.BinarySearch(value);
            sum += index < 0 ? ~index : index;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Page of 20 at an index: IndexableSkipList.EnumerateRange")]
    [BenchmarkCategory("Page")]
    public long PageSkipList()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes)
        {
            foreach (int value in _skipList.EnumerateRange(index, Math.Min(PageSize, N - index))) sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Page of 20 at an index: SortedSet.Skip.Take")]
    [BenchmarkCategory("Page")]
    public long PageSortedSet()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++)
        {
            foreach (int value in _sortedSet.Skip(ProbeIndexes[p]).Take(PageSize)) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Page of 20 at an index: List")]
    [BenchmarkCategory("Page")]
    public long PageList()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes)
        {
            foreach (int value in CollectionsMarshal.AsSpan(_list).Slice(index, Math.Min(PageSize, N - index))) sum += value;
        }

        return sum;
    }
}

/// <summary>Iterating every element in order.</summary>
public class IndexableSkipListEnumerationBenchmarks : SortedKeysBenchmarkBase
{
    private IndexableSkipList<int> _skipList = null!;
    private SortedSet<int> _sortedSet = null!;
    private List<int> _list = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateKeys();
        _skipList = new IndexableSkipList<int>(Keys);
        _sortedSet = new SortedSet<int>(Keys);
        _list = SortedListOfKeys();
    }

    [Benchmark(Description = "foreach: IndexableSkipList")]
    public long SkipList()
    {
        long sum = 0;
        foreach (int value in _skipList) sum += value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "foreach: SortedSet")]
    public long SortedSet()
    {
        long sum = 0;
        foreach (int value in _sortedSet) sum += value;
        return sum;
    }

    [Benchmark(Description = "foreach: List")]
    public long SortedList()
    {
        long sum = 0;
        foreach (int value in _list) sum += value;
        return sum;
    }
}

/// <summary>
/// Sliding-window median, the classic order-statistic workload: per step, remove the oldest value, add a new one
/// and read the middle element. The window holds N values; times are per step.
/// </summary>
public class IndexableSkipListRollingMedianBenchmarks
{
    private const int Steps = 1_000;

    [Params(1_000, 100_000)]
    public int N { get; set; }

    private IndexableSkipList<long> _skipList = null!;
    private SortedSet<long> _sortedSet = null!;
    private List<long> _list = null!;
    private long _skipListNext;
    private long _sortedSetNext;
    private long _listNext;

    [GlobalSetup]
    public void Setup()
    {
        long[] window = Enumerable.Range(0, N).Select(i => Mix(i)).ToArray();
        _skipList = new IndexableSkipList<long>(window);
        _sortedSet = new SortedSet<long>(window);
        _list = [.. window.Order()];
        _skipListNext = _sortedSetNext = _listNext = N;
    }

    [Benchmark(OperationsPerInvoke = Steps, Description = "Median step: IndexableSkipList")]
    public long SkipList()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _skipListNext++)
        {
            _skipList.Remove(Mix(_skipListNext - N));
            _skipList.Add(Mix(_skipListNext));
            sum += _skipList[N / 2];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Steps, Description = "Median step: SortedSet + ElementAt")]
    public long SortedSet()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _sortedSetNext++)
        {
            _sortedSet.Remove(Mix(_sortedSetNext - N));
            _sortedSet.Add(Mix(_sortedSetNext));
            sum += _sortedSet.ElementAt(N / 2);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Steps, Description = "Median step: List BinarySearch + Insert/RemoveAt")]
    public long SortedList()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _listNext++)
        {
            _list.RemoveAt(_list.BinarySearch(Mix(_listNext - N)));
            int index = _list.BinarySearch(Mix(_listNext));
            _list.Insert(index < 0 ? ~index : index, Mix(_listNext));
            sum += _list[N / 2];
        }

        return sum;
    }

    /// <summary>SplitMix64 finalizer: a bijection, so every step's value is distinct and the window never holds duplicates.</summary>
    private static long Mix(long counter)
    {
        ulong z = (ulong)counter + 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (long)(z ^ (z >> 31));
    }
}
