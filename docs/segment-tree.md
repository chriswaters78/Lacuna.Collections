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

The busiest hour in any part of the day.

```csharp
using Lacuna.Collections;

int[] cpu = [12, 25, 48, 71, 64, 93, 55, 30];              // one reading an hour, in %
var peaks = new SegmentTree<int, MaxMonoid<int>>(cpu);     // MaxMonoid means "keep the largest"

Console.WriteLine(peaks.Aggregate());                // 93: the peak of the whole day
Console.WriteLine(peaks.Aggregate(0, 4));            // 71: the peak of the first four hours
Console.WriteLine(peaks.IndexOfFirstAtLeast(70));    // 3: the first hour at 70% or more

peaks[5] = 60;                                       // the 93 was a mistake
Console.WriteLine(peaks.Aggregate());                // 71
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs). To run it:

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

You can ask for things that aren't built in. This finds the best run of days: the stretch of neighbouring days with the
highest profit in total.

To combine two stretches, it helps to know three things about each one besides its best run: its total, and the best runs
that touch its start and its end. The best run of the two together is then either the best of one side, or a run that
crosses the join.

```csharp
using Lacuna.Collections;

int[] profits = [50, -20, 80, -200, 60, 30];
var days = new SegmentTree<Run, Run>(profits.Select(Run.OneDay));

Console.WriteLine(days.Aggregate().Best);        // 110: 50 - 20 + 80
Console.WriteLine(days.Aggregate(3, 3).Best);    // 90: 60 + 30, looking only at the last three days

days[3] = Run.OneDay(-10);                       // the loss of 200 was a mistake
Console.WriteLine(days.Aggregate().Best);        // 190: now the best run is every day

public readonly record struct Run(int Total, int FromStart, int ToEnd, int Best) : IMonoid<Run>
{
    // A losing day has a best run of nothing at all.
    public static Run OneDay(int profit) => new(profit, Math.Max(profit, 0), Math.Max(profit, 0), Math.Max(profit, 0));

    public static Run Identity => default;

    public static Run Combine(Run left, Run right) => new(
        Total: left.Total + right.Total,
        FromStart: Math.Max(left.FromStart, left.Total + right.FromStart),
        ToEnd: Math.Max(right.ToEnd, left.ToEnd + right.Total),
        Best: Math.Max(Math.Max(left.Best, right.Best), left.ToEnd + right.FromStart));
}
```

[Aggregates](aggregates.md#writing-your-own) explains the pattern with a simpler example.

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

With 100,000 numbers. Times are for one operation.

| Operation | `SegmentTree` | An array | Result |
| --- | ---: | ---: | --- |
| Read one number | 0.67 ns | 0.39 ns | 1.7× slower |
| Change one number | 50 ns | 1.2 ns | 42× slower |
| Find the highest in a range | 82 ns | 1.2 µs | **15× faster** |
| Find the next number over a limit | 54 ns | 420 ns | **7.8× faster** |

Every change updates the stored answers, which is why changes are slower here. It pays off when you ask about ranges
often. The array's search uses the processor's vector instructions.

[How these were measured](benchmarks.md) · [More results](design/segment-trees.md)

---

[Design notes](design/segment-trees.md) · [Source](../src/Lacuna.Collections/SegmentTree.cs) · [All structures](../README.md#whats-included)
