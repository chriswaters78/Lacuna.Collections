# `LazySegmentTree<T, TAction, TPolicy>`

A [`SegmentTree`](segment-tree.md) where one call can change a whole range: add 5 to all of these, or set all of those
to zero. You can still ask for the total, minimum or maximum of any stretch.

**Good for**

- bookings against limited capacity: is a dock free for the whole of this slot?
- pricing rules that apply to blocks of seats or dates
- schedules where later entries overwrite earlier ones

**Choose something else when**

- you change one value at a time: use [`SegmentTree`](segment-tree.md)
- you only add to ranges and sum ranges: [`RangeFenwickTree<T>`](range-fenwick-tree.md) is about 6 times faster
- the list is small (around 1,000) and changes cover long ranges: a plain loop over an array is faster

## Example

Loading-dock bookings. A booking is accepted only if a dock is free for every hour of it.

```csharp
var free = new LazySegmentTree<int, int, RangeAddMin<int>>(Enumerable.Repeat(3, 12));   // 3 docks, 06:00-18:00
// …
if (free.Aggregate(hours) > 0)      // a dock is free in every hour of the booking, O(log n)
{
    free.Apply(hours, -1);          // take it, O(log n)
}
// …
int end = free.MaxRight(start, fewest => fewest > 0);   // the longest booking that could start then

var rate = new LazySegmentTree<decimal, decimal?, RangeAssignSum<decimal>>(12);
rate.Apply(.., 18.50m);             // the standard rate all day
rate.Apply(0, 2, 24.00m);           // early shift
rate.Apply(10.., 27.75m);           // overtime
decimal day = rate.Aggregate();     // 251.50
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeRangePoliciesExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LazySegmentTreeRangePolicies
```

## Quick tour

```csharp
var tree = new LazySegmentTree<long, long, RangeAddSum<long>>([1, 2, 3, 4, 5]);
tree.Apply(1, 3, 10);                      // add 10 to [1, 4): 1, 12, 13, 14, 5
long sum = tree.Aggregate(0, 3);           // 26

var heights = new LazySegmentTree<int, int?, RangeAssignMin<int>>([5, 8, 6, 3, 9]);
heights.Apply(1..4, 7);                    // 5, 7, 7, 7, 9
int min = heights.Aggregate(1, 4);         // 7
```

## Ready-made policies

A policy says what an update does and what the tree keeps track of.

| Policy | Update (`TAction`) | Aggregate |
| --- | --- | --- |
| `RangeAddSum<T>` | add an amount (`T`) | sum |
| `RangeAddMin<T>`, `RangeAddMax<T>` | add an amount (`T`) | min, max |
| `RangeAssignSum<T>` | assign a value (`T?`; `null` = no change) | sum |
| `RangeAssignMin<T>`, `RangeAssignMax<T>` | assign a value (`T?`) | min, max |

`null` means "leave it as it is", which is why assigning uses `T?`.

## Defining your own

Theatre seat prices, where a rule multiplies the price and adds a surcharge. The policy says how to combine two blocks,
how to combine two rules, and what a rule does to a block.

```csharp
public readonly struct SeatPricing : IMonoidAction<PriceSummary, PriceRule>
{
    public static PriceSummary Identity => new(0m, decimal.MaxValue);

    public static PriceSummary Combine(PriceSummary left, PriceSummary right) =>
        new(left.Total + right.Total, Math.Min(left.Cheapest, right.Cheapest));

    public static PriceRule IdentityAction => new(1m, 0m);

    // Older first, then newer: m2 × (m1 × p + s1) + s2.
    public static PriceRule Compose(PriceRule newer, PriceRule older) =>
        new(newer.Multiplier * older.Multiplier, newer.Multiplier * older.Surcharge + newer.Surcharge);

    // A block's total gains the surcharge once per seat; a non-negative multiplier keeps the cheapest seat cheapest.
    public static PriceSummary Apply(PriceRule rule, PriceSummary block, int length) =>
        new(block.Total * rule.Multiplier + rule.Surcharge * length, block.Cheapest * rule.Multiplier + rule.Surcharge);
}
// …
var row = new LazySegmentTree<PriceSummary, PriceRule, SeatPricing>(
    Enumerable.Repeat(new PriceSummary(40m, 40m), 12));

row.Apply(0, 3, new PriceRule(0.8m, 0m));    // seats 1-3 have a restricted view: 20% off
row.Apply(4..8, new PriceRule(1m, 15m));     // seats 5-8 are centre stalls: +15.00
row.Apply(.., new PriceRule(0.9m, 0m));      // early-bird sale on the whole row: 10% off
// …
PriceSummary block = row.Aggregate(first, count);   // O(log n), whatever the size of the block
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LazySegmentTree
```

A policy implements this interface:

```csharp
public interface IMonoidAction<T, TAction> : IMonoid<T>
{
    static abstract TAction IdentityAction { get; }                 // the update that changes nothing
    static abstract TAction Compose(TAction newer, TAction older);  // older first, then newer
    static abstract T Apply(TAction action, T value, int length);   // aggregate of `length` elements after the update
}
```

It also needs the two members of [`IMonoid<T>`](aggregates.md#writing-your-own). The rules it must follow are in the XML
documentation for `IMonoidAction`.

## Members

n is the length, which is fixed when you create it, up to 536,870,912 (2^29).

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | Every element starts as the identity |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Bottom-up build, no per-element updates |
| `Count` | O(1) | |
| `this[int]` get | O(log n) | |
| `this[int]` set | O(log n) | `tree[i] += x` works |
| `Aggregate()` | O(1) | The whole sequence; the identity when empty |
| `Aggregate(int index, int count)`, `Aggregate(Range)` | O(log n) | The identity for an empty range |
| `Apply(int index, int count, TAction)`, `Apply(Range, TAction)` | O(log n) | For one element pass a count of 1 |
| `MaxRight(int start, Predicate<T>)` | O(log n) | Largest `end` with `predicate(Aggregate(start..end))` |
| `MinLeft(int end, Predicate<T>)` | O(log n) | Smallest `start` with `predicate(Aggregate(start..end))` |
| `ToArray()`, `GetEnumerator()` | O(n) | Struct enumerator; pushes pending updates down first |

Even reading from a lazy tree can change its internals, so don't read one from several threads at once.

## Performance

With 100,000 values, adding to a range and then finding a minimum is 38 times faster than with an array. The
[`SegmentTree` page](segment-tree.md#performance) has the figures.

[How these were measured](benchmarks.md)

---

[Design notes](design/segment-trees.md) · [Source](../src/Lacuna.Collections/LazySegmentTree.cs) · [All structures](../README.md#whats-included)
