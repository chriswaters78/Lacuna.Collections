# `SegmentTree<T, TOp>`

A fixed-length list that can answer questions about any stretch of itself: the highest value, the lowest, the total, or
something you define. You can change values at any time and the answers stay right.

The second type parameter says what to compute: `MaxMonoid<int>` for the highest, `SumMonoid<int>` for the total.
[Aggregates](aggregates.md) lists the ready-made ones and shows how to write your own.

**Good for**

- the peak, or the low, over any time window
- "when did it first go over 70%?"
- statistics over any part of a series that gets corrected

**Choose something else when**

- you only need sums: [`FenwickTree<T>`](fenwick-tree.md) is as fast or faster, in half the memory
- the values never change and you need sums: use an array of running totals
- you change whole ranges at once: use [`LazySegmentTree`](lazy-segment-tree.md)
- positions aren't fixed, because entries come and go: use
  [`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md)

## Example

The peak CPU over any part of the day.

```csharp
// Hourly CPU % for one server, 00:00 to 23:00.
int[] cpu = [12, 10, 9, 8, 8, 11, 25, 48, 66, 71, 64, 58, 62, 69, 74, 70, 63, 55, 41, 33, 28, 22, 17, 14];
var peaks = new SegmentTree<int, MaxMonoid<int>>(cpu);

output.WriteLine($"Peak over the whole day:   {peaks.Aggregate()}%");
output.WriteLine($"Peak 09:00-17:00:          {peaks.Aggregate(9..17)}%");
output.WriteLine($"Peak 00:00-06:00:          {peaks.Aggregate(0, 6)}%");

// The 11:00 sample was lost and re-sent later: replace it in O(log n).
peaks[11] = 93;
output.WriteLine($"After correcting 11:00 to 93%, the 09:00-17:00 peak is {peaks.Aggregate(9..17)}%");

// MaxRight finds the longest run from a start hour for which the predicate holds. With max as the
// aggregate, "peak below 70" stops at the first hour that reaches 70: an O(log n) search.
foreach (int from in (int[])[0, 10, 15])
{
    int end = peaks.MaxRight(from, peak => peak < 70);
    output.WriteLine(end < peaks.Count
        ? $"From {from:00}:00 the first hour at 70% or more is {end:00}:00 ({peaks[end]}%)"
        : $"From {from:00}:00 no later hour reaches 70%");
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- SegmentTree
```

## Quick tour

```csharp
var sums = new SegmentTree<int, SumMonoid<int>>([5, 3, 8, 6, 1]);

int total  = sums.Aggregate();             // 23, O(1)
int middle = sums.Aggregate(1, 3);         // 3 + 8 + 6 = 17
sums[2] = 0;                               // O(log n)
int prefix = sums.Aggregate(..3);          // 5 + 3 + 0 = 8
int end    = sums.MaxRight(0, s => s <= 10); // 3: [0, 3) is the longest prefix summing to at most 10

var lows = new SegmentTree<int, MinMonoid<int>>([7, 2, 9, 4, 6]);
int low  = lows.Aggregate(0, 3);           // 2
```

## Defining your own

The best run of days in any date range. No built-in operation does this, so the example says how to combine two
neighbouring stretches, and the tree does the rest.

```csharp
public readonly record struct Runs(int Total, int BestFromStart, int BestToEnd, int Best) : IMonoid<Runs>
{
    public static Runs Day(int profit) => new(profit, Math.Max(profit, 0), Math.Max(profit, 0), Math.Max(profit, 0));

    public static Runs Identity => default;

    public static Runs Combine(Runs left, Runs right) => new(
        left.Total + right.Total,
        Math.Max(left.BestFromStart, left.Total + right.BestFromStart),
        Math.Max(right.BestToEnd, left.BestToEnd + right.Total),
        Math.Max(Math.Max(left.Best, right.Best), left.BestToEnd + right.BestFromStart));  // or the run across the join
}
// …
int[] profit = [120, -40, 85, -200, 60, 75, 90, -30, 110, -150, 40, 30, -20, 95];
var days = new SegmentTree<Runs, Runs>(profit.Select(Runs.Day));

Runs week1 = days.Aggregate(0, 7);                         // best run 225
Runs fortnight = days.Aggregate();                         // best run 305: days 5-9, across the weeks
days[3] = Runs.Day(-60);                                   // a correction, O(log n)
int end = days.MaxRight(0, runs => runs.Best < 250);       // 6: a run first reaches 250 on day 7
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeCustomMonoidExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- SegmentTreeCustomMonoid
```

There are more samples for
[totals, products and nearest prices](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeBuiltInMonoidsExample.cs),
[flags](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs) and
[the last known value](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeLastKnownExample.cs).

## Members

n is the length, which is fixed when you create it, up to 536,870,912 (2^29).

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | Every element starts as the identity |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Bottom-up build, no per-element updates |
| `Count` | O(1) | |
| `this[int]` get | O(1) | |
| `this[int]` set | O(log n) | `tree[i] += x` works |
| `Aggregate()` | O(1) | The whole sequence; the identity when empty |
| `Aggregate(int index, int count)`, `Aggregate(Range)` | O(log n) | The identity for an empty range |
| `MaxRight(int start, Predicate<T>)` | O(log n) | Largest `end` with `predicate(Aggregate(start..end))` |
| `MinLeft(int end, Predicate<T>)` | O(log n) | Smallest `start` with `predicate(Aggregate(start..end))` |
| `EnumerateMatches(Predicate<T>)`, `EnumerateMatches(int index, int count, Predicate<T>)`, `EnumerateMatches(Range, Predicate<T>)` | O((k + 1) log n) for k matches | Every element that passes, as `(Index, Value)`, skipping blocks the predicate rules out; lazy |
| `AsSpan()` | O(1) | A read-only view of the elements |
| `ToArray()`, `GetEnumerator()` | O(n) | Struct enumerator |

`MaxRight` answers "how far can I go before...?". With `SumMonoid`, `tree.MaxRight(0, sum => sum <= budget)` is how many
items you can afford, starting from the first. Your test must be true for an empty range, and once it turns false it
must stay false as the range grows.

To find values above or below a limit, use the ready-made [threshold searches](threshold-searches.md).

## Performance

With 100,000 values it is 90 to 130 times faster than scanning an array for a minimum. The last two rows are for
[`LazySegmentTree`](lazy-segment-tree.md). "Delegate tree" is the same tree with a `Func<>` in place of the type
parameter.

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

[How these were measured](benchmarks.md)

---

[Design notes](design/segment-trees.md) · [Source](../src/Lacuna.Collections/SegmentTree.cs) · [All structures](../README.md#whats-included)
