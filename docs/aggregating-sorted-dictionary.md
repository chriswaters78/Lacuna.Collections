# `AggregatingSortedDictionary<TKey, TValue, TOp>`

A sorted dictionary that can total up any range of keys almost instantly. The total can be a sum, minimum, maximum,
average, standard deviation or something of your own, and it stays correct as entries come and go.

It does everything [`IndexableSortedDictionary`](indexable-sorted-dictionary.md) does. The third type parameter says how
to combine values: `SumMonoid<decimal>` adds them, `MaxMonoid<int>` keeps the largest. See
[Aggregates](aggregates.md) for the full list.

**Good for**

- meter and sensor readings by time: the peak or average over any window
- readings that arrive late and have to go into the past
- price candles over any interval
- "when did this first go over the limit?"

**Choose something else when**

- you only ever total a few dozen entries at a time: a `SortedList` and a loop is faster
- the set of keys never changes: use a [`SegmentTree`](segment-tree.md)
- you don't need totals: [`IndexableSortedDictionary`](indexable-sorted-dictionary.md) does less work on each update

## Example

A shop's takings by date. Some days have no entry, and one day's takings are entered late.

```csharp
using Lacuna.Collections;

// SumMonoid means "add the values up".
var takings = new AggregatingSortedDictionary<DateOnly, decimal, SumMonoid<decimal>>
{
    [new(2026, 3, 2)] = 120m,
    [new(2026, 3, 5)] = 80m,
    [new(2026, 3, 9)] = 200m,
    [new(2026, 3, 12)] = 50m,
};

Console.WriteLine(takings.Aggregate());                   // 450: the total so far

// The first week of March. Neither date needs to have an entry.
DateOnly from = new(2026, 3, 1), to = new(2026, 3, 7);
Console.WriteLine(takings.AggregateBetween(from, to));    // 200: 120 + 80

// The takings for 3 March arrive late. Totals include them straight away.
takings[new(2026, 3, 3)] = 30m;
Console.WriteLine(takings.AggregateBetween(from, to));    // 230: 120 + 30 + 80

// On which day did the month's takings go over 300?
int daysWithin = takings.MaxRight(0, sum => sum <= 300m);         // the first 3 days come to 230
Console.WriteLine($"{takings.GetKeyAtIndex(daysWithin):d MMMM}");   // 9 March
```

To get the highest day in place of the total, change `SumMonoid` to `MaxMonoid`. Nothing else is different.

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- AggregatingSortedDictionary
```

## Keeping more than one total

Sometimes you want two answers about the same dates, such as the takings and the number of orders. Store both in one
small type, and say how to combine two of them:

```csharp
using Lacuna.Collections;

var sales = new AggregatingSortedDictionary<DateOnly, Sales, Sales>
{
    [new(2026, 3, 2)] = new(Takings: 120m, Orders: 4),
    [new(2026, 3, 5)] = new(Takings: 80m, Orders: 1),
    [new(2026, 3, 9)] = new(Takings: 200m, Orders: 10),
};

Sales firstWeek = sales.AggregateBetween(new(2026, 3, 1), new(2026, 3, 7));
Console.WriteLine(firstWeek.Takings);         // 200
Console.WriteLine(firstWeek.Orders);          // 5
Console.WriteLine(firstWeek.AverageOrder);    // 40

public readonly record struct Sales(decimal Takings, int Orders) : IMonoid<Sales>
{
    public static Sales Identity => new(0m, 0);   // no takings, no orders

    public static Sales Combine(Sales left, Sales right) =>
        new(left.Takings + right.Takings, left.Orders + right.Orders);

    public decimal AverageOrder => Takings / Orders;
}
```

`Sales` is the type of the values, and it's also the last type parameter, because it says how to combine them.
[Aggregates](aggregates.md#writing-your-own) explains how to write one.

For averages, spreads and price candles there are [ready-made types](aggregates.md#statistics), so you don't have to write
your own.

## More samples

- [Averages, spread and price candles](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs)
- [Weather statistics](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs)
- [Percentiles](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs)
- [River levels over a limit](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs)

## Members

It has every member of [`IndexableSortedDictionary`](indexable-sorted-dictionary.md#members) at the same cost, except
access by reference through `IndexableSortedDictionaryMarshal`. These are the extra ones:

| Member | Time | Notes |
| --- | --- | --- |
| `Aggregate()` | O(1) | The combination of every value in key order; the identity when empty |
| `AggregateBetween(TKey lowerKey, TKey upperKey)` | O(log n) | Both bounds inclusive, like `CountBetween` and `RemoveBetween`. Throws if `lowerKey > upperKey` |
| `AggregateRange(int index, int count)`, `AggregateRange(Range)` | O(log n) | By position, like `SegmentTree.Aggregate(int, int)`. The identity for an empty range |
| `MaxRight(int start, Predicate<TValue>)` | O(log n) | Largest `end` with `predicate(AggregateRange(start..end))` |
| `MinLeft(int end, Predicate<TValue>)` | O(log n) | Smallest `start` with `predicate(AggregateRange(start..end))` |
| `EnumerateMatches(Predicate<TValue>)`, `EnumerateMatchesRange(int index, int count, Predicate<TValue>)`, `EnumerateMatchesBetween(TKey lowerKey, TKey upperKey, Predicate<TValue>)` | O((k + 1) log n) for k matches | Every entry whose value passes, in key order, skipping each link whose summary the predicate rules out. The bound needs an exact predicate; see [Finding every match](threshold-searches.md#finding-every-match) |
| `this[TKey]` set, `Add`, `Remove`, `SetValueAtIndex`, … | O(log n) | Each also recomputes about 2.5 log₂ n link summaries |
| `RemoveRange`, `RemoveBetween` | O(log n + k) | As in `IndexableSortedDictionary`, plus one summary per level |
| `AddRange`, constructors from a collection | as `IndexableSortedDictionary` | A merge rebuilds the summaries in O(n): one `Combine` per entry |

`MaxRight` and `MinLeft` answer "how far can I go before the total passes a limit?". Your test must be true for an empty
range, and once it turns false it must stay false as the range grows. Both work by index: `LowerBound(key)` turns a key
into an index, and `GetKeyAtIndex` turns the answer back into a key.

Two sets of extension methods build on these:

- [Order statistics](order-statistics.md): medians, percentiles and ranks
- [Threshold searches](threshold-searches.md): the first, last or every value above or below a limit

## Performance

With 100,000 entries. Times are for one operation.

| Operation | `AggregatingSortedDictionary` | `SortedDictionary` | Result |
| --- | ---: | ---: | --- |
| Look up a key | 151 ns | 81 ns | 1.9× slower |
| Change a value | 408 ns | 26 ns | 16× slower |
| Remove a key and add it back | 653 ns | 298 ns | 2.2× slower |
| Add up the values between two keys | 583 ns | 969 µs | **1,700× faster** |
| Add up every value | under 1 ns | 1.1 ms | **already known** |

Every change also updates the stored totals, which is why changes are slower here. It pays off when you ask for totals
often. For ranges of a few dozen entries, a `SortedList` with a binary search and a loop is faster than either.

[How these were measured](benchmarks.md) · [More results](design/aggregating-sorted-dictionary.md)

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Source](../src/Lacuna.Collections/AggregatingSortedDictionary.cs) · [All structures](../README.md#whats-included)
