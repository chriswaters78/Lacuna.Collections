# Finding values above or below a limit

"When did the river first reach the alert level?" "List every hour the CPU was over 70%." `ThresholdSearchExtensions`
answers these without scanning, on an [`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md) or a
[`SegmentTree`](segment-tree.md).

What you can search for depends on what the collection keeps:

| It keeps | You can find values that are |
| --- | --- |
| `MaxMonoid<T>` | at least a limit |
| `MinMonoid<T>` | at most a limit |
| `AnyMonoid` | `true` |

## In a dictionary

```csharp
var highs = new AggregatingSortedDictionary<DateTime, decimal, MaxMonoid<decimal>>();
var lows  = new AggregatingSortedDictionary<DateTime, decimal, MinMonoid<decimal>>();
// … the same water levels in both, every half hour from 06:00 …

highs.TryGetFirstAtLeast(2.50m, out var alert);              // 09:00: MaxRight(0, max => max < 2.50m)
highs.TryGetFirstAtLeast(2.50m, quarterPastTen, out var back);  // 11:30: the first at or after 10:15
highs.TryGetLastAtLeast(2.50m, eleven, out var last);        // 10:00: the last at or before 11:00
highs.TryGetFirstAtLeast(highs.Aggregate(), out var peak);   // 09:30: the first reading at the maximum
lows.TryGetFirstAtMost(2.20m, peak.Key, out var normal);     // 13:00: back to normal after the peak
int i = highs.IndexOfFirstAtLeast(2.50m, startIndex: 10);    // by index: 11 (11:30), or -1 if there is none
```

| Member | Time | Notes |
| --- | --- | --- |
| `IndexOfFirstAtLeast(TValue threshold)`, `IndexOfFirstAtLeast(TValue threshold, int startIndex)` | O(log n) | `MaxMonoid`. The first entry at or after `startIndex` with a value `≥ threshold`. `startIndex` may equal `Count` |
| `IndexOfLastAtLeast(TValue threshold)`, `IndexOfLastAtLeast(TValue threshold, int startIndex)` | O(log n) | `MaxMonoid`. The last entry at or before `startIndex` with a value `≥ threshold`. `startIndex` must be less than `Count`, or -1 when empty |
| `TryGetFirstAtLeast(TValue threshold, out entry)`, `TryGetFirstAtLeast(TValue threshold, TKey fromKey, out entry)` | O(log n) | `MaxMonoid`. The entry with the smallest key `≥ fromKey` and a value `≥ threshold` |
| `TryGetLastAtLeast(TValue threshold, out entry)`, `TryGetLastAtLeast(TValue threshold, TKey throughKey, out entry)` | O(log n) | `MaxMonoid`. The entry with the largest key `≤ throughKey` and a value `≥ threshold` |
| `IndexOfFirstAtMost`, `IndexOfLastAtMost`, `TryGetFirstAtMost`, `TryGetLastAtMost` | O(log n) | `MinMonoid`. The same overloads, for a value `≤ threshold` |
| `EnumerateAtLeast(TValue threshold)`, `EnumerateAtLeastRange(TValue threshold, int index, int count)`, `EnumerateAtLeastBetween(TValue threshold, TKey lowerKey, TKey upperKey)` | O((k + 1) log n) for k matches | `MaxMonoid`. Every entry with a value `≥ threshold` (or NaN), in key order |
| `EnumerateAtMost`, `EnumerateAtMostRange`, `EnumerateAtMostBetween` | O((k + 1) log n) | `MinMonoid`. The same overloads, for a value `≤ threshold` (or NaN) |
| `IndexOfFirstTrue`, `IndexOfLastTrue`, `TryGetFirstTrue`, `TryGetLastTrue` | O(log n) | `AnyMonoid`. The same overloads as the `AtLeast` searches, without a threshold: the first or last entry whose value is `true` |
| `EnumerateTrue()`, `EnumerateTrueRange(int index, int count)`, `EnumerateTrueBetween(TKey lowerKey, TKey upperKey)` | O((k + 1) log n) | `AnyMonoid`. Every entry whose value is `true` |

The methods that return an index give -1 when nothing matches, like `List<T>.FindIndex`. The `TryGet` methods return
`false`. A `NaN` value counts as a match for any limit, so it shows up in the results and doesn't hide other matches.

## In a segment tree

The same methods work by position. There are no `TryGet` versions, because a position has no key to return.

```csharp
var peaks = new SegmentTree<int, MaxMonoid<int>>(cpu);
int first = peaks.IndexOfFirstAtLeast(70);                  // MaxRight(0, max => max < 70), or -1
int last  = peaks.IndexOfLastAtLeast(70, startIndex: 12);   // MinLeft(13, max => max < 70) - 1, or -1
foreach (var (hour, load) in peaks.EnumerateAtLeast(70, 9..17)) { }   // every hour at 70% or more, 09:00-17:00

var quiet = new SegmentTree<int, MinMonoid<int>>(cpu).EnumerateAtMost(10);   // every hour at 10% or less
var nights = new SegmentTree<bool, AnyMonoid>(conference);
int next = nights.IndexOfFirstTrue(7);                      // the first true at or after index 7, or -1
var all  = nights.EnumerateTrue();                          // every true element
```

## Finding every match

`EnumerateAtLeast`, `EnumerateAtMost` and `EnumerateTrue` list every match in order, skipping the stretches that can't
contain one:

```csharp
// The gauge from the threshold searches, with the late 12:45 reading.
foreach (var (time, level) in highs.EnumerateAtLeastBetween(2.50m, nine, five))
    Console.WriteLine($"{time:HH:mm} {level:F2} m");   // 09:00 2.55, 09:30 2.70, 10:00 2.65, 11:30 2.52, 12:45 2.58

// The same with the primitive, which takes any test: one predicate for summaries and values alike.
var same = highs.EnumerateMatchesBetween(nine, five, max => max >= 2.50m);
```

`EnumerateMatches` is the general version, and takes any test. The same test is used on single values and on whole
stretches, so it must never be false for a stretch that contains a match. `max => max >= 2.50m` is safe with
`MaxMonoid`, because if any value reaches the limit, so does the maximum.

This is much faster than a scan when matches are rare. When half the values match, an ordinary loop is faster.

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Sample](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs) · [All structures](../README.md#whats-included)
