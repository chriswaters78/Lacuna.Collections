# Medians, percentiles and ranks

`OrderStatisticExtensions` adds medians, percentiles and ranks to an
[`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md) that holds a count or weight for each value.

**If your counts are whole numbers, use [`SortedBag<T>`](sorted-bag.md) instead.** It does the same with a simpler API.
Use these methods when the weights are something else, such as tonnes or bytes, or when you already have the dictionary.

## Example

How far do deliveries travel? Each entry is a distance in km and the tonnes that went that far.

```csharp
using Lacuna.Collections;

var tonnes = new AggregatingSortedDictionary<int, decimal, SumMonoid<decimal>>
{
    [5] = 2.5m,
    [20] = 4.0m,
    [50] = 1.5m,
    [120] = 2.0m,
};

Console.WriteLine(tonnes.GetMedian());            // 20: half of all the tonnes go 20 km or less
Console.WriteLine(tonnes.GetQuantile(0.90m));     // 120: nine tenths go 120 km or less
Console.WriteLine(tonnes.WeightAtOrBelow(50));    // 8.0 tonnes go 50 km or less

tonnes.AddWeight(5, 6.5m);                        // a big local delivery
Console.WriteLine(tonnes.GetMedian());            // 5
```

## Members

| Member | Time | Notes |
| --- | --- | --- |
| `GetKeyAtRank(TWeight rank)`, `IndexOfRank(TWeight rank)` | O(log n) | Select: the first key where the running weight reaches `rank` (1 is the smallest item, with counts). Throws if `rank` is not in (0, total] |
| `WeightBelow(TKey key)`, `WeightAtOrBelow(TKey key)` | O(log n) | Rank: the weight of the keys `<` or `≤` a key, like `LowerBound` and `UpperBound` by weight. Zero when empty |
| `GetQuantile(double p)`, `GetQuantile(decimal p)` | O(log n) | Nearest rank: the first key where the running weight reaches `p` × total, p in (0, 1]. Pass a `decimal` for exact ranks with counts |
| `GetMedian()` | O(log n) | The lower median, exactly. Throws `InvalidOperationException` when the total weight is zero, as `GetQuantile` does |
| `AddWeight(TKey key, TWeight weight)` | O(log n) | Adds the key if absent. Throws if `weight` is not positive and finite, or on overflow |
| `RemoveWeight(TKey key, TWeight weight)` | O(log n) | Removes the key when its weight reaches zero. Throws if the key is absent or holds less |

Pass percentiles as `decimal` (`0.95m`) when you're counting things. A `double` can't hold 0.07 exactly, so you might
get the 8th of 100 items when you wanted the 7th.

The result is always one of your values, never a point between two of them.

## Performance

With 10,000 different values. Times are for one operation.

| Operation | `OrderStatisticExtensions` | `SortedDictionary` | Result |
| --- | ---: | ---: | --- |
| Add weight to a value and take it away | 359 ns | 199 ns | 1.8× slower |
| Find the median | 31 ns | 17 µs | **540× faster** |
| Add up the weight at or below x | 152 ns | 16 µs | **110× faster** |

This uses an `AggregatingSortedDictionary` with `SumMonoid<long>`. If you add weights far more often than you ask
questions, a `SortedDictionary` is faster.

[How these were measured](benchmarks.md) · [More results](design/aggregating-sorted-dictionary.md)

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Sample](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs) · [All structures](../README.md#whats-included)
