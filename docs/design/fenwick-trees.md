# Fenwick trees: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`FenwickTree<T>`](../fenwick-tree.md) or [`RangeFenwickTree<T>`](../range-fenwick-tree.md).

## How it works

A Fenwick tree (binary indexed tree) over a fixed number of values. A plain array updates a value
in O(1) but needs O(n) to add up a range. An array of prefix sums adds up a range in O(1) but needs
O(n) to update a value. A Fenwick tree does both in O(log n), so it wins when updates and queries
are mixed. It is one array of n + 1 values with no per-element overhead. `RangeFenwickTree<T>` is the two-tree
variant whose update adds to a whole range of values, also in O(log n).

`T` needs only `+`, `-` and an additive identity (`IAdditionOperators<T, T, T>`,
`ISubtractionOperators<T, T, T>`, `IAdditiveIdentity<T, T>`), so `int`, `long`, `double`,
`decimal`, `Half` and `Complex` all work. `LowerBound` and `UpperBound` also compare values with
`Comparer<T>.Default`.

`RangeFenwickTree<T>` keeps the differences between neighbouring values in one tree and the differences times their
index in another, so the sum of the first k values is `k × prefix(d) - prefix(d × j)`. It needs multiplication and
conversion from `int`, so `T` is constrained to `INumberBase<T>`. Each operation costs about twice a plain
`FenwickTree<T>`'s.

## Design choices

- **Generic math, not a monoid policy.** A Fenwick tree needs subtraction (to answer a range sum
  from two prefix sums and to recover a single value), so it is built on the generic-math operator
  interfaces rather than an associative-combine abstraction. Structures that only need an
  associative operation, such as a segment tree for min or max, are a better fit for that.
- **Overflow follows the operators.** Arithmetic is unchecked, like `+` itself: integer sums wrap,
  `decimal` throws `OverflowException`, floating-point sums round. Wrapping is harmless for
  integers. Any sum whose true value fits in `T` comes back exactly, even if a partial sum stored
  inside the tree wrapped (the arithmetic is exact modulo 2^bits). With floating-point values,
  reading a value back can differ in the last bits from the value set. If an operator throws
  part-way through an update, that update is partly applied.
- **The getter is O(1) on average.** A value is recovered from its node by subtracting the nodes
  that cover the rest of the node's span, one per trailing zero bit of its position. That makes
  enumeration, `CopyTo` and `ToArray` O(n) without a separate copy of the values.
- **`RangeSum` walks to the common ancestor.** The two prefix walks share their upper part, so
  it stops when they meet instead of computing two full prefix sums.
- **Overflow-safe indexing.** Index loops compare as `uint`, so `i + lowbit(i)` can't wrap into a
  negative index even for trees with more than 2^30 values.

## .NET conventions

- Implements `IReadOnlyList<T>` over the point values, so LINQ and `foreach` see the values, not
  the internal partial sums. It doesn't implement `IList<T>` or `ICollection<T>`: the length is
  fixed and `Add` means "add to a value", not "append".
- Zero-based indexes. `RangeSum(index, count)` takes the same arguments, and throws the same exceptions with the
  same parameter names, as `List<T>.GetRange`; `CopyTo(index, array, arrayIndex, count)` takes the same arguments
  as `List<T>.CopyTo`. `RangeSum(Range)` and `AddToRange(Range, delta)` accept any `Range`, including `^`
  indexes, and throw `ArgumentOutOfRangeException` naming `range` when it falls outside the tree.
- Versioned struct enumerators throw `InvalidOperationException` after a change. XML docs on every
  public member, a `DebuggerDisplay` and a debugger type proxy that shows the values.
- Not thread safe, like the other `System.Collections.Generic` types.

## Benchmark notes

The results are [on the structure's page](../fenwick-tree.md#performance).

`long` values; ranges are uniformly random, so a range covers N/3 values on average. The baseline is a plain array
(O(1) update, O(k) range sum); the prefix-sum array does an O(n) update and an O(1) sum. Both use `Vector<long>`
loops, so they are as fast as those approaches get. The segment trees, which can do the same job, are included.
Per operation unless marked total.

- **Point add + range sum** (`FenwickTreeRangeSumBenchmarks`)

- **Range add + range sum, 50/50** (`RangeFenwickTreeRangeAddBenchmarks`)

- **Build from N values** (total, `FenwickTreeConstructionBenchmarks`)

**Use it when** values change *and* you need sums over ranges. At 100,000 values it is 17–330× faster than either
array on every mix, and the gap grows with N. It matches or beats `SegmentTree<SumMonoid>` (they tie when nine in
ten operations are updates) in half the memory. For range updates, `RangeFenwickTree<T>` is about 6× faster than
`LazySegmentTree<RangeAddSum>`.

**Don't use it when**

- the values never change: a prefix-sum array answers range sums in O(1);
- the data is small and almost every operation is an update: at 1,000 values with 90% updates a plain array is
  within 30%;
- you need min, max or another aggregate that can't be subtracted: use `SegmentTree<T, TOp>`.

`--filter "*FenwickTree*"` (runs both Fenwick classes)
