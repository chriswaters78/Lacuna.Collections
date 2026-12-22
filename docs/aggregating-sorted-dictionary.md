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

A building's power meter. Readings arrive hourly, and a gateway that loses its connection sends the missing hours later.
One value type keeps both the peak and the energy used, so one query answers both.

```csharp
public readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid<Demand>
{
    public static Demand Hour(decimal kw) => new(kw, kw);

    public static Demand Identity => default;

    public static Demand Combine(Demand left, Demand right) =>
        new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
}

var meter = new AggregatingSortedDictionary<DateTime, Demand, Demand>();
// … hourly readings from 06:00 to 20:00, with 10:00 and 11:00 missing …

// The missing hours arrive late and land in the middle.
meter[day.AddHours(11)] = Demand.Hour(120);
meter[day.AddHours(10)] = Demand.Hour(110);
Demand whole = meter.Aggregate();                     // O(1): peak 130 kW, 1195 kWh

Demand morning = meter.AggregateBetween(day.AddHours(9), day.AddHours(12));   // peak 120 kW, 430 kWh

// When did the day's energy pass the budget? MaxRight is a search on the running total.
const decimal Budget = 600;
int within = meter.MaxRight(0, d => d.Kwh <= Budget);
DateTime hour = meter.GetKeyAtIndex(within);          // 12:00 (the sample checks within < meter.Count first)

// Looking back from the latest reading: the longest recent stretch within 250 kWh.
int start = meter.MinLeft(meter.Count, d => d.Kwh <= 250);   // from 17:00
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- AggregatingSortedDictionary
```

There are three more samples:
[averages, spread and price candles](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs),
[weather statistics](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs) and
[percentiles](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs).

## Quick tour

```csharp
var sales = new AggregatingSortedDictionary<DateOnly, decimal, SumMonoid<decimal>>
{
    [new(2026, 1, 2)] = 120m, [new(2026, 1, 5)] = 80m, [new(2026, 1, 7)] = 200m, [new(2026, 1, 9)] = 50m,
};

decimal all   = sales.Aggregate();                                          // 450, O(1)
decimal week  = sales.AggregateBetween(new(2026, 1, 3), new(2026, 1, 8));   // 80 + 200 = 280
decimal first = sales.AggregateRange(0, 2);                                 // 120 + 80 = 200
sales[new(2026, 1, 4)] = 30m;                                               // O(log n), updates every aggregate
int days = sales.MaxRight(0, total => total <= 250);                        // 3: the first three days total 230

var peaks = new AggregatingSortedDictionary<DateTime, double, MaxMonoid<double>>();
```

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

With 100,000 keys, summing a random range is about 60 times faster than a binary search and loop over a `SortedList`,
and 16 to 19 times faster when updates are mixed in. For ranges of a few dozen entries, the `SortedList` wins.

| Operation | N | AggregatingSortedDictionary | IndexableSortedDictionary + loop | SortedList + loop | Other |
| --- | ---: | ---: | ---: | ---: | --- |
| Window of 64 entries | 1,000 | 123 ns | 161 ns | 92 ns | **86 ns** static `SegmentTree` |
| Window of 64 entries | 100,000 | 299 ns | 382 ns | **110 ns** | 146 ns static `SegmentTree` |
| Window of 64 entries | 1,000,000 | 543 ns | 696 ns | **128 ns** | 218 ns static `SegmentTree` |
| Random window (N / 3 entries on average) | 1,000 | **131 ns** | 709 ns | 302 ns | 138 ns static `SegmentTree`; 7,760 ns `SortedDictionary` LINQ |
| Random window | 100,000 | 439 ns | 110,800 ns | 28,200 ns | **268 ns** static `SegmentTree`; 1,750,000 ns LINQ |
| Random window | 1,000,000 | 1,330 ns | 2,447,000 ns | 323,000 ns | **346 ns** static `SegmentTree`; 118,000,000 ns LINQ |
| 10% add or remove a key, 90% sum a window of N / 10 entries | 1,000 | 151 ns | 176 ns | **106 ns** | |
| 10% add or remove, 90% sum | 100,000 | **452 ns** | 24,100 ns | 7,190 ns | |
| 10% add or remove, 90% sum | 1,000,000 | **1,290 ns** | 775,000 ns | 96,700 ns | |
| 90% add or remove, 10% sum | 1,000 | 210 ns | 190 ns | **140 ns** | |
| 90% add or remove, 10% sum | 100,000 | **451 ns** | 3,280 ns | 8,390 ns | |
| 90% add or remove, 10% sum | 1,000,000 | **874 ns** | 77,300 ns | 339,000 ns | |

Finding every value over a limit, in a window of a tenth of the entries:

| Matches | N | `EnumerateAtLeastBetween` | `EnumerateBetween` + test | SortedList + loop |
| --- | ---: | ---: | ---: | ---: |
| 0.1% of the window | 1,000 | 114 ns | 206 ns | **88 ns** |
| 0.1% (about 10) | 100,000 | **2,250 ns** | 28,300 ns | 8,330 ns |
| 0.1% (about 100) | 1,000,000 | **42,900 ns** | 701,000 ns | 90,400 ns |
| 50% of the window | 1,000 | 389 ns | 209 ns | **118 ns** |
| 50% | 100,000 | 97,800 ns | 52,600 ns | **51,600 ns** |
| 50% | 1,000,000 | 1,225,000 ns | 997,000 ns | **559,000 ns** |

[How these were measured](benchmarks.md)

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Source](../src/Lacuna.Collections/AggregatingSortedDictionary.cs) · [All structures](../README.md#whats-included)
