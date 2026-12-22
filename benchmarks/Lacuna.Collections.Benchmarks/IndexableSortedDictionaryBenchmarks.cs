using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// IndexableSortedDictionary<int, int> against SortedDictionary<int, int> (the baseline) and SortedList<int, int>.
// Where a BCL type has no direct operation, it uses the usual workaround. Workarounds that are O(n) per query
// average over BenchmarkData.SlowProbes probes instead of BenchmarkData.Probes; times are per query either way.

/// <summary>Shared data: N distinct even keys in random order (value = key), and the three dictionaries built from them.</summary>
public abstract class IndexableSortedDictionaryBenchmarkBase : SortedKeysBenchmarkBase
{
    protected IndexableSortedDictionary<int, int> Indexable = null!;
    protected SortedDictionary<int, int> SortedDictionary = null!;
    protected SortedList<int, int> SortedList = null!;

    protected void CreateCollections()
    {
        CreateKeys();
        var pairs = Keys.ToDictionary(k => k, k => k);
        Indexable = new IndexableSortedDictionary<int, int>(pairs);
        SortedDictionary = new SortedDictionary<int, int>(pairs);
        SortedList = new SortedList<int, int>(pairs);
    }
}

/// <summary>Adding N keys in random order, one at a time.</summary>
public class IndexableSortedDictionaryAddBenchmarks : SortedKeysBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateKeys();

    [Benchmark(Description = "Add: IndexableSortedDictionary")]
    public IndexableSortedDictionary<int, int> Indexable()
    {
        var map = new IndexableSortedDictionary<int, int>();
        foreach (int key in Keys) map.Add(key, key);
        return map;
    }

    [Benchmark(Baseline = true, Description = "Add: SortedDictionary")]
    public SortedDictionary<int, int> SortedDictionary()
    {
        var map = new SortedDictionary<int, int>();
        foreach (int key in Keys) map.Add(key, key);
        return map;
    }

    [Benchmark(Description = "Add: SortedList")]
    public SortedList<int, int> SortedList()
    {
        var map = new SortedList<int, int>();
        foreach (int key in Keys) map.Add(key, key);
        return map;
    }
}

/// <summary>
/// Add-or-update, the word-count pattern: 4N increments over N distinct keys. The indexable dictionary does it with
/// one search per increment; the BCL types need <c>TryGetValue</c> and then the indexer.
/// </summary>
public class IndexableSortedDictionaryUpsertBenchmarks : SortedKeysBenchmarkBase
{
    private int[] _stream = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateKeys();
        _stream = [.. Keys, .. Keys, .. Keys, .. Keys];
        BenchmarkData.NewRandom().Shuffle(_stream);
    }

    [Benchmark(Description = "Upsert: IndexableSortedDictionary ref")]
    public IndexableSortedDictionary<int, int> Indexable()
    {
        var counts = new IndexableSortedDictionary<int, int>();
        foreach (int key in _stream) IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(counts, key, out _)++;
        return counts;
    }

    [Benchmark(Baseline = true, Description = "Upsert: SortedDictionary TryGetValue + set")]
    public SortedDictionary<int, int> SortedDictionary()
    {
        var counts = new SortedDictionary<int, int>();
        foreach (int key in _stream)
        {
            counts.TryGetValue(key, out int count);
            counts[key] = count + 1;
        }

        return counts;
    }

    [Benchmark(Description = "Upsert: SortedList TryGetValue + set")]
    public SortedList<int, int> SortedList()
    {
        var counts = new SortedList<int, int>();
        foreach (int key in _stream)
        {
            counts.TryGetValue(key, out int count);
            counts[key] = count + 1;
        }

        return counts;
    }
}

/// <summary>Single-key queries on a dictionary of N entries; times are per query.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class IndexableSortedDictionaryQueryBenchmarks : IndexableSortedDictionaryBenchmarkBase
{
    private SortedSet<int> _keySet = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateCollections();
        _keySet = new SortedSet<int>(Keys);
    }

    // ---- TryGetValue ----

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "TryGetValue: IndexableSortedDictionary")]
    [BenchmarkCategory("Lookup")]
    public long LookupIndexable()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) if (Indexable.TryGetValue(key, out int value)) sum += value;
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "TryGetValue: SortedDictionary")]
    [BenchmarkCategory("Lookup")]
    public long LookupSortedDictionary()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) if (SortedDictionary.TryGetValue(key, out int value)) sum += value;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "TryGetValue: SortedList")]
    [BenchmarkCategory("Lookup")]
    public long LookupSortedList()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) if (SortedList.TryGetValue(key, out int value)) sum += value;
        return sum;
    }

    // ---- Floor (largest key ≤ x) ----

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Floor: IndexableSortedDictionary.TryGetFloor")]
    [BenchmarkCategory("Floor")]
    public long FloorIndexable()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) if (Indexable.TryGetFloor(key, out var entry)) sum += entry.Value;
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Floor: SortedDictionary linear scan")]
    [BenchmarkCategory("Floor")]
    public long FloorSortedDictionary()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++)
        {
            int key = ProbeKeys[p];
            int found = -1;
            foreach (var entry in SortedDictionary)
            {
                if (entry.Key > key) break;
                found = entry.Value;
            }

            sum += found;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Floor: SortedDictionary + SortedSet<TKey>.GetViewBetween.Max")]
    [BenchmarkCategory("Floor")]
    public long FloorSortedDictionaryWithKeySet()
    {
        long sum = 0;
        foreach (int key in ProbeKeys)
        {
            var view = _keySet.GetViewBetween(int.MinValue, key);
            if (view.Count > 0) sum += SortedDictionary[view.Max];
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Floor: SortedList hand-written binary search")]
    [BenchmarkCategory("Floor")]
    public long FloorSortedList()
    {
        long sum = 0;
        IList<int> keys = SortedList.Keys;
        IList<int> values = SortedList.Values;
        foreach (int key in ProbeKeys)
        {
            int index = BenchmarkData.LowerBound(keys, key + 1) - 1;
            if (index >= 0) sum += values[index];
        }

        return sum;
    }

    // ---- Rank (number of keys < x) ----

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Rank: IndexableSortedDictionary.LowerBound")]
    [BenchmarkCategory("Rank")]
    public long RankIndexable()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) sum += Indexable.LowerBound(key);
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Rank: SortedDictionary linear count")]
    [BenchmarkCategory("Rank")]
    public long RankSortedDictionary()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++)
        {
            int key = ProbeKeys[p];
            foreach (int k in SortedDictionary.Keys)
            {
                if (k >= key) break;
                sum++;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Rank: SortedList hand-written binary search")]
    [BenchmarkCategory("Rank")]
    public long RankSortedList()
    {
        long sum = 0;
        IList<int> keys = SortedList.Keys;
        foreach (int key in ProbeKeys) sum += BenchmarkData.LowerBound(keys, key);
        return sum;
    }

    // ---- Select (key at index) ----

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Select: IndexableSortedDictionary.GetKeyAtIndex")]
    [BenchmarkCategory("Select")]
    public long SelectIndexable()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes) sum += Indexable.GetKeyAtIndex(index);
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Select: SortedDictionary.Keys.ElementAt")]
    [BenchmarkCategory("Select")]
    public long SelectSortedDictionary()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++) sum += SortedDictionary.Keys.ElementAt(ProbeIndexes[p]);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Select: SortedList.GetKeyAtIndex")]
    [BenchmarkCategory("Select")]
    public long SelectSortedList()
    {
        long sum = 0;
        foreach (int index in ProbeIndexes) sum += SortedList.GetKeyAtIndex(index);
        return sum;
    }
}

/// <summary>Range queries: sum the values whose keys fall in [x, x + 200], about 100 entries. Times are per query.</summary>
public class IndexableSortedDictionaryRangeBenchmarks : IndexableSortedDictionaryBenchmarkBase
{
    private const int Width = 200;
    private const int RangeProbes = 200;

    private SortedSet<KeyValuePair<int, int>> _pairSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateCollections();
        _pairSet = new SortedSet<KeyValuePair<int, int>>(
            SortedDictionary,
            Comparer<KeyValuePair<int, int>>.Create((a, b) => a.Key.CompareTo(b.Key)));
    }

    [Benchmark(OperationsPerInvoke = RangeProbes, Description = "Range: IndexableSortedDictionary.EnumerateBetween")]
    public long Indexable_()
    {
        long sum = 0;
        for (int p = 0; p < RangeProbes; p++)
        {
            int low = ProbeKeys[p];
            foreach (var entry in Indexable.EnumerateBetween(low, low + Width)) sum += entry.Value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Range: SortedDictionary scan from start")]
    public long SortedDictionary_()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++)
        {
            int low = ProbeKeys[p];
            foreach (var entry in SortedDictionary)
            {
                if (entry.Key > low + Width) break;
                if (entry.Key >= low) sum += entry.Value;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = RangeProbes, Description = "Range: SortedSet<KeyValuePair>.GetViewBetween")]
    public long SortedSetView()
    {
        long sum = 0;
        for (int p = 0; p < RangeProbes; p++)
        {
            int low = ProbeKeys[p];
            foreach (var entry in _pairSet.GetViewBetween(new(low, 0), new(low + Width, 0))) sum += entry.Value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = RangeProbes, Description = "Range: SortedList binary search + index")]
    public long SortedList_()
    {
        long sum = 0;
        IList<int> keys = SortedList.Keys;
        IList<int> values = SortedList.Values;
        for (int p = 0; p < RangeProbes; p++)
        {
            int low = ProbeKeys[p];
            for (int i = BenchmarkData.LowerBound(keys, low); i < keys.Count && keys[i] <= low + Width; i++) sum += values[i];
        }

        return sum;
    }
}

/// <summary>
/// The dictionary as an ordered work queue: per step, take and remove the entry with the smallest key, then add one
/// with a key larger than any present, so the size stays at N. Times are per step.
/// </summary>
public class IndexableSortedDictionaryPopMinBenchmarks : IndexableSortedDictionaryBenchmarkBase
{
    private const int Steps = 1_000;

    private int _indexableNext;
    private int _sortedDictionaryNext;
    private int _sortedListNext;

    [GlobalSetup]
    public void Setup()
    {
        CreateCollections();
        _indexableNext = _sortedDictionaryNext = _sortedListNext = 2 * N;
    }

    [Benchmark(OperationsPerInvoke = Steps, Description = "Pop min + add: IndexableSortedDictionary.TryRemoveMin")]
    public long Indexable_()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _indexableNext += 2)
        {
            Indexable.TryRemoveMin(out var entry);
            sum += entry.Value;
            Indexable.Add(_indexableNext, _indexableNext);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Steps, Description = "Pop min + add: SortedDictionary First() + Remove")]
    public long SortedDictionary_()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _sortedDictionaryNext += 2)
        {
            var entry = SortedDictionary.First();
            SortedDictionary.Remove(entry.Key);
            sum += entry.Value;
            SortedDictionary.Add(_sortedDictionaryNext, _sortedDictionaryNext);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Steps, Description = "Pop min + add: SortedList RemoveAt(0)")]
    public long SortedList_()
    {
        long sum = 0;
        for (int s = 0; s < Steps; s++, _sortedListNext += 2)
        {
            sum += SortedList.GetValueAtIndex(0);
            SortedList.RemoveAt(0);
            SortedList.Add(_sortedListNext, _sortedListNext);
        }

        return sum;
    }
}

/// <summary>Iterating every entry in key order.</summary>
public class IndexableSortedDictionaryEnumerationBenchmarks : IndexableSortedDictionaryBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateCollections();

    [Benchmark(Description = "foreach: IndexableSortedDictionary")]
    public long Indexable_()
    {
        long sum = 0;
        foreach (var entry in Indexable) sum += entry.Value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "foreach: SortedDictionary")]
    public long SortedDictionary_()
    {
        long sum = 0;
        foreach (var entry in SortedDictionary) sum += entry.Value;
        return sum;
    }

    [Benchmark(Description = "foreach: SortedList")]
    public long SortedList_()
    {
        long sum = 0;
        foreach (var entry in SortedList) sum += entry.Value;
        return sum;
    }
}
