using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// IntervalTree<int, int> against the obvious alternative, a List of bookings scanned in full (the baseline), and
// against an array sorted by start. The sorted array can only answer queries quickly because every booking here is
// shorter than MaxLength, so a query need only look back that far; with no bound on the length it is a full scan.

/// <summary>
/// Shared data: N half-open bookings with random starts over [0, 10N) and lengths in [1, 50), so a point is covered
/// by about 2.5 bookings on average, plus random probe points.
/// </summary>
public abstract class IntervalTreeBenchmarkBase
{
    protected const int Probes = BenchmarkData.Probes;
    protected const int MaxLength = 50;

    [Params(1_000, 10_000, 100_000)]
    public int N { get; set; }

    protected Booking[] Bookings = [];
    protected int[] ProbePoints = [];

    public readonly record struct Booking(int Start, int End, int Id);

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        int span = N * 10;
        Bookings = new Booking[N];
        for (int i = 0; i < N; i++)
        {
            int start = random.Next(span);
            Bookings[i] = new Booking(start, start + random.Next(1, MaxLength), i);
        }

        ProbePoints = BenchmarkData.RandomInts(random, Probes, span);
    }

    protected IntervalTree<int, int> TreeOf(IEnumerable<Booking> bookings)
    {
        var tree = new IntervalTree<int, int>();
        foreach (Booking b in bookings) tree.Add(b.Start, b.End, b.Id);
        return tree;
    }

    /// <summary>The index of the first booking whose start is ≥ <paramref name="value"/> in starts sorted ascending.</summary>
    protected static int FirstStartAtLeast(int[] starts, int value)
    {
        int low = 0;
        int high = starts.Length;
        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            if (starts[mid] < value) low = mid + 1; else high = mid;
        }

        return low;
    }
}

/// <summary>Queries on N bookings; times are per query.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class IntervalTreeQueryBenchmarks : IntervalTreeBenchmarkBase
{
    private IntervalTree<int, int> _tree = null!;
    private List<Booking> _list = null!;
    private Booking[] _sorted = [];
    private int[] _sortedStarts = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _tree = TreeOf(Bookings);
        _list = [.. Bookings];
        _sorted = [.. Bookings.OrderBy(b => b.Start)];
        _sortedStarts = _sorted.Select(b => b.Start).ToArray();
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Stab: IntervalTree.EnumerateContaining")]
    [BenchmarkCategory("Stab")]
    public long StabTree()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            foreach (var entry in _tree.EnumerateContaining(p)) sum += entry.Value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Stab: List scan")]
    [BenchmarkCategory("Stab")]
    public long StabList()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            foreach (Booking b in _list)
            {
                if (b.Start <= p && p < b.End) sum += b.Id;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Stab: sorted by start, look back MaxLength")]
    [BenchmarkCategory("Stab")]
    public long StabSorted()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            for (int i = FirstStartAtLeast(_sortedStarts, p - MaxLength + 1); i < _sorted.Length && _sorted[i].Start <= p; i++)
            {
                if (p < _sorted[i].End) sum += _sorted[i].Id;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Overlap (window 100): IntervalTree.EnumerateOverlapping")]
    [BenchmarkCategory("Overlap")]
    public long OverlapTree()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            foreach (var entry in _tree.EnumerateOverlapping(p, p + 100)) sum += entry.Value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Overlap (window 100): List scan")]
    [BenchmarkCategory("Overlap")]
    public long OverlapList()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            int end = p + 100;
            foreach (Booking b in _list)
            {
                if (b.Start < end && p < b.End) sum += b.Id;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Overlap (window 100): sorted by start, look back MaxLength")]
    [BenchmarkCategory("Overlap")]
    public long OverlapSorted()
    {
        long sum = 0;
        foreach (int p in ProbePoints)
        {
            int end = p + 100;
            for (int i = FirstStartAtLeast(_sortedStarts, p - MaxLength + 1); i < _sorted.Length && _sorted[i].Start < end; i++)
            {
                if (p < _sorted[i].End) sum += _sorted[i].Id;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Clash check (window 5): IntervalTree.AnyOverlapping")]
    [BenchmarkCategory("Any")]
    public int AnyTree()
    {
        int clashes = 0;
        foreach (int p in ProbePoints)
        {
            if (_tree.AnyOverlapping(p, p + 5)) clashes++;
        }

        return clashes;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Clash check (window 5): List scan, stop at first")]
    [BenchmarkCategory("Any")]
    public int AnyList()
    {
        int clashes = 0;
        foreach (int p in ProbePoints)
        {
            int end = p + 5;
            foreach (Booking b in _list)
            {
                if (b.Start < end && p < b.End)
                {
                    clashes++;
                    break;
                }
            }
        }

        return clashes;
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Clash check (window 5): sorted by start, look back MaxLength")]
    [BenchmarkCategory("Any")]
    public int AnySorted()
    {
        int clashes = 0;
        foreach (int p in ProbePoints)
        {
            int end = p + 5;
            for (int i = FirstStartAtLeast(_sortedStarts, p - MaxLength + 1); i < _sorted.Length && _sorted[i].Start < end; i++)
            {
                if (p < _sorted[i].End)
                {
                    clashes++;
                    break;
                }
            }
        }

        return clashes;
    }
}

/// <summary>Building and updating a set of N bookings. Build times are totals; churn times are per step.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class IntervalTreeUpdateBenchmarks : IntervalTreeBenchmarkBase
{
    private const int Steps = 1_000;

    private IntervalTree<int, int> _tree = null!;
    private List<Booking> _list = null!;
    private int _treeNext;
    private int _listNext;

    [GlobalSetup]
    public void Setup() => CreateData();

    [IterationSetup(Targets = [nameof(ChurnTree), nameof(ChurnList)])]
    public void ResetChurn()
    {
        _tree = TreeOf(Bookings);
        _list = [.. Bookings];
        _treeNext = _listNext = 0;
    }

    [Benchmark(Description = "Add N: IntervalTree.Add")]
    [BenchmarkCategory("Build")]
    public IntervalTree<int, int> BuildTree() => TreeOf(Bookings);

    [Benchmark(Description = "Add N: IntervalTree(collection)")]
    [BenchmarkCategory("Build")]
    public IntervalTree<int, int> BuildTreeBulk() =>
        new(Bookings.Select(b => new KeyValuePair<Interval<int>, int>(new(b.Start, b.End), b.Id)), IntervalBounds.HalfOpen);

    [Benchmark(Baseline = true, Description = "Add N: List.Add")]
    [BenchmarkCategory("Build")]
    public List<Booking> BuildList()
    {
        var list = new List<Booking>();
        foreach (Booking b in Bookings) list.Add(b);
        return list;
    }

    /// <summary>Per step: cancel the oldest booking and add one in its place.</summary>
    [Benchmark(OperationsPerInvoke = Steps, Description = "Churn step (remove + add): IntervalTree")]
    [BenchmarkCategory("Churn")]
    public int ChurnTree()
    {
        for (int s = 0; s < Steps; s++, _treeNext++)
        {
            Booking old = Bookings[_treeNext % N];
            _tree.Remove(old.Start, old.End, old.Id);
            _tree.Add(old.Start + 1, old.End + 1, old.Id);
        }

        return _tree.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Steps, Description = "Churn step (remove + add): List scan + RemoveAt")]
    [BenchmarkCategory("Churn")]
    public int ChurnList()
    {
        for (int s = 0; s < Steps; s++, _listNext++)
        {
            Booking old = Bookings[_listNext % N];
            _list.RemoveAt(_list.IndexOf(old));
            _list.Add(old with { Start = old.Start + 1, End = old.End + 1 });
        }

        return _list.Count;
    }
}
