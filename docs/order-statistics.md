# Medians, percentiles and ranks

`OrderStatisticExtensions` adds medians, percentiles and ranks to an
[`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md) that holds a count or weight for each value.

**If your counts are whole numbers, use [`SortedBag<T>`](sorted-bag.md) instead.** It does the same with a simpler API.
Use these methods when the weights are something else, such as tonnes or bytes, or when you already have the dictionary.

## Example

```csharp
// Request latencies in ms, with how many requests took each.
var latencies = new AggregatingSortedDictionary<int, long, SumMonoid<long>>
{
    [20] = 120, [25] = 260, [30] = 300, [40] = 150, [60] = 80, [90] = 50, [150] = 25, [400] = 10, [1200] = 5,
};

int p95 = latencies.GetQuantile(0.95m);           // 90 ms: the ⌈0.95 · N⌉-th smallest request
int tenth = latencies.GetKeyAtRank(10);           // 20 ms: the 10th smallest request
long fast = latencies.WeightAtOrBelow(100);       // 960 requests took at most 100 ms
latencies.AddWeight(800, 200);                    // a burst of slow requests: O(log n)
p95 = latencies.GetQuantile(0.95m);               // 800 ms
latencies.RemoveWeight(20, 100);                  // the oldest expire; a latency whose count reaches zero is removed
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

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Sample](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs) · [All structures](../README.md#whats-included)
