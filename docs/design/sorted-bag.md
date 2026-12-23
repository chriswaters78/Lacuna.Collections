# `SortedBag<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`SortedBag<T>`](../sorted-bag.md).

## How it works

A sorted multiset that keeps each distinct value once with a count of its copies, and answers order statistics over
the copies: the k-th smallest, how many are below a value, quantiles and the median, each in O(log d) for d distinct
values, however many copies there are. A million latencies in whole milliseconds, or a day's game scores, are a few
hundred entries.

- **Counts:** `Add(x)` and `Add(x, n)`, `Remove(x)` and `Remove(x, n)`, `SetCount(x, n)` and `CountOf(x)`, each
  O(log d). A value leaves the bag when its count reaches zero.
- **Order statistics over the copies:** `GetAt(i)` (the copy at position i), `CountBelow(x)` and `CountAtOrBelow(x)`
  (the rank), `CountBetween(a, b)`, `GetQuantile(p)` (nearest rank) and `GetMedian()`, each O(log d).
- **Sorted-set lookups:** `Min`, `Max`, floor, ceiling, predecessor and successor, and `RemoveBetween`.

It is a thin wrapper over an `AggregatingSortedDictionary<T, long, SumMonoid<long>>` and the
[order-statistic recipes](../order-statistics.md), with the names and checks of a collection of values.

## Design choices

- **Counted, not one entry per copy.** That is the point of the type, and what sets it apart from
  `IndexableSkipList<T>`, which is already a multiset with rank and select over every copy (see
  [Using it as a sorted multiset](../indexable-skip-list.md)). Counting pays off when values repeat: the
  structure is as big as the number of distinct values. When they seldom repeat, or every element must be kept as
  added (the comparer looks at only part of it), use the skip list.
- **Equal values share one entry, which keeps the first one added.** `TryGetValue` returns it.
- **A wrapper, not a new structure.** The summaries, searches and recipes already exist and are tested; the bag adds
  names, argument checks and `long` counts, and its own exceptions ("The bag is empty.").
- **Counts are `long` and checked.** A sliding window of a long-running service can pass `int.MaxValue`
  observations; adding past `long.MaxValue` throws `OverflowException` and changes nothing.
- **Removing more copies than there are removes them all.** `Remove(x, n)` returns how many it removed, as
  `Remove(x)` returns whether it removed one, rather than throwing. `RemoveWeight`, on the dictionary, throws
  instead, because a weight that does not match usually means a bug.
- **Whole counts only.** Weights such as bytes or money stay with the dictionary and the
  [order-statistic recipes](../order-statistics.md), which take any number type.

## .NET conventions

- Implements `IReadOnlyCollection<KeyValuePair<T, long>>`: it enumerates what it stores, as a dictionary of counts
  does, so enumeration costs O(d), not O(copies). `Count` is that number of entries; `TotalCount` counts copies.
- `Add(T)` makes collection initializers work: `new SortedBag<int> { 3, 1, 3 }` holds two values and three copies.
- `bool Remove(T)` follows `ICollection<T>.Remove`; the overloads with a count return counts instead.
- Constructors accept the same calls as `SortedSet<T>`'s, and `Min`, `Max`, `TryGetValue` and the floor and
  ceiling methods behave as theirs do.
- Order-statistic names follow the recipes and `IndexableSkipList<T>`: `GetAt`, not an indexer, since an indexer
  on a bag reads as a count lookup; and no `Select`, which would collide with LINQ.
- Adding a value or removing one invalidates enumerators. Changing a count does not, as setting an existing key's
  value in a `Dictionary<TKey, TValue>` does not.
- The debugger shows `Count` and `TotalCount`, and the values as `[value] count` rows.

## Benchmark notes

The structure's page has a [short comparison with .NET](../sorted-bag.md#performance). These are the full results.

A sliding-window 95th percentile: each step removes the oldest observation, adds a new one and reads p95 (nearest
rank). The window holds W observations drawn uniformly from D distinct values. Compared with `SortedDictionary<int,
long>` of counts and a walk over the counts to the rank (the baseline: what is usually written with the BCL), and with
`IndexableSkipList<int>` holding every copy, whose index is the rank. Per step, from a run of this class alone.

Each step allocates 32–57 bytes, the predicate of the quantile search.

| W observations | D distinct values | SortedBag | IndexableSkipList of every copy | SortedDictionary of counts + walk |
| ---: | ---: | ---: | ---: | ---: |
| 10,000 | 100 | **166 ns** | 419 ns | 548 ns |
| 10,000 | 10,000 | 993 ns | **481 ns** | 50,200 ns |
| 1,000,000 | 100 | **183 ns** | 725 ns | 545 ns |
| 1,000,000 | 10,000 | **786 ns** | 2,990 ns (±30%) | 85,400 ns |

**Use it when** values repeat: with 100 distinct values it is 3× faster than both alternatives, at any window size,
and it holds 100 entries where the skip list holds a node per observation. With many distinct values it is still
50–100× faster than walking a `SortedDictionary`, whose cost grows with D.

**Don't use it when** values seldom repeat: with 10,000 observations of 10,000 possible values, most adds and removes
create or delete an entry, and `IndexableSkipList<T>` of every copy is 2× faster. Use the skip list, too, when you need
each element as it was added.

`--filter "*SortedBag*"`
