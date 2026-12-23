# `AggregatingSortedDictionary<TKey, TValue, TOp>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`AggregatingSortedDictionary<TKey, TValue, TOp>`](../aggregating-sorted-dictionary.md).

## How it works

`IndexableSortedDictionary` with range aggregates: it also answers "combine the values of every key in this range"
in O(log n), for any `IMonoid<T>`, while keys are added and removed anywhere. `SegmentTree<T, TOp>` does range
aggregates too, but over a fixed sequence of positions. This type does them over a changing set of sparse keys:
timestamps, prices, dates, version numbers.

- **Range aggregates:** `Aggregate()` over every value in O(1); `AggregateBetween` over an inclusive range of keys
  and `AggregateRange` over a range of indexes in O(log n).
- **Searches on running totals:** `MaxRight` and `MinLeft`, as in `SegmentTree`: "how far from here until the total
  passes a budget", forwards or backwards, in O(log n).
- **Everything else** `IndexableSortedDictionary` has, with the same names, exceptions and costs, except
  by-reference access (see Design choices).

## Searches by index and by key

`MaxRight` and `MinLeft` have `SegmentTree`'s rules: the predicate must be true for the identity, and *monotone*
(once false for a range, false for every longer one). They call it O(log n) times. Both work by index:
`LowerBound(key)` turns a key into a start, and `GetKeyAtIndex` turns the answer back into a key.

For a dictionary of counts or weights summed with `SumMonoid<TWeight>` (any `INumber<TWeight>`), the extension
methods in `OrderStatisticExtensions` name the usual order statistics (see
[Order statistics and percentiles](../order-statistics.md)). Each is a few lines over the members above.

For a dictionary that keeps the maximum with `MaxMonoid<TValue>`, or the minimum with `MinMonoid<TValue>`,
`ThresholdSearchExtensions` finds the entries whose value is at least, or at most, a threshold (see
[Threshold searches](../threshold-searches.md)). The methods by index follow `List<T>.FindIndex` and `FindLastIndex`: the
same start indexes and exceptions, and -1 when there is no such entry. The methods by key follow `TryGetCeiling` and
`TryGetFloor`: the key (`fromKey` going forwards, `throughKey` going backwards) is inclusive and need not be present, and they return `false` when there is no such entry.
The `Enumerate` methods list every such entry in a whole dictionary, a range of indexes or an inclusive range of keys,
and the `True` methods do the same for the `true` values of a dictionary that keeps `AnyMonoid`: the first, the last,
or every one (see [Finding every match](../threshold-searches.md#finding-every-match)).

## Order statistics and percentiles

An order-statistic tree answers "what is the k-th smallest?" (select) and "how many are at most x?" (rank). Key the
dictionary by the value and store a count, with `SumMonoid`: the running total of the counts is the rank.

These are the extension methods in `OrderStatisticExtensions`, and they are nothing more than `SumMonoid` with the
dictionary's own searches. Select is `MaxRight` on the running total: `GetKeyAtRank(k)` is
`GetKeyAtIndex(MaxRight(0, count => count < k))`, and `GetQuantile(p)` is the same with k = p · N. Rank is a prefix
aggregate: `WeightAtOrBelow(x)` is `AggregateRange(0, UpperBound(x))`, the same as `AggregateBetween(min, x)`. They
use only public members, so they can't break the dictionary, and the same pattern works by hand for any other
monoid. They define the edge cases once: an empty window throws `InvalidOperationException` from `GetQuantile` and
`GetMedian`, a rank or fraction out of range throws `ArgumentOutOfRangeException`, and `RemoveWeight` refuses to
take a count below zero. Weights set through the indexer are not checked: a zero weight is never selected, and a
negative one makes the answers meaningless.

`GetQuantile` takes a `decimal` or a `double`. Use `decimal` with counts: 0.07m · 100 is exactly 7, but the
`double` nearest 0.07 is a little more, so `GetQuantile(0.07)` returns the 8th of 100 items, not the 7th. The result
is always a key, never an interpolation between two, so the keys need not be numbers.

Select and rank are each O(log n), and n is the number of *distinct* values, so a million requests at a few hundred
distinct latencies cost a few hundred entries. A sliding window adds new observations and subtracts expiring ones.
Counts can be any non-negative weights, such as bytes or tonnes, which gives weighted percentiles and a weighted median.
With whole counts, [`SortedBag<T>`](../sorted-bag.md) wraps all of this with a collection's names: `Add(x)`,
`Remove(x)`, `GetAt(i)`, `CountBelow(x)`, `GetQuantile(p)`. For a plain multiset that keeps every copy,
`IndexableSkipList<T>` is already an order-statistic structure: its index is the rank, `IndexOf`/`LowerBound` give
rank and `this[k]` gives select.

What this can't do is a percentile of the values in a *window of other keys*, such as the median latency between 09:00
and 10:00 when the key is time: that needs a structure keyed by time whose summaries are sorted lists (a merge-sort
tree) or a sketch.

## Threshold searches

"When did the river first reach the alert level after 10:15?" A stretch of readings has none at or above a level
exactly when its maximum is below it, so with `MaxMonoid` the first reading that reaches it is `MaxRight` on the
running maximum, in O(log n) however far it is. "At or below" is the same search on the running minimum, with
`MinMonoid`. `ThresholdSearchExtensions` names these searches and their mirror images, by index and by key, and
`IndexOfFirstTrue`, `IndexOfLastTrue`, `TryGetFirstTrue` and `TryGetLastTrue` do the same for the `true` values with
`AnyMonoid`. The same names work on a [`SegmentTree`](../segment-tree.md), by
index, except the `TryGet` forms: a tree position has no key to return, and `tree[i]` is O(1).

They use only public members, like the order-statistic recipes. The threshold comes first, as the item does in
`List<T>.IndexOf(item, index)`, so that `int` values and an `int` start index can't be swapped by accident. A
threshold beyond the monoid's identity (`MinValue` for the maximum, `MaxValue` for the minimum, or ∓∞) is met by every
value, and a NaN threshold throws. Both monoids propagate NaN, so a search can't see past a NaN value: it counts as
meeting every threshold. Only these pairings can be searched: a running maximum can't tell where the first value at
most x is. To search both ways on one dictionary, write a monoid over a value that keeps both.

## Finding every match

"Every reading at or above the alert level between 09:00 and 17:00" asks for all the matches, not the first one.
Scanning the window costs O(m) for m readings. `EnumerateMatches` costs O(log n) per match, because a stretch of
readings whose maximum is below the level can't hold one, and the skip list keeps the maximum of every stretch it links.

The search walks the skip list as `MaxRight` does. At each node it takes the highest link that stays inside the
range. If the predicate rules out the link's summary, it jumps past the whole link; otherwise it drops a level. At the
bottom it tests the entry's own value. This is the third standard query on an augmented structure:
`AggregateRange` folds a range, `MaxRight` finds where a running aggregate crosses a boundary, which is the *first*
match, and `EnumerateMatches` finds *every* match. `IntervalTree` does the same with its max-endpoint summary:
`EnumerateOverlapping` skips every subtree whose largest end point lies before the query. Here the summary is whatever
`TOp` computes, and the pruning test is the caller's.

The one predicate is used two ways, on summaries and on single values, and has this contract:

- **Sound (required):** if it is false for a run's summary, it is false for every value in the run. Equivalently, if
  any value passes, the summary passes. `max >= x` with `MaxMonoid` (when no value is NaN), `min <= x` with `MinMonoid`, `b => b` with
  `AnyMonoid` and `s => s.Contains('q')` with string concatenation are all sound.
- **What is returned:** exactly the entries in the range whose own value passes, in key order, the same as filtering
  `EnumerateBetween`. Every entry returned has been tested on its own, so an unsound predicate never adds a wrong
  entry; it misses the entries in the runs it wrongly rules out.
- **Cost:** when the predicate is also *exact*, true for a run only if some value in it passes, every descent ends at
  a match, so k matches cost O((k + 1) log n) expected predicate calls. The tests measure under 3 (k + 1) log₂ n. A
  sound but loose predicate, such as "the run's `MinMaxMonoid` span meets [lo, hi]" for a value in a band, also
  descends into runs with no match. It still tests each link at most once, about 4/3 calls per entry, so it is never
  worse than a constant times the scan.
- **Never the identity:** the predicate only sees runs that hold at least one entry of the range, so unlike
  `MaxRight`'s it need not accept the identity.

The results come lazily, from a struct enumerable that doesn't allocate, like `EnumerateBetween`'s: the predicate runs
as you enumerate. Adding or removing an entry afterwards makes enumerating throw. Changing a value is allowed, and
entries not yet reached are tested with their current values. There is no index form: `IndexOfKey(match.Key)` costs
O(log n), which keeps the same bound.

The recipes in `ThresholdSearchExtensions` are `EnumerateAtLeast` with `MaxMonoid`, `EnumerateAtMost` with
`MinMonoid` and `EnumerateTrue` with `AnyMonoid`, each for a whole dictionary, a range of indexes and an inclusive
range of keys. The threshold tests are written `!(v < x)` and `!(v > x)`, not `v >= x`: both monoids propagate NaN,
`NaN >= x` is false, and the plain test would skip every run that holds a NaN, real matches included. A NaN value is
returned instead, as it counts as meeting every threshold in the other searches too.

## Design choices

- **The values are the monoid's elements.** The alternative is a policy that maps each entry to a separate
  summary type, as finger trees do. That would make every declaration long, and the ready-made monoids would
  need adapters. To aggregate something richer than a number, store a value type that is its own summary, as
  the shop takings example does with `Sales`.
- **The same skip list as `IndexableSortedDictionary`, with no extra memory.** Each upper-level link already
  stores how many entries it skips. It now also stores the combination of their values, in the slot's `Value`
  field, which `IndexableSortedDictionary` leaves unused. The back links that `MinLeft` follows use the unused
  `Prev` field. The skip list is an internal engine shared by both types, with the summary upkeep compiled out
  of `IndexableSortedDictionary`.
- **Summaries are recomputed, not adjusted.** A general monoid has no inverse, so a changed summary is
  recomputed from the level below: about 4 `Combine` calls per level, 2.5 log₂ n per update at 65,536 entries.
  The tests count them.
- **No by-reference access.** A write through a `ref` would skip updating the summaries, so there is no
  `…Marshal` class. Values change through the indexer setter and `SetValueAtIndex`, in O(log n).
- **The total is cached.** `Aggregate()` is O(1): the total is refreshed from the top level after each change.
- **Values are combined in key order.** The operation need not be commutative. The tests run every operation
  with string concatenation, which fails if anything is combined out of order.
- **Expected, not worst-case, bounds.** As with every skip list here. A balanced tree would give worst-case
  bounds, but would need every operation (floor, rank, range removal, bulk build, views) written again.

## .NET conventions

- Everything listed for `IndexableSortedDictionary`: the same interfaces, constructors, exceptions, nullable
  annotations and enumerators.
- The monoid is a struct type argument constrained to `IMonoid<TValue>`, as in `SegmentTree<T, TOp>`, so
  `Combine` is a direct, usually inlined call, and it stays trimming- and AOT-safe. The ready-made monoids work
  as they are: `AggregatingSortedDictionary<DateTime, double, MaxMonoid<double>>`.
- `MaxRight`, `MinLeft` and `AggregateRange` have `SegmentTree`'s names, parameters and exceptions.
- `EnumerateMatches`, `EnumerateMatchesRange` and `EnumerateMatchesBetween` take the same ranges and throw the same
  exceptions as `EnumerateRange`, `EnumerateBetween` and `AggregateRange`, with the predicate last as in `MaxRight`.
  Like `EnumerateBetween` they return a struct enumerable with a struct enumerator that checks the version.
- The methods by key and by index have different names. With `int` keys, `Aggregate(TKey, TKey)` and
  `Aggregate(int, int)` would have the same signature, and C# would silently pick the index one.
  `IndexableSortedDictionary` avoids this the same way (`CountBetween` against `EnumerateRange`).
- The debugger shows the aggregate above the `[key] value` rows.

## Benchmark notes

The structure's page has a [short comparison with .NET](../aggregating-sorted-dictionary.md#performance). These are the full results.

`int` keys (N distinct even keys) with `long` values, summed over a window of keys, with `SumMonoid<long>`.
Compared with `SortedList<int, long>` with a hand-written binary search and a loop over the window (the baseline: the
fastest BCL option), with `IndexableSortedDictionary.EnumerateBetween` and a loop (the same skip list without
summaries), with a LINQ `Where` and `Sum` over a `SortedDictionary`, and with a static `SegmentTree` over the sorted
keys, which answers fast but can't take a new key. Per operation. These classes were run on their own, after the
rest of the suite, on the same machine. `AggregateBetween` now makes two passes rather than three (a search for the
lower key, then a fold that stops at the upper key by itself), and its figures for windows of 64 entries and for random
windows up to 100,000 entries come from a later run after that change; in that run `SortedList` took 86, 126 and
156 ns on the narrow windows and 310 and 26,200 ns on the random ones. The rest, including the mixed workloads, which
also call `AggregateBetween`, are from before it.

No query allocates.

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

**Use it when** keys come and go and you need aggregates over wide ranges of them. At 100,000 keys a random window
sum is about 60× faster than `SortedList`'s binary search and loop, and 16–19× faster in the mixed workloads; at a million
keys the gap is 75–390×. The cost grows with log n, not with the window.

**Don't use it when**

- the windows are narrow (tens of entries): the summaries don't help, and `SortedList`'s binary search and loop is
  2.5–4× faster at 100,000 entries and more, if the keys change rarely;
- the keys never change: a `SegmentTree` over the sorted keys, with a binary search to find each end, is about
  1.6× faster on wide windows at 100,000 keys and nearly 4× at a million;
- the collection is small: at 1,000 entries `SortedList` is 1.4–1.5× faster in the mixed workloads.

Keeping the summaries costs something on every update: in the 90% update mix at 1,000 entries this type was about
10% slower than `IndexableSortedDictionary`, within that run's noise. Use that type when you don't need aggregates.

**Finding every match** (`AggregatingSortedDictionaryEnumerateMatchesBenchmarks`): every entry with a value at least a
threshold in a window of N / 10 entries, values uniform in [0, 1000), with `MaxMonoid<long>`. `EnumerateAtLeastBetween`
against the same dictionary's `EnumerateBetween` with a test, and the baseline, `SortedList` with a binary search and a
loop. Times are per window, from a short run of this class alone.

| Matches | N | `EnumerateAtLeastBetween` | `EnumerateBetween` + test | SortedList + loop |
| --- | ---: | ---: | ---: | ---: |
| 0.1% of the window | 1,000 | 114 ns | 206 ns | **88 ns** |
| 0.1% (about 10) | 100,000 | **2,250 ns** | 28,300 ns | 8,330 ns |
| 0.1% (about 100) | 1,000,000 | **42,900 ns** | 701,000 ns | 90,400 ns |
| 50% of the window | 1,000 | 389 ns | 209 ns | **118 ns** |
| 50% | 100,000 | 97,800 ns | 52,600 ns | **51,600 ns** |
| 50% | 1,000,000 | 1,225,000 ns | 997,000 ns | **559,000 ns** |

With few matches at 100,000 and 1,000,000 keys it is 12–16× faster than scanning the same dictionary and 2–4× faster
than `SortedList`'s loop; at 1,000 keys the windows are too short to gain and `SortedList` is 1.3× faster. When half
the window matches, every link holds a match, so the search descends everywhere and calls the predicate about 4/3
times per entry: 1.2–1.9× slower than the dictionary's own scan, and 2–3× slower than `SortedList`. Use it when
matches are sparse. The recipe allocates its predicate once per call (80 bytes); the search itself allocates nothing.

`--filter "*AggregatingSortedDictionary*"`
