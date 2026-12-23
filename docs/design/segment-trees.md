# Segment trees: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`SegmentTree<T, TOp>`](../segment-tree.md) or [`LazySegmentTree<T, TAction, TPolicy>`](../lazy-segment-tree.md).

## How it works

A segment tree holds a fixed-length sequence and, for every power-of-two-aligned block of it, the
block's *aggregate*: its sum, minimum, gcd or anything else you can compute with an associative
operation. Any range is covered by at most 2 log n blocks, so the aggregate of `[i, j)` costs
O(log n) instead of a scan, and changing one element updates the log n blocks that contain it. A
prefix-sum array answers sum queries in O(1) but needs O(n) per update, and it can't do min or max at
all. The lazy variant also applies an update (add 5, set to 0, …) to a whole range in O(log n). The operation
is a struct type argument: see [`IMonoid<T>`](../aggregates.md) and
[`IMonoidAction<T, TAction>`](../lazy-segment-tree.md).

## Searching

`MaxRight` and `MinLeft` are binary searches on the tree itself, so they cost O(log n) calls to the
predicate, not O(log² n). The predicate must be true for the identity (the aggregate of an empty
range) and *monotone*: once false for a range, false for every longer one. For example, with
`MaxMonoid`, `tree.MaxRight(i, m => m < h)` is the index of the first element at or after `i` that
is at least `h`. With `SumMonoid` over non-negative values, `tree.MaxRight(0, s => s <= budget)` is
the length of the longest affordable prefix.

`MaxRight` finds the first match; `SegmentTree.EnumerateMatches` finds every one. It walks the tree from the start of
the range, skips each block whose aggregate the predicate rules out, descends into the others, and tests each element
it reaches on its own value. It has the contract of the dictionary's
[`EnumerateMatches`](../threshold-searches.md#finding-every-match): the predicate must be *sound* (false for a block's aggregate means false for
every element in it), every element returned has passed the test, and an *exact* test such as `max >= x` costs
O(log n) calls per match. The tests measure under 4 (k + 1) log₂ n; a loose test tests each node at most once, so at
most about two calls per element. Each match is an `(int Index, T Value)` pair, so
`foreach (var (i, v) in tree.EnumerateMatches(...))` works. The results come lazily from a struct enumerable that
doesn't allocate, and, like the tree's own enumerator, setting elements meanwhile is allowed: elements not yet
reached are tested with their current values.

`ThresholdSearchExtensions` has the same recipes for a `SegmentTree` as for the dictionary, by index, with the tree's
`(index, count)` and `Range` overloads. They are listed under [Threshold searches](../threshold-searches.md#in-a-segment-tree).

They test `!(v < x)` and `!(v > x)` rather than `v >= x` and `v <= x`, so a NaN value, which the maximum and minimum
propagate, is reported instead of hiding the real matches in its block, and a NaN threshold throws. Full examples:
[`SegmentTreeExample.cs`](../../samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs) and
[`SegmentTreeFlagsExample.cs`](../../samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs).
`LazySegmentTree` has `MaxRight` and `MinLeft` but not these yet.

## The operation is a type

The operation is passed as a struct type argument that implements `IMonoid<T>`, an interface with
static abstract members. This is the library's shared way to describe an aggregate:
[`AggregatingSortedDictionary<TKey, TValue, TOp>`](../aggregating-sorted-dictionary.md) takes the same
interface, and the same ready-made monoids, for sparse keys that change.

Because the tree is declared `where TOp : struct, IMonoid<T>`, the JIT (and Native AOT) compiles a
separate copy of the tree for each monoid, with `TOp.Combine` called directly and usually inlined. There
is no delegate, no interface dispatch and no allocation, and nothing is generated at run time, so it
stays trimming- and AOT-safe. The [benchmarks](#benchmark-notes) show what a delegate would cost instead.

The ready-made monoids are all `readonly struct`s in `Lacuna.Collections`. [Aggregates](../aggregates.md) lists them.

Summaries that need more than one number, such as a mean, a range or a regression line, are listed under
[Statistics](../aggregates.md#statistics).

Writing your own takes a few lines. The simplest way is to let the value be its own monoid: a record struct that
implements `IMonoid<T>` for itself, passed as both type arguments. The operation need not be commutative: operands
are always combined in sequence order (the tests use string concatenation to check this).

A separate monoid struct is still useful when one value type has several useful monoids, as `int` does, or when the
value type isn't yours.

### Statistics

Means, ranges, counts and regression lines don't fit in a single number, so each comes as a summary type, which the
structure stores as its value, and a monoid that combines two summaries. Make the summary of one value with the
summary's one-argument constructor (two for a weighted value or a point), and read the statistics off the aggregate.

They work in `SegmentTree<T, TOp>` as well. The details:

- **The empty summary** is each type's `default`, and the monoid's `Identity`. `Mean`, `Variance` and the standard
  deviations throw `InvalidOperationException` for it, as `Enumerable.Average` does for an empty sequence;
  `SampleVariance` and the regression's slope and correlation need two values, and a weighted mean a non-zero weight.
  `HasValue`, `Count` or `Weight` says whether a summary is empty.
- **Variance is numerically stable.** `VarianceMonoid` uses Chan's parallel form of Welford's algorithm, keeping the
  mean and the sum of squared deviations rather than Σx and Σx². The textbook `Σx² − (Σx)²/n` cancels catastrophically
  when values are large and close together: for 1,000 readings between 10⁹ and 10⁹ + 10, it gives a variance of 131
  instead of 8.56 (a test checks that it fails), while this monoid matches a two-pass computation. `RegressionMonoid`
  does the same for two variables, so x can be hours or ticks since some start. Use `MeanMonoid<decimal>` or
  `WeightedMeanMonoid<decimal>` when you need an exact decimal mean, of prices say.
- **Ties and order.** `ArgMaxMonoid` and `ArgMinMonoid` keep the first of equal values in key or sequence order, like
  `MaxBy` and `MinBy`. The monoids that compare with `Comparer<T>.Default` order NaN below every number, as
  `Enumerable.Min` and `Max` do. `OhlcMonoid` and `FirstLastMonoid` are not commutative: first comes from the earliest
  value and last from the latest, which every structure here guarantees.
- **First and last need gaps.** In an `AggregatingSortedDictionary` every key holds a value, so the first and last
  value of a key range are lookups at its ends (`LowerBound`, `GetValueAtIndex`). `FirstLastMonoid` earns its keep in a
  `SegmentTree` where most positions are empty: there `Aggregate(0, i + 1).Last` is the last known value at `i`.
- **Several statistics in one structure.** `PairMonoid` combines two monoids half by half, so it obeys the laws whenever
  both do. It can't express a half that depends on the other: a maximum and its count need `MaxCountMonoid`. There is no
  version for three, since pairs nest. For more than two, such as a candle with its traded volume and number of trades,
  a record that holds them all and is its own monoid reads better, as `Sales` in the [shop takings example](../aggregating-sorted-dictionary.md#keeping-more-than-one-total) does.

Every ready-made monoid is used in at least one [sample](../aggregates.md#samples).

**Which statistics can be kept this way?** Any whose summary has a fixed size and can be combined from the summaries
of two neighbouring runs: counts, sums, extremes, moments (mean, variance, covariance), first and last values, and
"best run" statistics such as the maximum subarray in the [best-run example](../segment-tree.md#defining-your-own). Exact medians, percentiles, modes and distinct counts of a
*window* can't: their state grows with the data. Exact percentiles of a whole changing collection are easy, though,
with an order-statistic structure, ordered by the value itself (see
[Order statistics](../order-statistics.md)). For approximate percentiles of a window, a mergeable sketch
(t-digest, HyperLogLog) can be the summary.

**Overflow.** The ready-made monoids and policies use the unchecked operators, so integer overflow
wraps around silently, as in an unchecked C# context. For sums, wrapping arithmetic is still
associative, so the result equals the wrapped result of a plain loop. For min/max with range add,
an overflowing addition reorders values and later answers are meaningless. Floating-point addition
isn't exactly associative, so a `double` sum can differ in the last bits from a left-to-right loop.

## Range updates

`LazySegmentTree` needs a policy that also knows how an update changes an aggregate. The policy
*is* the monoid, plus three more static members, because the answer depends on both. Adding `a` to
every element of a block adds `a × length` to its sum but only `a` to its minimum.

The laws a custom policy must satisfy (identity, composition order and "updating a block equals
updating its halves") are listed in the XML docs on `IMonoidAction<T, TAction>`. The tests include a
non-commutative affine policy (`x → a·x + b`) to check composition order.

## Design choices

- **A static-abstract struct policy, not a delegate or `IComparer`-style object.** See above: zero
  call overhead, AOT-safe, and the identity is part of the type, so a tree can't be built with a
  mismatched identity.
- **Power-of-two layout.** The tree is one array of 2 × (n rounded up to a power of two) values,
  root at 1, leaves at the end, padded with the identity. The compact 2n layout uses up to half the
  memory, but it combines operands out of order for non-commutative operations when n isn't a power
  of two, and it doesn't support the `MaxRight`/`MinLeft` descent. Memory is 2n to 4n values,
  plus n to 2n updates for the lazy tree.
- **Iterative, bottom-up.** No recursion. Queries climb from both ends of the range and combine at
  most 2 log n nodes. In `SegmentTree` the hot loops index without bounds checks
  (`MemoryMarshal.GetArrayDataReference`), guarded by `Debug.Assert`, as in `IndexableSkipList`;
  `LazySegmentTree` uses ordinary indexing.
- **The lazy policy includes `length`.** `Apply(action, value, length)` lets `RangeAddSum` use a
  plain `long` as its aggregate instead of a `(sum, count)` pair.
- **`MinMonoid<double>` uses +∞, not `double.MaxValue`, as the identity**, so an element equal to
  +∞ is handled correctly. NaN propagates, as with `Math.Min`, which keeps the operation associative.
- **Assignment uses `T?` as the update**, with `null` meaning no change, so `RangeAssignMin<int>` is
  a `LazySegmentTree<int, int?, RangeAssignMin<int>>` with no wrapper type.
- **The algorithms follow the AtCoder Library's `segtree` and `lazy_segtree`**, which are widely used
  and well tested. They're adapted to .NET naming: `prod` → `Aggregate`, `all_prod` → `Aggregate()`,
  `max_right`/`min_left` → `MaxRight`/`MinLeft`.

## .NET conventions

- Both implement `IReadOnlyList<T>`. Ranges are `(index, count)` like `List<T>.GetRange`, with a
  `System.Range` overload for `tree.Aggregate(^10..)`. Argument validation throws the same exception
  types, with the same parameter names, as `List<T>`. A `Range` outside the tree throws
  `ArgumentOutOfRangeException` naming `range`.
- Nullable annotations, XML docs on every public member, a `DebuggerDisplay` and a debugger type
  proxy that shows the elements.
- Not thread safe. In `LazySegmentTree` even reads (the indexer, `Aggregate` over a range, `MaxRight`,
  `MinLeft`, enumeration, `ToArray` and the debugger view) push pending updates down, so concurrent reads aren't
  safe either.
- `SegmentTree`'s enumerator isn't invalidated by setting elements (the length never changes, so
  it behaves like an array's). `LazySegmentTree`'s enumerator is versioned and throws
  `InvalidOperationException` after a change, like `List<T>`'s.

## Benchmark notes

The structure's page has a [short comparison with .NET](../segment-tree.md#performance). These are the full results.

`long` values; ranges are uniformly random, so a range covers N/3 values on average. The baseline is a plain array
scanned with `Vector<long>` loops. "Delegate tree" is the same bottom-up algorithm with the same bounds-check
elimination, taking `Func<long, long, long>` instead of a struct policy. Range sums with point updates are on the
[`FenwickTree<T>` page](../fenwick-tree.md). Per operation.

| Workload | N | SegmentTree / LazySegmentTree | Delegate tree | Array scan | Prefix sums |
| --- | ---: | ---: | ---: | ---: | ---: |
| Range sum, values fixed | 1,000 | 6.6 ns | 29.6 ns | 25.3 ns | **0.40 ns** |
| Range sum, values fixed | 100,000 | 42.6 ns | 68.3 ns | 2,450 ns | **0.80 ns** |
| Range min, values fixed | 1,000 | **22.3 ns** | 32.9 ns | 98.5 ns | – |
| Range min, values fixed | 100,000 | 78.2 ns | **75.8 ns** | 10,000 ns | – |
| 50/50 point set + range min | 1,000 | **9.8 ns** | 14.5 ns | 48.2 ns | – |
| 50/50 point set + range min | 100,000 | 52.0 ns | **39.7 ns** | 4,810 ns | – |
| 50/50 range add + range min (`LazySegmentTree<RangeAddMin>`) | 1,000 | 85.8 ns | – | **63.5 ns** | – |
| 50/50 range add + range min (`LazySegmentTree<RangeAddMin>`) | 100,000 | **172 ns** | – | 6,620 ns | – |

**Use it when** values change *and* you need an aggregate of a range other than a sum (min, max, gcd, …): at
100,000 values it is 40–130× faster than a vectorized scan. Use `LazySegmentTree` when whole ranges change at once.
The struct policy is 1.5–4.5× faster than a delegate on small trees, where the call is most of the work. On
100,000 values cache misses dominate, and the delegate tree measured level or faster (by 25% on point set + range
min, more than this run's noise of about ±10%).

**Don't use it when**

- the values never change: prefix sums answer range sums 15–50× faster than the tree;
- you need sums with point updates: `FenwickTree<T>` is as fast or faster in half the memory, and for range add +
  range sum `RangeFenwickTree<T>` is about 6× faster than `LazySegmentTree`;
- the array is small (around 1,000) and updates cover whole ranges: plain vectorized loops beat `LazySegmentTree`.

`--filter "*SegmentTree*"` (runs both segment tree classes)
