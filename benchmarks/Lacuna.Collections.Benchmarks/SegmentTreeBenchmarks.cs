using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// SegmentTree<long, TOp> and LazySegmentTree<long, long, TPolicy> against a plain array scanned with Vector<long>
// loops (the baseline), and against the same segment tree taking its operation as a delegate (DelegateSegmentTree
// below), which shows what the struct policy buys. Times are per operation. Data and operations come from
// RangeQueryBenchmarkBase. Range sums with point updates are measured in FenwickTreeRangeSumBenchmarks, and range
// additions with range sums in RangeFenwickTreeRangeAddBenchmarks, both with the segment trees included.

/// <summary>Range queries on a static array: sum and min.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class SegmentTreeQueryBenchmarks : RangeQueryBenchmarkBase
{
    private SegmentTree<long, SumMonoid<long>> _sumTree = null!;
    private SegmentTree<long, MinMonoid<long>> _minTree = null!;
    private DelegateSegmentTree<long> _sumDelegateTree = null!;
    private DelegateSegmentTree<long> _minDelegateTree = null!;
    private long[] _prefix = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData(updatePercent: 0);
        _sumTree = new(Values);
        _minTree = new(Values);
        _sumDelegateTree = new(Values, static (a, b) => a + b, 0);
        _minDelegateTree = new(Values, Math.Min, long.MaxValue);
        _prefix = PrefixSums();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum: SegmentTree<SumMonoid>")]
    [BenchmarkCategory("Sum")]
    public long SumStruct()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += _sumTree.Aggregate(op.Start, op.Count);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum: delegate segment tree")]
    [BenchmarkCategory("Sum")]
    public long SumDelegate()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += _sumDelegateTree.Aggregate(op.Start, op.Count);
        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum: array scan")]
    [BenchmarkCategory("Sum")]
    public long SumScan()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += BenchmarkData.VectorSum(Values.AsSpan(op.Start, op.Count));
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Sum: prefix sums")]
    [BenchmarkCategory("Sum")]
    public long SumPrefix()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += _prefix[op.Start + op.Count] - _prefix[op.Start];
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Min: SegmentTree<MinMonoid>")]
    [BenchmarkCategory("Min")]
    public long MinStruct()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += _minTree.Aggregate(op.Start, op.Count);
        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Min: delegate segment tree")]
    [BenchmarkCategory("Min")]
    public long MinDelegate()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += _minDelegateTree.Aggregate(op.Start, op.Count);
        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Min: array scan")]
    [BenchmarkCategory("Min")]
    public long MinScan()
    {
        long total = 0;
        foreach (RangeOperation op in Operations) total += BenchmarkData.VectorMin(Values.AsSpan(op.Start, op.Count));
        return total;
    }
}

/// <summary>Point assignments mixed 50/50 with range-min queries, which a Fenwick tree cannot answer.</summary>
public class SegmentTreePointUpdateBenchmarks : RangeQueryBenchmarkBase
{
    private SegmentTree<long, MinMonoid<long>> _tree = null!;
    private DelegateSegmentTree<long> _delegateTree = null!;
    private long[] _array = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData(updatePercent: 50);
        _tree = new(Values);
        _delegateTree = new(Values, Math.Min, long.MaxValue);
        _array = (long[])Values.Clone();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Point set + range min: SegmentTree<MinMonoid>")]
    public long Struct()
    {
        long total = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _tree[op.Index] = op.Amount;
            else total += _tree.Aggregate(op.Start, op.Count);
        }

        return total;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Point set + range min: delegate segment tree")]
    public long Delegate()
    {
        long total = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _delegateTree[op.Index] = op.Amount;
            else total += _delegateTree.Aggregate(op.Start, op.Count);
        }

        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Point set + range min: array scan")]
    public long Array()
    {
        long total = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _array[op.Index] = op.Amount;
            else total += BenchmarkData.VectorMin(_array.AsSpan(op.Start, op.Count));
        }

        return total;
    }
}

/// <summary>Range additions mixed 50/50 with range-min queries, which a range Fenwick tree cannot answer.</summary>
public class LazySegmentTreeRangeUpdateBenchmarks : RangeQueryBenchmarkBase
{
    private LazySegmentTree<long, long, RangeAddMin<long>> _tree = null!;
    private long[] _array = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData(updatePercent: 50);
        _tree = new(Values);
        _array = (long[])Values.Clone();
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "Range add + range min: LazySegmentTree<RangeAddMin>")]
    public long Lazy()
    {
        long total = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) _tree.Apply(op.Start, op.Count, op.Amount);
            else total += _tree.Aggregate(op.Start, op.Count);
        }

        return total;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Range add + range min: array loops")]
    public long Array()
    {
        long total = 0;
        foreach (RangeOperation op in Operations)
        {
            if (op.IsUpdate) BenchmarkData.VectorAdd(_array.AsSpan(op.Start, op.Count), op.Amount);
            else total += BenchmarkData.VectorMin(_array.AsSpan(op.Start, op.Count));
        }

        return total;
    }
}

/// <summary>
/// The same bottom-up segment tree as <see cref="SegmentTree{T, TOp}"/>, but taking the operation as a
/// delegate, the way you would write it without static abstract interface members. It skips bounds checks
/// in the same places, so the only difference measured is how the operation is called. For comparison only.
/// </summary>
public sealed class DelegateSegmentTree<T>
{
    private readonly T[] _nodes;
    private readonly int _leafCount;
    private readonly int _count;
    private readonly Func<T, T, T> _combine;
    private readonly T _identity;

    public DelegateSegmentTree(ReadOnlySpan<T> values, Func<T, T, T> combine, T identity)
    {
        _combine = combine;
        _identity = identity;
        _count = values.Length;
        _leafCount = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(values.Length, 1));
        _nodes = new T[2 * _leafCount];
        System.Array.Fill(_nodes, identity);
        values.CopyTo(_nodes.AsSpan(_leafCount));
        for (int k = _leafCount - 1; k > 0; k--)
        {
            _nodes[k] = combine(_nodes[2 * k], _nodes[(2 * k) + 1]);
        }
    }

    public T this[int index]
    {
        get => _nodes[_leafCount + (int)(uint)index];
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_count, nameof(index));
            int k = _leafCount + index;
            _nodes[k] = value;
            T[] nodes = _nodes;
            for (k >>= 1; k > 0; k >>= 1)
            {
                At(nodes, k) = _combine(At(nodes, 2 * k), At(nodes, (2 * k) + 1));
            }
        }
    }

    public T Aggregate(int index, int count)
    {
        int left = _leafCount + index;
        int right = left + count;
        T[] nodes = _nodes;
        T leftSum = _identity;
        T rightSum = _identity;
        while (left < right)
        {
            if ((left & 1) != 0) leftSum = _combine(leftSum, At(nodes, left++));
            if ((right & 1) != 0) rightSum = _combine(At(nodes, --right), rightSum);
            left >>= 1;
            right >>= 1;
        }

        return _combine(leftSum, rightSum);
    }

    private static ref T At(T[] nodes, int k) =>
        ref System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(nodes), k);
}
