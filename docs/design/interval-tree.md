# `IntervalTree<TKey, TValue>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`IntervalTree<TKey, TValue>`](../interval-tree.md).

## How it works

A balanced binary search tree of intervals, each with a value. It answers "what overlaps this
range?", "what covers this point?" and "does anything clash?" without scanning every entry.
Entries are kept in (start, end) order, and each node also records the largest end point in its
subtree, so a query skips every subtree that ends too early and stops at the first interval that
starts too late.

## Cost of a query

**About the query bound.** Listing k matches costs O(min(n, (k + 1) log n)) in the worst case. When
the matches sit close together in start order, which is the usual case for bookings and dated
records, it is much closer to O(log n + k). The worst case is a few long intervals scattered among
many short ones that end before the query. A guaranteed O(log n + k) needs a different structure,
such as a priority search tree or a centred interval tree, which would cost more to update and
would not return results in sorted order.

## Interval semantics

Each tree fixes whether intervals include their end point, through the `IntervalBounds` passed to
the constructor:

- `Add` throws `ArgumentException` when `start > end`, and also when `start == end` for a half-open
  tree. An empty interval could never be found by any query, so storing one is almost always a
  data bug, and the tree reports it straight away rather than hiding it.
- Query ranges follow the same bounds. `start > end` throws `ArgumentException`; an empty half-open range such as
  `EnumerateOverlapping(t, t)` matches nothing (use `EnumerateContaining(t)` for an instant).
- `Interval<TKey>` is a small readonly struct with `Start`, `End`, `Overlaps`, `Contains` and
  `IsEmpty`, plus equality, `Deconstruct` and a `ToString()` of the form `Start..End`. Its methods take the
  bounds and an optional comparer, so it can be used on its own.

## Design choices

- **AVL, not red-black.** Every insert and remove has to walk back to the root anyway to keep the
  max-end values correct, so red-black's main advantage (O(1) rotations that can stop early) is lost.
  AVL trees are shallower (at most about 1.44 log₂ n, against 2 log₂ n), which makes every query
  faster. The walk back up stops early once a node's height and max end are unchanged. A
  deterministic tree also gives repeatable performance, unlike a treap or skip list.
- **Parent links instead of an explicit stack.** Each node links to its parent, so the in-order
  enumerator and the query enumerator are small structs that hold a single node.
  They need no stack, no `ArrayPool` rental and no height bound, and `foreach` allocates nothing.
  Each query step searches on from that node, climbing through parent links.
- **One query routine for both bounds.** Overlapping a range and containing a point are both "start
  before X and end after Y". Only strictness changes between half-open and closed, so a single
  pruned search serves all six query methods.
- **Duplicates allowed, insertion order kept.** As in `IndexableSkipList<T>`, an equal interval goes
  after the existing ones, so `Remove` takes out the earliest match and enumeration is
  deterministic.
- **Removing a node with two children** copies its in-order successor's entry into it and unlinks the
  successor. Enumerators are versioned, so no external reference to a node can see the change.
- **No `CountOverlapping`.** An O(log n) count needs a second index ordered by end point, which would
  double the memory and the update cost. Counting the matches is as fast as enumerating them.
- **The default comparer is devirtualized for value types**, as in `IndexableSkipList<T>`.

## .NET conventions

- Implements `ICollection<KeyValuePair<Interval<TKey>, TValue>>`, `IReadOnlyCollection<…>` and non-generic
  `ICollection`, so it supports collection initializers (`{ { 9, 17, "day shift" } }`), LINQ and deconstruction
  (`foreach (var (interval, value) in tree)`). Each entry is a `KeyValuePair` whose `Key` is the interval. Both
  deconstruct, so a clash found by `TryGetFirstOverlapping` unpacks as `var ((start, end), value) = clash;`.
- Constructors take the bounds, then an optional key comparer and an optional value comparer, so name the one you
  set: `new IntervalTree<int, string>(IntervalBounds.Closed, valueComparer: StringComparer.Ordinal)`. A `null`
  comparer means `Comparer<TKey>.Default` or `EqualityComparer<TValue>.Default`. Argument validation throws the
  BCL's exception types.
- Versioned struct enumerators throw `InvalidOperationException` after a change. Nullable annotations, XML docs
  on every public member, a `DebuggerDisplay` and a debugger type proxy.
- Not thread safe, like the other `System.Collections.Generic` types.

## Benchmark notes

The structure's page has a [short comparison with .NET](../interval-tree.md#performance). These are the full results.

N half-open bookings with `int` keys: random starts over `[0, 10N)` and lengths from 1 to 49, so about 2.5 bookings
cover any point. The baseline is a `List` of bookings scanned in full. The third column is an array sorted by start
that looks back only 49 places before the query, which works only because every booking here is shorter than 50.
Per operation unless marked total.

| Operation | N | IntervalTree | List scan | Sorted by start, bounded length |
| --- | ---: | ---: | ---: | ---: |
| Clash check: anything overlapping a 5-wide window? | 1,000 | 11.2 ns | 194 ns (stops at the first hit) | **7.6 ns** |
| Clash check | 100,000 | 70 ns | 66,300 ns | **40 ns** |
| Stabbing query: everything containing a point | 1,000 | 30 ns | 832 ns | **9.8 ns** |
| Stabbing query | 100,000 | 125 ns | 218,000 ns | **47 ns** |
| Overlap query: everything overlapping a 100-wide window (about 12 matches) | 1,000 | 96 ns | 956 ns | **14 ns** |
| Overlap query | 100,000 | 250 ns | 216,000 ns | **63 ns** |
| Churn step: remove the oldest booking, add a new one | 1,000 | 213 ns | **84 ns** | – |
| Churn step | 10,000 | **289 ns** | 1,160 ns | – |
| Churn step | 100,000 | **533 ns** | 14,200 ns | – |
| Build from N bookings (total) | 100,000 | 17.2 ms / 6.1 MB (`Add`); 14.6 ms / 9.9 MB (constructor) | **0.45 ms / 3.0 MB** | – |

**Use it when** intervals have no small upper bound on their length and the set changes. At 100,000 bookings
queries are 850–1,750× faster than a scan, and from about 10,000 entries updates are too.

**Don't use it when**

- every interval is known to be short and the set rarely changes: an array sorted by start, searched with a
  binary search and a bounded look-back, was 1.5–7× faster here. That trick breaks as soon as one interval is long;
- the set is small (around 1,000) and changes constantly: removing from a `List` is a fast `memmove`;
- you build once and query a handful of times: building costs about 40× filling a list.

`--filter "*IntervalTree*"`
