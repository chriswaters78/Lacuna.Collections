using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>
/// Shared data for the multimap benchmarks: <see cref="N"/> pairs spread over N / <see cref="ValuesPerKey"/>
/// distinct even keys, in random order, plus key probes (half hit, half miss).
/// </summary>
/// <remarks>
/// Three contenders:
/// <list type="bullet">
/// <item><see cref="SortedMultiMap{TKey, TValue}"/>: a skip list of distinct keys, each holding a value array.</item>
/// <item>Flat skip list: <see cref="IndexableSkipList{T}"/> of pairs ordered by key only, the other layout considered.</item>
/// <item><see cref="SortedDictionary{TKey, TValue}"/> of <see cref="List{T}"/>: what you would write with the BCL, and the baseline.</item>
/// </list>
/// </remarks>
public abstract class SortedMultiMapBenchmarkBase
{
    [Params(100_000)]
    public int N { get; set; }

    [Params(1, 16)]
    public int ValuesPerKey { get; set; }

    protected KeyValuePair<int, int>[] Pairs = [];
    protected int[] ProbeKeys = [];
    protected KeyValuePair<int, int>[] ProbePairs = [];

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        int keys = N / ValuesPerKey;
        Pairs = Enumerable.Range(0, N).Select(i => KeyValuePair.Create(2 * (i % keys), i)).ToArray();
        random.Shuffle(Pairs);
        ProbeKeys = BenchmarkData.RandomInts(random, BenchmarkData.Probes, 2 * keys);
        ProbePairs = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N).Select(i => Pairs[i]).ToArray();
    }

    protected SortedMultiMap<int, int> BuildMultiMap()
    {
        var map = new SortedMultiMap<int, int>();
        foreach (KeyValuePair<int, int> pair in Pairs) map.Add(pair.Key, pair.Value);
        return map;
    }

    protected IndexableSkipList<KeyValuePair<int, int>> BuildFlat()
    {
        var list = new IndexableSkipList<KeyValuePair<int, int>>(ByKey.Instance);
        foreach (KeyValuePair<int, int> pair in Pairs) list.Add(pair);
        return list;
    }

    protected SortedDictionary<int, List<int>> BuildDictionary()
    {
        var dictionary = new SortedDictionary<int, List<int>>();
        foreach (KeyValuePair<int, int> pair in Pairs) AddToDictionary(dictionary, pair.Key, pair.Value);
        return dictionary;
    }

    protected static void AddToDictionary(SortedDictionary<int, List<int>> dictionary, int key, int value)
    {
        if (!dictionary.TryGetValue(key, out List<int>? list))
        {
            dictionary.Add(key, list = []);
        }

        list.Add(value);
    }

    protected static KeyValuePair<int, int> Probe(int key) => new(key, 0);

    /// <summary>Orders pairs by key only, so equal keys keep insertion order in the flat skip list.</summary>
    protected sealed class ByKey : IComparer<KeyValuePair<int, int>>
    {
        public static readonly ByKey Instance = new();

        public int Compare(KeyValuePair<int, int> x, KeyValuePair<int, int> y) => x.Key.CompareTo(y.Key);
    }
}

/// <summary>Adding N pairs one at a time. Allocated bytes approximate each layout's memory use.</summary>
public class SortedMultiMapAddBenchmarks : SortedMultiMapBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "Add: SortedMultiMap")]
    public SortedMultiMap<int, int> MultiMap() => BuildMultiMap();

    [Benchmark(Description = "Add: flat IndexableSkipList<pair>")]
    public IndexableSkipList<KeyValuePair<int, int>> Flat() => BuildFlat();

    [Benchmark(Baseline = true, Description = "Add: SortedDictionary<K, List<V>>")]
    public SortedDictionary<int, List<int>> Dictionary() => BuildDictionary();
}

/// <summary>Single-key queries and updates on a map of N pairs; times are per operation.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class SortedMultiMapQueryBenchmarks : SortedMultiMapBenchmarkBase
{
    private SortedMultiMap<int, int> _map = null!;
    private IndexableSkipList<KeyValuePair<int, int>> _flat = null!;
    private SortedDictionary<int, List<int>> _dictionary = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _map = BuildMultiMap();
        _flat = BuildFlat();
        _dictionary = BuildDictionary();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "ContainsKey: SortedMultiMap")]
    [BenchmarkCategory("ContainsKey")]
    public int ContainsKeyMultiMap()
    {
        int hits = 0;
        foreach (int key in ProbeKeys) if (_map.ContainsKey(key)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "ContainsKey: flat")]
    [BenchmarkCategory("ContainsKey")]
    public int ContainsKeyFlat()
    {
        int hits = 0;
        foreach (int key in ProbeKeys) if (_flat.Contains(Probe(key))) hits++;
        return hits;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "ContainsKey: SortedDictionary")]
    [BenchmarkCategory("ContainsKey")]
    public int ContainsKeyDictionary()
    {
        int hits = 0;
        foreach (int key in ProbeKeys) if (_dictionary.ContainsKey(key)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum a key's values: SortedMultiMap")]
    [BenchmarkCategory("GetValues")]
    public long GetValuesMultiMap()
    {
        long sum = 0;
        foreach (int key in ProbeKeys)
        {
            foreach (int value in _map[key]) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum a key's values: flat")]
    [BenchmarkCategory("GetValues")]
    public long GetValuesFlat()
    {
        long sum = 0;
        foreach (int key in ProbeKeys)
        {
            foreach (KeyValuePair<int, int> pair in _flat.EnumerateBetween(Probe(key), Probe(key))) sum += pair.Value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum a key's values: SortedDictionary")]
    [BenchmarkCategory("GetValues")]
    public long GetValuesDictionary()
    {
        long sum = 0;
        foreach (int key in ProbeKeys)
        {
            if (_dictionary.TryGetValue(key, out List<int>? list))
            {
                foreach (int value in list) sum += value;
            }
        }

        return sum;
    }

    // Churn: remove an existing pair and add it back (it moves to the end of its key's values).
    // The map stays the same size, so every iteration measures the same workload.

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Remove + re-add a pair: SortedMultiMap")]
    [BenchmarkCategory("Churn")]
    public void ChurnMultiMap()
    {
        foreach (KeyValuePair<int, int> pair in ProbePairs)
        {
            _map.Remove(pair.Key, pair.Value);
            _map.Add(pair.Key, pair.Value);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Remove + re-add a pair: flat")]
    [BenchmarkCategory("Churn")]
    public void ChurnFlat()
    {
        foreach (KeyValuePair<int, int> pair in ProbePairs)
        {
            // Find the pair within its key's run, then remove it by index.
            int index = _flat.LowerBound(pair);
            foreach (KeyValuePair<int, int> candidate in _flat.EnumerateRange(index, _flat.Count - index))
            {
                if (candidate.Value == pair.Value) break;
                index++;
            }

            _flat.RemoveAt(index);
            _flat.Add(pair);
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Remove + re-add a pair: SortedDictionary")]
    [BenchmarkCategory("Churn")]
    public void ChurnDictionary()
    {
        foreach (KeyValuePair<int, int> pair in ProbePairs)
        {
            List<int> list = _dictionary[pair.Key];
            list.Remove(pair.Value);
            if (list.Count == 0) _dictionary.Remove(pair.Key);
            AddToDictionary(_dictionary, pair.Key, pair.Value);
        }
    }

    // SortedDictionary has no rank (it would be an O(n) scan), so the flat skip list is the only alternative.

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Pair rank (LowerBound): SortedMultiMap")]
    [BenchmarkCategory("Rank")]
    public long RankMultiMap()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) sum += _map.LowerBound(key);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Pair rank (LowerBound): flat")]
    [BenchmarkCategory("Rank")]
    public long RankFlat()
    {
        long sum = 0;
        foreach (int key in ProbeKeys) sum += _flat.LowerBound(Probe(key));
        return sum;
    }
}

/// <summary>Removing a whole key and adding its values back; times are per key.</summary>
public class SortedMultiMapRemoveKeyBenchmarks : SortedMultiMapBenchmarkBase
{
    private SortedMultiMap<int, int> _map = null!;
    private IndexableSkipList<KeyValuePair<int, int>> _flat = null!;
    private SortedDictionary<int, List<int>> _dictionary = null!;
    private int[][] _valuesOfProbe = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _map = BuildMultiMap();
        _flat = BuildFlat();
        _dictionary = BuildDictionary();
        _valuesOfProbe = ProbePairs.Select(p => _map[p.Key].ToArray()).ToArray();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Remove(key) + AddRange: SortedMultiMap")]
    public void MultiMap()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int key = ProbePairs[i].Key;
            _map.Remove(key);
            _map.AddRange(key, _valuesOfProbe[i]);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RemoveRange + Add each: flat")]
    public void Flat()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int key = ProbePairs[i].Key;
            _flat.RemoveRange(_flat.LowerBound(Probe(key)), _flat.CountOf(Probe(key)));
            foreach (int value in _valuesOfProbe[i]) _flat.Add(new KeyValuePair<int, int>(key, value));
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Remove + new List: SortedDictionary")]
    public void Dictionary()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            int key = ProbePairs[i].Key;
            _dictionary.Remove(key);
            _dictionary.Add(key, [.. _valuesOfProbe[i]]);
        }
    }
}

/// <summary>Iterating every pair in order.</summary>
public class SortedMultiMapEnumerationBenchmarks : SortedMultiMapBenchmarkBase
{
    private SortedMultiMap<int, int> _map = null!;
    private IndexableSkipList<KeyValuePair<int, int>> _flat = null!;
    private SortedDictionary<int, List<int>> _dictionary = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _map = BuildMultiMap();
        _flat = BuildFlat();
        _dictionary = BuildDictionary();
    }

    [Benchmark(Description = "foreach pair: SortedMultiMap")]
    public long MultiMap()
    {
        long sum = 0;
        foreach (KeyValuePair<int, int> pair in _map) sum += pair.Value;
        return sum;
    }

    [Benchmark(Description = "foreach pair: flat")]
    public long Flat()
    {
        long sum = 0;
        foreach (KeyValuePair<int, int> pair in _flat) sum += pair.Value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "foreach pair: SortedDictionary")]
    public long Dictionary()
    {
        long sum = 0;
        foreach (KeyValuePair<int, List<int>> entry in _dictionary)
        {
            foreach (int value in entry.Value) sum += value;
        }

        return sum;
    }
}
