using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// AggregatingSortedDictionary<int, long, SumMonoid<long>>: the sum of the values whose keys lie in a window, against
// the ways to get it without the structure. SortedList with a hand-written binary search and a loop over the window is
// the baseline: the fastest BCL option. IndexableSortedDictionary.EnumerateBetween plus a loop is the same skip list
// without summaries. A full LINQ scan of a SortedDictionary is what is often written. A SegmentTree over the sorted
// keys answers a static set of keys, but can't take a new key. Times are per operation. O(window) workarounds on wide
// windows average over BenchmarkData.SlowProbes probes instead of BenchmarkData.Probes.

/// <summary>Shared data: N distinct even keys in random order with random values, and windows over them.</summary>
public abstract class AggregatingSortedDictionaryBenchmarkBase
{
    [Params(1_000, 100_000, 1_000_000)]
    public int N { get; set; }

    protected int[] Keys = [];
    protected long[] Values = [];

    protected KeyValuePair<int, long>[] Pairs() => [.. Keys.Select((k, i) => new KeyValuePair<int, long>(k, Values[i]))];

    protected void CreateKeys(Random random)
    {
        Keys = BenchmarkData.DistinctEvenShuffled(random, N);
        Values = BenchmarkData.RandomLongs(random, N, 0, 1_000);
    }

    /// <summary>A window [low, high] of keys that holds about <paramref name="entries"/> entries; uniformly random if it is 0.</summary>
    protected static (int Low, int High) Window(Random random, int n, int entries)
    {
        if (entries == 0)
        {
            int a = random.Next(2 * n);
            int b = random.Next(2 * n);
            return (Math.Min(a, b), Math.Max(a, b));
        }

        int low = random.Next(2 * n);
        return (low, low + (2 * entries) - 1); // keys are even, so 2 × entries keys apart
    }

    protected static long SortedListSum(SortedList<int, long> list, int low, int high)
    {
        IList<int> keys = list.Keys;
        IList<long> values = list.Values;
        long sum = 0;
        for (int i = BenchmarkData.LowerBound(keys, low); i < keys.Count && keys[i] <= high; i++)
        {
            sum += values[i];
        }

        return sum;
    }

    protected static long IndexableSum(IndexableSortedDictionary<int, long> map, int low, int high)
    {
        long sum = 0;
        foreach (var entry in map.EnumerateBetween(low, high))
        {
            sum += entry.Value;
        }

        return sum;
    }
}

/// <summary>Window sums over a fixed set of keys: narrow windows of 64 entries, and wide ones of N / 3 on average.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class AggregatingSortedDictionaryQueryBenchmarks : AggregatingSortedDictionaryBenchmarkBase
{
    private AggregatingSortedDictionary<int, long, SumMonoid<long>> _aggregating = null!;
    private IndexableSortedDictionary<int, long> _indexable = null!;
    private SortedList<int, long> _sortedList = null!;
    private SortedDictionary<int, long> _sortedDictionary = null!;
    private SegmentTree<long, SumMonoid<long>> _segmentTree = null!;
    private int[] _sortedKeys = [];
    private (int Low, int High)[] _narrow = [];
    private (int Low, int High)[] _wide = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        CreateKeys(random);
        KeyValuePair<int, long>[] pairs = Pairs();
        _aggregating = new(pairs);
        _indexable = new(pairs);
        _sortedList = new(pairs.ToDictionary());
        _sortedDictionary = new(pairs.ToDictionary());
        _sortedKeys = [.. _sortedList.Keys];
        _segmentTree = new([.. _sortedList.Values]);
        _narrow = [.. Enumerable.Range(0, BenchmarkData.Probes).Select(_ => Window(random, N, 64))];
        _wide = [.. Enumerable.Range(0, BenchmarkData.Probes).Select(_ => Window(random, N, 0))];
    }

    private long SegmentTreeSum(int low, int high)
    {
        int first = Array.BinarySearch(_sortedKeys, low);
        first = first < 0 ? ~first : first;
        int end = Array.BinarySearch(_sortedKeys, high + 1);
        end = end < 0 ? ~end : end;
        return _segmentTree.Aggregate(first, end - first);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Narrow: AggregatingSortedDictionary.AggregateBetween")]
    [BenchmarkCategory("Narrow")]
    public long NarrowAggregating()
    {
        long total = 0;
        foreach (var (low, high) in _narrow) total += _aggregating.AggregateBetween(low, high);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Narrow: IndexableSortedDictionary.EnumerateBetween + loop")]
    [BenchmarkCategory("Narrow")]
    public long NarrowIndexable()
    {
        long total = 0;
        foreach (var (low, high) in _narrow) total += IndexableSum(_indexable, low, high);
        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Narrow: SortedList binary search + loop")]
    [BenchmarkCategory("Narrow")]
    public long NarrowSortedList()
    {
        long total = 0;
        foreach (var (low, high) in _narrow) total += SortedListSum(_sortedList, low, high);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Narrow: static SegmentTree over sorted keys")]
    [BenchmarkCategory("Narrow")]
    public long NarrowSegmentTree()
    {
        long total = 0;
        foreach (var (low, high) in _narrow) total += SegmentTreeSum(low, high);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Wide: AggregatingSortedDictionary.AggregateBetween")]
    [BenchmarkCategory("Wide")]
    public long WideAggregating()
    {
        long total = 0;
        foreach (var (low, high) in _wide) total += _aggregating.AggregateBetween(low, high);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Wide: IndexableSortedDictionary.EnumerateBetween + loop")]
    [BenchmarkCategory("Wide")]
    public long WideIndexable()
    {
        long total = 0;
        for (int k = 0; k < BenchmarkData.SlowProbes; k++) total += IndexableSum(_indexable, _wide[k].Low, _wide[k].High);
        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Wide: SortedList binary search + loop")]
    [BenchmarkCategory("Wide")]
    public long WideSortedList()
    {
        long total = 0;
        for (int k = 0; k < BenchmarkData.SlowProbes; k++) total += SortedListSum(_sortedList, _wide[k].Low, _wide[k].High);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Wide: SortedDictionary LINQ Where + Sum")]
    [BenchmarkCategory("Wide")]
    public long WideSortedDictionary()
    {
        long total = 0;
        for (int k = 0; k < BenchmarkData.SlowProbes; k++)
        {
            (int low, int high) = _wide[k];
            total += _sortedDictionary.Where(e => e.Key >= low && e.Key <= high).Sum(e => e.Value);
        }

        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Wide: static SegmentTree over sorted keys")]
    [BenchmarkCategory("Wide")]
    public long WideSegmentTree()
    {
        long total = 0;
        foreach (var (low, high) in _wide) total += SegmentTreeSum(low, high);
        return total;
    }
}

/// <summary>
/// Keys arriving and leaving mixed with window sums of about N / 10 entries. An update toggles a random key in
/// [0, 2N): removes it if present, adds it otherwise, so the size stays near N. A second invocation toggles the
/// same keys back. A static segment tree can't take a new key, so it isn't in this one.
/// </summary>
public class AggregatingSortedDictionaryMixedBenchmarks : AggregatingSortedDictionaryBenchmarkBase
{
    private AggregatingSortedDictionary<int, long, SumMonoid<long>> _aggregating = null!;
    private IndexableSortedDictionary<int, long> _indexable = null!;
    private SortedList<int, long> _sortedList = null!;
    private (bool IsUpdate, int Key, int Low, int High)[] _operations = [];

    [Params(10, 90)]
    public int UpdatePercent { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        CreateKeys(random);
        KeyValuePair<int, long>[] pairs = Pairs();
        _aggregating = new(pairs);
        _indexable = new(pairs);
        _sortedList = new(pairs.ToDictionary());
        _operations = new (bool, int, int, int)[BenchmarkData.Probes];
        for (int k = 0; k < _operations.Length; k++)
        {
            var (low, high) = Window(random, N, Math.Max(1, N / 10));
            _operations[k] = (random.Next(100) < UpdatePercent, random.Next(2 * N), low, high);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Mixed: AggregatingSortedDictionary")]
    public long Aggregating()
    {
        long total = 0;
        foreach (var (isUpdate, key, low, high) in _operations)
        {
            if (!isUpdate)
            {
                total += _aggregating.AggregateBetween(low, high);
            }
            else if (!_aggregating.Remove(key))
            {
                _aggregating.Add(key, key % 1_000);
            }
        }

        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Mixed: IndexableSortedDictionary + loop")]
    public long Indexable()
    {
        long total = 0;
        foreach (var (isUpdate, key, low, high) in _operations)
        {
            if (!isUpdate)
            {
                total += IndexableSum(_indexable, low, high);
            }
            else if (!_indexable.Remove(key))
            {
                _indexable.Add(key, key % 1_000);
            }
        }

        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Mixed: SortedList + loop")]
    public long SortedList()
    {
        long total = 0;
        foreach (var (isUpdate, key, low, high) in _operations)
        {
            if (!isUpdate)
            {
                total += SortedListSum(_sortedList, low, high);
            }
            else if (!_sortedList.Remove(key))
            {
                _sortedList.Add(key, key % 1_000);
            }
        }

        return total;
    }
}

/// <summary>
/// Every entry in a window of about N / 10 entries whose value is at least a threshold, with values uniform in
/// [0, 1000): few matches (0.1% of the window) or many (50%). <c>EnumerateAtLeastBetween</c> on the maximum skips each
/// run with no match; the alternatives scan the window: the same dictionary's <c>EnumerateBetween</c> with a test, and
/// the baseline, a SortedList with a binary search and a loop. Each returns the count and sum of the matches.
/// </summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class AggregatingSortedDictionaryEnumerateMatchesBenchmarks : AggregatingSortedDictionaryBenchmarkBase
{
    private AggregatingSortedDictionary<int, long, MaxMonoid<long>> _aggregating = null!;
    private SortedList<int, long> _sortedList = null!;
    private (int Low, int High)[] _windows = [];
    private long _threshold;

    /// <summary>The share of values that match, in percent.</summary>
    [Params(0.1, 50.0)]
    public double MatchPercent { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        CreateKeys(random);
        KeyValuePair<int, long>[] pairs = Pairs();
        _aggregating = new(pairs);
        _sortedList = new(pairs.ToDictionary());
        _windows = [.. Enumerable.Range(0, BenchmarkData.SlowProbes).Select(_ => Window(random, N, Math.Max(1, N / 10)))];
        _threshold = 1_000 - (long)Math.Round(MatchPercent * 10);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "AggregatingSortedDictionary.EnumerateAtLeastBetween")]
    [BenchmarkCategory("EnumerateMatches")]
    public long EnumerateAtLeast()
    {
        long total = 0;
        foreach (var (low, high) in _windows)
        {
            foreach (var entry in _aggregating.EnumerateAtLeastBetween(_threshold, low, high))
            {
                total += entry.Value + 1;
            }
        }

        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "AggregatingSortedDictionary.EnumerateBetween + test")]
    [BenchmarkCategory("EnumerateMatches")]
    public long EnumerateBetweenAndTest()
    {
        long total = 0;
        foreach (var (low, high) in _windows)
        {
            foreach (var entry in _aggregating.EnumerateBetween(low, high))
            {
                if (entry.Value >= _threshold)
                {
                    total += entry.Value + 1;
                }
            }
        }

        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "SortedList binary search + loop + test")]
    [BenchmarkCategory("EnumerateMatches")]
    public long SortedListScan()
    {
        long total = 0;
        IList<int> keys = _sortedList.Keys;
        IList<long> values = _sortedList.Values;
        foreach (var (low, high) in _windows)
        {
            for (int i = BenchmarkData.LowerBound(keys, low); i < keys.Count && keys[i] <= high; i++)
            {
                if (values[i] >= _threshold)
                {
                    total += values[i] + 1;
                }
            }
        }

        return total;
    }
}
