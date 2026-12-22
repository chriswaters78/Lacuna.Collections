using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// RadixTree<int> against Dictionary<string, int> (the baseline for exact lookups and building), a sorted string[]
// searched by hand (the baseline for prefix queries), SortedSet<string> views and SortedDictionary<string, int>.
// All string comparisons are ordinal.

/// <summary>
/// Shared data for the radix tree benchmarks: N distinct words built from a small set of syllables, so that they
/// share prefixes the way natural vocabularies and identifiers do, plus probes.
/// </summary>
public abstract class RadixTreeBenchmarkBase
{
    protected const int Probes = BenchmarkData.Probes;

    private static readonly string[] Syllables =
        ["ka", "ri", "mo", "to", "na", "shi", "ru", "te", "ra", "ko", "su", "mi", "ne", "ha", "lo", "ve", "an", "or", "el", "us"];

    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected string[] Keys = [];
    protected string[] SortedKeys = [];
    protected int[] SortedValues = [];
    protected string[] HitProbes = [];
    protected string[] MissProbes = [];
    protected string[] PrefixProbes = [];
    protected string[] TextProbes = [];

    protected RadixTree<int> Tree = null!;
    protected Dictionary<string, int> Dictionary = null!;
    protected SortedDictionary<string, int> SortedDictionary = null!;
    protected SortedSet<string> SortedSet = null!;

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (keys.Count < N)
        {
            int syllables = random.Next(2, 7);
            var word = new System.Text.StringBuilder();
            for (int s = 0; s < syllables; s++)
            {
                word.Append(Syllables[random.Next(Syllables.Length)]);
            }

            keys.Add(word.ToString());
        }

        Keys = [.. keys];
        random.Shuffle(Keys);
        SortedKeys = [.. Keys.Order(StringComparer.Ordinal)];

        HitProbes = Enumerable.Range(0, Probes).Select(_ => new string(Keys[random.Next(N)])).ToArray();
        MissProbes = HitProbes.Select(k => k + "x").ToArray();
        PrefixProbes = HitProbes.Select(k => k[..Math.Min(k.Length, 4)]).ToArray();
        TextProbes = HitProbes.Select(k => k + "kamoto").ToArray();

        Tree = new RadixTree<int>();
        Dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
        SortedDictionary = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Keys.Length; i++)
        {
            Tree.Add(Keys[i], i);
            Dictionary.Add(Keys[i], i);
            SortedDictionary.Add(Keys[i], i);
        }

        SortedSet = new SortedSet<string>(Keys, StringComparer.Ordinal);
        SortedValues = SortedKeys.Select(k => Dictionary[k]).ToArray();
    }

}

/// <summary>Adding N words one at a time.</summary>
public class RadixTreeAddBenchmarks : RadixTreeBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "RadixTree.Add")]
    public RadixTree<int> Radix()
    {
        var tree = new RadixTree<int>();
        for (int i = 0; i < Keys.Length; i++) tree.Add(Keys[i], i);
        return tree;
    }

    [Benchmark(Baseline = true, Description = "Dictionary.Add")]
    public Dictionary<string, int> Hash()
    {
        var dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Keys.Length; i++) dictionary.Add(Keys[i], i);
        return dictionary;
    }

    [Benchmark(Description = "SortedDictionary.Add")]
    public SortedDictionary<string, int> Sorted()
    {
        var dictionary = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Keys.Length; i++) dictionary.Add(Keys[i], i);
        return dictionary;
    }
}

/// <summary>Exact lookups, half hits and half misses (per lookup).</summary>
public class RadixTreeLookupBenchmarks : RadixTreeBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(OperationsPerInvoke = 2 * Probes, Description = "RadixTree.TryGetValue")]
    public int Radix()
    {
        int sum = 0;
        foreach (string key in HitProbes) if (Tree.TryGetValue(key, out int v)) sum += v;
        foreach (string key in MissProbes) if (Tree.TryGetValue(key, out int v)) sum += v;
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = 2 * Probes, Description = "Dictionary.TryGetValue")]
    public int Hash()
    {
        int sum = 0;
        foreach (string key in HitProbes) if (Dictionary.TryGetValue(key, out int v)) sum += v;
        foreach (string key in MissProbes) if (Dictionary.TryGetValue(key, out int v)) sum += v;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = 2 * Probes, Description = "SortedDictionary.TryGetValue")]
    public int Sorted()
    {
        int sum = 0;
        foreach (string key in HitProbes) if (SortedDictionary.TryGetValue(key, out int v)) sum += v;
        foreach (string key in MissProbes) if (SortedDictionary.TryGetValue(key, out int v)) sum += v;
        return sum;
    }
}

/// <summary>Counting the keys that start with a 4-character prefix (per query).</summary>
public class RadixTreePrefixCountBenchmarks : RadixTreeBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(OperationsPerInvoke = Probes, Description = "RadixTree.CountPrefix")]
    public int Radix()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes) sum += Tree.CountPrefix(prefix);
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Sorted array, two binary searches")]
    public int SortedArray()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes)
        {
            int first = BenchmarkData.LowerBound(SortedKeys, prefix);
            int end = first;
            int low = first, high = SortedKeys.Length;
            while (low < high)
            {
                int mid = (low + high) >>> 1;
                if (SortedKeys[mid].StartsWith(prefix, StringComparison.Ordinal)) low = mid + 1; else high = mid;
            }

            end = low;
            sum += end - first;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "SortedSet.GetViewBetween().Count")]
    public int SortedSetView()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes) sum += SortedSet.GetViewBetween(prefix, prefix + '\uffff').Count;
        return sum;
    }
}

/// <summary>Reading the first 10 keys, in order, that start with a 4-character prefix (per query).</summary>
public class RadixTreePrefixEnumerateBenchmarks : RadixTreeBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(OperationsPerInvoke = Probes, Description = "RadixTree.EnumeratePrefix, first 10")]
    public int Radix()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes)
        {
            int taken = 0;
            foreach (KeyValuePair<string, int> pair in Tree.EnumeratePrefix(prefix))
            {
                sum += pair.Value;
                if (++taken == 10) break;
            }
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Sorted array, binary search then scan")]
    public int SortedArray()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes)
        {
            int i = BenchmarkData.LowerBound(SortedKeys, prefix);
            for (int taken = 0; taken < 10 && i < SortedKeys.Length && SortedKeys[i].StartsWith(prefix, StringComparison.Ordinal); taken++, i++)
            {
                sum += SortedValues[i];
            }
        }

        return sum;
    }

    // A SortedSet holds no values, so this sums key lengths instead.
    [Benchmark(OperationsPerInvoke = Probes, Description = "SortedSet.GetViewBetween, first 10")]
    public int SortedSetView()
    {
        int sum = 0;
        foreach (string prefix in PrefixProbes)
        {
            int taken = 0;
            foreach (string key in SortedSet.GetViewBetween(prefix, prefix + '\uffff'))
            {
                sum += key.Length;
                if (++taken == 10) break;
            }
        }

        return sum;
    }
}

/// <summary>Finding the longest key that a text starts with (per query).</summary>
public class RadixTreeLongestPrefixBenchmarks : RadixTreeBenchmarkBase
{
    private Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _lookup;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _lookup = Dictionary.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "RadixTree.TryGetLongestPrefix")]
    public int Radix()
    {
        int sum = 0;
        foreach (string text in TextProbes) if (Tree.TryGetLongestPrefix(text, out string? key, out _)) sum += key.Length;
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Dictionary span lookup of every prefix, longest first")]
    public int Hash()
    {
        int sum = 0;
        foreach (string text in TextProbes)
        {
            for (int length = text.Length; length >= 0; length--)
            {
                if (_lookup.ContainsKey(text.AsSpan(0, length)))
                {
                    sum += length;
                    break;
                }
            }
        }

        return sum;
    }
}

/// <summary>Finding every key within edit distance 1 or 2 of a misspelled word (per query).</summary>
public class RadixTreeEditDistanceBenchmarks : RadixTreeBenchmarkBase
{
    private const int FuzzyProbes = 100;
    private string[] _typos = [];

    [Params(1, 2)]
    public int Distance { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        var random = new Random(7);
        _typos = HitProbes.Take(FuzzyProbes).Select(k =>
        {
            char[] chars = k.ToCharArray();
            chars[random.Next(chars.Length)] = 'z';
            return new string(chars);
        }).ToArray();
    }

    [Benchmark(OperationsPerInvoke = FuzzyProbes, Description = "RadixTree.FindWithinEditDistance")]
    public int Radix()
    {
        int sum = 0;
        foreach (string typo in _typos) sum += Tree.FindWithinEditDistance(typo, Distance).Count;
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = FuzzyProbes, Description = "Brute force: Levenshtein against every key")]
    public int BruteForce()
    {
        int sum = 0;
        var previous = new int[64];
        var current = new int[64];
        foreach (string typo in _typos)
        {
            foreach (string key in Keys)
            {
                if (Math.Abs(key.Length - typo.Length) > Distance) continue;   // cheap length filter
                if (BoundedLevenshtein(key, typo, Distance, previous, current) <= Distance) sum++;
            }
        }

        return sum;
    }

    private static int BoundedLevenshtein(string a, string b, int max, int[] previous, int[] current)
    {
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            int best = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                current[j] = v;
                if (v < best) best = v;
            }

            if (best > max) return best;   // early exit: the row can only grow
            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
