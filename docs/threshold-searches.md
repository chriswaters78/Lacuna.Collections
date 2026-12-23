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

Hourly river levels in metres, where 2.5 is the level for a flood alert:

```csharp
using Lacuna.Collections;

var levels = new AggregatingSortedDictionary<TimeOnly, decimal, MaxMonoid<decimal>>
{
    [new(8, 0)] = 2.1m,
    [new(9, 0)] = 2.6m,
    [new(10, 0)] = 2.3m,
    [new(11, 0)] = 2.7m,
    [new(12, 0)] = 2.2m,
};

levels.TryGetFirstAtLeast(2.5m, out var first);
Console.WriteLine($"{first.Key:HH:mm}");    // 09:00: the first time it reached 2.5

levels.TryGetFirstAtLeast(2.5m, new(9, 30), out var next);
Console.WriteLine($"{next.Key:HH:mm}");     // 11:00: the first time from 09:30 onwards

levels.TryGetLastAtLeast(2.5m, out var last);
Console.WriteLine($"{last.Value} m");       // 2.7 m: the most recent reading over the limit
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
using Lacuna.Collections;

var cpu = new SegmentTree<int, MaxMonoid<int>>([12, 48, 71, 64, 93, 30]);

Console.WriteLine(cpu.IndexOfFirstAtLeast(70));       // 2: 71 is the first
Console.WriteLine(cpu.IndexOfLastAtLeast(70));        // 4: 93 is the last
Console.WriteLine(cpu.IndexOfFirstAtLeast(70, 3));    // 4: the first from position 3 onwards
Console.WriteLine(cpu.IndexOfFirstAtLeast(95));       // -1: there isn't one
```

## Finding every match

`EnumerateAtLeast`, `EnumerateAtMost` and `EnumerateTrue` list every match in order, skipping the stretches that can't
contain one:

```csharp
using Lacuna.Collections;

var levels = new AggregatingSortedDictionary<TimeOnly, decimal, MaxMonoid<decimal>>
{
    [new(8, 0)] = 2.1m,
    [new(9, 0)] = 2.6m,
    [new(10, 0)] = 2.3m,
    [new(11, 0)] = 2.7m,
};

foreach (var (time, level) in levels.EnumerateAtLeast(2.5m))
{
    Console.WriteLine($"{time:HH:mm} {level} m");
}

// Prints:
// 09:00 2.6 m
// 11:00 2.7 m
```

To look at only part of the day, use `levels.EnumerateAtLeastBetween(2.5m, new(8, 0), new(10, 0))`.

`EnumerateMatches` is the general version, and takes any test. The same test is used on single values and on whole
stretches, so it must never be false for a stretch that contains a match. `max => max >= 2.50m` is safe with
`MaxMonoid`, because if any value reaches the limit, so does the maximum.

This is much faster than a scan when matches are rare. When half the values match, an ordinary loop is faster.

## Performance

With 100,000 readings, about ten of them over the limit. Times are for one operation.

| Operation | `ThresholdSearchExtensions` | `SortedDictionary` | Result |
| --- | ---: | ---: | --- |
| Find the first reading over the limit after a key | 623 ns | 747 µs | **1,200× faster** |
| List every reading over the limit | 1.4 µs | 1.0 ms | **720× faster** |
| Change a reading | 576 ns | 82 ns | 7× slower |

This uses an `AggregatingSortedDictionary` with `MaxMonoid<int>`. It works best when few readings are over the limit.
When about half are, looping is faster.

[How these were measured](benchmarks.md) · [More results](design/aggregating-sorted-dictionary.md)

---

[Design notes](design/aggregating-sorted-dictionary.md) · [Sample](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs) · [All structures](../README.md#whats-included)
