using System.Numerics;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// DisjointSet<long> and BacktrackingDisjointSet<long> against what you would write without them: a Dictionary that
// numbers the elements, plus lists of ints for parent and rank (HandWrittenUnionFind below), which is the
// baseline. The plain union-find workloads also show an int[] union-find over the indexes 0 to N - 1. That one
// skips the hashing entirely, so it only applies when your elements already are dense integers. Every method
// builds its structure from empty with no capacity given, so adding the N elements, and growing, is part of
// every time.

/// <summary>Shared data: N distinct random longs, and random picks from them (as keys and as indexes).</summary>
public abstract class DisjointSetBenchmarkBase
{
    /// <summary>Unions (and finds) per checkpoint in the search workload.</summary>
    protected const int RoundSize = 16;

    [Params(10_000, 1_000_000)]
    public int N { get; set; }

    protected long[] Keys = [];
    protected long[] Lookups = [];
    protected long[] UnionA = [];
    protected long[] UnionB = [];
    protected int[] LookupIndexes = [];
    protected int[] UnionAIndexes = [];
    protected int[] UnionBIndexes = [];

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        var seen = new HashSet<long>(N);
        Keys = new long[N];
        for (int i = 0; i < N; i++)
        {
            long key;
            do
            {
                key = random.NextInt64(long.MinValue, long.MaxValue);
            }
            while (!seen.Add(key));
            Keys[i] = key;
        }

        LookupIndexes = BenchmarkData.RandomInts(random, N, N);
        UnionAIndexes = BenchmarkData.RandomInts(random, N, N);
        UnionBIndexes = BenchmarkData.RandomInts(random, N, N);
        Lookups = LookupIndexes.Select(i => Keys[i]).ToArray();
        UnionA = UnionAIndexes.Select(i => Keys[i]).ToArray();
        UnionB = UnionBIndexes.Select(i => Keys[i]).ToArray();
    }

    /// <summary>The size of the tall tree: the largest power of two ≤ N.</summary>
    protected int TallTreeSize => 1 << BitOperations.Log2((uint)N);

    /// <summary>
    /// Like a backtracking search: N/2 unions build a base state, then rounds of checkpoint, 16 unions and 16 finds,
    /// and rollback, for N unions and N finds in all.
    /// </summary>
    protected long SearchRounds(BacktrackingDisjointSet<long> set)
    {
        for (int i = 0; i < N / 2; i++) set.Union(UnionA[i], UnionB[i]);

        long sum = 0;
        for (int start = 0; start + RoundSize <= N; start += RoundSize)
        {
            int checkpoint = set.Checkpoint();
            for (int i = start; i < start + RoundSize; i++)
            {
                set.Union(UnionA[i], UnionB[i]);
                sum += set.Find(Lookups[i]);
            }

            set.RollbackTo(checkpoint);
        }

        return sum;
    }
}

/// <summary>Plain union-find: N additions, N random unions, then N finds. No undo.</summary>
public class DisjointSetUnionFindBenchmarks : DisjointSetBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "DisjointSet")]
    public long Plain()
    {
        var set = new DisjointSet<long>();
        foreach (long key in Keys) set.Add(key);
        for (int i = 0; i < N; i++) set.Union(UnionA[i], UnionB[i]);
        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    [Benchmark(Description = "BacktrackingDisjointSet")]
    public long Backtracking()
    {
        var set = new BacktrackingDisjointSet<long>();
        foreach (long key in Keys) set.Add(key);
        for (int i = 0; i < N; i++) set.Union(UnionA[i], UnionB[i]);
        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    [Benchmark(Baseline = true, Description = "Hand-written union-find (path halving)")]
    public long HandWritten()
    {
        var set = new HandWrittenUnionFind(pathHalving: true);
        foreach (long key in Keys) set.Add(key);
        for (int i = 0; i < N; i++) set.Union(UnionA[i], UnionB[i]);
        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    [Benchmark(Description = "int[] union-find over indexes 0..N-1")]
    public long DenseArray()
    {
        var set = new DenseUnionFind(N);
        for (int i = 0; i < N; i++) set.Union(UnionAIndexes[i], UnionBIndexes[i]);
        long sum = 0;
        foreach (int index in LookupIndexes) sum += Keys[set.Find(index)];
        return sum;
    }
}

/// <summary>
/// The tallest tree union by rank or size allows (equal-size merges of 1, 2, 4, … elements, depth log2 N), then N
/// finds. This is the worst case for finds; path compression flattens the tree as they go.
/// </summary>
public class DisjointSetTallTreeBenchmarks : DisjointSetBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "DisjointSet")]
    public long Plain()
    {
        var set = new DisjointSet<long>();
        foreach (long key in Keys) set.Add(key);
        for (int width = 1; width < TallTreeSize; width *= 2)
        {
            for (int i = 0; i < TallTreeSize; i += 2 * width) set.Union(Keys[i], Keys[i + width]);
        }

        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    [Benchmark(Description = "BacktrackingDisjointSet")]
    public long Backtracking()
    {
        var set = new BacktrackingDisjointSet<long>();
        foreach (long key in Keys) set.Add(key);
        for (int width = 1; width < TallTreeSize; width *= 2)
        {
            for (int i = 0; i < TallTreeSize; i += 2 * width) set.Union(Keys[i], Keys[i + width]);
        }

        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    [Benchmark(Baseline = true, Description = "Hand-written union-find (path halving)")]
    public long HandWritten()
    {
        var set = new HandWrittenUnionFind(pathHalving: true);
        foreach (long key in Keys) set.Add(key);
        for (int width = 1; width < TallTreeSize; width *= 2)
        {
            for (int i = 0; i < TallTreeSize; i += 2 * width) set.Union(Keys[i], Keys[i + width]);
        }

        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }
}

/// <summary>
/// Like a backtracking search: N/2 unions build a base state, then rounds of checkpoint, 16 unions and 16 finds,
/// and rollback, for N unions and N finds in all.
/// </summary>
public class BacktrackingDisjointSetUndoBenchmarks : DisjointSetBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "BacktrackingDisjointSet")]
    public long DisjointSet()
    {
        var set = new BacktrackingDisjointSet<long>();
        foreach (long key in Keys) set.Add(key);
        return SearchRounds(set);
    }

    [Benchmark(Baseline = true, Description = "Hand-written union-find with an undo log")]
    public long HandWritten()
    {
        var set = new HandWrittenUnionFind(pathHalving: false);
        foreach (long key in Keys) set.Add(key);
        for (int i = 0; i < N / 2; i++) set.Union(UnionA[i], UnionB[i]);

        long sum = 0;
        for (int start = 0; start + RoundSize <= N; start += RoundSize)
        {
            int checkpoint = set.Checkpoint();
            for (int i = start; i < start + RoundSize; i++)
            {
                set.Union(UnionA[i], UnionB[i]);
                sum += set.Find(Lookups[i]);
            }

            set.RollbackTo(checkpoint);
        }

        return sum;
    }
}

/// <summary>The four path modes on workloads with unions and undos (the structure against itself, so no baseline).</summary>
public class BacktrackingDisjointSetPathModeBenchmarks : DisjointSetBenchmarkBase
{
    private const int FindsPerUndo = 256;

    [Params(DisjointSetPathMode.None, DisjointSetPathMode.Compression, DisjointSetPathMode.Splitting, DisjointSetPathMode.Halving)]
    public DisjointSetPathMode Mode { get; set; }

    [GlobalSetup]
    public void Setup() => CreateData();

    private BacktrackingDisjointSet<long> NewSet()
    {
        var set = new BacktrackingDisjointSet<long>(pathMode: Mode);
        foreach (long key in Keys) set.Add(key);
        return set;
    }

    /// <summary>N random unions, then N random finds. No undos.</summary>
    [Benchmark(Description = "Random: N Union, N Find")]
    public long RandomUnionsThenFinds()
    {
        BacktrackingDisjointSet<long> set = NewSet();
        for (int i = 0; i < N; i++) set.Union(UnionA[i], UnionB[i]);
        long sum = 0;
        foreach (long key in Lookups) sum += set.Find(key);
        return sum;
    }

    /// <summary>The same rounds as <see cref="BacktrackingDisjointSetUndoBenchmarks"/>.</summary>
    [Benchmark(Description = "Search: rounds of 16 Union + 16 Find, rollback")]
    public long BacktrackingSearch()
    {
        return SearchRounds(NewSet());
    }

    /// <summary>
    /// The worst shape for union by rank: equal-rank merges give a tree of depth log2 N. Then N finds, undoing and
    /// redoing the top union every 256 finds, which makes every shortcut through it stale.
    /// </summary>
    [Benchmark(Description = "Tall tree: N Find, undo/redo top every 256")]
    public long TallTreeWithUndo()
    {
        BacktrackingDisjointSet<long> set = NewSet();
        int size = TallTreeSize;
        for (int width = 1; width < size; width *= 2)
        {
            for (int i = 0; i < size; i += 2 * width) set.Union(Keys[i], Keys[i + width]);
        }

        long top = Keys[0], other = Keys[size / 2];
        long sum = 0;
        for (int i = 0; i < N; i++)
        {
            sum += set.Find(Lookups[i]);
            if (i % FindsPerUndo == FindsPerUndo - 1)
            {
                set.Deunion();
                set.Union(top, other);
            }
        }

        return sum;
    }
}

/// <summary>
/// The union-find you would write by hand for arbitrary keys: a <see cref="Dictionary{TKey, TValue}"/> numbers the
/// elements, and lists of ints hold each one's parent and rank. Union by rank. With <c>pathHalving</c>, finds
/// shorten paths and unions cannot be undone; without it, each union is logged so it can be rolled back.
/// </summary>
public sealed class HandWrittenUnionFind(bool pathHalving)
{
    private readonly Dictionary<long, int> _index = [];
    private readonly List<long> _values = [];
    private readonly List<int> _parent = [];
    private readonly List<int> _rank = [];
    private readonly Stack<(int Child, int Root, bool RankRaised)> _log = new();

    public void Add(long value)
    {
        if (_index.TryAdd(value, _values.Count))
        {
            _parent.Add(_values.Count);
            _rank.Add(0);
            _values.Add(value);
        }
    }

    public long Find(long value) => _values[Root(_index[value])];

    public bool Union(long x, long y)
    {
        int a = Root(_index[x]);
        int b = Root(_index[y]);
        if (a == b)
        {
            return false;
        }

        if (_rank[a] < _rank[b])
        {
            (a, b) = (b, a);
        }

        bool raise = _rank[a] == _rank[b];
        _parent[b] = a;
        if (raise)
        {
            _rank[a]++;
        }

        if (!pathHalving)
        {
            _log.Push((b, a, raise));
        }

        return true;
    }

    public int Checkpoint() => _log.Count;

    public void RollbackTo(int checkpoint)
    {
        while (_log.Count > checkpoint)
        {
            (int child, int root, bool raised) = _log.Pop();
            _parent[child] = child;
            if (raised)
            {
                _rank[root]--;
            }
        }
    }

    private int Root(int i)
    {
        while (_parent[i] != i)
        {
            if (pathHalving)
            {
                _parent[i] = _parent[_parent[i]];
            }

            i = _parent[i];
        }

        return i;
    }
}

/// <summary>
/// The textbook union-find over the integers 0 to n − 1: int arrays for parent and rank, union by rank and path
/// halving. Usable only when the elements already are dense indexes.
/// </summary>
public sealed class DenseUnionFind
{
    private readonly int[] _parent;
    private readonly byte[] _rank;

    public DenseUnionFind(int count)
    {
        _parent = new int[count];
        _rank = new byte[count];
        for (int i = 0; i < count; i++)
        {
            _parent[i] = i;
        }
    }

    public int Find(int i)
    {
        int[] parent = _parent;
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    public bool Union(int x, int y)
    {
        int a = Find(x);
        int b = Find(y);
        if (a == b)
        {
            return false;
        }

        if (_rank[a] < _rank[b])
        {
            (a, b) = (b, a);
        }

        _parent[b] = a;
        if (_rank[a] == _rank[b])
        {
            _rank[a]++;
        }

        return true;
    }
}
