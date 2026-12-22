using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// FenwickTree<long> and RangeFenwickTree<long> against the arrays you would otherwise use: a plain array (O(1)
// update, O(k) range sum, the baseline) and an array of prefix sums (O(n) update, O(1) range sum). The array loops
// use Vector<long>, so they are as fast as those approaches get. The segment trees, which can do the same job, are
// included for comparison. Times are per operation. Data and operations come from RangeQueryBenchmarkBase.

/// <summary>Point additions mixed with range sums, at three update rates.</summary>
public class FenwickTreeRangeSumBenchmarks : RangeQueryBenchmarkBase
{
    /// <summary>Percentage of operations that are updates; the rest are range sums.</summary>
    [Params(10, 50, 90)]
    public int UpdatePercent { get; set; }

    private FenwickTree<long> _tree = null!;
    private SegmentTree<long, SumMonoid<long>> _segmentTree = null!;
    private long[] _array = [];
    private long[] _prefix = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData(UpdatePercent);
        _tree = new FenwickTree<long>(Values);
        _segmentTree = new SegmentTree<long, SumMonoid<long>>(Values);
        _array = (long[])Values.Clone();
        _prefix = PrefixSums();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "FenwickTree")]
    public long Fenwick()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _tree.Add(op.Index, op.Amount);
            else sum += _tree.RangeSum(op.Start, op.Count);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SegmentTree<SumMonoid>")]
    public long SegmentTree()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _segmentTree[op.Index] += op.Amount;
            else sum += _segmentTree.Aggregate(op.Start, op.Count);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Plain array (sum the range)")]
    public long PlainArray()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _array[op.Index] += op.Amount;
            else sum += BenchmarkData.VectorSum(_array.AsSpan(op.Start, op.Count));
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Prefix-sum array (rewrite the suffix)")]
    public long PrefixArray()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) BenchmarkData.VectorAdd(_prefix.AsSpan(op.Index + 1), op.Amount);
            else sum += _prefix[op.Start + op.Count] - _prefix[op.Start];
        }

        return sum;
    }
}

/// <summary>Building from N values: the O(n) constructor against N calls to <c>Add</c>. Times are totals.</summary>
public class FenwickTreeConstructionBenchmarks
{
    [Params(1_000, 100_000)]
    public int N { get; set; }

    private long[] _values = [];

    [GlobalSetup]
    public void Setup() => _values = BenchmarkData.RandomLongs(BenchmarkData.NewRandom(), N, -1_000_000, 1_000_000);

    [Benchmark(Description = "new FenwickTree(span)")]
    public FenwickTree<long> FromSpan() => new(_values.AsSpan());

    [Benchmark(Description = "new FenwickTree(n) + n × Add")]
    public FenwickTree<long> RepeatedAdd()
    {
        var tree = new FenwickTree<long>(_values.Length);
        for (int i = 0; i < _values.Length; i++) tree.Add(i, _values[i]);
        return tree;
    }

    [Benchmark(Description = "new SegmentTree<SumMonoid>(span)")]
    public SegmentTree<long, SumMonoid<long>> SegmentTree() => new(_values);

    [Benchmark(Baseline = true, Description = "Prefix-sum array")]
    public long[] PrefixArray()
    {
        long[] prefix = new long[_values.Length + 1];
        for (int i = 0; i < _values.Length; i++) prefix[i + 1] = prefix[i] + _values[i];
        return prefix;
    }
}

/// <summary>Range additions mixed 50/50 with range sums.</summary>
public class RangeFenwickTreeRangeAddBenchmarks : RangeQueryBenchmarkBase
{
    private RangeFenwickTree<long> _tree = null!;
    private LazySegmentTree<long, long, RangeAddSum<long>> _lazyTree = null!;
    private long[] _array = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData(updatePercent: 50);
        _tree = new RangeFenwickTree<long>(Values);
        _lazyTree = new LazySegmentTree<long, long, RangeAddSum<long>>(Values);
        _array = (long[])Values.Clone();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RangeFenwickTree")]
    public long RangeFenwick()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _tree.AddToRange(op.Start, op.Count, op.Amount);
            else sum += _tree.RangeSum(op.Start, op.Count);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "LazySegmentTree<RangeAddSum>")]
    public long LazySegmentTree()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _lazyTree.Apply(op.Start, op.Count, op.Amount);
            else sum += _lazyTree.Aggregate(op.Start, op.Count);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Plain array (update and sum the range)")]
    public long PlainArray()
    {
        long sum = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) BenchmarkData.VectorAdd(_array.AsSpan(op.Start, op.Count), op.Amount);
            else sum += BenchmarkData.VectorSum(_array.AsSpan(op.Start, op.Count));
        }

        return sum;
    }
}
