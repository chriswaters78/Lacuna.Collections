# Lacuna.Collections

Useful generic data structures for .NET 11 that the base class library doesn't provide.

| Structure | What it's for |
| --- | --- |
| [`IndexableSkipList<T>`](src/Lacuna.Collections/IndexableSkipList.cs) | A sorted list with O(log n) insert, remove and search, plus O(log n) access by index and rank |
| [`DisjointSet<T>`](src/Lacuna.Collections/DisjointSet.cs) | A union-find over any element type, with near-constant amortized time per operation |
| [`BacktrackingDisjointSet<T>`](src/Lacuna.Collections/BacktrackingDisjointSet.cs) | A union-find over any element type whose unions can be undone, most recent first, back to a checkpoint |
| [`DoublyLinkedList<T>`](src/Lacuna.Collections/DoublyLinkedList.cs) | A linked list, optionally circular, with O(1) node moves and whole-list splices, range moves, splitting, rotation and a stable in-place sort |
| [`Deque<T>`](src/Lacuna.Collections/Deque.cs) | A double-ended queue: amortized O(1) add and remove at both ends, O(1) access by index, and inserts and removals that move only the shorter side |
| [`CircularBuffer<T>`](src/Lacuna.Collections/CircularBuffer.cs) | A fixed-capacity ring buffer that keeps the last N items: adding to a full buffer overwrites the oldest in O(1) and returns it, and the contents are readable as two spans without copying |
| [`FenwickTree<T>`](src/Lacuna.Collections/FenwickTree.cs) | A fixed-length array of numbers with O(log n) point update and O(log n) prefix or range sum |
| [`RangeFenwickTree<T>`](src/Lacuna.Collections/RangeFenwickTree.cs) | A fixed-length array of numbers with O(log n) add to a range and O(log n) range sum |
| [`SegmentTree<T, TOp>`](src/Lacuna.Collections/SegmentTree.cs) | A fixed-length sequence with O(log n) point update and O(log n) aggregate (sum, min, max, gcd, …) of any range |
| [`LazySegmentTree<T, TAction, TPolicy>`](src/Lacuna.Collections/LazySegmentTree.cs) | A fixed-length sequence with O(log n) update (add, assign, …) of a whole range and O(log n) aggregate of any range |
| [`IntervalTree<TKey, TValue>`](src/Lacuna.Collections/IntervalTree.cs) | A collection of intervals with values that finds every interval overlapping a range or containing a point without a scan |
| [`DictionaryExtensions`](src/Lacuna.Collections/DictionaryExtensions.cs) | Extension methods that give `Dictionary<TKey, TValue>` and its `AlternateLookup` a `GetOrAdd`, `AddOrUpdate` and `TryUpdate` that find the key once |
| [`IndexableSortedDictionary<TKey, TValue>`](src/Lacuna.Collections/IndexableSortedDictionary.cs) | A sorted dictionary with O(log n) floor and ceiling, rank and select, range queries and single-search updates |
| [`AggregatingSortedDictionary<TKey, TValue, TOp>`](src/Lacuna.Collections/AggregatingSortedDictionary.cs) | The same sorted dictionary, plus O(log n) aggregate (sum, min, max, …) of the values in any range of keys, and searches on running totals |
| [`OrderStatisticExtensions`](src/Lacuna.Collections/OrderStatisticExtensions.cs) | Extension methods that make an `AggregatingSortedDictionary` of counts or weights an order-statistic tree: select, rank, quantiles and the median in O(log n) |
| [`ThresholdSearchExtensions`](src/Lacuna.Collections/ThresholdSearchExtensions.cs) | Extension methods that find the first or last entry of an `AggregatingSortedDictionary` or `SegmentTree` with `MaxMonoid` or `MinMonoid` whose value is at least or at most a threshold, from any index (or key), in O(log n), or list every such entry in O(log n) each; the same for the `true` values with `AnyMonoid` |
| [`SortedBag<T>`](src/Lacuna.Collections/SortedBag.cs) | A sorted multiset that counts copies of each value, with O(log d) rank, select, quantiles and the median over the copies, for d distinct values |
| [`SortedMultiMap<TKey, TValue>`](src/Lacuna.Collections/SortedMultiMap.cs) | A sorted map in which a key can have many values, with O(log n) floor and ceiling, rank and select, and range queries |
| [`IndexedPriorityQueue<TElement, TPriority>`](src/Lacuna.Collections/IndexedPriorityQueue.cs) | A priority queue whose entries can be re-prioritized and removed in O(log n) through the handle `Enqueue` returns |
| [`KeyedPriorityQueue<TElement, TPriority>`](src/Lacuna.Collections/KeyedPriorityQueue.cs) | A priority queue whose entries can be re-prioritized and removed in O(log n) by the element itself |
| [`IntervalHeap<TElement, TPriority>`](src/Lacuna.Collections/IntervalHeap.cs) | A double-ended priority queue with O(1) peek and O(log n) removal at either end, handles, and an optional size cap for keeping the best N |
| [`KeyedIntervalHeap<TElement, TPriority>`](src/Lacuna.Collections/KeyedIntervalHeap.cs) | A double-ended priority queue whose entries are updated and removed by the element itself, with the same optional size cap |
| [`RadixHeap<TElement, TPriority>`](src/Lacuna.Collections/RadixHeap.cs) | A monotone priority queue for integer priorities with O(1) enqueue and decrease-key through handles |
| [`KeyedRadixHeap<TElement, TPriority>`](src/Lacuna.Collections/KeyedRadixHeap.cs) | A monotone priority queue for integer priorities with O(1) enqueue and decrease-key by the element itself |
| [`RadixTree<TValue>`](src/Lacuna.Collections/RadixTree.cs) | A string-keyed dictionary (compressed trie) with O(prefix length) counting, enumeration and removal by prefix, longest-prefix match and edit-distance search |

Each structure has a section below with the same layout: what it is for, an example from the samples project, the API with
the cost of each member, the .NET conventions it follows, its design choices, and benchmarks that say when to use it and
when not to.

## When they pay off

The big gains come where the BCL has no such operation, so the alternative is a scan. There these structures are
10× to 1,000× faster, and the gap grows with N. Where the BCL already does the job (lookup, add, iterate), they
are usually 1.5–2× slower. They also lose to specialised hand-written code, such as a union-find over dense
`int` indexes, and to sorted arrays when the data rarely changes.

**Rule of thumb:** reach for one of these when the collection changes **and** you need an answer the BCL can only
get with a scan: a position or rank, a floor or ceiling, an aggregate over a range, the intervals that overlap,
or a prefix or near-match search. If you only look up, add and iterate, stay with the BCL.

Large wins, at 100,000 elements unless stated (figures from the Benchmarks subsections, run as described under
[Layout](#layout)):

| Structure | Workload | This library | Alternative | Gain |
| --- | --- | ---: | ---: | ---: |
| [`IndexableSkipList<T>`](#indexableskiplistt) | Rolling median step (remove, add, read the middle) | 619 ns | 9,750 ns sorted `List`; 451,000 ns `SortedSet` | 16× / 700× |
| [`IndexableSkipList<T>`](#indexableskiplistt) | Element at an index, rank of a value, page of 20 | 66–96 ns | 158,000–209,000 ns `SortedSet` | 1,600–3,200× |
| [`IndexableSortedDictionary<TKey, TValue>`](#indexablesorteddictionarytkey-tvalue) | Floor, rank of a key, key at an index | 62–102 ns | 147,000–585,000 ns `SortedDictionary` workarounds | 1,400–9,400× |
| [`AggregatingSortedDictionary<TKey, TValue, TOp>`](#aggregatingsorteddictionarytkey-tvalue-top) | Sum over a range of keys while keys are added and removed | 439–452 ns | 7,190–28,200 ns `SortedList` binary search + loop | 16–60× |
| [`SortedBag<T>`](#sortedbagt) | Sliding-window p95 step (remove, add, read p95), 10,000 distinct values in a window of 10,000 or 1,000,000 | 786–993 ns | 50,200–85,400 ns `SortedDictionary` of counts + walk | 50–110× |
| [`FenwickTree<T>`](#fenwicktreet-and-rangefenwicktreet) | Point update + range sum, any mix | 7.6–14 ns | 246–4,710 ns vectorized arrays | 17–330× |
| [`RangeFenwickTree<T>`](#fenwicktreet-and-rangefenwicktreet) | Range add + range sum | 24 ns | 3,010 ns vectorized array | 125× |
| [`SegmentTree<T, TOp>`](#segmenttreet-top-and-lazysegmenttreet-taction-tpolicy) | Point set + range min; range min of fixed values | 52 ns; 78 ns | 4,810 ns; 10,000 ns vectorized scan | 90×; 130× |
| [`LazySegmentTree<T, TAction, TPolicy>`](#segmenttreet-top-and-lazysegmenttreet-taction-tpolicy) | Range add + range min | 172 ns | 6,620 ns vectorized scan | 38× |
| [`IntervalTree<TKey, TValue>`](#intervaltreetkey-tvalue) | Clash, stabbing or overlap query, intervals of any length | 70–250 ns | 66,300–218,000 ns `List` scan | 850–1,750× |
| [`IntervalTree<TKey, TValue>`](#intervaltreetkey-tvalue) | Remove a booking and add one | 533 ns | 14,200 ns `List` | 27× |
| [`RadixTree<TValue>`](#radixtreetvalue) | Count the keys with a prefix | 17 ns | 131 ns sorted array; 2,770 ns `SortedSet` view | 8× / 160× |
| [`RadixTree<TValue>`](#radixtreetvalue) | Keys within edit distance 1 / 2 | 9.8 µs / 114 µs | 1,940 µs / 4,230 µs checking every key | 200× / 37× |
| [`IndexedPriorityQueue<TElement, TPriority>`](#indexedpriorityqueuetelement-tpriority-and-keyedpriorityqueuetelement-tpriority) | 1,000 timer reschedules, vs `PriorityQueue.Remove` | 1.51 ms | 12.6 ms | 8× |
| [`DoublyLinkedList<T>`](#doublylinkedlistt) | Join two lists and split them again | 141 µs | 939 µs moving node by node | 7× |
| [`Deque<T>`](#dequet) | Insert and remove among the first 16 elements | 34 ns | 9,020 ns `List` | 270× |

Solid wins:

- [`RadixHeap`](#radixheaptelement-tpriority-and-keyedradixheaptelement-tpriority) on Dijkstra with integer weights:
  1.4–1.8× faster than `PriorityQueue` on a million-vertex graph, and 1.4× faster at 10,000 vertices.
- [`Deque`](#dequet) against `LinkedList` used as a deque: adding and removing at both ends is 6× faster with no
  allocation per element, and a sliding-window maximum is 2.5–6.6× faster.
- [`CircularBuffer`](#circularbuffert) against a `Queue` kept at a fixed size: adding (and dropping the oldest) is
  3–4× faster, and summing the contents through `GetSpans` with SIMD is 6–8× faster than `foreach`.
- [`IndexableSortedDictionary`](#indexablesorteddictionarytkey-tvalue) against `SortedDictionary`: `foreach` is 3×
  faster, taking the minimum 2×, and add-or-update 1.5× at 1,000 keys. A range of about 100 keys is 2× faster than
  the `SortedSet` view workaround. Against `SortedList`, building or updating 100,000 keys is 4–14× faster.
- [`SortedMultiMap`](#sortedmultimaptkey-tvalue) with mostly one value per key, against
  `SortedDictionary<TKey, List<TValue>>`: adds 1.6× faster with 40% less memory and changes pairs 1.7× faster, and
  it has floor, rank and range queries, which that type can't do.
- [`IntervalHeap`](#intervalheaptelement-tpriority-and-keyedintervalheaptelement-tpriority) taking from both ends at
  1,000 entries: 17% faster than two BCL heaps with lazy deletion, with a twenty-fifth of the memory. It is 2–4.5×
  faster than a `SortedSet` from 1,000 to 100,000 entries.
- [`DictionaryExtensions`](#dictionaryextensions) counting words with span keys: `AlternateLookup.AddOrUpdate` takes
  45% less time than making a string per word, and allocates 3% as much.

Where the value isn't speed:

- [`DisjointSet`](#disjointsett) and [`BacktrackingDisjointSet`](#backtrackingdisjointsett) are slower than a
  hand-written union-find. The BCL has nothing comparable, and they give you a tested, generic structure with set
  sizes, set counts and, in the backtracking one, checkpoints and undo.
- [`IndexedPriorityQueue` and `KeyedPriorityQueue`](#indexedpriorityqueuetelement-tpriority-and-keyedpriorityqueuetelement-tpriority)
  let you change or remove queued entries, never hold stale duplicates, and can keep ties in order. On raw
  throughput, lazy deletion with the BCL queue is often faster.

**`IndexableSkipList` or `IndexableSortedDictionary`?** Both are built on the same width-annotated skip list
design. `IndexableSkipList<T>` holds sorted values only, with duplicates allowed by default; it implements
`IList<T>` and replaces `SortedSet<T>` or a sorted `List<T>`. `IndexableSortedDictionary<TKey, TValue>` maps unique
keys to values; it replaces `SortedDictionary` or `SortedList`, and adds indexable `Keys` and `Values`,
`SetValueAtIndex` and `TryRemoveMin`/`TryRemoveMax`. For keys that repeat, use `SortedMultiMap<TKey, TValue>`.
For sums, minimums or other aggregates over ranges of keys, use `AggregatingSortedDictionary<TKey, TValue, TOp>`,
the same dictionary with a monoid summary on every link.

## Layout

```
src/Lacuna.Collections/            the library (net11.0, AOT-compatible, warnings as errors)
tests/Lacuna.Collections.Tests/    xUnit tests, including randomized model-based tests for most structures
samples/Lacuna.Collections.Samples/        a console app with at least one runnable example per structure
benchmarks/Lacuna.Collections.Benchmarks/   BenchmarkDotNet suite
```

```powershell
dotnet test
```

The tests also run every sample and check its output.

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- RadixHeap
```

Pass a structure's name to run its example, `all` to run every example, or nothing to list them. A structure with
a second example names it after itself (`SegmentTreeCustomMonoid`). Each example is
one file in [`samples/Lacuna.Collections.Samples/Examples/`](samples/Lacuna.Collections.Samples/Examples/), and
its `<remarks>` explain why the structure fits the problem. The `### Example` subsection of each section below is an
excerpt from that file.

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- --filter "*"
```

Every benchmark class is named `<Structure><Scenario>Benchmarks` (the six updatable queues share
`UpdatablePriorityQueue<Scenario>Benchmarks`), so a narrower filter runs one structure
(`--filter "*RadixTree*"`) or one class (`--filter "*IndexableSkipListRollingMedian*"`). Each class marks the
alternative you would otherwise use as its baseline.

The figures in the Benchmarks sections below come from one run of the full suite (the disjoint-set classes were
run again on their own after `DisjointSet<T>` joined it) on an Intel Core Ultra 7 255H (16 cores), Windows 11,
.NET 11.0.1, BenchmarkDotNet 0.15.8 with the in-process toolchain (3 warmup and 10 measured iterations).
Run-to-run noise is about ±10% for most benchmarks, but can reach 2× for allocation-heavy ones at the largest
sizes, where garbage collection dominates, so treat the figures as relative, not absolute. In the tables,
**bold** marks the fastest option and "/ x MB" is memory allocated.

---

## `IndexableSkipList<T>`

A skip list in which each forward link also records how many elements it skips (its *width*).
With the widths it's an order-statistic collection. It keeps elements sorted like
`SortedSet<T>`, and it can also answer "what is the 50,000th element?" and "how many elements are
below x?" in O(log n). `SortedSet<T>` needs O(n) for both. A sorted `List<T>` answers them in
O(1)/O(log n) but needs O(n) to insert or remove.

Typical uses: rolling medians and percentiles, leaderboards (rank of a score, the top k), sorted
paging (`EnumerateRange(index, count)`), and scheduling (the next event after time t).

### Example

A rolling median over the last five request latencies. The window must stay sorted to read the median, and it changes
by one add and one remove per request. A sorted `List<T>` shifts elements on every change, and `SortedSet<T>` rejects
two equal latencies and can't find the 3rd smallest without walking the set. Here the add, the remove and the select
by rank are O(log n) each, and duplicates are kept.

```csharp
int[] latencies = [120, 95, 130, 900, 110, 105, 140, 98, 101, 125];
const int WindowSize = 5;

var window = new IndexableSkipList<int>();   // duplicates allowed by default
var arrivalOrder = new Queue<int>();          // which value leaves the window next

foreach (int ms in latencies)
{
    window.Add(ms);
    arrivalOrder.Enqueue(ms);
    if (arrivalOrder.Count > WindowSize)
    {
        window.Remove(arrivalOrder.Dequeue());   // removes one copy, O(log n)
    }

    // Select by rank: the median is the middle element. Unlike the mean, one 900 ms outlier
    // barely moves it.
    int median = window[window.Count / 2];
    // …
}

// Rank queries answer "how many?" without a scan: the count at or below a target is UpperBound.
int withinTarget = window.UpperBound(120);
```

Full example: [`IndexableSkipListExample.cs`](samples/Lacuna.Collections.Samples/Examples/IndexableSkipListExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- IndexableSkipList`.

### API and complexity

```csharp
var scores = new IndexableSkipList<int> { 70, 95, 82, 95, 60 };

int median = scores[scores.Count / 2];      // 82
int rank   = scores.LowerBound(90);         // 3 scores are below 90
int top    = scores.Max;                    // 95, O(1)
scores.TryGetCeiling(75, out int next);     // 82
foreach (int s in scores.EnumerateBetween(80, 100)) { }  // 82, 95, 95
scores.RemoveAt(0);                         // removes 60
```

All times are expected (the structure is randomized); n is `Count`, k is the size of a range,
m is the size of a batch.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(log n) | Returns `false` only when duplicates are disallowed and an equal element exists |
| `AddRange(IEnumerable<T>)` | O(m log n) or O(n + m log m) | Large batches are sorted and merged in one pass |
| `Remove(T)` | O(log n) | Removes the first equal element |
| `RemoveAt(int)` | O(log n) | |
| `RemoveRange(int, int)` | O(log n + k) | |
| `RemoveBetween(T, T)` | O(log n + k) | Removes every element in an inclusive value range; returns the count removed |
| `RemoveAll(Predicate<T>)` | O(n) | |
| `Clear()` | O(1) | |
| `Count`, `Comparer`, `AllowDuplicates` | O(1) | |
| `this[int]` | O(log n) | Read-only; the `IList<T>` setter throws `NotSupportedException` |
| `Contains`, `IndexOf`, `LastIndexOf`, `BinarySearch` | O(log n) | `BinarySearch` returns `~insertionIndex` on a miss, like `List<T>` |
| `LowerBound`, `UpperBound` | O(log n) | Index of first element ≥ / > a value, which is also a rank |
| `CountOf(T)`, `CountBetween(T, T)` | O(log n) | |
| `TryGetValue` | O(log n) | Returns the stored element equal to a probe (useful with key comparers) |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Largest ≤ / smallest ≥ a value |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Largest < / smallest > a value |
| `Min`, `Max` | O(1) | Return `default` when empty, like `SortedSet<T>` |
| `GetEnumerator()`, `Reverse()` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateRange(int, int)`, `EnumerateBetween(T, T)` | O(log n) + O(1) per step | Struct enumerables; not live views |
| `GetRange(int, int)` | O(log n + k) | Returns a new list |
| `CopyTo` (3 overloads), `ToArray()` | O(log n + k) / O(n) | |

The `*Between` methods throw `ArgumentException` when the lower value is greater than the upper one. `EnumerateRange`
and `GetRange` throw when the index and count run past the end, as `List<T>.GetRange` does, so clamp the count for
a short last page.

### Using it as a sorted multiset

There's no separate type, because `IndexableSkipList<T>` already is one. It allows duplicates by
default, keeps equal elements in insertion order (as `std::multiset` does), and adds rank and
select on top:

| `std::multiset` | `IndexableSkipList<T>` | Time |
| --- | --- | --- |
| `insert(x)` | `Add(x)` | O(log n) |
| `count(x)` | `CountOf(x)` | O(log n) |
| `find(x)`, `contains(x)` | `Contains(x)`, `IndexOf(x)`, `TryGetValue(x, out …)` | O(log n) |
| `lower_bound(x)`, `upper_bound(x)` | `LowerBound(x)`, `UpperBound(x)` (indexes, so also ranks) | O(log n) |
| `equal_range(x)` | `EnumerateBetween(x, x)` | O(log n) + O(1) per step |
| `erase(iterator)`: one copy | `RemoveAt(index)`, or `Remove(x)` for the first equal copy | O(log n) |
| `erase(x)`: all copies | `RemoveBetween(x, x)`, which returns the count | O(log n + k) |

For equal elements that are interchangeable and heavily repeated, [`SortedBag<T>`](#sortedbagt) stores each
distinct value once with a count, so its size is the number of distinct values, and it still answers rank, select
and quantiles over every copy. `IndexableSkipList<T>` keeps every element you added as it is, which matters when the
comparer looks at only part of an element.

### .NET conventions followed

- Implements `IList<T>`, `IReadOnlyList<T>`, `ICollection<T>`, `IReadOnlyCollection<T>` and
  non-generic `ICollection`. `IList<T>` means LINQ's `ElementAt`, `Last` and `Count()` use the fast
  paths.
- Constructors accept every call that `SortedSet<T>`'s do: `()`, `(IComparer<T>?)`, `(IEnumerable<T>)` and
  `(IEnumerable<T>, IComparer<T>?)`. `allowDuplicates` is an optional last parameter and the comparer is
  optional too, so name what you set: `new IndexableSkipList<int>(allowDuplicates: false)`. A `null` comparer
  means `Comparer<T>.Default`.
- `Add` returns `bool` and `ICollection<T>.Add` quietly ignores a rejected duplicate, as
  `SortedSet<T>` and `HashSet<T>` do. `Min`, `Max`, `Reverse()`, `TryGetValue` and `Comparer`
  behave like their `SortedSet<T>` counterparts. `RemoveAt`, `RemoveRange`, `RemoveAll`,
  `GetRange`, `BinarySearch` and `CopyTo(int, T[], int, int)` behave like `List<T>`'s.
- Versioned enumerators throw `InvalidOperationException` after a change. Argument validation
  throws the same exception types, with the same parameter names, as the BCL.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public
  member, a `DebuggerDisplay` and a debugger type proxy.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **Duplicates allowed by default.** It's a *list*, and equal elements keep insertion order
  (`AddRange` and the constructor use a stable sort to preserve this). Pass
  `allowDuplicates: false` for set semantics.
- **No `ISet<T>`.** With duplicates allowed, the set contract wouldn't hold, so the type doesn't
  claim it.
- **Branching factor p = 1/4.** This gives about 1.33 levels per node instead of 2 for p = 1/2.
  Measured against p = 1/2, it was faster on every benchmark and used about 20% less memory.
  Heights come from a per-instance xorshift64* generator, so no shared `Random` state is involved.
- **Node layout.** Each node is a single `Slot[]` whose length is its height, so every element is
  one allocation and a search touches one object per step. Slot 0 holds the element and the
  forward and backward links. Each upper slot holds a link, its width and a *copy of the next
  node's key*, so a search can decide to drop a level without loading the next node. The
  backward links give O(1) `Max` and allocation-free `Reverse()`.
- **No bounds checks in the search loops.** The structure guarantees that a node reached on level
  i is taller than i. The four search loops use that to skip array bounds checks
  (`MemoryMarshal.GetArrayDataReference`), guarded by `Debug.Assert`. All other code uses
  ordinary indexing.
- **Bulk operations relink in one pass.** `AddRange` (large batches), the collection
  constructor, `RemoveAll` and `GetRange` collect nodes in order and rebuild every level in O(n)
  instead of doing n searches. `RemoveRange` and `RemoveBetween` splice each level once. A comparer that throws
  during a merged batch leaves the list unchanged.
- **The default comparer is devirtualized for value types.** `Comparer<T>.Default.Compare` is
  called directly so the JIT can inline it.

### Benchmarks

`int` values: N distinct values in random order, with probes of which half hit. Compared with `SortedSet<int>`
(the baseline) and a `List<int>` kept sorted with `BinarySearch`. Per operation unless marked total.

| Operation | N | IndexableSkipList | SortedSet | Sorted List |
| --- | ---: | ---: | ---: | ---: |
| Rolling median step (remove, add, read `[N/2]`) | 1,000 | 201 ns | 2,470 ns | **153 ns** |
| Rolling median step | 100,000 | **619 ns** | 451,000 ns | 9,750 ns |
| `this[i]` | 100,000 | 66 ns | 209,000 ns (`ElementAt`) | **0.44 ns** |
| Rank of a value (`LowerBound`) | 100,000 | 95 ns | 158,000 ns (`GetViewBetween().Count`) | **46 ns** |
| Page of 20 from an index | 100,000 | 96 ns | 208,000 ns (`Skip().Take()`) | **4.4 ns** |
| `Contains` | 1,000 | 15.5 ns | **7.6 ns** | 10.2 ns |
| `Contains` | 100,000 | 95 ns | 49 ns | **45 ns** |
| Add N values one at a time (total) | 1,000 | 65 µs | **19 µs** | 44 µs |
| Add N values one at a time (total) | 100,000 | 18.3 ms / 5.3 MB | **12.2 ms / 3.8 MB** | 129 ms / 1.0 MB |
| Build from N unsorted values (total) | 100,000 | 7.0 ms / 6.1 MB | 5.5 ms / 4.2 MB | **4.2 ms / 0.4 MB** |
| `foreach` over all (total) | 100,000 | 220 µs | 230 µs | **31 µs** |

**Use it when** the collection changes often *and* you need the element at an index, the rank of a value or a
page of sorted results. At 100,000 elements a rolling-median step is 16× faster than a sorted `List<T>` and 700×
faster than `SortedSet<T>`, and the gap grows with N.

**Don't use it when**

- you only need sorted membership: `SortedSet<T>` answers `Contains` twice as fast and uses about 30% less memory;
- the collection is small (around 1,000 elements) or rarely changes: a sorted `List<T>` wins, because its O(n)
  insert is a fast `memmove` and its index is an array access.

`--filter "*IndexableSkipList*"`

---

## `DisjointSet<T>`

A disjoint-set (union-find) structure: elements are divided into sets, each element starts in a
set of its own, `Union` merges two sets and `Find` returns a set's representative. Sets are merged
by size and every find compresses the path it walks, so each operation takes O(α(n)) amortized
time (Tarjan, 1975). α is the inverse Ackermann function, which is at most 4 for any n that fits
in memory, so in practice this is constant time.

Typical uses: Kruskal's minimum spanning tree, connected components as edges arrive, grouping
records that match on any of several keys (deduplication), percolation and image segmentation,
and type or equality unification. If you need to undo unions, use
[`BacktrackingDisjointSet<T>`](#backtrackingdisjointsett) instead.

### Example

Merging sign-ups that share an email address, so that each person is counted once. Sharing an address is transitive:
S1 and S5 have no address in common, but both share one with S3, so all three are one person. Each sign-up is united
with the first sign-up that used the same address, and sign-ups with the same representative are one person. Nothing
is ever un-merged, so the plain `DisjointSet<T>` fits.

```csharp
(string Id, string[] Emails)[] signUps =
[
    ("S1", ["alice@example.com", "alice.w@example.com"]),
    // …
    ("S3", ["alice.w@example.com", "ali@example.com"]),
    // …
    ("S5", ["ali@example.com"]),
    // …
];

var people = new DisjointSet<string>(signUps.Select(s => s.Id));   // each sign-up starts as its own person
var firstUserOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
int merges = 0;

foreach (var (id, emails) in signUps)
{
    foreach (string email in emails)
    {
        if (!firstUserOf.TryAdd(email, id) && people.Union(id, firstUserOf[email]))   // false if already merged
        {
            merges++;
        }
    }
}
// …
output.WriteLine($"S5 and S1 are the same person? {people.AreConnected("S5", "S1")}");   // linked only through S3
```

Full example: [`DisjointSetExample.cs`](samples/Lacuna.Collections.Samples/Examples/DisjointSetExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- DisjointSet`.

### API and complexity

```csharp
var network = new DisjointSet<string>(["a", "b", "c", "d", "e"]);

network.Union("a", "b");
network.Union("c", "d");
network.Union("b", "d");
network.AreConnected("a", "c");    // true
network.SizeOf("d");               // 4
int sets = network.SetCount;       // 2: {a, b, c, d} and {e}
network.Union("a", "d");           // false: already in the same set
```

n is `Count`. α(n) is amortized over any sequence of operations; a single find can take
O(log n), after which the path it walked is one link long.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(1) | Returns `false` if the element is already present |
| `Contains(T)` | O(1) | |
| `Find(T)`, `TryFind(T, out T)` | O(α(n)) amortized | The representative changes only when a union involves its set |
| `AreConnected(T, T)`, `SizeOf(T)` | O(α(n)) amortized | |
| `Union(T, T)` | O(α(n)) amortized | Returns `false` if the elements were already in one set |
| `Count`, `SetCount`, `Comparer` | O(1) | |
| `Clear()` | O(n) | |
| `GetEnumerator()` | O(1) per step | Struct enumerator over the elements, not the sets |

An element that hasn't been added throws `KeyNotFoundException`; a `null` element throws
`ArgumentNullException`.

### .NET conventions followed

- Constructors mirror `HashSet<T>`: `()`, `(IEqualityComparer<T>?)`, `(int capacity)`,
  `(int, IEqualityComparer<T>?)`, `(IEnumerable<T>)` and `(IEnumerable<T>, IEqualityComparer<T>?)`. A `null`
  comparer means `EqualityComparer<T>.Default`.
- Implements `IReadOnlyCollection<T>`, so collection initializers and LINQ work. `Add` returns `bool`
  like `HashSet<T>.Add`; `TryFind` follows the `Try` pattern with `[MaybeNullWhen(false)]`.
- Argument validation throws the same exception types, with the method's own parameter names, as the BCL does.
  Enumerators are invalidated by `Add`, but not by unions, which don't change the elements. After `Clear`
  an enumerator simply ends.
- Nullable annotations, XML docs on every public member, a `DebuggerDisplay` and a debugger type
  proxy that shows the sets.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **Union by size, not rank.** Either gives the α(n) bound with path compression. Sizes are needed
  for `SizeOf` anyway, so ranks would be an extra field per element for no gain.
- **Full path compression.** A find walks to the root, then walks the path again pointing every
  node at the root. It is iterative, so deep trees can't overflow the stack.
- **Three fields per node** (value, parent, size), against nine in `BacktrackingDisjointSet<T>`,
  which needs union stamps and shortcut links to support undo.
- **`Find` changes links**, so even read-only-looking calls are not safe to make from several
  threads at once. The debugger view and the test diagnostics walk the tree without compressing it.

### Benchmarks

`long` keys; every time is a total that includes adding the N elements to an empty structure. The baseline is the
union-find you would write by hand for arbitrary keys (`HandWrittenUnionFind` in the suite): a `Dictionary<long, int>`
that numbers the elements, plus lists of ints for parent and rank, with union by rank and path halving. The last
column is the textbook `int[]` union-find, which only applies when the elements already are the indexes 0 to N − 1.

| Workload (total) | N | DisjointSet | BacktrackingDisjointSet | Hand-written union-find | `int[]` union-find |
| --- | ---: | ---: | ---: | ---: | ---: |
| N random `Union`, then N `Find` | 10,000 | 0.79 ms | 1.17 ms | 0.71 ms | **0.07 ms** |
| N random `Union`, then N `Find` | 1,000,000 | 455 ms / 110 MB | 543 ms / 205 MB | 286 ms / 104 MB | **18 ms / 4.8 MB** |
| Tallest tree union by size allows, then N `Find` | 10,000 | 0.68 ms | 0.88 ms | **0.60 ms** | – |
| Tallest tree union by size allows, then N `Find` | 1,000,000 | 245 ms / 110 MB | 335 ms / 173 MB | **164 ms / 104 MB** | – |

**Use it when** you want a ready-made, generic union-find with `SizeOf`, `SetCount`, `AreConnected`, enumeration
and argument checking, and don't need undo. It is 15–35% faster than `BacktrackingDisjointSet<T>` and uses half the
memory once unions are involved.

**Don't use it when**

- speed matters most: the hand-written version is 10% faster at 10,000 elements and 1.5–1.6× faster at a million,
  because a dictionary plus int lists keeps the parent links in contiguous arrays, where this class allocates a
  node object per element;
- your elements already are dense integers: an `int[]` union-find skips the hashing and is 10–25× faster with a
  twentieth of the memory.

`--filter "*DisjointSet*"` (runs the benchmarks of both disjoint-set types)

---

## `BacktrackingDisjointSet<T>`

A disjoint-set (union-find) structure whose unions can be undone, most recent first. Each element
starts in a set of its own; `Union` merges two sets, `Find` returns a set's representative, and
`Deunion` undoes the latest union. `Checkpoint` and `RollbackTo` undo back to a saved point, which
is what a backtracking search needs: try a merge, explore, and take it back. If you never undo,
[`DisjointSet<T>`](#disjointsett) is faster and smaller.

This is the *set union with backtracking* problem of Mannila and Ukkonen, as analysed by Westbrook
and Tarjan in "Amortized Analysis of Algorithms for Set Union with Backtracking" (SIAM J. Comput.,
1989). Ordinary union-find can't undo, because path compression rewrites links that an undo would
need.

Typical uses: backtracking solvers with equality constraints (puzzles, CSP and SAT solvers,
unification with backtracking), offline dynamic connectivity (a segment tree over time that adds
edges on the way down and rolls them back on the way up), and "what if these were connected?"
queries on a graph.

### Example

The cheapest set of cable links that connects five offices, when two of the links share a duct that takes only one
cable. The duct rule breaks Kruskal's greedy choice, so this is a branch-and-bound search: build a link, explore, then
take it back. Each try is a union that is undone on the way back out by rolling back to a checkpoint.

```csharp
var network = new BacktrackingDisjointSet<string>(offices);
// …
void Search(int next, int cost)
{
    explored++;
    if (cost >= bestCost) return;                                             // can't beat the best plan
    if (network.SetCount == 1) { (best, bestCost) = ([.. chosen], cost); return; }   // all connected
    if (next == links.Length) return;

    Link link = links[next];
    bool ductFree = link.Duct is null || !chosen.Exists(c => c.Duct == link.Duct);
    if (ductFree && !network.AreConnected(link.From, link.To))
    {
        int checkpoint = network.Checkpoint();
        network.Union(link.From, link.To);   // build it...
        chosen.Add(link);
        Search(next + 1, cost + link.Cost);
        chosen.RemoveAt(chosen.Count - 1);
        network.RollbackTo(checkpoint);      // ...and take it back, O(1)
    }

    Search(next + 1, cost);                  // or don't build it
}
```

Full example: [`BacktrackingDisjointSetExample.cs`](samples/Lacuna.Collections.Samples/Examples/BacktrackingDisjointSetExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- BacktrackingDisjointSet`.

### API and complexity

```csharp
var cities = new BacktrackingDisjointSet<string>(["Leeds", "York", "Hull", "Derby"]);

cities.Union("Leeds", "York");
int checkpoint = cities.Checkpoint();
cities.Union("York", "Hull");
cities.AreConnected("Leeds", "Hull");   // true
cities.SizeOf("Hull");                  // 3
int sets = cities.SetCount;             // 2: {Leeds, York, Hull} and {Derby}

cities.RollbackTo(checkpoint);          // undoes York–Hull, keeps Leeds–York
cities.AreConnected("Leeds", "Hull");   // false
sets = cities.SetCount;                 // 3
```

n is `Count`; k is the number of unions undone. Times are for the default path mode,
`DisjointSetPathMode.None`, and are worst case apart from the hashing in each call.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(1) | Returns `false` if the element is already present. Cannot be undone |
| `Contains(T)` | O(1) | |
| `Find(T)`, `TryFind(T, out T)` | O(log n) | The representative changes only when a union or undo involves its set |
| `AreConnected(T, T)`, `SizeOf(T)` | O(log n) | |
| `Union(T, T)` | O(log n) | Returns `false` if already in one set, but is still recorded so every call pairs with one `Deunion` |
| `Deunion()`, `TryDeunion()` | O(1) | `Deunion` throws `InvalidOperationException` when there is nothing to undo |
| `Checkpoint()` | O(1) | Returns `UnionDepth`, the number of unions that can be undone |
| `RollbackTo(int)` | O(k) | Throws `ArgumentOutOfRangeException` for a checkpoint below 0 or above `UnionDepth` |
| `Count`, `SetCount`, `UnionDepth`, `Comparer`, `PathMode` | O(1) | |
| `Clear()` | O(n) | Removes elements and union history |
| `GetEnumerator()` | O(1) per step | Struct enumerator over the elements, not the sets |

An element that hasn't been added throws `KeyNotFoundException`; a `null` element throws
`ArgumentNullException`.

### Path modes

`DisjointSetPathMode` picks how finds shorten paths. All modes give the same answers.

| Mode | What a find does |
| --- | --- |
| `None` (default) | Follows parent links only. Union by rank keeps every path at most log₂ n long |
| `Compression` | Gives every node on the path a shortcut to the root |
| `Splitting` | Gives every node on the path a shortcut to its grandparent |
| `Halving` | Gives every other node on the path a shortcut to its grandparent |

Each shortcut is tagged with the newest union on the stretch of path it skips. Because unions are
undone most recent first, the shortcut stays valid exactly as long as that union is still in place,
an O(1) check, and finds drop stale shortcuts as they meet them. Westbrook and Tarjan prove
O(log n / log log n) amortized time for compression, splitting and halving. This implementation
keeps one shortcut per node to stay within O(n) memory; that can't give wrong answers, but it has
not been proven to keep their bound.

### .NET conventions followed

- The same as [`DisjointSet<T>`'s](#disjointsett): `HashSet<T>`-style constructors, `IReadOnlyCollection<T>`,
  the `Try` pattern, BCL argument validation, the debugger view and no thread safety. `pathMode` is an optional
  last parameter of the comparer, capacity and collection constructors, and the comparer is optional too, so name
  what you set: `new BacktrackingDisjointSet<string>(pathMode: DisjointSetPathMode.Halving)`.
- Enumerators are invalidated by `Add`, but not by unions or undos, which don't change the elements. After
  `Clear` an enumerator simply ends.

### Design choices

- **Any element type.** Elements are stored in a `Dictionary<T, Node>`, so the cost of hashing is
  paid once per call; from there a find follows object references. Elements whose hash codes
  collide are kept apart by `Equals`, as in any dictionary.
- **Union by rank.** The root with the lower rank goes under the other, which bounds every path at
  log₂ n. The union stack records what each union changed, so `Deunion` restores the rank, size and
  set count exactly.
- **No-op unions are recorded.** `Union` of two elements already in one set still pushes a record,
  so code that pairs each `Union` with a `Deunion` stays correct without checking the result.
- **`Add` can't be undone.** As in the paper, only unions are undone. `Union` doesn't add unknown
  elements automatically, because undoing that union would split the sets again but leave the new
  elements behind.
- **`None` is the default** because it was the fastest mode in every benchmark below.

### Benchmarks

`long` keys; every time is a total that includes adding the N elements. The baseline is the same hand-written
union-find as for `DisjointSet<T>`, without path halving, logging each union so that it can be rolled back. Plain
union-find workloads, against `DisjointSet<T>` too, are in the `DisjointSet<T>` table above.

| Workload (total) | N | BacktrackingDisjointSet | Hand-written union-find with an undo log |
| --- | ---: | ---: | ---: |
| Search: N/2 `Union`, then rounds of checkpoint, 16 `Union` + 16 `Find`, roll back | 10,000 | 1.42 ms | **1.05 ms** |
| Search, as above | 1,000,000 | 669 ms / 173 MB | **388 ms / 120 MB** |
| N random `Union`, then N `Find` (no undo) | 1,000,000 | 543 ms / 205 MB | **286 ms / 104 MB** (path halving) |

**Path modes** (the class against itself; total time at N = 1,000,000)

| Workload | None | Compression | Splitting | Halving |
| --- | ---: | ---: | ---: | ---: |
| N random `Union`, then N `Find` | **552 ms** | 754 ms | 632 ms | 635 ms |
| Search rounds, as above | **652 ms** | 862 ms | 713 ms | 700 ms |
| Tallest tree, N `Find`, undo and redo the top union every 256 | **347 ms** | 449 ms | 393 ms | 397 ms |

**Use it when** you need to undo unions (backtracking search, what-if analysis, offline dynamic connectivity) and
want a generic, tested structure with checkpoints, `Deunion` and the usual union-find queries. Undo is cheap: a
rollback of k unions is k O(1) steps.

**Don't use it when**

- you never undo: `DisjointSet<T>` is 15–35% faster with half the memory;
- raw speed matters most: the hand-written undo log is 1.4–1.7× faster with about 30% less memory, again because
  int lists beat a node object per element. Keep the default path mode (`None`): shortening paths never paid in
  these workloads, since union by rank already caps them at log₂ n.

`--filter "*DisjointSet*"`

---

## `DoublyLinkedList<T>`

A doubly linked list that does what `LinkedList<T>` won't: circular navigation, moving nodes and
ranges between lists, O(1) splicing of whole lists, splitting, rotation, and in-place reverse,
sort and merge. Every operation relinks the existing nodes, so a node you hold a reference to (in a
dictionary, say) stays valid wherever it moves.

Typical uses: LRU caches (move to front), round-robin schedulers (rotate), editors and undo buffers
(cut and paste ranges), tour-improvement algorithms such as 2-opt (reverse a range), and building
a list in pieces and joining them without copying.

### Example

A least-recently-used cache. The list keeps the entries most recent first, and a dictionary maps each key to its node.
A hit is one hash lookup and an O(1) `MoveFirst`; an eviction is an O(1) removal from the end. `MoveFirst` relinks the
node itself, so the dictionary entry stays valid. `LinkedList<T>` can also do this, with `Remove` and
`AddFirst(node)`; what it can't do (splicing, splitting, range moves and rotation) is shown at the start of the API
below.

```csharp
private readonly Dictionary<TKey, DoublyLinkedListNode<(TKey Key, TValue Value)>> _nodes = [];
private readonly DoublyLinkedList<(TKey Key, TValue Value)> _recency = new();
// …
public bool TryGet(TKey key, out TValue value)
{
    if (_nodes.TryGetValue(key, out var node))
    {
        _recency.MoveFirst(node);   // O(1): now the most recently used
        value = node.Value.Value;
        return true;
    }

    value = default!;
    return false;
}

/// <summary>Adds an entry and returns the key it evicted, if any.</summary>
public TKey? Add(TKey key, TValue value)
{
    _nodes[key] = _recency.AddFirst((key, value));
    if (_recency.Count <= capacity) return default;

    DoublyLinkedListNode<(TKey Key, TValue Value)> oldest = _recency.Last!;
    _recency.Remove(oldest);         // O(1): the least recently used
    _nodes.Remove(oldest.Value.Key);
    return oldest.Value.Key;
}
```

Full example: [`DoublyLinkedListExample.cs`](samples/Lacuna.Collections.Samples/Examples/DoublyLinkedListExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- DoublyLinkedList`.

### API and complexity

```csharp
// Round robin: a circular list whose First is the current turn.
var players = new DoublyLinkedList<string>(["ann", "bob", "cat"]) { IsCircular = true };
string afterCat = players.Last!.Next!.Value;     // "ann": Next wraps around
players.Rotate(1);                               // bob, cat, ann

// Move to front for an LRU cache: O(1), and the node keeps its identity.
var recent = new DoublyLinkedList<int>([1, 2, 3, 4]);
recent.MoveFirst(recent.Find(3)!);               // 3, 1, 2, 4

// Splice a whole list in O(1), then split it off again.
var tail = new DoublyLinkedList<int>([5, 6]);
recent.SpliceLast(tail);                         // 3, 1, 2, 4, 5, 6; tail is now empty
DoublyLinkedList<int> back = recent.SplitAfter(recent.Find(4)!);   // back: 5, 6

// Cut a range and paste it elsewhere, in this list or another.
recent.MoveFirst(recent.Find(2)!, recent.Last!); // 2, 4, 3, 1
recent.Sort();                                   // 1, 2, 3, 4 (stable, relinks nodes)
```

n is `Count`, k is the size of a range, m is the size of another list, and p and s are the sizes of the two parts
of a split.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<T>)` | O(1), O(n) | |
| `Count`, `First`, `Last` | O(1) | `First` and `Last` are nodes, `null` when the list is empty |
| `AddFirst`, `AddLast`, `AddBefore`, `AddAfter` | O(1) | Value and node overloads, as in `LinkedList<T>` |
| `Remove(node)`, `RemoveFirst`, `RemoveLast`, `TryRemoveFirst`, `TryRemoveLast` | O(1) | A removed node is detached and can be added again |
| `Remove(T)`, `Find`, `FindLast`, `Contains` | O(n) | `EqualityComparer<T>.Default` |
| `RemoveAll(Predicate<T>)`, `Clear()` | O(n) | |
| `MoveFirst`, `MoveLast`, `MoveBefore`, `MoveAfter` (one node) | O(1) | The node may be in this list, another list, or none |
| `MoveFirst`, `MoveLast`, `MoveBefore`, `MoveAfter` (`first`, `last`) | O(k) | A range from this list or another; O(1) when it is all of another list |
| `SpliceFirst`, `SpliceLast`, `SpliceBefore`, `SpliceAfter` | O(1) | Moves every node of another list and leaves it empty |
| `SplitAfter(node)` | O(min(p, s)) | Returns the nodes after `node` as a new list; only the smaller part is visited |
| `Merge(source[, comparer])` | O(n + m) | Stable merge of two sorted lists |
| `Sort()`, `Sort(IComparer<T>)`, `Sort(Comparison<T>)` | O(n log n) | Stable; relinks nodes; pooled buffers. `Sort()` and `Sort(IComparer<T>)` allocate nothing |
| `Reverse()`, `Reverse(first, last)` | O(n), O(k) | In place |
| `Rotate(int)`, `RotateTo(node)` | O(min(k, n − k)), O(1) | Chooses which node is `First` |
| `Swap(first, second)` | O(1) | |
| `IsCircular` | O(1) | When `true`, `Next` and `Previous` wrap around instead of returning `null` |
| `GetEnumerator()`, `EnumerateBackward()`, `EnumerateFrom(node)`, `EnumerateBackwardFrom(node)` | O(1) per step | Struct enumerators; the last three return a `TraversalEnumerable`. In a circular list `EnumerateFrom` and `EnumerateBackwardFrom` wrap around, visiting each element once |
| `CopyTo(T[], int)` | O(n) | |

### .NET conventions followed

- Mirrors `LinkedList<T>`: the same constructors, the same member names and overloads for adding, removing and
  finding, `First`/`Last`, nodes (`new DoublyLinkedListNode<T>(value)`) with `List`, `Next`, `Previous`, `Value`
  and `ValueRef`, and the same
  `InvalidOperationException` when a node belongs to another list or an added node is already in one.
- Implements `ICollection<T>`, `IReadOnlyCollection<T>` and non-generic `ICollection`.
- `Sort` overloads and their exception behaviour match `List<T>.Sort` (a comparer that throws
  surfaces as `InvalidOperationException`), except that the sort is stable and a failed sort
  leaves the list unchanged.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

### Design choices

- **A ring with a sentinel.** The nodes always form a ring through one hidden sentinel node.
  `IsCircular` only changes whether `Next`/`Previous` step over the sentinel or stop at it, which
  the sentinel itself records, so navigation never has to look up the owning list. Rotating moves
  the sentinel, which is why `RotateTo` is O(1) and needs no special circular mode.
- **Safe ownership with O(1) splices.** `LinkedList<T>` stores the owning list in every node, so a
  splice would have to visit every moved node. Here each node points to an owner token, and the
  tokens form a union-find forest (path halving, union by rank). Splicing a whole list unions two
  roots in O(1), yet every node still reports the right `List`, and passing a node to the wrong
  list still throws. `DoublyLinkedListNode<T>.List` looks up the owner without changing anything; members that
  take a node, including `EnumerateFrom` and `EnumerateBackwardFrom`, may halve paths as they check it.
- **Splits visit only the smaller part.** `SplitAfter` walks outwards from the split point in both
  directions until one side ends. If the tail is larger, the new list takes over the existing
  ownership tree and only the head's nodes are re-owned.
- **Ranges are checked, not trusted.** A range move or reverse walks the range once to check that
  `last` follows `first` in the same list and that the destination is not inside it. C++'s
  `std::list::splice` leaves these cases undefined; here they throw and change nothing. That walk is
  why range moves are O(k). Moving all of another list is detected and done in O(1).
- **A fast stable sort.** `Sort` copies the values into pooled buffers and sorts them with the
  BCL's introsort, which is specialized for primitive keys. It then sorts each run of equal keys by
  original position, which makes the result stable, and relinks the nodes in one pass.

### Benchmarks

`int` values, compared with `LinkedList<int>` (the baseline) and, where it does the same job, `List<int>` or
`Queue<int>`. Per operation unless marked total.

| Operation | N | DoublyLinkedList | LinkedList | List or Queue |
| --- | ---: | ---: | ---: | ---: |
| Move a node to the front (LRU) | 100,000 | **8.8 ns** | 10.1 ns | – |
| Round robin: move the current item to the back | 100,000 | 7.7 ns (`Rotate(1)`) | 10.0 ns | **1.9 ns** (`Queue` Dequeue + Enqueue) |
| Join two halves and split them again (total) | 1,000 | **1.0 µs** | 9.4 µs (node by node) | – |
| Join two halves and split them again (total) | 100,000 | **141 µs** | 939 µs | – |
| Sort (total) | 1,000 | 86 µs | **77 µs** (copy out, `Array.Sort`, write back) | – |
| Sort (total) | 100,000 | 5.5 ms / 0 B | **4.6 ms** / 0.4 MB | – |
| `AddLast` N values (total) | 100,000 | 1.11 ms / 4.6 MB | 1.13 ms / 4.6 MB | **0.16 ms / 1.0 MB** (`List.Add`) |
| `foreach` over all (total) | 100,000 | 117 µs | 116 µs | **32 µs** (`List`) |

**Use it when** you move nodes or whole runs between lists: splicing and splitting are 7–9× faster than moving
nodes one by one, node moves are 13% faster than `Remove` plus `AddFirst`, and the list can be circular.

**Don't use it when**

- you only add, remove at the ends and iterate: it costs the same as `LinkedList<T>`, and `List<T>` or `Queue<T>`
  is 3–7× faster;
- you need a fast sort: copying the values out, sorting the array and writing them back is 10–20% faster, although
  `Sort` is stable and allocates nothing.

`--filter "*DoublyLinkedList*"`

---

## `Deque<T>`

A double-ended queue: one array used as a ring, like `Queue<T>`, but open at both ends. `AddFirst`, `AddLast`,
`RemoveFirst` and `RemoveLast` are amortized O(1), the indexer is O(1), and it implements `IList<T>`. The BCL has no
deque. `Queue<T>` removes only from the front, `Stack<T>` only from the top, `List<T>` moves every element to
change the front, and `LinkedList<T>` allocates a node per element and can't index.

Typical uses: sliding-window maximum or minimum (a monotonic deque), 0-1 BFS (weight-0 edges to the front,
weight-1 edges to the back), undo histories with a cap (drop the oldest), work-stealing queues, round-robin
scheduling (`Rotate`), and any list that grows or shrinks at the front.

### Example

The busiest minute of the last five, updated as each minute's request count arrives. The deque holds the minutes that
could still be a later window's peak, oldest first, with their counts strictly decreasing. A new minute removes from
the back every minute it beats, then joins at the back. The minute at the front leaves once it falls out of the
window, and the front is always the peak. Every minute is added once and removed at most once, so each step is O(1)
amortized, where rescanning the window is O(window). The second example,
[`DequeUndoHistoryExample.cs`](samples/Lacuna.Collections.Samples/Examples/DequeUndoHistoryExample.cs), is an undo
history that drops its oldest edit, which a `Stack<T>` can't do.

```csharp
var candidates = new Deque<int>();   // minutes, oldest first, with strictly decreasing request counts

for (int minute = 0; minute < requests.Length; minute++)
{
    while (candidates.TryPeekLast(out int last) && requests[last] <= requests[minute])
    {
        candidates.RemoveLast();          // beaten by this minute: never the peak again
    }

    candidates.AddLast(minute);
    if (candidates.PeekFirst() <= minute - Window)
    {
        candidates.RemoveFirst();         // fell out of the window
    }

    int peak = candidates.PeekFirst();
    // …
}
```

Full example: [`DequeExample.cs`](samples/Lacuna.Collections.Samples/Examples/DequeExample.cs). Run it with
`dotnet run --project samples/Lacuna.Collections.Samples -- Deque`, or `-- DequeUndoHistory` for the second.

### API and complexity

```csharp
var deque = new Deque<int>([3, 4, 5]);
deque.AddFirst(2);                  // 2, 3, 4, 5
deque.AddLast(6);                   // 2, 3, 4, 5, 6
int first = deque.RemoveFirst();    // 2; the deque is 3, 4, 5, 6
int last = deque.RemoveLast();      // 6; the deque is 3, 4, 5
int middle = deque[1];              // 4: O(1) by index
deque.Insert(1, 9);                 // 3, 9, 4, 5: only the 3 moves
deque.Rotate(1);                    // 9, 4, 5, 3
foreach (int x in deque.EnumerateBackward()) { }   // 3, 5, 4, 9
```

n is `Count` and m is the number of elements added or removed.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(int capacity)`, `new(IEnumerable<T>)` | O(1), O(1), O(n) | |
| `Count`, `Capacity`, indexer get and set | O(1) | Setting an element invalidates enumerators, as in `List<T>` |
| `AddFirst`, `AddLast` | Amortized O(1) | The array doubles when full |
| `RemoveFirst`, `RemoveLast`, `PeekFirst`, `PeekLast` | O(1) | Throw `InvalidOperationException` when empty |
| `TryRemoveFirst`, `TryRemoveLast`, `TryPeekFirst`, `TryPeekLast` | O(1) | Return `false` when empty |
| `AddRange(IEnumerable<T>)` | O(m) | Appends; an `ICollection<T>` is copied in bulk after growing at most once |
| `Insert(index, item)`, `RemoveAt(index)` | O(min(index, n − index)) | Moves only the shorter side, so both are O(1) near either end |
| `RemoveRange(index, count)` | O(min(index, n − index − count)) | Plus O(count) to clear the slots when `T` holds references. Removing a prefix or suffix moves nothing |
| `Rotate(int count)` | O(min(k, n − k)) | Moves k = count mod n elements from the front to the back (negative: back to front). O(1) when `Count == Capacity` |
| `IndexOf`, `Contains`, `Remove(T)` | O(n) | `EqualityComparer<T>.Default`, vectorized for primitives via `Array.IndexOf` |
| `Clear()` | O(n), or O(1) | O(1) when `T` holds no references. Keeps the capacity |
| `EnsureCapacity(int)`, `TrimExcess()`, `TrimExcess(int)` | O(n) if resized | As in `Queue<T>` and `List<T>` |
| `GetEnumerator()`, `EnumerateBackward()` | O(1) per step | Struct enumerators |
| `ToArray()`, `CopyTo(T[], int)` | O(n) | First to last, in at most two block copies |

### .NET conventions followed

- Names follow the BCL's two-ended type, `LinkedList<T>`: `AddFirst`, `AddLast`, `RemoveFirst`, `RemoveLast`.
  The `Peek` and `Try` forms follow `Queue<T>` (`TryRemoveFirst` is `TryDequeue` at the front), and `EnsureCapacity`
  and `TrimExcess` follow `Queue<T>` and `List<T>`. An empty deque throws the same message as an empty `Queue<T>`.
- Implements `IList<T>`, `IReadOnlyList<T>` and non-generic `ICollection`, with `List<T>`'s exceptions for indexes,
  ranges and `CopyTo`. `ICollection<T>.Add` adds at the end.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe, like the other
  `System.Collections.Generic` types.

### Design choices

- **A ring, not blocks.** C++'s `std::deque` uses a map of fixed-size blocks, so pointers to elements survive
  growth. .NET code holds indexes, not pointers, so one ring buffer is simpler and gives the fastest indexer and
  enumerator. The cost is that growing copies every element once, as `List<T>` and `Queue<T>` do. Capacity is not
  rounded to a power of two, so `new Deque<T>(n)` and `TrimExcess` keep exactly the size asked for. Wrapping is a
  compare and subtract, not a mask.
- **Shift the shorter side.** `Insert`, `RemoveAt` and `RemoveRange` move the elements before the change towards the
  back, or the ones after it towards the front, whichever is fewer. Each move is at most three `Array.Copy` calls,
  one per stretch that wraps on neither side, so it runs at `memmove` speed.
- **Cheap rotation.** `Rotate` copies only the smaller part into the free slots at the other end. When the deque is
  full there are no free slots, and the ring only needs a new start, so rotation is O(1). `TrimExcess(Count)` makes it
  full on purpose.
- **No leaks.** Removed slots are cleared when `T` holds references, so the deque never keeps a removed object alive.
  For other types, clearing is skipped and `Clear` is O(1). The tests check every free slot after every operation.

### Benchmarks

`int` values, compared with `LinkedList<int>`, the BCL's only two-ended type, and with `Queue<int>` or `List<int>`
where those already do the job. Per operation unless marked total.

| Operation | N | Deque | LinkedList | Queue, List or a scan |
| --- | ---: | ---: | ---: | ---: |
| Sliding-window maximum, window 100 (total) | 1,000 | **2.0 µs** / 184 B | 13.3 µs / 48 KB | 19.9 µs (vectorized rescan of the window) |
| Sliding-window maximum, window 100 (total) | 100,000 | **0.72 ms** / 184 B | 1.82 ms / 4.8 MB | 2.13 ms |
| Add at a random end, remove from a random end | 1,000 | **2.6 ns** / 0 B | 16.0 ns / 48 B | – |
| Add at a random end, remove from a random end | 100,000 | **3.0 ns** / 0 B | 19.0 ns / 48 B | – |
| `AddFirst` N values (total) | 1,000 | **1.7 µs** / 8 KB | 6.2 µs / 47 KB | – |
| `AddFirst` N values (total) | 100,000 | **0.42 ms** / 1.0 MB | 1.40 ms / 4.6 MB | – |
| FIFO: `AddLast` + `RemoveFirst` | 100,000 | **1.40 ns** | – | 1.89 ns (`Queue` Enqueue + Dequeue) |
| `Insert` + `RemoveAt` among the first 16 | 1,000 | **34 ns** | – | 61 ns (`List`) |
| `Insert` + `RemoveAt` among the first 16 | 100,000 | **34 ns** | – | 9,020 ns (`List`) |
| `Insert` + `RemoveAt` at random indexes | 1,000 | 64 ns | – | **39 ns** (`List`) |
| `Insert` + `RemoveAt` at random indexes | 100,000 | **2.2 µs** | – | 4.4 µs (`List`) |
| Read at a random index | 100,000 | 0.73 ns | – | **0.46 ns** (`List`) |
| `foreach` over all (total) | 100,000 | 47 µs | 118 µs | **32 µs** (`List`) |

**Use it when** you work at both ends: against `LinkedList<T>` it is 6× faster per add-and-remove, 3× faster to
build, uses a fifth of the memory and allocates nothing per element. The monotonic sliding window is 2.5–6.6×
faster than with `LinkedList<T>` and 3–10× faster than rescanning the window with SIMD. Inserting and removing near
the front of a large list is 270× faster than `List<T>` at 100,000 elements. As a plain FIFO queue it matched
`Queue<T>` or beat it (by 25% in this run).

**Don't use it when**

- you mostly read by index or iterate: `List<T>` is 1.6–2× faster to index and 1.3–1.5× faster to enumerate,
  because the deque has to wrap its index;
- you insert and remove at random positions in small lists: `List<T>` is 1.6× faster at 1,000 elements, as one
  `memmove` beats the deque's bookkeeping. From about 10,000 elements, moving the shorter side wins (2× at 100,000).

`--filter "*Deque*"`

---

## `CircularBuffer<T>`

A fixed-capacity ring buffer: it holds at most `Capacity` elements, and adding to a full buffer overwrites the
element at the other end instead of growing. It always holds the most recent N items, never allocates after it is
created, and needs no trimming. Index 0 is the oldest element. `AddLast` overwrites the oldest when full, and
`AddFirst` the newest; their `out` overloads return the element they overwrote. The BCL has nothing like it: the usual
workaround is a `Queue<T>` with a `Dequeue` before every `Enqueue`, which can't index and grows if one is missed.

Typical uses: the last N log lines or events, recent-activity lists, moving averages and other statistics over the
last N samples, sliding-log rate limiters, and audio or sensor sample buffers.

### Example

A rate limiter that allows at most five requests in any ten seconds. It keeps the times of the last five accepted
requests. A request is refused if the buffer is full and its oldest time is less than ten seconds ago. Accepting
a request overwrites that oldest time, so the log never grows.

```csharp
private readonly CircularBuffer<double> _accepted = new(limit);   // times of the last `limit` accepted requests

public bool TryAccept(double now, out double retryAt)
{
    if (_accepted.IsFull && now - _accepted.PeekFirst() < windowSeconds)
    {
        retryAt = _accepted.PeekFirst() + windowSeconds;
        return false;
    }

    _accepted.AddLast(now);   // when full, overwrites the oldest time, which is now outside the window
    retryAt = now;
    return true;
}
```

Full example: [`CircularBufferExample.cs`](samples/Lacuna.Collections.Samples/Examples/CircularBufferExample.cs). Run
it with `dotnet run --project samples/Lacuna.Collections.Samples -- CircularBuffer`.

### API and complexity

```csharp
var recent = new CircularBuffer<int>(capacity: 3);
recent.AddLast(1);
recent.AddLast(2);
recent.AddLast(3);                          // full: 1, 2, 3
bool full = recent.AddLast(4, out int dropped);   // true, dropped 1; now 2, 3, 4
int newest = recent[^1];                    // 4; recent[0] is the oldest
foreach (int x in recent.EnumerateBackward()) { }   // 4, 3, 2

// Sum without copying: the contents as two spans, oldest first.
recent.GetSpans(out ReadOnlySpan<int> first, out ReadOnlySpan<int> second);

recent.SetCapacity(2);                      // keeps the newest: 3, 4
```

n is `Count`.

| Member | Time | Notes |
| --- | --- | --- |
| `new(capacity)`, `new(capacity, IEnumerable<T>)` | O(capacity), O(capacity + m) | The second keeps the last `capacity` of m elements |
| `Count`, `Capacity`, `IsFull`, indexer get and set | O(1) | Index 0 is the oldest. Setting an element invalidates enumerators, as in `List<T>` |
| `AddLast(item)`, `AddLast(item, out overwritten)` | O(1) | When full, overwrites the oldest; the second form returns it and `true` |
| `AddFirst(item)`, `AddFirst(item, out overwritten)` | O(1) | When full, overwrites the newest |
| `RemoveFirst`, `RemoveLast`, `PeekFirst`, `PeekLast` | O(1) | Throw `InvalidOperationException` when empty |
| `TryRemoveFirst`, `TryRemoveLast`, `TryPeekFirst`, `TryPeekLast` | O(1) | Return `false` when empty |
| `GetSpans(out first, out second)` | O(1) | Read-only views of the storage, oldest first; valid until the next change |
| `IndexOf`, `Contains` | O(n) | `EqualityComparer<T>.Default`, vectorized for primitives via `Array.IndexOf` |
| `SetCapacity(int)` | O(min(n, capacity)) | Keeps the newest elements if they don't all fit |
| `Clear()` | O(n), or O(1) | O(1) when `T` holds no references. Keeps the capacity |
| `GetEnumerator()`, `EnumerateBackward()` | O(1) per step | Struct enumerators, oldest first and newest first |
| `ToArray()`, `CopyTo(T[], int)` | O(n) | Oldest first, in at most two block copies |

### .NET conventions followed

- Shares its names with `Deque<T>` (`AddFirst`, `AddLast`, `RemoveFirst`, `RemoveLast`, the `Peek` and `Try`
  forms), and its empty-buffer exception with `Queue<T>`. The overwriting add takes an `out` parameter for the element
  it replaced and returns whether it replaced one, the `Try` pattern's shape.
- Implements `IReadOnlyList<T>` and non-generic `ICollection`, like `Queue<T>`, but not `ICollection<T>`: an `Add`
  that may silently drop an element, and a `Remove(T)` from the middle, don't fit a fixed ring.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe, like the other
  `System.Collections.Generic` types.

### Design choices

- **A separate type, not a mode of `Deque<T>`.** Overwriting at capacity and growing at capacity are different
  contracts, and a mode would put an extra check on every add. Without growth, an add to a full buffer is one store
  and one head move, and the capacity can't be exceeded by mistake.
- **Spans, not a copy.** `GetSpans` hands out the two stretches of the ring, so a moving average or a search can use
  span and vector code directly. They are read-only, so the buffer's order can't be corrupted through them.
- **Any capacity.** The capacity is exactly the one asked for, not rounded to a power of two, so a "last 1,000"
  buffer holds 1,000. Wrapping is a compare and subtract, as in `Deque<T>`.
- **No leaks.** Overwritten and removed slots are cleared when `T` holds references (an overwrite replaces the
  reference, so it needs no extra work). The tests check every free slot after every operation.

### Benchmarks

`long` values in a full buffer of N, compared with `Queue<long>` kept at N by a `Dequeue` before each `Enqueue` (the
baseline) and, for adds, with `Deque<long>` used the same way. Per operation unless marked total.

| Operation | N | CircularBuffer | Queue | Deque |
| --- | ---: | ---: | ---: | ---: |
| Add to a full buffer, dropping the oldest | 1,000 | **0.57 ns** | 2.39 ns | 1.89 ns |
| Add to a full buffer, dropping the oldest | 100,000 | **0.64 ns** | 1.97 ns | 1.21 ns |
| Sum the contents (total) | 1,000 | **69 ns** (`GetSpans`, vector sum); 447 ns `foreach` | 428 ns `foreach` | – |
| Sum the contents (total) | 100,000 | **5.8 µs** (`GetSpans`, vector sum); 45.6 µs `foreach` | 43.5 µs `foreach` | – |
| Read the element at a random position | 1,000 | **0.53 ns** | 434 ns (`ElementAt`) | – |
| Read the element at a random position | 100,000 | **0.66 ns** | 37,600 ns (`ElementAt`) | – |

**Use it when** you keep the last N items: adding is 3–4× faster than `Queue<T>` (one store, against a dequeue and
an enqueue) and 2–3× faster than `Deque<T>`, reading the k-th most recent item is O(1) where `Queue<T>` can only
walk to it, and `GetSpans` lets SIMD code sum or scan the contents 6–8× faster than `foreach`.

**Don't use it when** you need the collection to grow, or to drop items only when you say so: use `Deque<T>` or
`Queue<T>`. Enumerating with `foreach` costs the same as `Queue<T>`, so a buffer you only fill and iterate gains
nothing but the guarantee that it stays at N.

`--filter "*CircularBuffer*"`

---

## `FenwickTree<T>` and `RangeFenwickTree<T>`

A Fenwick tree (binary indexed tree) over a fixed number of values. A plain array updates a value
in O(1) but needs O(n) to add up a range. An array of prefix sums adds up a range in O(1) but needs
O(n) to update a value. A Fenwick tree does both in O(log n), so it wins when updates and queries
are mixed. It is one array of n + 1 values with no per-element overhead. `RangeFenwickTree<T>` is the two-tree
variant whose update adds to a whole range of values, also in O(log n).

Typical uses: running totals that keep changing (sales per day, bytes per bucket), counting
inversions or "how many seen so far are smaller than x" over value buckets, cumulative frequency
tables, and weighted random choice (`UpperBound` with a random number below the total).

`T` needs only `+`, `-` and an additive identity (`IAdditionOperators<T, T, T>`,
`ISubtractionOperators<T, T, T>`, `IAdditiveIdentity<T, T>`), so `int`, `long`, `double`,
`decimal`, `Half` and `Complex` all work. `LowerBound` and `UpperBound` also compare values with
`Comparer<T>.Default`.

`RangeFenwickTree<T>` keeps the differences between neighbouring values in one tree and the differences times their
index in another, so the sum of the first k values is `k × prefix(d) - prefix(d × j)`. It needs multiplication and
conversion from `int`, so `T` is constrained to `INumberBase<T>`. Each operation costs about twice a plain
`FenwickTree<T>`'s.

### Example

Order counts per day of the month, with month-to-date totals while late corrections keep changing past days. A plain
array makes each total O(n), and an array of running totals makes each correction O(n). The Fenwick tree does both in
O(log n), and `LowerBound` searches the running totals.

```csharp
// Orders on days 1 to 14 of a 30-day month; index 0 is day 1.
int[] firstTwoWeeks = [12, 9, 15, 7, 11, 4, 3, 14, 10, 13, 8, 12, 5, 2];
var orders = new FenwickTree<int>(30);
for (int day = 1; day <= firstTwoWeeks.Length; day++)
{
    orders.Add(day - 1, firstTwoWeeks[day - 1]);
}

output.WriteLine($"Month to date (days 1-14): {orders.PrefixSum(14)} orders");
output.WriteLine($"Week 2 (days 8-14):        {orders.RangeSum(7, 7)} orders");

// Late corrections touch past days: three orders on day 4 were cancelled, and day 9's count was
// re-imported. Each is one O(log n) update; every running total stays correct.
orders.Add(3, -3);
orders[8] = 16;   // sets day 9 by adding the difference
output.WriteLine($"After corrections, days 1-14: {orders.PrefixSum(14)} orders; day 4 now {orders[3]}, day 9 now {orders[8]}");

// A binary search over the running totals: the first day on which the month passed 100 orders.
int index = orders.LowerBound(100);
output.WriteLine($"The month reached 100 orders on day {index + 1} (running total {orders.PrefixSum(index + 1)}).");
```

Full example: [`FenwickTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/FenwickTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- FenwickTree`.

Hotel occupancy, where each booking adds rooms to a run of nights and the report needs room-nights for any period. A
booking and a report are O(log n) each, however long the stay or the period.

```csharp
var roomsBooked = new RangeFenwickTree<int>(14);     // two weeks of nights

Booking[] bookings =
[
    new("Alice Example", FirstNight: 0, Nights: 5, Rooms: 2),
    new("Example Ltd", FirstNight: 2, Nights: 3, Rooms: 6),
    new("Bob Example", FirstNight: 4, Nights: 7, Rooms: 1),
    new("Carol Example", FirstNight: 9, Nights: 2, Rooms: 3),
];
foreach (Booking b in bookings)
{
    roomsBooked.AddToRange(b.FirstNight, b.Nights, b.Rooms);   // O(log n), however long the stay
}

// Example Ltd cancels one of its six rooms: subtract it from the same nights.
roomsBooked.AddToRange(2, 3, -1);
// …
output.WriteLine($"Room-nights in week 1: {roomsBooked.RangeSum(0, 7)}");
output.WriteLine($"Room-nights in week 2: {roomsBooked.RangeSum(7..)}");
output.WriteLine($"Weekend of 12-13 June: {roomsBooked.RangeSum(5, 2)} room-nights");
```

Full example: [`RangeFenwickTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/RangeFenwickTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- RangeFenwickTree`.

### API and complexity

```csharp
var sales = new FenwickTree<int>([5, 3, 0, 8, 2]);

sales.Add(2, 4);                    // values are now 5, 3, 4, 8, 2
int firstThree = sales.PrefixSum(3);    // 12
int middle     = sales.RangeSum(1, 3);  // 15  (3 + 4 + 8)
int lastTwo    = sales.RangeSum(^2..);  // 10
sales[4] = 7;                       // sets a value (adds the difference)
int reached13  = sales.LowerBound(13);  // 3: running totals are 5, 8, 12, 20, 27
```

n is `Count`; k is the size of a range. Both types have the members below unless the notes say otherwise.

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | All values zero |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Built in place, not by n updates |
| `Count` | O(1) | Fixed at construction |
| `Add(int index, T delta)` | O(log n) | Point update |
| `AddToRange(int index, int count, T delta)`, `AddToRange(Range, T delta)` | O(log n) | `RangeFenwickTree` only: adds `delta` to every value in the range |
| `this[int]` get | O(log n) | `FenwickTree`: O(1) on average, recovered from the tree by subtraction |
| `this[int]` set | O(log n) | Adds the difference from the current value |
| `PrefixSum(int count)` | O(log n) | Sum of the first `count` values; 0 ≤ `count` ≤ `Count` |
| `RangeSum(int index, int count)`, `RangeSum(Range)` | O(log n) | `Range` accepts `^` indexes |
| `LowerBound(T)`, `UpperBound(T)` | O(log n) | `FenwickTree` only: first index whose running total is ≥ / > a target; needs non-negative values |
| `Clear()` | O(n) | Sets every value to zero; the length is unchanged |
| `GetEnumerator()` | O(1) per step on average | Struct enumerator; values in index order |
| `CopyTo` (3 overloads), `ToArray()` | O(log n + k) / O(n) | Point values, not the internal partial sums |

### .NET conventions followed

- Implements `IReadOnlyList<T>` over the point values, so LINQ and `foreach` see the values, not
  the internal partial sums. It doesn't implement `IList<T>` or `ICollection<T>`: the length is
  fixed and `Add` means "add to a value", not "append".
- Zero-based indexes. `RangeSum(index, count)` takes the same arguments, and throws the same exceptions with the
  same parameter names, as `List<T>.GetRange`; `CopyTo(index, array, arrayIndex, count)` takes the same arguments
  as `List<T>.CopyTo`. `RangeSum(Range)` and `AddToRange(Range, delta)` accept any `Range`, including `^`
  indexes, and throw `ArgumentOutOfRangeException` naming `range` when it falls outside the tree.
- Versioned struct enumerators throw `InvalidOperationException` after a change. XML docs on every
  public member, a `DebuggerDisplay` and a debugger type proxy that shows the values.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **Generic math, not a monoid policy.** A Fenwick tree needs subtraction (to answer a range sum
  from two prefix sums and to recover a single value), so it is built on the generic-math operator
  interfaces rather than an associative-combine abstraction. Structures that only need an
  associative operation, such as a segment tree for min or max, are a better fit for that.
- **Overflow follows the operators.** Arithmetic is unchecked, like `+` itself: integer sums wrap,
  `decimal` throws `OverflowException`, floating-point sums round. Wrapping is harmless for
  integers. Any sum whose true value fits in `T` comes back exactly, even if a partial sum stored
  inside the tree wrapped (the arithmetic is exact modulo 2^bits). With floating-point values,
  reading a value back can differ in the last bits from the value set. If an operator throws
  part-way through an update, that update is partly applied.
- **The getter is O(1) on average.** A value is recovered from its node by subtracting the nodes
  that cover the rest of the node's span, one per trailing zero bit of its position. That makes
  enumeration, `CopyTo` and `ToArray` O(n) without a separate copy of the values.
- **`RangeSum` walks to the common ancestor.** The two prefix walks share their upper part, so
  it stops when they meet instead of computing two full prefix sums.
- **Overflow-safe indexing.** Index loops compare as `uint`, so `i + lowbit(i)` can't wrap into a
  negative index even for trees with more than 2^30 values.

### Benchmarks

`long` values; ranges are uniformly random, so a range covers N/3 values on average. The baseline is a plain array
(O(1) update, O(k) range sum); the prefix-sum array does an O(n) update and an O(1) sum. Both use `Vector<long>`
loops, so they are as fast as those approaches get. The segment trees, which can do the same job, are included.
Per operation unless marked total.

**Point add + range sum** (`FenwickTreeRangeSumBenchmarks`)

| N | Updates | FenwickTree | SegmentTree&lt;SumMonoid&gt; | Plain array | Prefix-sum array |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 10% | **3.1 ns** | 6.2 ns | 22.2 ns | 5.0 ns |
| 1,000 | 50% | **2.6 ns** | 5.6 ns | 13.0 ns | 19.8 ns |
| 1,000 | 90% | **2.0 ns** | 6.5 ns | 2.6 ns | 34.8 ns |
| 100,000 | 10% | **7.6 ns** | 38.4 ns | 2,240 ns | 494 ns |
| 100,000 | 50% | **10.0 ns** | 12.1 ns | 1,190 ns | 2,720 ns |
| 100,000 | 90% | 14.2 ns | **13.7 ns** | 246 ns | 4,710 ns |

**Range add + range sum, 50/50** (`RangeFenwickTreeRangeAddBenchmarks`)

| N | RangeFenwickTree | LazySegmentTree&lt;RangeAddSum&gt; | Plain array |
| ---: | ---: | ---: | ---: |
| 1,000 | **7.1 ns** | 49 ns | 25 ns |
| 100,000 | **24 ns** | 139 ns | 3,010 ns |

**Build from N values** (total, `FenwickTreeConstructionBenchmarks`)

| N | `new FenwickTree(span)` | N × `Add` | `new SegmentTree(span)` | Prefix-sum array |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | **0.81 µs** | 2.1 µs | 0.92 µs | 1.5 µs |
| 100,000 | **135 µs** | 458 µs | 340 µs / 2.0 MB | 200 µs / 0.8 MB |

**Use it when** values change *and* you need sums over ranges. At 100,000 values it is 17–330× faster than either
array on every mix, and the gap grows with N. It matches or beats `SegmentTree<SumMonoid>` (they tie when nine in
ten operations are updates) in half the memory. For range updates, `RangeFenwickTree<T>` is about 6× faster than
`LazySegmentTree<RangeAddSum>`.

**Don't use it when**

- the values never change: a prefix-sum array answers range sums in O(1);
- the data is small and almost every operation is an update: at 1,000 values with 90% updates a plain array is
  within 30%;
- you need min, max or another aggregate that can't be subtracted: use `SegmentTree<T, TOp>`.

`--filter "*FenwickTree*"` (runs both Fenwick classes)

---

## `SegmentTree<T, TOp>` and `LazySegmentTree<T, TAction, TPolicy>`

A segment tree holds a fixed-length sequence and, for every power-of-two-aligned block of it, the
block's *aggregate*: its sum, minimum, gcd or anything else you can compute with an associative
operation. Any range is covered by at most 2 log n blocks, so the aggregate of `[i, j)` costs
O(log n) instead of a scan, and changing one element updates the log n blocks that contain it. A
prefix-sum array answers sum queries in O(1) but needs O(n) per update, and it can't do min or max at
all. The lazy variant also applies an update (add 5, set to 0, …) to a whole range in O(log n). The operation
is a struct type argument: see [`IMonoid<T>`](#the-operation-is-a-type-imonoidt) and
[`IMonoidAction<T, TAction>`](#range-updates-imonoidactiont-taction) below.

Typical uses: range minimum/maximum over a changing array (sliding-window extremes, scheduling
capacity, "highest bar in this range"), running totals with edits, interval bookkeeping with range
assignments, and binary searches over prefix aggregates ("how far can I go before the total exceeds
my budget?") with `MaxRight`/`MinLeft`.

### Example

Peak CPU over any window of a day's hourly readings. A prefix-sum array can't answer this, because a maximum can't be
subtracted out. A segment tree over `MaxMonoid<int>` answers any window in O(log n), takes a corrected reading in
O(log n), and `MaxRight` finds the first hour at or over a limit.

```csharp
// Hourly CPU % for one server, 00:00 to 23:00.
int[] cpu = [12, 10, 9, 8, 8, 11, 25, 48, 66, 71, 64, 58, 62, 69, 74, 70, 63, 55, 41, 33, 28, 22, 17, 14];
var peaks = new SegmentTree<int, MaxMonoid<int>>(cpu);

output.WriteLine($"Peak over the whole day:   {peaks.Aggregate()}%");
output.WriteLine($"Peak 09:00-17:00:          {peaks.Aggregate(9..17)}%");
output.WriteLine($"Peak 00:00-06:00:          {peaks.Aggregate(0, 6)}%");

// The 11:00 sample was lost and re-sent later: replace it in O(log n).
peaks[11] = 93;
output.WriteLine($"After correcting 11:00 to 93%, the 09:00-17:00 peak is {peaks.Aggregate(9..17)}%");

// MaxRight finds the longest run from a start hour for which the predicate holds. With max as the
// aggregate, "peak below 70" stops at the first hour that reaches 70: an O(log n) search.
foreach (int from in (int[])[0, 10, 15])
{
    int end = peaks.MaxRight(from, peak => peak < 70);
    output.WriteLine(end < peaks.Count
        ? $"From {from:00}:00 the first hour at 70% or more is {end:00}:00 ({peaks[end]}%)"
        : $"From {from:00}:00 no later hour reaches 70%");
}
```

Full example: [`SegmentTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- SegmentTree`.

The best run of consecutive trading days in any date range. No ready-made monoid can answer this, because the best
run of two neighbouring blocks may cross the join. A custom [`IMonoid<T>`](#the-operation-is-a-type-imonoidt) keeps
four numbers per block, which are enough to combine two blocks. The value is its own monoid, so the tree is
`SegmentTree<Runs, Runs>`. The operation isn't commutative, and the tree always passes the earlier block as `left`.

```csharp
public readonly record struct Runs(int Total, int BestFromStart, int BestToEnd, int Best) : IMonoid<Runs>
{
    public static Runs Day(int profit) => new(profit, Math.Max(profit, 0), Math.Max(profit, 0), Math.Max(profit, 0));

    public static Runs Identity => default;

    public static Runs Combine(Runs left, Runs right) => new(
        left.Total + right.Total,
        Math.Max(left.BestFromStart, left.Total + right.BestFromStart),
        Math.Max(right.BestToEnd, left.BestToEnd + right.Total),
        Math.Max(Math.Max(left.Best, right.Best), left.BestToEnd + right.BestFromStart));  // or the run across the join
}
// …
int[] profit = [120, -40, 85, -200, 60, 75, 90, -30, 110, -150, 40, 30, -20, 95];
var days = new SegmentTree<Runs, Runs>(profit.Select(Runs.Day));

Runs week1 = days.Aggregate(0, 7);                         // best run 225
Runs fortnight = days.Aggregate();                         // best run 305: days 5-9, across the weeks
days[3] = Runs.Day(-60);                                   // a correction, O(log n)
int end = days.MaxRight(0, runs => runs.Best < 250);       // 6: a run first reaches 250 on day 7
```

Full example: [`SegmentTreeCustomMonoidExample.cs`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeCustomMonoidExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- SegmentTreeCustomMonoid`.

Seat prices in a theatre row, changed by discounts and surcharges that each cover a range of seats, with the total and
the cheapest seat of any block. No ready-made policy combines "multiply, then add" with "total and minimum", so the
example defines its own [`IMonoidAction`](#range-updates-imonoidactiont-taction). `PriceSummary(Total, Cheapest)` and
`PriceRule(Multiplier, Surcharge)` are record structs.

```csharp
public readonly struct SeatPricing : IMonoidAction<PriceSummary, PriceRule>
{
    public static PriceSummary Identity => new(0m, decimal.MaxValue);

    public static PriceSummary Combine(PriceSummary left, PriceSummary right) =>
        new(left.Total + right.Total, Math.Min(left.Cheapest, right.Cheapest));

    public static PriceRule IdentityAction => new(1m, 0m);

    // Older first, then newer: m2 × (m1 × p + s1) + s2.
    public static PriceRule Compose(PriceRule newer, PriceRule older) =>
        new(newer.Multiplier * older.Multiplier, newer.Multiplier * older.Surcharge + newer.Surcharge);

    // A block's total gains the surcharge once per seat; a non-negative multiplier keeps the cheapest seat cheapest.
    public static PriceSummary Apply(PriceRule rule, PriceSummary block, int length) =>
        new(block.Total * rule.Multiplier + rule.Surcharge * length, block.Cheapest * rule.Multiplier + rule.Surcharge);
}
// …
var row = new LazySegmentTree<PriceSummary, PriceRule, SeatPricing>(
    Enumerable.Repeat(new PriceSummary(40m, 40m), 12));

row.Apply(0, 3, new PriceRule(0.8m, 0m));    // seats 1-3 have a restricted view: 20% off
row.Apply(4..8, new PriceRule(1m, 15m));     // seats 5-8 are centre stalls: +15.00
row.Apply(.., new PriceRule(0.9m, 0m));      // early-bird sale on the whole row: 10% off
// …
PriceSummary block = row.Aggregate(first, count);   // O(log n), whatever the size of the block
```

Full example: [`LazySegmentTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- LazySegmentTree`.

Loading-dock bookings with the ready-made policies. `RangeAddMin` keeps the free docks in each hour: a booking is
accepted if the minimum over its hours is above zero, and then takes one dock from each of those hours.
`RangeAssignSum` keeps the labour rate per hour, where later shifts overwrite earlier ones.

```csharp
var free = new LazySegmentTree<int, int, RangeAddMin<int>>(Enumerable.Repeat(3, 12));   // 3 docks, 06:00-18:00
// …
if (free.Aggregate(hours) > 0)      // a dock is free in every hour of the booking, O(log n)
{
    free.Apply(hours, -1);          // take it, O(log n)
}
// …
int end = free.MaxRight(start, fewest => fewest > 0);   // the longest booking that could start then

var rate = new LazySegmentTree<decimal, decimal?, RangeAssignSum<decimal>>(12);
rate.Apply(.., 18.50m);             // the standard rate all day
rate.Apply(0, 2, 24.00m);           // early shift
rate.Apply(10.., 27.75m);           // overtime
decimal day = rate.Aggregate();     // 251.50
```

Full example: [`LazySegmentTreeRangePoliciesExample.cs`](samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeRangePoliciesExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- LazySegmentTreeRangePolicies`.

### API and complexity

```csharp
var sums = new SegmentTree<int, SumMonoid<int>>([5, 3, 8, 6, 1]);

int total  = sums.Aggregate();             // 23, O(1)
int middle = sums.Aggregate(1, 3);         // 3 + 8 + 6 = 17
sums[2] = 0;                               // O(log n)
int prefix = sums.Aggregate(..3);          // 5 + 3 + 0 = 8
int end    = sums.MaxRight(0, s => s <= 10); // 3: [0, 3) is the longest prefix summing to at most 10

var lows = new SegmentTree<int, MinMonoid<int>>([7, 2, 9, 4, 6]);
int low  = lows.Aggregate(0, 3);           // 2

var tree = new LazySegmentTree<long, long, RangeAddSum<long>>([1, 2, 3, 4, 5]);
tree.Apply(1, 3, 10);                      // add 10 to [1, 4): 1, 12, 13, 14, 5
long sum = tree.Aggregate(0, 3);           // 26

var heights = new LazySegmentTree<int, int?, RangeAssignMin<int>>([5, 8, 6, 3, 9]);
heights.Apply(1..4, 7);                    // 5, 7, 7, 7, 9
int min = heights.Aggregate(1, 4);         // 7
```

n is `Count`. Both trees have a fixed length, set when they are created, of at most `MaxLength` (2^29). Both
types have the members below unless the notes say otherwise.

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | Every element starts as the identity |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Bottom-up build, no per-element updates |
| `Count` | O(1) | |
| `this[int]` get | O(1) / O(log n) | `SegmentTree` / `LazySegmentTree` |
| `this[int]` set | O(log n) | `tree[i] += x` works |
| `Aggregate()` | O(1) | The whole sequence; the identity when empty |
| `Aggregate(int index, int count)`, `Aggregate(Range)` | O(log n) | The identity for an empty range |
| `Apply(int index, int count, TAction)`, `Apply(Range, TAction)` | O(log n) | `LazySegmentTree` only. For one element pass a count of 1 |
| `MaxRight(int start, Predicate<T>)` | O(log n) | Largest `end` with `predicate(Aggregate(start..end))` |
| `MinLeft(int end, Predicate<T>)` | O(log n) | Smallest `start` with `predicate(Aggregate(start..end))` |
| `EnumerateMatches(Predicate<T>)`, `EnumerateMatches(int index, int count, Predicate<T>)`, `EnumerateMatches(Range, Predicate<T>)` | O((k + 1) log n) for k matches | `SegmentTree` only. Every element that passes, as `(Index, Value)`, skipping blocks the predicate rules out; lazy |
| `AsSpan()` | O(1) | `SegmentTree` only. A read-only view of the elements |
| `ToArray()`, `GetEnumerator()` | O(n) | Struct enumerator; the lazy tree pushes pending updates down first |

`MaxRight` and `MinLeft` are binary searches on the tree itself, so they cost O(log n) calls to the
predicate, not O(log² n). The predicate must be true for the identity (the aggregate of an empty
range) and *monotone*: once false for a range, false for every longer one. For example, with
`MaxMonoid`, `tree.MaxRight(i, m => m < h)` is the index of the first element at or after `i` that
is at least `h`. With `SumMonoid` over non-negative values, `tree.MaxRight(0, s => s <= budget)` is
the length of the longest affordable prefix.

`MaxRight` finds the first match; `SegmentTree.EnumerateMatches` finds every one. It walks the tree from the start of
the range, skips each block whose aggregate the predicate rules out, descends into the others, and tests each element
it reaches on its own value. It has the contract of the dictionary's
[`EnumerateMatches`](#finding-every-match): the predicate must be *sound* (false for a block's aggregate means false for
every element in it), every element returned has passed the test, and an *exact* test such as `max >= x` costs
O(log n) calls per match. The tests measure under 4 (k + 1) log₂ n; a loose test tests each node at most once, so at
most about two calls per element. Each match is an `(int Index, T Value)` pair, so
`foreach (var (i, v) in tree.EnumerateMatches(...))` works. The results come lazily from a struct enumerable that
doesn't allocate, and, like the tree's own enumerator, setting elements meanwhile is allowed: elements not yet
reached are tested with their current values.

`ThresholdSearchExtensions` has the same recipes for a `SegmentTree` as for the dictionary, by index, with the tree's
`(index, count)` and `Range` overloads:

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

They test `!(v < x)` and `!(v > x)` rather than `v >= x` and `v <= x`, so a NaN value, which the maximum and minimum
propagate, is reported instead of hiding the real matches in its block, and a NaN threshold throws. Full examples:
[`SegmentTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs) and
[`SegmentTreeFlagsExample.cs`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs).
`LazySegmentTree` has `MaxRight` and `MinLeft` but not these yet.

### The operation is a type: `IMonoid<T>`

The operation is passed as a struct type argument that implements `IMonoid<T>`, an interface with
static abstract members. This is the library's shared way to describe an aggregate:
[`AggregatingSortedDictionary<TKey, TValue, TOp>`](#aggregatingsorteddictionarytkey-tvalue-top) takes the same
interface, and the same ready-made monoids, for sparse keys that change.

```csharp
public interface IMonoid<T>
{
    static abstract T Identity { get; }               // Combine(Identity, x) == x == Combine(x, Identity)
    static abstract T Combine(T left, T right);       // must be associative; need not be commutative
}
```

Because the tree is declared `where TOp : struct, IMonoid<T>`, the JIT (and Native AOT) compiles a
separate copy of the tree for each monoid, with `TOp.Combine` called directly and usually inlined. There
is no delegate, no interface dispatch and no allocation, and nothing is generated at run time, so it
stays trimming- and AOT-safe. The benchmarks below show what a delegate would cost instead.

Ready-made monoids (all `readonly struct`s in `Lacuna.Collections`):

| Monoid | `Combine` | `Identity` | `T` constraint |
| --- | --- | --- | --- |
| `SumMonoid<T>` | `a + b` (unchecked) | 0 | `IAdditionOperators`, `IAdditiveIdentity` (any number, `BigInteger`, `Complex`) |
| `ProductMonoid<T>` | `a * b` (unchecked) | 1 | `IMultiplyOperators`, `IMultiplicativeIdentity` |
| `MinMonoid<T>` | smaller; NaN propagates | `MaxValue`, or +∞ for `double`/`float`/`Half`/`NFloat` | `IComparisonOperators`, `IMinMaxValue` |
| `MaxMonoid<T>` | larger; NaN propagates | `MinValue`, or −∞ for floating point | `IComparisonOperators`, `IMinMaxValue` |
| `GcdMonoid<T>` | greatest common divisor | 0 | `IBinaryInteger` (a monoid on non-negative values) |
| `BitwiseAndMonoid<T>`, `BitwiseOrMonoid<T>`, `BitwiseXorMonoid<T>` | `&`, `\|`, `^` | all bits set, 0, 0 | `IBinaryInteger` |
| `AnyMonoid`, `AllMonoid` | `\|\|`, `&&` | `false`, `true` | `bool` |

Summaries that need more than one number, such as a mean, a range or a regression line, are under
[Statistics](#statistics) below.

Writing your own takes a few lines. The simplest way is to let the value be its own monoid: a record struct that
implements `IMonoid<T>` for itself, passed as both type arguments. The operation need not be commutative: operands
are always combined in sequence order (the tests use string concatenation to check this).

```csharp
// The peak power and the energy of a stretch of hourly readings.
readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid<Demand>
{
    public static Demand Identity => default;

    public static Demand Combine(Demand left, Demand right) =>
        new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
}

var meter = new AggregatingSortedDictionary<DateTime, Demand, Demand>();
var hours = new SegmentTree<Demand, Demand>([new(40, 40), new(95, 95), new(80, 80)]);
Demand all = hours.Aggregate();             // (95, 215)
```

A separate monoid struct is still useful when one value type has several useful monoids, as `int` does, or when the
value type isn't yours.

#### Statistics

Means, ranges, counts and regression lines don't fit in a single number, so each comes as a summary type, which the
structure stores as its value, and a monoid that combines two summaries. Make the summary of one value with the
summary's one-argument constructor (two for a weighted value or a point), and read the statistics off the aggregate:

| Summary | Monoid | Gives | `T` |
| --- | --- | --- | --- |
| `MeanSummary<T>(Count, Sum)` | `MeanMonoid<T>` | `Mean` | `IFloatingPoint`: `double`, `decimal`, … |
| `VarianceSummary<T>(Count, Mean, SumOfSquaredDeviations)` | `VarianceMonoid<T>` | `Mean`, `Variance`, `SampleVariance`, `StandardDeviation`, `SampleStandardDeviation` | `IFloatingPointIeee754`: `double`, `float`, … |
| `ArgExtremum<T, TArg>(Value, Arg)` | `ArgMaxMonoid<T, TArg>`, `ArgMinMonoid<T, TArg>` | the extreme `Value`, where it was (`Arg`), `HasValue` | any `T` that `Comparer<T>.Default` orders |
| `OhlcSummary<T>(Open, High, Low, Close, Count)` | `OhlcMonoid<T>` | first, highest, lowest and last value | `INumber` |
| `MinMaxSummary<T>(Min, Max, Count)` | `MinMaxMonoid<T>` | the lowest and highest value together | any `T` that `Comparer<T>.Default` orders |
| `ExtremumCount<T>(Value, Count)` | `MaxCountMonoid<T>`, `MinCountMonoid<T>` | the extreme value and how many times it occurs | any `T` that `Comparer<T>.Default` orders |
| `FirstLastSummary<T>(First, Last, Count)` | `FirstLastMonoid<T>` | the first and last value; with gaps, the last known value | any `T` |
| `WeightedMeanSummary<T>(value, weight)` | `WeightedMeanMonoid<T>` | `Mean`, `Weight`: a weighted mean such as VWAP | `IFloatingPoint` |
| `RegressionSummary<T>(x, y)` | `RegressionMonoid<T>` | `Slope`, `Intercept`, `Correlation`, `Covariance`, `SampleCovariance`, `Predict(x)` | `IFloatingPointIeee754` |

```csharp
// A cold room's temperature, keyed by time: the spread, and the warmest moment, of any window.
var spread  = new AggregatingSortedDictionary<DateTime, VarianceSummary<double>, VarianceMonoid<double>>();
var warmest = new AggregatingSortedDictionary<DateTime, ArgExtremum<double, DateTime>, ArgMaxMonoid<double, DateTime>>();
spread[time]  = new(celsius);
warmest[time] = new(celsius, time);          // store the key in the value to learn where the peak was

VarianceSummary<double> hour = spread.AggregateBetween(from, to);
double mean = hour.Mean, sd = hour.StandardDeviation;
ArgExtremum<double, DateTime> peak = warmest.AggregateBetween(from, to);   // peak.Value at peak.Arg

// Price candles of any interval, cut from trades on demand.
var candles = new AggregatingSortedDictionary<DateTime, OhlcSummary<decimal>, OhlcMonoid<decimal>>();
candles[tradeTime] = new(price);
OhlcSummary<decimal> halfHour = candles.AggregateBetween(start, start.AddMinutes(30).AddTicks(-1));
```

They work in `SegmentTree<T, TOp>` as well. The details:

- **The empty summary** is each type's `default`, and the monoid's `Identity`. `Mean`, `Variance` and the standard
  deviations throw `InvalidOperationException` for it, as `Enumerable.Average` does for an empty sequence;
  `SampleVariance` and the regression's slope and correlation need two values, and a weighted mean a non-zero weight.
  `HasValue`, `Count` or `Weight` says whether a summary is empty.
- **Variance is numerically stable.** `VarianceMonoid` uses Chan's parallel form of Welford's algorithm, keeping the
  mean and the sum of squared deviations rather than Σx and Σx². The textbook `Σx² − (Σx)²/n` cancels catastrophically
  when values are large and close together: for 1,000 readings between 10⁹ and 10⁹ + 10, it gives a variance of 131
  instead of 8.56 (a test checks that it fails), while this monoid matches a two-pass computation. `RegressionMonoid`
  does the same for two variables, so x can be hours or ticks since some start. Use `MeanMonoid<decimal>` or
  `WeightedMeanMonoid<decimal>` when you need an exact decimal mean, of prices say.
- **Ties and order.** `ArgMaxMonoid` and `ArgMinMonoid` keep the first of equal values in key or sequence order, like
  `MaxBy` and `MinBy`. The monoids that compare with `Comparer<T>.Default` order NaN below every number, as
  `Enumerable.Min` and `Max` do. `OhlcMonoid` and `FirstLastMonoid` are not commutative: first comes from the earliest
  value and last from the latest, which every structure here guarantees.
- **First and last need gaps.** In an `AggregatingSortedDictionary` every key holds a value, so the first and last
  value of a key range are lookups at its ends (`LowerBound`, `GetValueAtIndex`). `FirstLastMonoid` earns its keep in a
  `SegmentTree` where most positions are empty: there `Aggregate(0, i + 1).Last` is the last known value at `i`.
- **One statistic per structure.** To keep several in one, such as a candle with its traded volume, write a record
  that holds them all and is its own monoid, as `Demand` above does.

Every ready-made monoid is used in at least one sample:

| Sample | Monoids |
| --- | --- |
| [`SegmentTree`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs) | `MaxMonoid`, `MinMonoid` |
| [`SegmentTreeBuiltInMonoids`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeBuiltInMonoidsExample.cs) | `SumMonoid`, `ProductMonoid`, `GcdMonoid`, `ArgMinMonoid`, `MinCountMonoid` |
| [`SegmentTreeFlags`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs) | `AllMonoid`, `AnyMonoid`, `BitwiseAndMonoid`, `BitwiseOrMonoid`, `BitwiseXorMonoid` |
| [`SegmentTreeLastKnown`](samples/Lacuna.Collections.Samples/Examples/SegmentTreeLastKnownExample.cs) | `FirstLastMonoid` |
| [`AggregatingSortedDictionaryStatistics`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs) | `VarianceMonoid`, `ArgMaxMonoid`, `OhlcMonoid`, `MeanMonoid`, `WeightedMeanMonoid` |
| [`AggregatingSortedDictionaryWeather`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs) | `MinMaxMonoid`, `MaxCountMonoid`, `RegressionMonoid` |
| [`AggregatingSortedDictionaryPercentiles`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs) | `SumMonoid` as an order-statistic tree |
| [`AggregatingSortedDictionaryThresholds`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs) | `MaxMonoid` and `MinMonoid` threshold searches |

**Which statistics can be kept this way?** Any whose summary has a fixed size and can be combined from the summaries
of two neighbouring runs: counts, sums, extremes, moments (mean, variance, covariance), first and last values, and
"best run" statistics such as the maximum subarray above. Exact medians, percentiles, modes and distinct counts of a
*window* can't: their state grows with the data. Exact percentiles of a whole changing collection are easy, though,
with an order-statistic structure, ordered by the value itself (see
[Order statistics](#order-statistics-and-percentiles)). For approximate percentiles of a window, a mergeable sketch
(t-digest, HyperLogLog) can be the summary.

**Overflow.** The ready-made monoids and policies use the unchecked operators, so integer overflow
wraps around silently, as in an unchecked C# context. For sums, wrapping arithmetic is still
associative, so the result equals the wrapped result of a plain loop. For min/max with range add,
an overflowing addition reorders values and later answers are meaningless. Floating-point addition
isn't exactly associative, so a `double` sum can differ in the last bits from a left-to-right loop.

### Range updates: `IMonoidAction<T, TAction>`

`LazySegmentTree` needs a policy that also knows how an update changes an aggregate. The policy
*is* the monoid, plus three more static members, because the answer depends on both. Adding `a` to
every element of a block adds `a × length` to its sum but only `a` to its minimum.

```csharp
public interface IMonoidAction<T, TAction> : IMonoid<T>
{
    static abstract TAction IdentityAction { get; }                 // the update that changes nothing
    static abstract TAction Compose(TAction newer, TAction older);  // older first, then newer
    static abstract T Apply(TAction action, T value, int length);   // aggregate of `length` elements after the update
}
```

| Policy | Update (`TAction`) | Aggregate |
| --- | --- | --- |
| `RangeAddSum<T>` | add an amount (`T`) | sum |
| `RangeAddMin<T>`, `RangeAddMax<T>` | add an amount (`T`) | min, max |
| `RangeAssignSum<T>` | assign a value (`T?`; `null` = no change) | sum |
| `RangeAssignMin<T>`, `RangeAssignMax<T>` | assign a value (`T?`) | min, max |

The laws a custom policy must satisfy (identity, composition order and "updating a block equals
updating its halves") are listed in the XML docs on `IMonoidAction<T, TAction>`. The tests include a
non-commutative affine policy (`x → a·x + b`) to check composition order.

### .NET conventions followed

- Both implement `IReadOnlyList<T>`. Ranges are `(index, count)` like `List<T>.GetRange`, with a
  `System.Range` overload for `tree.Aggregate(^10..)`. Argument validation throws the same exception
  types, with the same parameter names, as `List<T>`. A `Range` outside the tree throws
  `ArgumentOutOfRangeException` naming `range`.
- Nullable annotations, XML docs on every public member, a `DebuggerDisplay` and a debugger type
  proxy that shows the elements.
- Not thread safe. In `LazySegmentTree` even reads (the indexer, `Aggregate` over a range, `MaxRight`,
  `MinLeft`, enumeration, `ToArray` and the debugger view) push pending updates down, so concurrent reads aren't
  safe either.
- `SegmentTree`'s enumerator isn't invalidated by setting elements (the length never changes, so
  it behaves like an array's). `LazySegmentTree`'s enumerator is versioned and throws
  `InvalidOperationException` after a change, like `List<T>`'s.

### Design choices

- **A static-abstract struct policy, not a delegate or `IComparer`-style object.** See above: zero
  call overhead, AOT-safe, and the identity is part of the type, so a tree can't be built with a
  mismatched identity.
- **Power-of-two layout.** The tree is one array of 2 × (n rounded up to a power of two) values,
  root at 1, leaves at the end, padded with the identity. The compact 2n layout uses up to half the
  memory, but it combines operands out of order for non-commutative operations when n isn't a power
  of two, and it doesn't support the `MaxRight`/`MinLeft` descent. Memory is 2n to 4n values,
  plus n to 2n updates for the lazy tree.
- **Iterative, bottom-up.** No recursion. Queries climb from both ends of the range and combine at
  most 2 log n nodes. In `SegmentTree` the hot loops index without bounds checks
  (`MemoryMarshal.GetArrayDataReference`), guarded by `Debug.Assert`, as in `IndexableSkipList`;
  `LazySegmentTree` uses ordinary indexing.
- **The lazy policy includes `length`.** `Apply(action, value, length)` lets `RangeAddSum` use a
  plain `long` as its aggregate instead of a `(sum, count)` pair.
- **`MinMonoid<double>` uses +∞, not `double.MaxValue`, as the identity**, so an element equal to
  +∞ is handled correctly. NaN propagates, as with `Math.Min`, which keeps the operation associative.
- **Assignment uses `T?` as the update**, with `null` meaning no change, so `RangeAssignMin<int>` is
  a `LazySegmentTree<int, int?, RangeAssignMin<int>>` with no wrapper type.
- **The algorithms follow the AtCoder Library's `segtree` and `lazy_segtree`**, which are widely used
  and well tested. They're adapted to .NET naming: `prod` → `Aggregate`, `all_prod` → `Aggregate()`,
  `max_right`/`min_left` → `MaxRight`/`MinLeft`.

### Benchmarks

`long` values; ranges are uniformly random, so a range covers N/3 values on average. The baseline is a plain array
scanned with `Vector<long>` loops. "Delegate tree" is the same bottom-up algorithm with the same bounds-check
elimination, taking `Func<long, long, long>` instead of a struct policy. Range sums with point updates are in the
`FenwickTree<T>` tables above. Per operation.

| Workload | N | SegmentTree / LazySegmentTree | Delegate tree | Array scan | Prefix sums |
| --- | ---: | ---: | ---: | ---: | ---: |
| Range sum, values fixed | 1,000 | 6.6 ns | 29.6 ns | 25.3 ns | **0.40 ns** |
| Range sum, values fixed | 100,000 | 42.6 ns | 68.3 ns | 2,450 ns | **0.80 ns** |
| Range min, values fixed | 1,000 | **22.3 ns** | 32.9 ns | 98.5 ns | – |
| Range min, values fixed | 100,000 | 78.2 ns | **75.8 ns** | 10,000 ns | – |
| 50/50 point set + range min | 1,000 | **9.8 ns** | 14.5 ns | 48.2 ns | – |
| 50/50 point set + range min | 100,000 | 52.0 ns | **39.7 ns** | 4,810 ns | – |
| 50/50 range add + range min (`LazySegmentTree<RangeAddMin>`) | 1,000 | 85.8 ns | – | **63.5 ns** | – |
| 50/50 range add + range min (`LazySegmentTree<RangeAddMin>`) | 100,000 | **172 ns** | – | 6,620 ns | – |

**Use it when** values change *and* you need an aggregate of a range other than a sum (min, max, gcd, …): at
100,000 values it is 40–130× faster than a vectorized scan. Use `LazySegmentTree` when whole ranges change at once.
The struct policy is 1.5–4.5× faster than a delegate on small trees, where the call is most of the work. On
100,000 values cache misses dominate, and the delegate tree measured level or faster (by 25% on point set + range
min, more than this run's noise of about ±10%).

**Don't use it when**

- the values never change: prefix sums answer range sums 15–50× faster than the tree;
- you need sums with point updates: `FenwickTree<T>` is as fast or faster in half the memory, and for range add +
  range sum `RangeFenwickTree<T>` is about 6× faster than `LazySegmentTree`;
- the array is small (around 1,000) and updates cover whole ranges: plain vectorized loops beat `LazySegmentTree`.

`--filter "*SegmentTree*"` (runs both segment tree classes)

---

## `IntervalTree<TKey, TValue>`

A balanced binary search tree of intervals, each with a value. It answers "what overlaps this
range?", "what covers this point?" and "does anything clash?" without scanning every entry.
Entries are kept in (start, end) order, and each node also records the largest end point in its
subtree, so a query skips every subtree that ends too early and stops at the first interval that
starts too late.

Typical uses: room and resource bookings (does a new booking clash?), effective-dated records
(which price, rate or policy applied on a date?), and number or IP address ranges (which range holds
this address?).

### Example

Booking a meeting room and refusing any request that clashes with an existing booking. `TryGetFirstOverlapping`
answers "does anything overlap this time?" in O(log n) and returns the clash. Bookings are half-open, so a meeting
that ends at 10:00 doesn't clash with one that starts at 10:00.

```csharp
var roomA = new IntervalTree<DateTime, string>();   // IntervalBounds.HalfOpen by default

(string Who, double From, double To)[] requests =
[
    ("Alice Example", 9, 10),
    ("Bob Example", 10, 11.5),     // back to back with Alice: allowed
    // …
];

foreach (var (who, from, to) in requests)
{
    DateTime start = day.AddHours(from), end = day.AddHours(to);
    if (roomA.TryGetFirstOverlapping(start, end, out var clash))   // O(log n)
    {
        var ((heldFrom, heldTo), holder) = clash;   // an entry is (interval, value); both deconstruct
        output.WriteLine($"REFUSED {who,-14} {start:HH:mm}-{end:HH:mm}: clashes with {holder} {heldFrom:HH:mm}-{heldTo:HH:mm}");
    }
    else
    {
        roomA.Add(start, end, who);
        output.WriteLine($"BOOKED  {who,-14} {start:HH:mm}-{end:HH:mm}");
    }
}
```

Full example: [`IntervalTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/IntervalTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- IntervalTree`.

### API and complexity

```csharp
var day  = new DateTime(2026, 3, 2);
var room = new IntervalTree<DateTime, string>();          // half-open [start, end)
room.Add(day.AddHours(9),  day.AddHours(10), "Stand-up");
room.Add(day.AddHours(10), day.AddHours(12), "Design review");
room.Add(day.AddHours(14), day.AddHours(15), "1:1");

room.AnyOverlapping(day.AddHours(10), day.AddHours(11));  // true: clashes with the design review
room.AnyOverlapping(day.AddHours(12), day.AddHours(14));  // false: 12:00 to 14:00 is free

foreach (var (slot, meeting) in room.EnumerateOverlapping(day.AddHours(9.5), day.AddHours(11)))
{
    // "Stand-up" (09:00 to 10:00), then "Design review" (10:00 to 12:00)
}

room.EnumerateContaining(day.AddHours(10));               // "Design review" only: 10:00 ends the stand-up
room.Remove(day.AddHours(10), day.AddHours(12), "Design review");
```

n is `Count`. k is the number of entries a query returns. d is the number of entries that share
one interval.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IntervalBounds, comparer = null, valueComparer = null)` | O(1) | An empty tree |
| `new(collection, IntervalBounds, comparer = null, valueComparer = null)` | O(n), or O(n log n) if unsorted | Builds a perfectly balanced tree; equal intervals keep the order supplied |
| `Add(start, end, value)` | O(log n) | The same interval, and the same interval and value, can be added more than once |
| `Remove(start, end, value)` | O(log n + d) | Removes the first matching entry, in the order added; values are matched with `ValueComparer` |
| `Contains(start, end, value)` | O(log n + d) | |
| `Clear()` | O(1) | |
| `AnyOverlapping(start, end)`, `AnyContaining(point)` | O(log n) | Follows one root-to-leaf path. This is the booking clash check |
| `TryGetFirstOverlapping`, `TryGetFirstContaining` | O(log n) | Gets the first match in (start, end) order |
| `EnumerateOverlapping(start, end)`, `EnumerateContaining(point)` | O(log n) to the first match, then at most O(log n) per match | Results come in (start, end) order. Struct enumerable, no allocation, not a live view |
| `GetEnumerator()` | O(1) amortized per step | Entries come in (start, end) order, then the order added. Struct enumerator, no allocation |
| `Min`, `Max` | O(log n) | First and last entries in (start, end) order; `default` when empty |
| `Extent` | O(log n) | From the earliest start to the latest end; `default` when empty |
| `Count`, `Bounds`, `Comparer`, `ValueComparer` | O(1) | |
| `CopyTo`, `ToArray()` | O(n) | |

**About the query bound.** Listing k matches costs O(min(n, (k + 1) log n)) in the worst case. When
the matches sit close together in start order, which is the usual case for bookings and dated
records, it is much closer to O(log n + k). The worst case is a few long intervals scattered among
many short ones that end before the query. A guaranteed O(log n + k) needs a different structure,
such as a priority search tree or a centred interval tree, which would cost more to update and
would not return results in sorted order.

### Interval semantics

Each tree fixes whether intervals include their end point, through the `IntervalBounds` passed to
the constructor:

| `IntervalBounds` | Meaning | Touching `[1, 5]` and `[5, 9]` | `start == end` | Good for |
| --- | --- | --- | --- | --- |
| `HalfOpen` (default) | `[start, end)`: start included, end excluded | Don't overlap | Rejected: the interval would hold no points | Times and dates with a time of day, bookings, `Range`-style indexes |
| `Closed` | `[start, end]`: both included | Overlap at 5 | Allowed: a single point | Integers, IP address ranges, whole-day dates (`DateOnly`) |

- `Add` throws `ArgumentException` when `start > end`, and also when `start == end` for a half-open
  tree. An empty interval could never be found by any query, so storing one is almost always a
  data bug, and the tree reports it straight away rather than hiding it.
- Query ranges follow the same bounds. `start > end` throws `ArgumentException`; an empty half-open range such as
  `EnumerateOverlapping(t, t)` matches nothing (use `EnumerateContaining(t)` for an instant).
- `Interval<TKey>` is a small readonly struct with `Start`, `End`, `Overlaps`, `Contains` and
  `IsEmpty`, plus equality, `Deconstruct` and a `ToString()` of the form `Start..End`. Its methods take the
  bounds and an optional comparer, so it can be used on its own.

### .NET conventions followed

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

### Design choices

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

### Benchmarks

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

---

## `DictionaryExtensions`

`ConcurrentDictionary<TKey, TValue>` has `GetOrAdd` and `AddOrUpdate`; `Dictionary<TKey, TValue>` doesn't. The
usual replacement is `TryGetValue` followed by `Add` or an indexer set. For an update, or for an add with a fixed
value, that hashes the key and searches the table twice. These extension methods use `CollectionsMarshal` to find
the entry once and write through a reference to it. None of them searches more often than the hand-written code.
They work on any `Dictionary<TKey, TValue>`, with its own comparer, so there's no new collection type to adopt.

Typical uses: counting and grouping (`AddOrUpdate`, `GetOrAdd`), memoizing a function in a plain dictionary, caches
filled on first use, updating only the keys already present (`TryUpdate`), and counting or grouping straight from
spans of text through an `AlternateLookup`, without a string per lookup.

### Example

Counting words, and indexing the lines they appear on, from spans of the text. Through an `AlternateLookup` keyed by
`ReadOnlySpan<char>`, `AddOrUpdate` finds the entry once and creates a string only the first time a word is seen.
`GetOrAdd` does the same for grouping: each list is created once per word.

```csharp
var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
var linesByWord = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
var countLookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
var lineLookup = linesByWord.GetAlternateLookup<ReadOnlySpan<char>>();

int wordsRead = 0;
for (int i = 0; i < lines.Length; i++)
{
    ReadOnlySpan<char> line = lines[i];
    foreach (Range range in line.SplitAny(" ,."))
    {
        ReadOnlySpan<char> word = line[range];
        if (word.IsEmpty) continue;
        wordsRead++;

        countLookup.AddOrUpdate(word, 1, static (_, n) => n + 1);   // one lookup, no string if seen before
        List<int> seenOn = lineLookup.GetOrAdd(word, static _ => []);
        if (seenOn.Count == 0 || seenOn[^1] != i + 1) seenOn.Add(i + 1);
    }
```

Full example: [`DictionaryExtensionsExample.cs`](samples/Lacuna.Collections.Samples/Examples/DictionaryExtensionsExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- DictionaryExtensions`.

### API and complexity

```csharp
using Lacuna.Collections;

var counts = new Dictionary<string, int>();
counts.AddOrUpdate(word, 1, static (_, n) => n + 1);           // count occurrences

var byCustomer = new Dictionary<int, List<Order>>();
byCustomer.GetOrAdd(order.CustomerId, static _ => []).Add(order);   // group

var cache = new Dictionary<int, long>();
long Fib(int n) => n < 2 ? n : cache.GetOrAdd(n, k => Fib(k - 1) + Fib(k - 2));   // memoize, even recursively

prices.TryUpdate("ABC", 101.5m);                                // set only if present
```

Every member is O(1) expected. The Time column counts hash lookups: when the key is present / when it is missing.

| Member | Time | Notes |
| --- | --- | --- |
| `GetOrAdd(key, value)` | 1 / 1 | Returns the existing value, or adds and returns `value` |
| `GetOrAdd(key, valueFactory)` | 1 / 2 | The factory runs only when the key is missing |
| `GetOrAdd(key, valueFactory, factoryArgument)` | 1 / 2 | Lets the factory be a `static` lambda; `factoryArgument` can be a span |
| `AddOrUpdate(key, addValue, updateValueFactory)` | 1 / 1 | Returns the value now stored |
| `AddOrUpdate(key, addValueFactory, updateValueFactory)` | 1 / 2 | |
| `AddOrUpdate(key, addValueFactory, updateValueFactory, factoryArgument)` | 1 / 2 | |
| `TryUpdate(key, newValue)` | 1 / 1 | Returns `false`, and adds nothing, when the key is missing |
| On `Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey>`: `GetOrAdd(key, value)`, `GetOrAdd(key, valueFactory)`, `AddOrUpdate(key, addValue, updateValueFactory)`, `TryUpdate(key, newValue)` | as above | The alternate key (for example `ReadOnlySpan<char>`) is converted to `TKey` only when an entry is added |

### .NET conventions followed

- Names, overloads and parameter names follow `ConcurrentDictionary<TKey, TValue>`. `TryUpdate` has no
  comparison value, because there is no race to guard against.
- Not thread safe, like `Dictionary<TKey, TValue>` itself.
- Argument validation throws `ArgumentNullException` with the BCL's parameter names; a `null` key is reported
  as `key` before any delegate runs.
- Nullable annotations and XML docs on every public member.

### Design choices

- **Factories run before the insert.** A one-lookup `GetOrAdd(key, factory)` would have to insert a placeholder
  and then call the factory while holding a reference into the table. A factory that touched the dictionary
  (memoized recursion, for example) could then resize it and the value would be written into the old array.
  Instead, the factory runs on a miss and a second lookup inserts the result. Misses already pay for the factory
  call and the insert, so the second lookup costs relatively little, and hits stay at one lookup. If the factory
  adds the same key itself, `GetOrAdd` keeps that value and `AddOrUpdate` overwrites it with its own result, so
  each method's return value is always what the dictionary holds.
- **Update delegates are guarded, cheaply.** `AddOrUpdate` calls `updateValueFactory` while it holds a reference
  to the entry, which is what keeps it at one lookup. If the delegate changes `Count` or the capacity, the method
  throws `InvalidOperationException` and stores nothing. The check costs two integer comparisons. It can't
  catch a delegate that removes the key *and* adds a different one (`Count` is unchanged and the new key can
  reuse the freed entry), so the documented rule is that update delegates must not add or remove entries.
  Reading the dictionary's private version field would close the gap, but it would tie the library to a private
  implementation detail.
- **No `HashSet<T>` equivalent.** `HashSet<T>.Add` already reports whether the item was new, so
  `Contains`-then-`Add` is never needed. A one-lookup "return the stored equal item" (interning) isn't possible
  through the public API, and a two-lookup helper measured within noise of writing it out by hand.

### Benchmarks

`int` keys unless stated; 100,000 operations over 1,000 or 100,000 distinct keys, starting from an empty
dictionary. With 1,000 distinct keys almost every operation finds its key; with 100,000, most add one and the
table resizes as it grows. The baseline in each group is the hand-written two-lookup pattern. Totals; the fastest
in each group is bold.

| Workload | 1,000 distinct | 100,000 distinct |
| --- | ---: | ---: |
| Count: `TryGetValue`, then set | 522 µs | 1.73 ms |
| Count: `AddOrUpdate(key, 1, (_, n) => n + 1)` | 481 µs | 1.64 ms |
| Count: `CollectionsMarshal.GetValueRefOrAddDefault(...)++` | **404 µs** | **1.49 ms** |
| Group into lists: `TryGetValue`, then `Add` | 844 µs | **8.46 ms** |
| Group into lists: `GetOrAdd(key, _ => [])` | **817 µs** | 8.83 ms |
| Count words (`string` keys): `ToString()`, `TryGetValue`, then set | 3.13 ms / 4.6 MB | 10.9 ms |
| Count words: span `AlternateLookup`, `TryGetValue`, then set | 2.12 ms / 0.14 MB | 8.53 ms |
| Count words: span `AlternateLookup.AddOrUpdate` | **1.73 ms / 0.14 MB** | **8.21 ms** |

**Use them when** you update keys that are usually present: `AddOrUpdate` was 5–8% faster than `TryGetValue`
then set, and reads as one step. With span keys the gain is larger: looking words up as `ReadOnlySpan<char>`
avoids a string per word, and `AlternateLookup.AddOrUpdate` was 45% faster than `ToString()` with 3% of the
allocation when most words repeat (25% faster when most are new).

**Don't use them when**

- you want speed from `GetOrAdd(key, factory)`: it is a convenience. The hand-written pattern also finds an existing
  key with one lookup, and the two measured within noise of each other;
- it is the hottest loop: `CollectionsMarshal.GetValueRefOrAddDefault` is 14–23% faster again (no delegate call or
  modification check), at the price of a reference that any later change to the dictionary invalidates.

`--filter "*DictionaryExtensions*"`

---

## `IndexableSortedDictionary<TKey, TValue>`

A sorted dictionary that does what `SortedDictionary<TKey, TValue>` can't. It's built on the same
width-annotated skip list as `IndexableSkipList<T>`, with a key and a value in each node. On top of
the usual dictionary operations it adds:

- **Navigation:** the smallest and largest entries (`Min`, `Max`) in O(1), and floor, ceiling, predecessor and
  successor queries ("the price as of Tuesday", "the next event after t").
- **Rank and select:** the index of a key, the entry at an index, and `LowerBound`/`UpperBound`.
- **Ranges:** counting, enumerating and removing a range of keys or indexes without allocating a
  view.
- **Single-search updates:** add-or-update, `TryAdd` and remove-and-return each take one search,
  and values can be read or written by reference.

`SortedDictionary` has none of these except by scanning in O(n). `SortedList<TKey, TValue>` has
indexing but needs O(n) to insert or remove, and has no floor or ceiling.

Typical uses: effective-dated or versioned values ("as of" lookups by floor), order books and price ladders,
leaderboards and percentiles by rank, paging a sorted index by position, and time-ordered event stores that are
read and pruned by range.

### Example

An effective-dated price list. "What did this cost on the order date?" is a floor query (the latest change on or
before a date), and "when does it change next?" is a successor query. The list also counts changes in a date range,
pages through its history by position, and prunes old entries by key range.

```csharp
var prices = new IndexableSortedDictionary<DateOnly, decimal>
{
    [new(2026, 1, 1)] = 10.00m, [new(2026, 3, 15)] = 10.50m, [new(2026, 6, 1)] = 9.99m,
    [new(2026, 9, 1)] = 11.25m, [new(2026, 11, 20)] = 11.75m, [new(2027, 1, 1)] = 12.00m,
};

foreach (DateOnly orderDate in (DateOnly[])[new(2026, 2, 10), new(2026, 6, 1), new(2026, 12, 24)])
{
    prices.TryGetFloor(orderDate, out var current);   // the change in force on that date
    string next = prices.TryGetSuccessor(orderDate, out var change)
        ? $"next change {change.Key:yyyy-MM-dd} to {change.Value:0.00}"
        : "no later change";
    output.WriteLine($"Ordered {orderDate:yyyy-MM-dd}: {current.Value:0.00} (since {current.Key:yyyy-MM-dd}), {next}");
}

output.WriteLine($"First price {prices.Min.Value:0.00} on {prices.Min.Key:yyyy-MM-dd}; latest {prices.Max.Value:0.00} on {prices.Max.Key:yyyy-MM-dd}");
output.WriteLine($"Changes during 2026: {prices.CountBetween(new(2026, 1, 1), new(2026, 12, 31))}");
output.WriteLine($"The 2026-09-01 change was change number {prices.IndexOfKey(new(2026, 9, 1)) + 1} of {prices.Count}");
// …
// Keep only the last year of history, but keep the price that was in force at the cutoff.
var cutoff = new DateOnly(2026, 7, 1);
prices.TryGetFloor(cutoff, out var inForceAtCutoff);
int removed = prices.RemoveBetween(prices.Min.Key, inForceAtCutoff.Key.AddDays(-1));
```

Full example: [`IndexableSortedDictionaryExample.cs`](samples/Lacuna.Collections.Samples/Examples/IndexableSortedDictionaryExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- IndexableSortedDictionary`.

### API and complexity

```csharp
var prices = new IndexableSortedDictionary<DateOnly, decimal>
{
    [new(2026, 1, 5)] = 101.2m, [new(2026, 1, 2)] = 100.0m,
    [new(2026, 1, 9)] = 99.1m,  [new(2026, 1, 7)] = 102.5m,
};

prices.TryGetFloor(new(2026, 1, 8), out var asOf);       // (7 Jan, 102.5): the last price on or before 8 Jan
var opening = prices.Min;                                // (2 Jan, 100.0), O(1)
int rank    = prices.IndexOfKey(new(2026, 1, 7));        // 2
var middle  = prices.GetKeyAtIndex(prices.Count / 2);    // 7 Jan
int inWeek  = prices.CountBetween(new(2026, 1, 3), new(2026, 1, 7));                // 2
foreach (var (day, price) in prices.EnumerateBetween(new(2026, 1, 3), new(2026, 1, 7))) { }

ref decimal p = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(prices, new(2026, 1, 12), out _);
p = 98.4m;                                               // added with one search
prices.RemoveBetween(DateOnly.MinValue, new(2026, 1, 5)); // drops 2 and 5 Jan
```

All times are expected (the structure is randomized). n is `Count`, k is the number of entries in
a range, and m is the size of a batch.

| Member | Time | Notes |
| --- | --- | --- |
| `this[TKey]` get / set | O(log n) | The setter adds or replaces with one search. The getter throws `KeyNotFoundException` |
| `Add`, `TryAdd` | O(log n) | `Add` throws on a duplicate key. `TryAdd` returns `false` and searches only once |
| `AddRange(IEnumerable<KeyValuePair>)` | O(m log n) or O(n + m log m) | Large batches are sorted and merged in one pass. A duplicate key throws and leaves the dictionary unchanged |
| `Remove(TKey)`, `Remove(TKey, out TValue)` | O(log n) | The second returns the removed value from the same search |
| `TryRemoveMin`, `TryRemoveMax` | O(log n) | Pop the smallest or largest entry |
| `RemoveAt(int)` | O(log n) | |
| `RemoveRange(int, int)`, `RemoveBetween(TKey, TKey)` | O(log n + k) | By index range or inclusive key range. `RemoveBetween` returns the count removed |
| `Clear()` | O(1) | |
| `Count`, `Comparer` | O(1) | |
| `TryGetValue`, `ContainsKey` | O(log n) | |
| `ContainsValue`, `IndexOfValue` | O(n) | |
| `Min`, `Max`, `TryGetMin`, `TryGetMax` | O(1) | `Min` and `Max` return `default` when empty, like `SortedSet<T>.Min` and `Max` |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Entry with the largest key ≤ / smallest key ≥ a key |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Entry with the largest key < / smallest key > a key |
| `IndexOfKey(TKey)` | O(log n) | -1 if absent, as in `SortedList` |
| `LowerBound`, `UpperBound` | O(log n) | Index of the first key ≥ / > a key; also the rank of the key |
| `CountBetween(TKey, TKey)` | O(log n) | Inclusive |
| `GetAt`, `GetKeyAtIndex`, `GetValueAtIndex`, `SetValueAtIndex` | O(log n) | Names follow `OrderedDictionary<,>.GetAt` and `SortedList<,>` |
| `GetEnumerator()`, `Reverse()` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateBetween(TKey, TKey)`, `EnumerateRange(int, int)` | O(log n) + O(1) per step | Struct enumerables with a `Count`; not live views |
| `Keys`, `Values` | O(1) | Live views that implement `IReadOnlyList<T>` and read-only `IList<T>`. `Keys[i]` and `Keys.IndexOf` are O(log n) |
| `CopyTo(KeyValuePair<TKey, TValue>[], int)` | O(n) | |
| `IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault` | O(log n) | `ref` to the value, adding a default entry if needed: one search for add-or-update |
| `IndexableSortedDictionaryMarshal.GetValueRefOrNullRef` | O(log n) | `ref` to the value, or a null ref |
| `IndexableSortedDictionaryMarshal.GetValueRefAtIndex` | O(log n) | `ref` to the value at an index |

### .NET conventions followed

- Implements `IDictionary<TKey, TValue>`, `IReadOnlyDictionary<TKey, TValue>` and
  `IReadOnlyList<KeyValuePair<TKey, TValue>>`. The list indexer is explicit, so `map[i]` with an `int` key
  still means the key, not the position. `OrderedDictionary<TKey, TValue>` uses the same split. LINQ
  special-cases only `IList<T>`, so `ElementAt` and `Last()` on the dictionary itself enumerate: use `GetAt(i)`
  and `Max`, or go through `Keys` and `Values`, which implement `IList<T>` (`map.Keys.ElementAt(i)` is O(log n)).
- Constructors mirror `SortedDictionary`: `()`, `(IComparer<TKey>?)`, a collection, and a
  collection with a comparer. The collection overloads take any
  `IEnumerable<KeyValuePair<TKey, TValue>>`, including any `IDictionary`, and throw
  `ArgumentException` on a duplicate key, as `Dictionary` does. A `null` comparer means
  `Comparer<TKey>.Default`.
- `where TKey : notnull`, and every member that takes a key throws `ArgumentNullException` for
  `null`, as `SortedDictionary` does. Exception types, messages and parameter names match the BCL.
- By-reference access lives in a static `IndexableSortedDictionaryMarshal` class, like
  `CollectionsMarshal.GetValueRefOrAddDefault` for `Dictionary`, so it's clearly an advanced API.
  Nodes never move, so a reference stays valid while its entry exists, even as other entries are
  added and removed. A write through a reference to a removed entry is lost.
- Replacing a value (through the indexer, `SetValueAtIndex` or a reference) doesn't invalidate
  enumerators, as with `Dictionary`. Adding or removing does.
- Nullable annotations, `[MaybeNullWhen(false)]` on `TryGetValue` and `Remove(key, out value)`,
  XML docs on every public member, a `DebuggerDisplay`, and debugger proxies that show
  `[key] value` rows.
- Not thread safe.

### Design choices

- **The name.** `IndexableSortedDictionary` says what it is in .NET terms: a `SortedDictionary` you can also
  index, with the same prefix as `IndexableSkipList<T>`. Its constructors, members and generic interfaces are a
  superset of `SortedDictionary<TKey, TValue>`'s, so switching to it usually means only changing the type name
  (it doesn't implement the non-generic `IDictionary`; see below). "Map" isn't a .NET collection word (it's
  Java's `NavigableMap`), and `OrderedDictionary` is taken: in .NET it means insertion order, not key order.
- **Its own skip list, not a wrapper.** Wrapping `IndexableSkipList<KeyValuePair<TKey, TValue>>`
  would copy whole pairs into every upper-level link, and couldn't return a `ref` to a value. Each
  node here is still one `Slot[]`, but the slots hold a key plus, on level 0 only, the value. Upper
  levels cache only the next node's key. The search, splice and bulk-relink algorithms are the
  skip list's, adapted for unique keys. `IndexableSkipList<T>` is unchanged. The skip list itself is an internal
  engine shared with `AggregatingSortedDictionary`, which also keeps a summary in each upper-level slot; here
  that upkeep is compiled out, so it costs nothing.
- **Unique keys use early exit.** `TryGetValue`, `ContainsKey` and the indexer getter stop as soon
  as a cached key on an upper level matches, without descending to level 0.
- **Range removal splices once per level.** `RemoveRange` and `RemoveBetween` find the
  predecessors once, then skip the removed nodes on each level. The work is O(log n + k), not
  k separate removals.
- **Bulk load is all-or-nothing.** The constructor and `AddRange` sort the batch if needed (keys
  and pairs are sorted together with `Array.Sort(keys, items)`). They reject duplicates before
  changing anything, then merge and relink every level in one pass.
- **`Min` and `Max`, as in `SortedSet<T>`.** They return `default` when the dictionary is empty, as
  `SortedSet<T>.Min` does. A default pair can't be told apart from a real entry, so when the dictionary may be
  empty, check `Count` or use `TryGetMin` and `TryGetMax`. The names don't hide LINQ's `First()` and `Last()`.
- **No non-generic `IDictionary`/`ICollection`.** They are legacy, and they would add a boxing
  `IDictionaryEnumerator` path that nothing in the library needs.

### Benchmarks

`int` keys and values, compared with `SortedDictionary<int, int>` (the baseline) and `SortedList<int, int>`. Where a
BCL type has no direct operation, the table shows the usual workaround. Per operation unless marked total.

| Operation | N | IndexableSortedDictionary | SortedDictionary | SortedList |
| --- | ---: | ---: | ---: | ---: |
| Floor (largest key ≤ x) | 100,000 | 102 ns | 471,000 ns (scan); 147,000 ns (extra `SortedSet` + `GetViewBetween`) | **30 ns** (hand-written binary search) |
| Rank of a key | 100,000 | 94 ns | 451,000 ns (scan) | **23 ns** (hand-written binary search) |
| Key at index | 100,000 | 62 ns | 585,000 ns (`ElementAt`) | **0.55 ns** |
| Range of about 100 keys, summed | 100,000 | 292 ns, 0 B | 466,000 ns (scan); 590 ns, 392 B (`SortedSet<KeyValuePair>` view) | **90 ns** |
| Pop the minimum, add a larger key | 1,000 | 89 ns | 86 ns (`First()` + `Remove`) | **50 ns** (`RemoveAt(0)`) |
| Pop the minimum, add a larger key | 100,000 | **128 ns** | 258 ns | 9,250 ns |
| Add-or-update, 4 per key (total) | 1,000 | **214 µs** | 331 µs | 331 µs |
| Add-or-update, 4 per key (total) | 100,000 | **74.2 ms** | 76.1 ms | 321 ms |
| Add N random keys (total) | 1,000 | 68 µs | **21 µs** | 67 µs |
| Add N random keys (total) | 100,000 | 19.5 ms / 6.4 MB | **13.3 ms / 4.6 MB** | 276 ms / 2.0 MB |
| `TryGetValue` | 1,000 | 11.4 ns | **7.8 ns** | 10.1 ns |
| `TryGetValue` | 100,000 | 90 ns | 56 ns | **45 ns** |
| `foreach` over all entries (total) | 100,000 | 259 µs | 792 µs | **42 µs** |

**Use it when** the dictionary changes often and you need more than lookup: floor and ceiling, rank, the entry at
an index, a range, or the minimum and maximum. `SortedDictionary` has to scan for each of these, which at 100,000
entries is three to four orders of magnitude slower. Taking the minimum is twice as fast at 100,000 entries, add-or-update through
`IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault` searches once (1.5× faster at 1,000 entries, level at
100,000), and enumeration is 3× faster.

**Don't use it when**

- you only look up keys and enumerate in order: `SortedDictionary` is 1.5–1.6× faster at lookups, 1.5–3.3× faster at
  inserts and about 30% leaner;
- the dictionary is built once and then only read: `SortedList` answers floor, rank, select and ranges 3–110×
  faster, because it is an array. Its O(n) insert makes building or updating 100,000 keys 4–14× slower than this
  type.

`--filter "*IndexableSortedDictionary*"`

---

## `AggregatingSortedDictionary<TKey, TValue, TOp>`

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

### Example

A building's power meter. Readings are keyed by timestamp, and a gateway that loses its connection sends the missing
hours later, into the past. One value type keeps the peak power and the energy of a stretch and is its own monoid, so
every window answers both.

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

Full example: [`AggregatingSortedDictionaryExample.cs`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- AggregatingSortedDictionary`.

For the usual statistics there are ready-made monoids: mean and weighted mean (VWAP), variance and standard deviation,
range (min and max together), the extreme with its count, arg-max and arg-min (the peak *and when it was*), price
candles, and a regression line. See [Statistics](#statistics) and the samples
[`AggregatingSortedDictionaryStatistics`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs)
(a cold room's spread and warmest moment, candles and VWAP from trades) and
[`AggregatingSortedDictionaryWeather`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs)
(temperature range, strongest gust and how often, warming rate).

### API and complexity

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

All times are expected (the structure is randomized). n is `Count`. Every member of
`IndexableSortedDictionary<TKey, TValue>` is here too, with the same cost, except the
`IndexableSortedDictionaryMarshal` methods. These are the additions:

| Member | Time | Notes |
| --- | --- | --- |
| `Aggregate()` | O(1) | The combination of every value in key order; the identity when empty |
| `AggregateBetween(TKey lowerKey, TKey upperKey)` | O(log n) | Both bounds inclusive, like `CountBetween` and `RemoveBetween`. Throws if `lowerKey > upperKey` |
| `AggregateRange(int index, int count)`, `AggregateRange(Range)` | O(log n) | By position, like `SegmentTree.Aggregate(int, int)`. The identity for an empty range |
| `MaxRight(int start, Predicate<TValue>)` | O(log n) | Largest `end` with `predicate(AggregateRange(start..end))` |
| `MinLeft(int end, Predicate<TValue>)` | O(log n) | Smallest `start` with `predicate(AggregateRange(start..end))` |
| `EnumerateMatches(Predicate<TValue>)`, `EnumerateMatchesRange(int index, int count, Predicate<TValue>)`, `EnumerateMatchesBetween(TKey lowerKey, TKey upperKey, Predicate<TValue>)` | O((k + 1) log n) for k matches | Every entry whose value passes, in key order, skipping each link whose summary the predicate rules out. The bound needs an exact predicate; see [Finding every match](#finding-every-match) |
| `this[TKey]` set, `Add`, `Remove`, `SetValueAtIndex`, … | O(log n) | Each also recomputes about 2.5 log₂ n link summaries |
| `RemoveRange`, `RemoveBetween` | O(log n + k) | As in `IndexableSortedDictionary`, plus one summary per level |
| `AddRange`, constructors from a collection | as `IndexableSortedDictionary` | A merge rebuilds the summaries in O(n): one `Combine` per entry |

`MaxRight` and `MinLeft` have `SegmentTree`'s rules: the predicate must be true for the identity, and *monotone*
(once false for a range, false for every longer one). They call it O(log n) times. Both work by index:
`LowerBound(key)` turns a key into a start, and `GetKeyAtIndex` turns the answer back into a key.

For a dictionary of counts or weights summed with `SumMonoid<TWeight>` (any `INumber<TWeight>`), the extension
methods in `OrderStatisticExtensions` name the usual order statistics (see
[Order statistics and percentiles](#order-statistics-and-percentiles)). Each is a few lines over the members above.

| Member | Time | Notes |
| --- | --- | --- |
| `GetKeyAtRank(TWeight rank)`, `IndexOfRank(TWeight rank)` | O(log n) | Select: the first key where the running weight reaches `rank` (1 is the smallest item, with counts). Throws if `rank` is not in (0, total] |
| `WeightBelow(TKey key)`, `WeightAtOrBelow(TKey key)` | O(log n) | Rank: the weight of the keys `<` or `≤` a key, like `LowerBound` and `UpperBound` by weight. Zero when empty |
| `GetQuantile(double p)`, `GetQuantile(decimal p)` | O(log n) | Nearest rank: the first key where the running weight reaches `p` × total, p in (0, 1]. Pass a `decimal` for exact ranks with counts |
| `GetMedian()` | O(log n) | The lower median, exactly. Throws `InvalidOperationException` when the total weight is zero, as `GetQuantile` does |
| `AddWeight(TKey key, TWeight weight)` | O(log n) | Adds the key if absent. Throws if `weight` is not positive and finite, or on overflow |
| `RemoveWeight(TKey key, TWeight weight)` | O(log n) | Removes the key when its weight reaches zero. Throws if the key is absent or holds less |

For a dictionary that keeps the maximum with `MaxMonoid<TValue>`, or the minimum with `MinMonoid<TValue>`,
`ThresholdSearchExtensions` finds the entries whose value is at least, or at most, a threshold (see
[Threshold searches](#threshold-searches)). The methods by index follow `List<T>.FindIndex` and `FindLastIndex`: the
same start indexes and exceptions, and -1 when there is no such entry. The methods by key follow `TryGetCeiling` and
`TryGetFloor`: the key (`fromKey` going forwards, `throughKey` going backwards) is inclusive and need not be present, and they return `false` when there is no such entry.
The `Enumerate` methods list every such entry in a whole dictionary, a range of indexes or an inclusive range of keys,
and the `True` methods do the same for the `true` values of a dictionary that keeps `AnyMonoid`: the first, the last,
or every one (see [Finding every match](#finding-every-match)).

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

### Order statistics and percentiles

An order-statistic tree answers "what is the k-th smallest?" (select) and "how many are at most x?" (rank). Key the
dictionary by the value and store a count, with `SumMonoid`: the running total of the counts is the rank.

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
With whole counts, [`SortedBag<T>`](#sortedbagt) wraps all of this with a collection's names: `Add(x)`,
`Remove(x)`, `GetAt(i)`, `CountBelow(x)`, `GetQuantile(p)`. For a plain multiset that keeps every copy,
`IndexableSkipList<T>` is already an order-statistic structure: its index is the rank, `IndexOf`/`LowerBound` give
rank and `this[k]` gives select.

What this can't do is a percentile of the values in a *window of other keys*, such as the median latency between 09:00
and 10:00 when the key is time: that needs a structure keyed by time whose summaries are sorted lists (a merge-sort
tree) or a sketch.

Full example: [`AggregatingSortedDictionaryPercentilesExample.cs`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- AggregatingSortedDictionaryPercentiles`.

### Threshold searches

"When did the river first reach the alert level after 10:15?" A stretch of readings has none at or above a level
exactly when its maximum is below it, so with `MaxMonoid` the first reading that reaches it is `MaxRight` on the
running maximum, in O(log n) however far it is. "At or below" is the same search on the running minimum, with
`MinMonoid`. `ThresholdSearchExtensions` names these searches and their mirror images, by index and by key, and
`IndexOfFirstTrue`, `IndexOfLastTrue`, `TryGetFirstTrue` and `TryGetLastTrue` do the same for the `true` values with
`AnyMonoid`. The same names work on a [`SegmentTree`](#segmenttreet-top-and-lazysegmenttreet-taction-tpolicy), by
index, except the `TryGet` forms: a tree position has no key to return, and `tree[i]` is O(1).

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

They use only public members, like the order-statistic recipes. The threshold comes first, as the item does in
`List<T>.IndexOf(item, index)`, so that `int` values and an `int` start index can't be swapped by accident. A
threshold beyond the monoid's identity (`MinValue` for the maximum, `MaxValue` for the minimum, or ∓∞) is met by every
value, and a NaN threshold throws. Both monoids propagate NaN, so a search can't see past a NaN value: it counts as
meeting every threshold. Only these pairings can be searched: a running maximum can't tell where the first value at
most x is. To search both ways on one dictionary, write a monoid over a value that keeps both.

Full example: [`AggregatingSortedDictionaryThresholdsExample.cs`](samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- AggregatingSortedDictionaryThresholds`.

### Finding every match

"Every reading at or above the alert level between 09:00 and 17:00" asks for all the matches, not the first one.
Scanning the window costs O(m) for m readings. `EnumerateMatches` costs O(log n) per match, because a stretch of
readings whose maximum is below the level can't hold one, and the skip list keeps the maximum of every stretch it links.

```csharp
// The gauge from the threshold searches, with the late 12:45 reading.
foreach (var (time, level) in highs.EnumerateAtLeastBetween(2.50m, nine, five))
    Console.WriteLine($"{time:HH:mm} {level:F2} m");   // 09:00 2.55, 09:30 2.70, 10:00 2.65, 11:30 2.52, 12:45 2.58

// The same with the primitive, which takes any test: one predicate for summaries and values alike.
var same = highs.EnumerateMatchesBetween(nine, five, max => max >= 2.50m);
```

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

### .NET conventions followed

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

### Design choices

- **The values are the monoid's elements.** The alternative is a policy that maps each entry to a separate
  summary type, as finger trees do. That would make every declaration long, and the ready-made monoids would
  need adapters. To aggregate something richer than a number, store a value type that is its own summary, as
  the power meter does with `Demand`.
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

### Benchmarks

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

No query allocates.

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
loop. Per window, from a short run of this class alone:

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

---

## `SortedBag<T>`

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
[order-statistic recipes](#order-statistics-and-percentiles), with the names and checks of a collection of values.

### Example

A puzzle game's daily scores, where hundreds of games share each score.

```csharp
var scores = new SortedBag<int>();
scores.Add(40, 500);            // 500 games scored 40
scores.Add(55, 300);
// … 60, 70, 80, 90 and 100 …

int median = scores.GetMedian();                  // 55: the 735th of 1470 games
int p90 = scores.GetQuantile(0.90m);              // 80: the ⌈0.90 · 1470⌉-th

long beaten = scores.CountBelow(75);              // a new score of 75 beats 1260 games (86%)
scores.Add(75);

long first = scores.CountBelow(60) + 1;           // the 200 games at 60 are at positions 801…
long last = scores.CountAtOrBelow(60);            // … to 1000, counting up from the lowest
int hundredthBest = scores.GetAt(scores.TotalCount - 100);   // 80

scores.Remove(100, 15);                           // 15 flagged games
scores.RemoveBetween(0, 49);                      // 500 practice games; 40 leaves the bag

foreach ((int score, long games) in scores) { … } // 55×300, 60×200, 70×260, 75×1, 80×150, 90×45
```

Full example: [`SortedBagExample.cs`](samples/Lacuna.Collections.Samples/Examples/SortedBagExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- SortedBag`.

### API and complexity

d is the number of distinct values. Counts and positions are `long`, so a bag can hold more than `int.MaxValue`
copies.

| Member | Time | Notes |
| --- | --- | --- |
| `SortedBag()`, `SortedBag(IComparer<T>?)` | O(1) | A `null` comparer means `Comparer<T>.Default` |
| `SortedBag(IEnumerable<T>)`, `SortedBag(IEnumerable<T>, IComparer<T>?)` | O(m log d) | Counts the copies of each element |
| `Count` | O(1) | Distinct values: the number of entries enumeration returns |
| `TotalCount` | O(1) | All copies |
| `Comparer`, `Min`, `Max` | O(1) | `Min` and `Max` are the default value when empty, as in `SortedSet<T>` |
| `long Add(T item)`, `long Add(T item, long count)` | O(log d) | Returns the new count. A count of zero changes nothing |
| `AddRange(IEnumerable<T>)` | O(m log d) | |
| `bool Remove(T item)` | O(log d) | One copy; `false` if there was none |
| `long Remove(T item, long count)` | O(log d) | Up to `count` copies; returns how many were removed |
| `long SetCount(T item, long count)` | O(log d) | Returns the previous count. `SetCount(x, 0)` removes every copy |
| `long RemoveBetween(T lowerValue, T upperValue)` | O(log d + k) | Every copy of k values; returns the copies removed |
| `Clear()` | O(d) | |
| `Contains(T)`, `long CountOf(T)` | O(log d) | |
| `TryGetValue(T equalValue, out T actualValue)` | O(log d) | The value kept for equal ones: the first added |
| `TryGetMin`, `TryGetMax` | O(1) | |
| `TryGetFloor`, `TryGetCeiling`, `TryGetPredecessor`, `TryGetSuccessor` | O(log d) | Over the distinct values |
| `T GetAt(long index)` | O(log d) | The copy at a zero-based position, from 0 to `TotalCount - 1` |
| `long CountBelow(T)`, `long CountAtOrBelow(T)` | O(log d) | Copies `< x` and `≤ x`: the positions of x's first copy and one past its last |
| `long CountBetween(T lowerValue, T upperValue)` | O(log d) | Copies in an inclusive range |
| `GetQuantile(double p)`, `GetQuantile(decimal p)` | O(log d) | The ⌈p · N⌉-th smallest copy, 0 < p ≤ 1; throws on an empty bag |
| `GetMedian()` | O(log d) | The ⌈N / 2⌉-th smallest copy: the lower middle when N is even |
| `GetEnumerator()` | O(1) per step | `(value, count)` pairs in ascending order; a struct enumerator |

### .NET conventions followed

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

### Design choices

- **Counted, not one entry per copy.** That is the point of the type, and what sets it apart from
  `IndexableSkipList<T>`, which is already a multiset with rank and select over every copy (see
  [Using it as a sorted multiset](#using-it-as-a-sorted-multiset)). Counting pays off when values repeat: the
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
  [order-statistic recipes](#order-statistics-and-percentiles), which take any number type.

### Benchmarks

A sliding-window 95th percentile: each step removes the oldest observation, adds a new one and reads p95 (nearest
rank). The window holds W observations drawn uniformly from D distinct values. Compared with `SortedDictionary<int,
long>` of counts and a walk over the counts to the rank (the baseline: what is usually written with the BCL), and with
`IndexableSkipList<int>` holding every copy, whose index is the rank. Per step, from a run of this class alone.

| W observations | D distinct values | SortedBag | IndexableSkipList of every copy | SortedDictionary of counts + walk |
| ---: | ---: | ---: | ---: | ---: |
| 10,000 | 100 | **166 ns** | 419 ns | 548 ns |
| 10,000 | 10,000 | 993 ns | **481 ns** | 50,200 ns |
| 1,000,000 | 100 | **183 ns** | 725 ns | 545 ns |
| 1,000,000 | 10,000 | **786 ns** | 2,990 ns (±30%) | 85,400 ns |

Each step allocates 32–57 bytes, the predicate of the quantile search.

**Use it when** values repeat: with 100 distinct values it is 3× faster than both alternatives, at any window size,
and it holds 100 entries where the skip list holds a node per observation. With many distinct values it is still
50–100× faster than walking a `SortedDictionary`, whose cost grows with D.

**Don't use it when** values seldom repeat: with 10,000 observations of 10,000 possible values, most adds and removes
create or delete an entry, and `IndexableSkipList<T>` of every copy is 2× faster. Use the skip list, too, when you need
each element as it was added.

`--filter "*SortedBag*"`

---

## `SortedMultiMap<TKey, TValue>`

A map sorted by key in which a key can have any number of values: the .NET counterpart of C++'s
`std::multimap`. The BCL doesn't have one. `SortedSet<T>` rejects duplicates, and faking them
with a comparer that never returns 0 breaks `Remove` and `Contains`. `SortedDictionary<TKey,
List<TValue>>` works, but you manage the lists yourself: create one on a key's first value,
remove it when it empties, and you get no range or rank queries over the pairs. `Lookup<TKey,
TElement>` is immutable and unordered.

Keys are ordered by an `IComparer<TKey>`. Each key's values keep the order they were added, so
the map enumerates pairs by key and then by insertion order. `Count` is the number of pairs and
`KeyCount` the number of distinct keys.

Typical uses: order books (price level → orders in arrival order), schedules and timelines
(time → events), secondary indexes on a non-unique field, and grouping that also needs range
queries ("every event between 9:00 and 12:00"). For a sorted multiset, with no separate values, use
[`IndexableSkipList<T>`](#using-it-as-a-sorted-multiset).

### Example

A conference timeline, in which several sessions can start at the same time. Sessions at one time keep the order they
were added, `agenda[slot]` is a view of them rather than a copy, and range, next and previous queries are O(log n).

```csharp
var agenda = new SortedMultiMap<TimeOnly, string>();
agenda.Add(new(9, 0), "Keynote (Main hall)");
agenda.AddRange(new(10, 0), ["Intro to caching (Room A)", "Data modelling (Room B)"]);
agenda.Add(new(11, 30), "Hands-on lab (Room A)");
agenda.Add(new(10, 0), "Accessibility clinic (Room C)");   // joins the other 10:00 sessions
agenda.AddRange(new(13, 0), ["Lightning talks (Main hall)", "Office hours (Room B)"]);
agenda.Add(new(16, 0), "Closing panel (Main hall)");
// …
// Range query: everything starting from 10:00 to 12:00 inclusive.
output.WriteLine("Starting 10:00-12:00: " + string.Join("; ",
    agenda.EnumerateBetween(new(10, 0), new(12, 0)).Select(p => $"{p.Key:HH:mm} {p.Value}")));

// "What's next?" for someone checking the app at 11:15: the first slot at or after now.
var now = new TimeOnly(11, 15);
if (agenda.TryGetCeiling(now, out TimeOnly nextSlot, out var nextSessions))
{
    output.WriteLine($"At {now:HH:mm} the next slot is {nextSlot:HH:mm}: {string.Join(", ", nextSessions)}");
}

// A session is cancelled: remove that one pair; the other sessions at 13:00 stay.
agenda.Remove(new(13, 0), "Office hours (Room B)");
output.WriteLine($"After the cancellation 13:00 has {agenda.CountOf(new(13, 0))} session(s); afternoon total {agenda.CountBetween(new(12, 0), new(18, 0))}");
```

Full example: [`SortedMultiMapExample.cs`](samples/Lacuna.Collections.Samples/Examples/SortedMultiMapExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- SortedMultiMap`.

### API and complexity

```csharp
var bids = new SortedMultiMap<decimal, string>();   // price level → orders, in arrival order
bids.Add(101.5m, "order-1");
bids.Add(101.0m, "order-2");
bids.Add(101.5m, "order-3");
bids.AddRange(100.5m, ["order-4", "order-5"]);

var best   = bids[101.5m];                      // order-1, order-3: a read-only view, no copy
int orders = bids.Count;                        // 5 pairs
int levels = bids.KeyCount;                     // 3 distinct keys
decimal top = bids.MaxKey;                      // 101.5, O(1)
bids.TryGetFloor(101.2m, out decimal level);    // 101.0
int near   = bids.CountBetween(100.5m, 101.0m); // 3 pairs, O(log n)
var first  = bids.GetAt(0);                     // [100.5, order-4]: select by pair index
bids.Remove(101.5m, "order-1");                 // removes one pair
bids.RemoveBetween(0m, 100.9m);                 // removes every level below 100.9: 2 pairs
```

All times are expected (the structure is randomized). n is `KeyCount`, k is the number of values
of the key involved, m is the size of a batch.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(key, value)` | O(log n) | Appends after the key's existing values |
| `AddRange(key, values)` | O(log n + m) | One search for the whole batch; an empty batch adds nothing |
| `AddRange(pairs)`, collection constructor | O(m log n) or O(n + m log m) | Large batches are stably sorted by key and merged in one pass |
| `Remove(key)` | O(log n) | Removes the key and all its values |
| `Remove(key, value)`, `Remove(key, value, IEqualityComparer<TValue>?)` | O(log n + k) | Removes the first equal value. A key's last value takes the key with it |
| `RemoveAt(int)` | O(log n + k) | By pair index |
| `RemoveBetween(lowerKey, upperKey)` | O(log n) | Does not depend on how many keys are removed. Returns the number of pairs removed |
| `Clear()` | O(1) | |
| `this[key]`, `GetValues(key)`, `TryGetValues(key, out …)` | O(log n) | A `ValueList` view (see below). Empty for a missing key, as with `ILookup` |
| `ContainsKey`, `CountOf(key)` | O(log n) | |
| `Contains(key, value)`, `Contains(key, value, IEqualityComparer<TValue>?)` | O(log n + k) | |
| `Count`, `KeyCount`, `MinKey`, `MaxKey`, `Comparer` | O(1) | `MinKey`/`MaxKey` return `default` when empty, like `SortedSet<T>.Min`/`Max` |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Largest key ≤ / smallest key ≥ a key; overloads also return its values |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Largest key < / smallest key > a key; overloads also return its values |
| `GetAt(int)` | O(log n) | The pair at a position in enumeration order (select over pairs) |
| `LowerBound`, `UpperBound` | O(log n) | Index of the first pair with key ≥ / > a key, which is also a pair rank |
| `CountBetween(lowerKey, upperKey)` | O(log n) | Pairs with keys in the range |
| `GetKeyAtIndex(int)`, `IndexOfKey(key)` | O(log n) | Select and rank over distinct keys, named after `SortedList<TKey, TValue>`'s |
| `GetEnumerator()`, `Reverse()`, `Keys` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateRange(int, int)`, `EnumerateBetween(lowerKey, upperKey)` | O(log n) + O(1) per step | Struct enumerables over pairs; not live views |
| `AsLookup()` | O(1) | A live `ILookup<TKey, TValue>` adapter |
| `CopyTo`, `ToArray()` | O(n + `Count`) | |

`ValueList` is a `readonly struct` that implements `IReadOnlyList<TValue>`. Its `foreach`
doesn't allocate, `AsSpan()` returns the key's values as a `ReadOnlySpan<TValue>` over the
map's own storage, and `ToArray()` copies them. A view stays valid until the map next changes. After that its
members throw `InvalidOperationException`, as an enumerator would.

### .NET conventions followed

- Implements `ICollection<KeyValuePair<TKey, TValue>>` and
  `IReadOnlyCollection<KeyValuePair<TKey, TValue>>`, so LINQ, `ToList()` and collection
  initializers (`{ { 1, "a" }, { 1, "b" } }`) work. `ICollection<T>.Remove(pair)` and
  `Contains(pair)` act on one pair.
- Constructors mirror `SortedDictionary<TKey, TValue>`: `()`, `(IComparer<TKey>?)`,
  `(IEnumerable<KeyValuePair<TKey, TValue>>)` and `(IEnumerable<…>, IComparer<TKey>?)`. A `null`
  comparer means `Comparer<TKey>.Default`.
- `Remove(key)` returns `bool` like `Dictionary<TKey, TValue>.Remove`. `TryGetValues` follows
  the `TryGetValue` pattern. `GetKeyAtIndex` and `IndexOfKey` behave like `SortedList<TKey,
  TValue>`'s. `MinKey`, `MaxKey` and `Reverse()` follow `SortedSet<T>`'s `Min`, `Max` and
  `Reverse()`.
- Versioned enumerators and views throw `InvalidOperationException` after a change. Argument
  validation throws the same exception types, with the same parameter names, as the BCL.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public
  member, a `DebuggerDisplay` (`Count`, `KeyCount`) and a debugger type proxy that shows one
  entry per key with its values.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **The name.** In .NET a *dictionary* means one value per key: `IDictionary<TKey, TValue>`'s
  indexer gets and sets a single value. So this type is a *multimap*, the name used by C++
  (`std::multimap`), Guava and Apache Commons. The `Sorted` prefix puts it next to
  `SortedDictionary`, `SortedList` and `SortedSet` in IntelliSense.
- **Layout: a skip list of distinct keys, each with a value array.** The alternative was a
  flat skip list of pairs (an `IndexableSkipList<KeyValuePair<TKey, TValue>>` ordered by key).
  The benchmarks below compare the two. With one value per key they're close. With many values
  per key the bucketed layout is much faster, because every search runs over keys rather than
  pairs and a key's values sit together in one array. It also makes `Remove(key)` and
  `CountOf` independent of the number of values, and it lets `this[key]` return a view (and, through
  `AsSpan()`, a span) with no copying. A key's first value is stored in the node itself, and the array is created only when
  a second value arrives, so keys with one value cost no extra allocation. Otherwise the node
  layout is the one `IndexableSkipList<T>` uses: one `Slot[]` per key with cached next keys and
  no bounds checks in the search loops, and p = 1/4.
- **Rank and select over pairs *and* keys.** Each link records two widths: how many keys it
  skips and how many pairs. Pairs are the main index space because that's the enumeration
  order, so `GetAt`, `LowerBound`, `EnumerateRange` and `RemoveAt` agree with `foreach` and
  paging works. Keys get `GetKeyAtIndex` and `IndexOfKey`. The second width costs 4 bytes per
  slot. Keeping it up to date when a key gains or loses a value touches one link per level.
- **`RemoveBetween` is O(log n).** It searches for both ends of the range and splices each
  level once, using the widths to work out how many keys and pairs were cut out. The removed
  nodes are never visited.
- **Missing keys give an empty view, not an exception.** In a multimap "no values" is an
  ordinary answer. This matches `ILookup<TKey, TElement>`'s indexer. Use `ContainsKey` or
  `TryGetValues` to tell a missing key from an empty answer.
- **No `ILookup<TKey, TValue>` on the type itself.** It would add a second `IEnumerable<T>`
  (of groupings), and then LINQ calls on the map stop compiling because type inference is
  ambiguous. `AsLookup()` returns a small live adapter instead.
- **`Reverse()` is the exact reverse of `foreach`.** Keys go from largest to smallest, and each
  key's values go from newest to oldest, like a C++ `reverse_iterator`.
- **Bulk operations relink in one pass.** The collection constructor and large `AddRange`
  batches sort the batch stably, merge it with the existing keys (appending to their arrays) and
  rebuild every level in O(n + m). Every comparison happens before anything changes, so a
  comparer that throws leaves the map unchanged.
- **Keys may be `null`** if the comparer accepts them (`Comparer<T>.Default` sorts `null` first).
  This is unlike `SortedDictionary<TKey, TValue>`.

### Benchmarks

100,000 `int → int` pairs in random order, over 100,000 keys (1 value per key) or 6,250 keys (16 values per key).
The baseline is the BCL workaround, `SortedDictionary<int, List<int>>`; the flat alternative is an
`IndexableSkipList<KeyValuePair<int, int>>` with a key-only comparer. Per operation (averaged over 1,000 random
probes, half of the key probes missing) unless marked total.

| Operation | Values per key | SortedMultiMap | Flat skip list of pairs | SortedDictionary&lt;K, List&lt;V&gt;&gt; |
| --- | ---: | ---: | ---: | ---: |
| Add 100,000 pairs (total) | 1 | 21.4 ms / 7.4 MB | **19.9 ms / 6.4 MB** | 34.4 ms / 12.2 MB |
| Add 100,000 pairs (total) | 16 | 10.6 ms / 1.6 MB | 19.6 ms / 6.4 MB | **7.1 ms / 1.6 MB** |
| `ContainsKey` | 1 | 133 ns | 134 ns | **80 ns** |
| `ContainsKey` | 16 | 34.5 ns | 118 ns | **17.0 ns** |
| Look up a key and sum its values | 1 | 130 ns | 222 ns | **78 ns** |
| Look up a key and sum its values | 16 | 61 ns | 270 ns | **27 ns** |
| Remove one pair and add it back | 1 | **314 ns** | 453 ns | 529 ns |
| Remove one pair and add it back | 16 | 163 ns | 616 ns | **84 ns** |
| Remove a key and add its values back | 1 | **351 ns** | 571 ns | 366 ns |
| Remove a key and add its values back | 16 | 277 ns | 2,600 ns | **257 ns** |
| Pair rank (`LowerBound`) | 1 | 141 ns | **121 ns** | O(n), not offered |
| Pair rank (`LowerBound`) | 16 | **38 ns** | 132 ns | O(n), not offered |
| `foreach` over all pairs (total) | 1 | 1.35 ms | **1.25 ms** | 1.33 ms |
| `foreach` over all pairs (total) | 16 | 114 µs | 1,250 µs | **91 µs** |

**Use it when** you need ordered or ranged access to a key-to-many-values mapping: floor, ceiling, predecessor
and successor, rank and select over pairs or keys, and counting or removing a key range in O(log n) (enumerating
it costs O(log n) plus O(1) per pair).
`SortedDictionary` has to scan for each of those. With mostly one value per key it also adds 1.6× faster with 40%
less memory, and churns pairs 1.7× faster, because there is no `List<T>` per key.

**Don't use it when**

- you only look up exact keys and enumerate: `SortedDictionary<TKey, List<TValue>>` is 1.7–2.3× faster at lookups,
  and with many values per key it is faster at adding and churn as well (or use `Dictionary<TKey, List<TValue>>`
  if you don't need order);
- you were going to use a flat sorted list of pairs instead: it wins nowhere by more than 20%, and once keys repeat
  it is 2–11× slower than the bucketed layout and uses 4× the memory.

`--filter "*SortedMultiMap*"`

---

## `IndexedPriorityQueue<TElement, TPriority>` and `KeyedPriorityQueue<TElement, TPriority>`

Priority queues whose entries can be **re-prioritized and removed in O(log n)**. The base class
library's `PriorityQueue<TElement, TPriority>` cannot change a priority at all, and its `Remove`
is a linear scan by element equality.

- `IndexedPriorityQueue` gives you a `PriorityQueueHandle` from `Enqueue`. Keep it to change or
  remove that entry later. There's no hashing, and the same element can be queued more than once.
- `KeyedPriorityQueue` lets you use the element itself as the key, so you can call
  `EnqueueOrDecrease(vertex, distance)` or `UpdatePriority(jobId, due)` without keeping a handle.
  It adds one dictionary lookup per call, and each element can be queued at most once.

Both mirror `PriorityQueue<,>`, apart from its remove-by-element, so either can replace it. The handles and the
interfaces they share with the other queues in this library are described
[below](#shared-interfaces-and-handles).

Typical uses: timers and schedulers that cancel and reschedule, A* open sets and Dijkstra without stale entries,
simulations, and anything that must report or change an entry's priority while it is queued.

### Example

Timers that are rescheduled and cancelled through the handle `Enqueue` returns, with no searching and no hashing.
Because entries are found by handle, the same element can be queued twice: here, two "Heartbeat" timers.

```csharp
// Element: what to do. Priority: when, in minutes from now. Stable, so equal times fire in order.
var timers = new IndexedPriorityQueue<string, int>(stable: true);

PriorityQueueHandle sessionTimeout = timers.Enqueue("Expire session for alice@example.com", 30);
PriorityQueueHandle reminder = timers.Enqueue("Send reminder to bob@example.com", 10);
timers.Enqueue("Heartbeat", 5);
timers.Enqueue("Heartbeat", 15);   // the same element again: fine, each has its own handle
timers.Enqueue("Rotate log files", 20);

// Minute 8: Alice is active again, so push her timeout back to 38. O(log n), found by handle.
timers.UpdatePriority(sessionTimeout, 38);
output.WriteLine($"Alice's session now expires at minute {timers.GetPriority(sessionTimeout)}");

// Minute 9: Bob replied, so cancel his reminder. The handle goes stale and stays stale.
timers.Remove(reminder);
output.WriteLine($"Reminder cancelled; handle still valid? {timers.Contains(reminder)}");

// Run the clock to minute 40, firing each timer when it falls due.
while (timers.TryPeek(out string? action, out int due) && due <= 40)
{
    timers.Dequeue();
    output.WriteLine($"minute {due,2}: {action}");
}
```

Full example: [`IndexedPriorityQueueExample.cs`](samples/Lacuna.Collections.Samples/Examples/IndexedPriorityQueueExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- IndexedPriorityQueue`.

Support-ticket triage. Every ticket has a unique id, and every change arrives with it ("escalate T-104"). With
`IndexedPriorityQueue` you would keep a dictionary of handles beside the queue and keep it in step on every dequeue;
`KeyedPriorityQueue` is that dictionary and queue in one, and refuses a second entry for the same element.

```csharp
// Element: the ticket id. Priority: severity (1 is most urgent), then the time opened.
var queue = new KeyedPriorityQueue<string, (int Severity, TimeOnly Opened)>();
queue.Enqueue("T-101", (3, new(9, 5)));
queue.Enqueue("T-102", (2, new(9, 10)));
queue.Enqueue("T-103", (2, new(9, 30)));
queue.Enqueue("T-104", (3, new(9, 40)));

// A customer escalates T-104 to severity 1. Found by id: no handle was kept.
queue.TryGetPriority("T-104", out var t104);
queue.UpdatePriority("T-104", (1, t104.Opened));

// Bob reset his own password, so T-102 is closed before anyone takes it.
queue.Remove("T-102");

// A duplicate submission of T-103 is refused: an element can be queued only once.
bool duplicateAdded = queue.TryEnqueue("T-103", (2, new(9, 45)));
output.WriteLine($"Duplicate T-103 added? {duplicateAdded}. Open tickets: {queue.Count}");
// …
// ...and Bob reopens T-102. EnqueueOrUpdate adds it, or updates it if it were still queued.
queue.EnqueueOrUpdate("T-102", (2, new(10, 15)));
```

Full example: [`KeyedPriorityQueueExample.cs`](samples/Lacuna.Collections.Samples/Examples/KeyedPriorityQueueExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- KeyedPriorityQueue`.

### API and complexity

```csharp
// Dijkstra: no stale entries, no visited set.
var frontier = new KeyedPriorityQueue<int, long>();
frontier.Enqueue(source, 0);
while (frontier.TryDequeue(out int v, out long d))
    foreach ((int to, int w) in graph[v])
        if (d + w < dist[to]) { dist[to] = d + w; frontier.EnqueueOrDecrease(to, d + w); }
```

n is `Count` and m is the size of a batch. Times on the keyed queue are expected, because they include a hash
lookup.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Listed under .NET conventions below |
| `Count`, `Capacity`, `Comparer`, `IsStable` | O(1) | |
| `Enqueue` | O(log n) | Returns a handle. On the keyed queue it throws `ArgumentException` if the element is already queued |
| `Dequeue`, `TryDequeue` | O(log n) | |
| `Peek`, `TryPeek`, `PeekHandle`, `TryPeekHandle` | O(1) | |
| `EnqueueDequeue`, `DequeueEnqueue` | O(log n) | As `PriorityQueue<,>`, except that in a stable queue an existing entry wins a tie |
| `UpdatePriority(handle, p)` | O(log n) | Moves the entry towards the front or the back as needed |
| `TryDecreasePriority(handle, p)` | O(log n) | Lowers the priority only if `p` is lower: the Dijkstra/A* "relax" step |
| `Remove(handle)`, `Remove(handle, out element, out priority)` | O(log n) | Returns `false` for a stale handle |
| `Contains(handle)`, `GetElement`, `GetPriority`, `TryGetPriority` | O(1) | |
| `EnqueueRange` | O(n + m) or O(m log n) | Rebuilds the heap if the queue was empty or the batch is at least as large as the queue |
| `RemoveAll(match)` | O(n) | If `match` throws, the queue is unchanged; if it changes the queue, `InvalidOperationException` |
| `EnumerateOrdered()` | O(k log k) for the first k | Priority order without dequeuing; a cheap top k |
| `ToOrderedArray()` | O(n log n) | |
| `UnorderedItems` | O(1) per step | Like `PriorityQueue<,>.UnorderedItems` |
| `EnsureCapacity`, `TrimExcess` | O(n) | |
| `Clear()` | O(n) | Every handle goes stale |
| **Keyed only:** `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| **Keyed only:** `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(log n) | `UpdatePriority(e, p)` throws `KeyNotFoundException` for an element that isn't queued |

### Shared interfaces and handles

All six queues in this library (these two, [`IntervalHeap`](#intervalheaptelement-tpriority-and-keyedintervalheaptelement-tpriority)
and [`RadixHeap`](#radixheaptelement-tpriority-and-keyedradixheaptelement-tpriority) and their keyed versions)
implement the same interfaces, so code can be written against whichever level it needs:

| Interface | Adds |
| --- | --- |
| `IPriorityQueue<TElement, TPriority>` | `Count`, `Comparer`, `Enqueue`, `Peek`, `Dequeue`, `TryPeek`, `TryDequeue`, `Clear` |
| `IUpdatablePriorityQueue<TElement, TPriority>` | `Enqueue` returning a handle; `Contains`, `GetElement`, `GetPriority`, `TryGetPriority`, `UpdatePriority`, `TryDecreasePriority` and `Remove`, all by handle |
| `IKeyedPriorityQueue<TElement, TPriority>` | `ElementComparer`; `Contains`, `TryGetHandle`, `TryGetPriority`, `UpdatePriority` and `Remove` by element; `EnqueueOrUpdate`, and `EnqueueOrDecrease` returning an `EnqueueResult`. Each element is queued at most once |

| Queue | Implements |
| --- | --- |
| `IndexedPriorityQueue`, `IntervalHeap`, `RadixHeap` | `IUpdatablePriorityQueue` |
| `KeyedPriorityQueue`, `KeyedIntervalHeap`, `KeyedRadixHeap` | `IKeyedPriorityQueue` |

Every queue's `Enqueue` returns a `PriorityQueueHandle`, and every queue follows the same rules for it:

- A handle records the queue that issued it, a slot and a generation. When an entry leaves the queue (dequeued,
  removed, evicted or cleared), its slot's generation changes, so the old handle goes stale and stays stale
  when the slot is reused. A handle from another queue is always rejected.
- Members that only ask a question (`Contains`, `TryGetPriority`, `Remove`) return `false` for a stale or
  foreign handle. Members that need a live entry throw `ArgumentException` naming `handle`.
- `default(PriorityQueueHandle)` is never valid; `handle.IsDefault` tells you a handle was never assigned.

The keyed queues add element rules: enqueueing an element that is already queued throws `ArgumentException`
(`TryEnqueue` returns `false` instead), and a member that needs a queued element throws `KeyNotFoundException`.

"Decrease" and "lower" are in the comparer's order: towards the front of the queue. With a comparer that puts
the largest value first, `TryDecreasePriority` and `EnqueueOrDecrease` keep the larger value.

An enqueue that might do something other than add an entry says what it did with an `EnqueueResult`:

| Value | Meaning | Returned by |
| --- | --- | --- |
| `Added` | A new entry was added and nothing left the queue | `EnqueueOrDecrease`, `EnqueueAndEvict` |
| `Replaced` | A new entry was added, and a full bounded queue evicted its highest entry | `EnqueueAndEvict`; `EnqueueOrDecrease` on a bounded queue |
| `Rejected` | A full bounded queue turned the new entry away; nothing changed | `EnqueueAndEvict`; `EnqueueOrDecrease` on a bounded queue |
| `Decreased` | The element was already queued, and its priority was lowered | `EnqueueOrDecrease` |
| `Unchanged` | The element was already queued with a lower or equal priority; nothing changed | `EnqueueOrDecrease` |

Only `IntervalHeap` and `KeyedIntervalHeap` can be bounded, and only they have `EnqueueAndEvict`.

### .NET conventions followed

- Constructors accept every call that `PriorityQueue<TElement, TPriority>`'s do: `()`, `(int initialCapacity)`,
  `(IComparer?)`, `(int, IComparer?)`, `(IEnumerable<(TElement, TPriority)>)` and `(IEnumerable<…>, IComparer?)`.
  `stable` is an optional last parameter, and every parameter other than the capacity or the collection is
  optional, so name what you set: `new IndexedPriorityQueue<string, int>(stable: true)`. `KeyedPriorityQueue` also takes
  an optional `IEqualityComparer<TElement>?` after the comparer, and has an `(IEqualityComparer<TElement>?)`
  constructor. A `null` comparer means the default one. The collection constructors build the heap in O(n).
- `Enqueue`, `Dequeue`, `Peek`, the `Try` forms, `EnqueueDequeue`, `DequeueEnqueue`, `EnqueueRange`,
  `UnorderedItems`, `EnsureCapacity`, `TrimExcess` and `Clear` behave like `PriorityQueue<,>`'s, with the same
  exception types and parameter names. There is no `Remove(TElement, out, out, IEqualityComparer?)`: remove by
  handle, by element on the keyed queue, or with `RemoveAll`.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public member, a
  `DebuggerDisplay` and a debugger proxy that lists the entries in priority order.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **4-ary array heap, like the BCL's.** The heap array holds `(priority, slot)` pairs, so a sift
  compares priorities without leaving the array. Each slot holds the element, the entry's current
  heap position, a generation number and an enqueue sequence number. A sift writes each moved entry's new
  position back to its slot. Nothing else is added to the hot path.
- **Stale handles stay stale after `TrimExcess`.** It raises the starting generation for slots created later,
  so dropping slots can't bring an old handle back to life.
- **Optional stable ties.** Pass `stable: true` and entries with equal priorities are dequeued in
  the order they were enqueued, at a cost of at most about 5% on plain enqueue/dequeue. Changing an entry's priority keeps its
  original place in that order. Without the option, ties come out in no particular order, as in
  the BCL.
- **The keyed queue is a dictionary in front of the indexed one.** The dictionary maps element to
  handle and is used only at the API boundary, never during a sift, so the handle members cost almost nothing
  extra (removing by handle also removes the element from the dictionary). All three keyed queues share one
  internal keyed layer (`KeyedIndex`), which also follows a bounded queue's evictions. `KeyedPriorityQueue` also
  uses the indexed heap's internal bulk append and root replacement, so its `EnqueueRange` still builds the heap
  in O(n + m), and `EnqueueDequeue` and `DequeueEnqueue` replace the minimum in place.
- **Merging is deliberately left out.** Handles from the absorbed queue can't stay valid, and an
  array heap merges in O(n + m) anyway. Use `EnqueueRange`.
- **The default comparer is devirtualized for value types**, as in the BCL and `IndexableSkipList`.

### Benchmarks

`int` elements, `long` priorities, all queues against the BCL `PriorityQueue<int, long>` (the baseline). The
workloads are shared by every updatable queue (`UpdatablePriorityQueue*Benchmarks`); the interval and radix heaps
appear in their own sections. Totals.

| Workload | N | PriorityQueue | IndexedPriorityQueue | KeyedPriorityQueue |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N random priorities, dequeue all | 1,000 | **11.6 µs** | 27.4 µs (stable: 27.2 µs) | 49.4 µs |
| Enqueue N random priorities, dequeue all | 100,000 | **8.5 ms / 4.0 MB** | 11.5 ms / 10.0 MB (stable: 11.6 ms) | 16.1 ms / 18.1 MB |
| Dijkstra, sparse random graph, weights ≤ 100 | 10,000 vertices | 1.32 ms (lazy deletion) | **1.30 ms** | 1.55 ms |
| Dijkstra, weights ≤ 1,000,000 | 10,000 vertices | 1.44 ms | **1.24 ms** | 1.50 ms |
| Dijkstra, weights ≤ 100 | 1,000,000 vertices | **577 ms / 72 MB** | 772 ms / 99 MB | 902 ms / 122 MB |
| Dijkstra, weights ≤ 1,000,000 | 1,000,000 vertices | **658 ms** | 811 ms | 907 ms |
| 1,000 timer reschedules and fires | 1,000 timers | **57 µs** lazy; 159 µs `Remove` | 60 µs | 84 µs |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** lazy; 12.6 ms `Remove` | 1.51 ms | 2.45 ms |

Dijkstra runs from vertex 0; each vertex has an edge to the next and 7 random out-edges. The BCL queue has no
decrease-key, so it enqueues duplicates and skips stale ones (lazy deletion); the indexed queue relaxes through a
handle per vertex, the keyed queue with `EnqueueOrDecrease`. The timer workload reschedules a random timer and
fires the earliest at each step; the BCL options are lazy deletion with a version stamp per timer, or
`PriorityQueue.Remove` (a linear scan) and `Enqueue`.

**Use it when** you need to change, remove or read the priority of a queued entry and don't want stale duplicates:
schedulers that cancel and reschedule, A* open sets, simulations. It is 8× faster than `PriorityQueue.Remove` at
100,000 entries, it never holds more than one entry per item, and it can be stable. `KeyedPriorityQueue` lets you
do the same by element instead of by handle.

**Don't use it when**

- you never change or remove entries: plain enqueue and dequeue are 1.4–2.4× faster with `PriorityQueue<,>`, which
  uses 40% of the memory;
- lazy deletion is acceptable: it beat decrease-key by 17–20% in the timer workload at 100,000 timers and by
  1.2–1.3× on Dijkstra with a million vertices (decrease-key won at 10,000 vertices). The price is a queue that
  grows with every reschedule or relaxation, and a version stamp per item to recognize the dead entries. For
  Dijkstra with integer weights, use `RadixHeap<TElement, TPriority>`;
- you only need lookup by element for convenience in a hot loop: the keyed queue costs 15–80% more than handles.

`--filter "*UpdatablePriorityQueue*"`

---

## `IntervalHeap<TElement, TPriority>` and `KeyedIntervalHeap<TElement, TPriority>`

A double-ended priority queue: like `PriorityQueue<TElement, TPriority>`, but you can peek or remove
the entry with the lowest **or** the highest priority, in O(1) and O(log n). It's an *interval heap*,
an implicit binary tree in an array whose nodes each hold a low and a high entry. The lows form a
min-heap, the highs a max-heap, and each node's [low, high] interval contains its children's.

Every `Enqueue` returns a [`PriorityQueueHandle`](#shared-interfaces-and-handles), so an entry's priority can be
changed, or the entry removed, in O(log n) without searching. `KeyedIntervalHeap` is the same queue with each
element queued at most once, so you can work by element instead of by handle. Both have two options:

- **Bounded** (`maxCount`): the queue never holds more than `maxCount` entries. When it is full, an
  enqueue keeps the lowest entries: it evicts the highest one if the new entry is lower, and otherwise
  drops the new one. This is a "keep the k smallest" filter whose contents you can still read from
  either end.
- **Stable** (`stable: true`): equal priorities leave the min end in enqueue order (FIFO). The max
  end returns the latest of equal entries, so `DequeueMax` gives exactly the reverse of `DequeueMin`.

Typical uses: bounded best-k searches (beam search, k-nearest neighbours) that also need the current
worst, sliding schedulers that take work from one end and shed it from the other, and anywhere you
would otherwise keep two heaps in step with lazy deletion.

### Example

Keeping the three cheapest supplier quotes from a stream. The cheapest is at one end, to award the contract, and the
dearest kept quote is at the other, as the price to beat. With `maxCount` the queue does the evicting itself: a new
quote gets in only if it beats the dearest kept one.

```csharp
// Bounded to three; stable, so of two equal prices the earlier quote is kept.
var shortlist = new IntervalHeap<string, decimal>(stable: true, maxCount: 3);

foreach (var (supplier, price) in quotes)
{
    string outcome = shortlist.EnqueueAndEvict(supplier, price, out _, out string? dropped, out decimal droppedPrice) switch
    {
        EnqueueResult.Added => "shortlisted",
        EnqueueResult.Replaced => $"shortlisted, replacing {dropped} ({droppedPrice})",
        _ => "rejected: not below the price to beat",   // EnqueueResult.Rejected
    };
    shortlist.TryPeekMax(out _, out decimal toBeat);   // O(1): the dearest quote still kept
    output.WriteLine($"{supplier} at {price,5}: {outcome,-44} price to beat {toBeat}");
}

// Award in order, cheapest first, from the min end.
output.WriteLine("Shortlist, cheapest first:");
while (shortlist.TryDequeueMin(out string? supplier, out decimal price))
{
    output.WriteLine($"  {supplier} {price}");
}
```

Full example: [`IntervalHeapExample.cs`](samples/Lacuna.Collections.Samples/Examples/IntervalHeapExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- IntervalHeap`.

A live top-3 leaderboard in which each player appears once, with their best score. A reversed comparer puts the
highest score at the min end, so `PeekMin` is the leader and `PeekMax` the score to beat. `EnqueueOrDecrease` adds a
new player or improves an existing one: with a reversed comparer, "decrease" means a higher score. Its
`EnqueueResult` says what happened, including whether a newcomer pushed someone off the board or was turned away.

```csharp
// Higher scores are better, so reverse the comparer: the "min" end is the leader.
var highestFirst = Comparer<int>.Create((a, b) => b.CompareTo(a));
var top3 = new KeyedIntervalHeap<string, int>(highestFirst, stable: true, maxCount: 3);
// …
foreach (var (player, score) in results)
{
    // "Decrease" means "move towards the front", which with this comparer is a higher score.
    string outcome = top3.EnqueueOrDecrease(player, score) switch
    {
        EnqueueResult.Added => "on the board",
        EnqueueResult.Replaced => "on the board, 3rd out",   // the old 3rd place was evicted
        EnqueueResult.Decreased => "personal best",
        EnqueueResult.Unchanged => "not a personal best",
        _ => "turned away",                                   // EnqueueResult.Rejected
    };
    top3.TryPeekMax(out _, out int third);   // O(1): third place, the score a newcomer must beat
    string toBeat = top3.Count < top3.MaxCount ? "places still open" : $"score to beat {third}";
    output.WriteLine($"{player,-14} {score}: {outcome,-21} leader {top3.PeekMin()}, {toBeat}");
}

output.WriteLine($"Bob still listed? {top3.Contains("Bob Example")}");

// Dan is disqualified: remove by name, no handle needed.
top3.Remove("Dan Example");
```

Full example: [`KeyedIntervalHeapExample.cs`](samples/Lacuna.Collections.Samples/Examples/KeyedIntervalHeapExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- KeyedIntervalHeap`.

### API and complexity

```csharp
var queue = new IntervalHeap<string, int>();
PriorityQueueHandle report = queue.Enqueue("report", 5);
queue.Enqueue("email", 1);
queue.Enqueue("backup", 9);

string next = queue.PeekMin();             // "email"
string last = queue.PeekMax();             // "backup"
queue.UpdatePriority(report, 0);           // "report" moves to the front
queue.DequeueMin();                        // "report"
queue.DequeueMax();                        // "backup"
```

n is `Count`; m is the size of a batch. Both types have the members below unless the notes say otherwise; on
`KeyedIntervalHeap` each call also makes one hash lookup, so its times are expected.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Listed under .NET conventions below |
| `Count`, `Capacity`, `Comparer`, `MaxCount`, `IsStable` | O(1) | `MaxCount` is `null` for an unbounded queue |
| `Enqueue(TElement, TPriority)` | O(log n) | Returns a handle; in a full bounded queue, `default` if the new entry was not admitted |
| `EnqueueAndEvict(..., out handle, out evictedElement, out evictedPriority)` | O(log n) | Returns an [`EnqueueResult`](#shared-interfaces-and-handles); on `Replaced` the evicted entry is in the `out` values, on `Rejected` the handle is `default` |
| `EnqueueRange` (2 overloads) | O(m) into an empty queue, else O(m log n) | Bulk build bottom-up; no handles returned. `KeyedIntervalHeap` always enqueues one at a time, O(m log n) |
| `PeekMin`, `PeekMax`, `TryPeekMin`, `TryPeekMax` | O(1) | |
| `PeekMinHandle`, `PeekMaxHandle`, `TryPeekMinHandle`, `TryPeekMaxHandle` | O(1) | The handle of the entry each end would remove |
| `DequeueMin`, `DequeueMax`, `TryDequeueMin`, `TryDequeueMax` | O(log n) | |
| `Contains`, `GetElement`, `GetPriority`, `TryGetPriority` (by handle) | O(1) | |
| `UpdatePriority`, `TryDecreasePriority` (by handle) | O(log n) | Moves the entry towards whichever end it now belongs to |
| `Remove(handle)`, `Remove(handle, out element, out priority)` | O(log n) | `false` for a stale handle |
| `RemoveAll(Func<TElement, TPriority, bool>)` | O(n) | Rebuilds the heap once; a throwing predicate leaves the queue unchanged |
| `Clear()` | O(n) | Makes every outstanding handle stale |
| `ToOrderedArray()` | O(n log n) | Lowest first, ties in enqueue order when stable; reverse it for the max end's order |
| `UnorderedItems` | O(1) per step | Struct enumerator, versioned, like `PriorityQueue`'s |
| `EnsureCapacity`, `TrimExcess` | O(n) | `TrimExcess` keeps live handles valid |
| **Keyed only:** `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| **Keyed only:** `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(log n) | See the bounded rules below |

In a bounded `KeyedIntervalHeap` the element index follows the heap: an evicted element, or a new one that was
turned away, is no longer `Contains`. `Enqueue` and `EnqueueOrUpdate` return a `default` handle for a new
element that was turned away, and `TryEnqueue` returns `false`. `EnqueueOrDecrease` and `EnqueueAndEvict` say
what happened with an [`EnqueueResult`](#shared-interfaces-and-handles), and `EnqueueAndEvict` reports the
evicted element.

### .NET conventions followed

- Implements `IUpdatablePriorityQueue<TElement, TPriority>`, or `IKeyedPriorityQueue` for the keyed version, and
  follows the [shared handle rules](#shared-interfaces-and-handles). The interface's `Peek`, `Dequeue`,
  `TryPeek` and `TryDequeue` act on the min end and are implemented explicitly, so the public
  surface always names the end it touches.
- `IntervalHeap`'s constructors accept every call that `PriorityQueue<TElement, TPriority>`'s do: `()`, `(int)`,
  `(IComparer?)`, `(int, IComparer?)`, `(IEnumerable<(TElement, TPriority)>)` and `(IEnumerable<...>, IComparer?)`.
  Every parameter other than the capacity or the collection is optional, so name what you set:
  `new IntervalHeap<string, decimal>(stable: true, maxCount: 3)`. `maxCount` is an `int?`, `null` for unbounded;
  the capacity constructor has none, so a queue made with it is unbounded. `KeyedIntervalHeap`'s constructors
  also take an optional `IEqualityComparer<TElement>?` after the comparer, as `KeyedPriorityQueue`'s do. A `null`
  comparer means the default one.
- `EnqueueRange`, `EnsureCapacity`, `TrimExcess`, `Capacity`, `UnorderedItems` and `Clear` behave like
  `PriorityQueue`'s, with the same exception types, parameter names and messages.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public member, a
  `DebuggerDisplay` and a debugger proxy that lists the entries from lowest to highest.
- Not thread safe, like the other `System.Collections.Generic` types.

### Design choices

- **Priorities stay in the heap array.** Each heap position holds the priority and a slot index; the
  element, the entry's current position and a generation live in a separate slot table. Comparisons
  only touch the heap array, and a handle (slot, generation) finds its entry in O(1).
- **Freed slots are reused LIFO.** Freeing a slot bumps its generation, so a stale handle never matches a
  later entry in the same slot.
- **One repair routine.** Updating a priority, removing an arbitrary entry and evicting the highest
  entry all put an entry at some position and call the same repair, which sifts it up whichever heap
  it now violates, or trickles it down and then up the other heap if it crossed sides on the way.
- **Bounded eviction is in place.** When a full queue admits a new entry, it takes the evicted entry's
  position and is repaired from there: one O(log n) pass, not a removal and an insertion. Ties with the
  highest entry are rejected, which in stable mode is exactly what the enqueue order says.
- **Stable mode is nearly free when it's off.** Enqueue sequence numbers live in a separate array that
  only stable queues allocate, and are read only when two priorities compare equal. An updated entry
  keeps its original sequence number.
- **No `Remove(TElement)`, `EnqueueDequeue` or `DequeueEnqueue`.** `PriorityQueue` has an O(n)
  remove-by-element and combined push-pop operations. Handles (and `RemoveAll`) cover the first, and
  the push-pops would need a min and a max form each; bounded mode covers their main use, keeping the
  best k. For lookup and update by element, use `KeyedIntervalHeap`.
- **A reversed comparer turns the ends round.** To keep the highest scores, pass a comparer that puts higher
  first: the min end is then the best and the max end the worst kept. For what "decrease" means then, see
  [Shared interfaces and handles](#shared-interfaces-and-handles).
- **The default comparer is devirtualized for value types**, as in `IndexableSkipList<T>`.

### Benchmarks

`int` elements and priorities in the first two tables, compared with what you would otherwise build: two BCL
`PriorityQueue`s with lazy deletion (the baseline), or a `SortedSet` of (priority, id) pairs. Totals.

**Double-ended steady state: N entries, then 10,000 rounds of enqueue, dequeue min, enqueue, dequeue max**

| N | IntervalHeap | KeyedIntervalHeap | 2 × PriorityQueue, lazy deletion | SortedSet&lt;(priority, id)&gt; |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | **1.06 ms / 20 KB** | 1.41 ms / 50 KB | 1.28 ms / 506 KB | 2.04 ms / 984 KB |
| 100,000 | 4.23 ms / 1.9 MB | 5.72 ms / 4.8 MB | **3.75 ms** / 4.7 MB | 18.6 ms / 5.5 MB |

**Bounded top-k: keep the K smallest of 1,000,000 random values, then read them in order**

| K | IntervalHeap (`maxCount: K`) | PriorityQueue max-heap of K | SortedSet of K |
| ---: | ---: | ---: | ---: |
| 100 | 747 µs | **745 µs** | 1.68 ms |
| 10,000 | **5.98 ms** | 6.27 ms | 14.1 ms |

**As a plain min-queue** (the shared workloads described under `IndexedPriorityQueue`, `long` priorities)

| Workload | Size | PriorityQueue | IntervalHeap | KeyedIntervalHeap |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N, dequeue all | 100,000 | **8.5 ms** | 12.9 ms | 17.3 ms |
| Dijkstra, weights ≤ 100 | 1,000,000 vertices | **577 ms** (lazy deletion) | 892 ms | 1,020 ms |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** (lazy deletion) | 2.53 ms | 3.21 ms |

**Use it when** you take from both ends: at 1,000 entries it beats two BCL heaps kept in step with a twenty-fifth of
the memory, since lazy deletion leaves a dead entry in one heap for every dequeue from the other, and it can
change or remove an entry. `SortedSet` is 2–4.5× slower. For bounded top-k it matches a single BCL max-heap, the
usual trick, and also gives you the best of the K, handles and an eviction report.

**Don't use it when**

- you only take from one end: it is 1.5–2× slower than `PriorityQueue<,>`, and `IndexedPriorityQueue` is faster if
  you need handles;
- the queue is large and memory doesn't matter: at 100,000 entries the two BCL heaps were 13% faster, at 2.5× the
  memory. `KeyedIntervalHeap` adds about 35% for lookup by element.

`--filter "*IntervalHeap*"` (and `"*UpdatablePriorityQueue*"` for the min-queue table)

---

## `RadixHeap<TElement, TPriority>` and `KeyedRadixHeap<TElement, TPriority>`

A priority queue for integer priorities that never go below the last priority dequeued. This is
the radix heap of Ahuja, Mehlhorn, Orlin and Tarjan, in the form that buckets each entry by the
highest bit in which its priority differs from the last one dequeued. Enqueueing and changing a
priority are O(1). A dequeue is O(log C) amortized, where C is the spread of the priorities in the
queue (for Dijkstra, the largest edge weight). Entries only ever move to lower buckets, so a
dequeue makes a handful of cheap bit operations instead of a chain of comparisons down a heap.

That rule, that priorities only rise, is the *monotone* property. It is exactly what Dijkstra's
algorithm with non-negative integer weights and discrete event simulation need: a new tentative
distance, or the time of a newly scheduled event, is never earlier than the one just processed.
The BCL's `PriorityQueue<TElement, TPriority>` has no such restriction, but it has no
decrease-key either. `RadixHeap` implements
`IUpdatablePriorityQueue<TElement, TPriority>`, so entries can be re-prioritized and removed
through the [handle](#shared-interfaces-and-handles) `Enqueue` returns. `KeyedRadixHeap` is the same queue with
each element queued at most once, so you can work by element instead of by handle; it implements
`IKeyedPriorityQueue`.

Typical uses: shortest paths on road networks, grids and other integer-weighted graphs, discrete
event simulation with integer timestamps (ticks, nanoseconds), and any "process in time order,
schedule later work" loop.

### Example

A discrete-event simulation of a job server in integer milliseconds. A simulation only schedules events at or after
the current time, which is the monotone rule. Each job's client timeout is cancelled through its handle when the job
finishes first; once the timeout has fired, the handle is stale and `Remove` returns `false`.

```csharp
var events = new RadixHeap<(Kind Kind, int Job), long>();   // priority: simulated time in ms
var timeouts = new PriorityQueueHandle[jobs.Length];
// …
long workerFreeAt = 0;
while (events.TryDequeue(out var e, out long now))   // events come out in time order
{
    string job = jobs[e.Job].Job;
    switch (e.Kind)
    {
        case Kind.Arrive:
            timeouts[e.Job] = events.Enqueue((Kind.Timeout, e.Job), now + TimeoutMs);
            workerFreeAt = Math.Max(now, workerFreeAt) + jobs[e.Job].Duration;   // queue behind earlier jobs
            events.Enqueue((Kind.Finish, e.Job), workerFreeAt);                  // never earlier than now
            output.WriteLine($"{now,5} ms  {job} arrives; will finish at {workerFreeAt} ms");
            break;
        case Kind.Finish:
            bool cancelled = events.Remove(timeouts[e.Job]);   // false if the timeout already fired
            output.WriteLine($"{now,5} ms  {job} finishes{(cancelled ? "; timeout cancelled" : ", but the client had already given up")}");
            break;
        case Kind.Timeout:
            output.WriteLine($"{now,5} ms  {job} TIMED OUT after {TimeoutMs} ms");
            break;
    }
}
```

Full example: [`RadixHeapExample.cs`](samples/Lacuna.Collections.Samples/Examples/RadixHeapExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- RadixHeap`.

Dijkstra across a warehouse floor plan, with the grid cell itself as the key: `EnqueueOrDecrease(cell, cost)` adds the
cell or lowers its cost, with no handle array and no stale entries to skip. On large graphs `RadixHeap` with an array
of handles is faster (see the benchmarks below).

```csharp
var cost = new Dictionary<(int R, int C), int> { [start] = 0 };
var cameFrom = new Dictionary<(int R, int C), (int R, int C)>();
var frontier = new KeyedRadixHeap<(int R, int C), int>();
frontier.Enqueue(start, 0);

while (frontier.TryDequeue(out var cell, out int soFar))
{
    if (cell == end) break;
    foreach (var (dr, dc) in (ValueTuple<int, int>[])[(-1, 0), (1, 0), (0, -1), (0, 1)])
    {
        (int R, int C) next = (cell.R + dr, cell.C + dc);
        if (next.R < 0 || next.R >= rows || next.C < 0 || next.C >= cols || floor[next.R][next.C] == '#') continue;

        int step = floor[next.R][next.C] == '~' ? 4 : 1;
        if (cost.TryGetValue(next, out int known) && known <= soFar + step) continue;

        cost[next] = soFar + step;
        cameFrom[next] = cell;
        frontier.EnqueueOrDecrease(next, soFar + step);   // add it, or lower its cost: O(1)
    }
}
```

Full example: [`KeyedRadixHeapExample.cs`](samples/Lacuna.Collections.Samples/Examples/KeyedRadixHeapExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- KeyedRadixHeap`.

### API and complexity

```csharp
var queue = new RadixHeap<int, long>();          // any built-in integer type, signed or unsigned
var handles = new PriorityQueueHandle[graph.VertexCount];
handles[source] = queue.Enqueue(source, 0);

while (queue.TryDequeue(out int u, out long d))  // LastDequeuedPriority is now d
{
    foreach (var (v, weight) in graph.Edges(u))
    {
        if (handles[v].IsDefault)
            handles[v] = queue.Enqueue(v, d + weight);           // d + weight >= d: allowed
        else if (queue.Contains(handles[v]))                     // not yet settled
            queue.TryDecreasePriority(handles[v], d + weight);   // O(1) relax step
    }
}

queue.Enqueue(-1, queue.LastDequeuedPriority - 1); // throws ArgumentOutOfRangeException
```

n is `Count`; C is the largest priority in the queue minus `LastDequeuedPriority` (at most
2^bits); m is the size of a batch. All bounds are amortized. Both types have the members below unless the notes
say otherwise; on `KeyedRadixHeap` each call also makes one hash lookup, so its times are expected.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Listed under .NET conventions below |
| `Count`, `Capacity`, `Comparer` | O(1) | `Comparer` is always `Comparer<TPriority>.Default` |
| `Enqueue(TElement, TPriority)` | O(1) | Returns a `PriorityQueueHandle`. Throws `ArgumentOutOfRangeException` below `LastDequeuedPriority` |
| `EnqueueRange` (2 overloads) | O(m) | Not atomic: pairs before a rejected priority stay queued |
| `Dequeue()`, `TryDequeue` | O(log C) | Sets `LastDequeuedPriority` to the removed priority |
| `Peek()`, `TryPeek`, `PeekHandle()`, `TryPeekHandle` | O(1), or one scan of the lowest bucket | The scan is cached and reused by the next dequeue. Does not change `LastDequeuedPriority` |
| `EnqueueDequeue`, `DequeueEnqueue` | as `Enqueue` + `Dequeue` | `RadixHeap.EnqueueDequeue` returns the new element at once when it is strictly lowest |
| `TryDecreasePriority(handle, p)` | O(1) | Returns `false` if `p` is not lower; the relax step of Dijkstra |
| `UpdatePriority(handle, p)` | O(1) | An increase can add O(log C) to later dequeues |
| `Remove(handle)`, `Remove(handle, out, out)` | O(1) | Returns `false` for a stale or foreign handle |
| `Contains`, `GetElement`, `GetPriority`, `TryGetPriority` | O(1) | |
| `LastDequeuedPriority` | O(1) | The lowest priority the queue accepts; `MinValue` when new or cleared |
| `RemoveAll(Func<TElement, TPriority, bool>)` | O(n) | A throwing predicate leaves the queue unchanged; doesn't change `LastDequeuedPriority` |
| `ToOrderedArray()` | O(n log n) | Lowest first, ties in enqueue order |
| `Clear()` | O(n) | Resets `LastDequeuedPriority`; every handle becomes stale |
| `UnorderedItems` | O(1) per step | Struct enumerator over `(Element, Priority)`, versioned |
| `EnsureCapacity`, `TrimExcess` | O(capacity) | Capacity counts handle slots; see below |
| **Keyed only:** `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| **Keyed only:** `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(1) | A call that would break the monotone rule throws `ArgumentOutOfRangeException` and leaves the queue and the element index unchanged |

### .NET conventions followed

- Mirrors `PriorityQueue<TElement, TPriority>`: constructors `()`, `(int initialCapacity)` and
  `(IEnumerable<(TElement, TPriority)>)`, which `KeyedRadixHeap` extends with an `IEqualityComparer<TElement>?`;
  `Enqueue`, `EnqueueRange` (both overloads), `Peek`,
  `TryPeek`, `Dequeue`, `TryDequeue`, `EnqueueDequeue`, `DequeueEnqueue`, `Clear`,
  `EnsureCapacity`, `TrimExcess`, `UnorderedItems` with the same exception types and parameter
  names. There are no comparer overloads: priorities are ordered by value.
- Implements `IUpdatablePriorityQueue<TElement, TPriority>`, or `IKeyedPriorityQueue` for the keyed version, and
  follows the [shared handle rules](#shared-interfaces-and-handles).
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public
  member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

### Design choices

- **Signed priorities are supported, at no cost.** The constraint is
  `IBinaryInteger<TPriority>, IMinMaxValue<TPriority>`, which covers every built-in integer type
  from `byte`/`sbyte` to `UInt128`/`Int128`, plus `nint`, `nuint` and `char`. Flipping the sign bit
  maps two's complement order onto unsigned order, and the flip cancels out of the XOR that picks
  a bucket (`(p ^ min) ^ (base ^ min) == p ^ base`), so signed types run the same code. This lets
  `RadixHeap<int, long>` drop into Dijkstra code that already uses `long` distances.
- **The monotone rule is enforced, not assumed.** `Enqueue`, `UpdatePriority`,
  `TryDecreasePriority`, `EnqueueRange`, `EnqueueDequeue` and `DequeueEnqueue` throw
  `ArgumentOutOfRangeException` (with the priority as `ActualValue`) rather than silently
  misordering. The bound is the last priority *dequeued*, not the current minimum: `Peek` finds
  the minimum without moving the buckets' base, so enqueueing below the peeked minimum (but at or
  above the last dequeued priority) is still allowed. `Remove` doesn't change the bound; `Clear`
  resets it.
- **Ties are first in, first out.** Each bucket keeps its entries in insertion order: entries that
  leave a bucket leave a dead slot behind instead of being swapped, new entries go at the end,
  and bucket 0 (the current minimum) is consumed from the front. Dead slots are dropped when a
  bucket is spread out, or by compaction once they make up half its array, so this stays O(1)
  amortized. An entry whose priority changes counts as newly enqueued for tie-breaking.
- **Buckets are arrays, not linked lists.** Finding a bucket's minimum and spreading it over the
  lower buckets read memory in order. An earlier version threaded entries through one slot array
  as linked lists: it beat the BCL heap on small graphs but lost to it at a million vertices,
  because every step was a cache miss. The array layout beats the BCL heap on Dijkstra at every graph size
  measured. Each handle names a slot that records its entry's bucket and position. Free slots are reused, and
  generations come from one per-queue counter, so a stale handle never matches a later entry.
- **Memory.** `Capacity` counts handle slots (12 bytes each). Bucket arrays grow on demand and
  keep their size between uses, so after a burst the buckets can hold more memory than the queue
  needs. `TrimExcess` shrinks the slot table (down to the last occupied slot, because handles pin
  slots) and every bucket.

### Benchmarks

`int` elements, `long` priorities, against the BCL `PriorityQueue<int, long>` (the baseline), in the shared
workloads described under `IndexedPriorityQueue`. In Dijkstra the radix heap runs both with decrease-key (a handle
per vertex) and, like the BCL queue, with lazy deletion. Totals.

**Dijkstra from vertex 0** (each vertex has an edge to the next and 7 random out-edges, integer weights in
[0, MaxWeight])

| Vertices | MaxWeight | PriorityQueue, lazy | RadixHeap | RadixHeap, lazy | KeyedRadixHeap | IndexedPriorityQueue |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10,000 | 100 | 1.32 ms | **0.93 ms** | 1.07 ms | 1.25 ms | 1.30 ms |
| 10,000 | 1,000,000 | 1.44 ms | **1.19 ms** | 1.53 ms | 1.50 ms | 1.24 ms |
| 1,000,000 | 100 | 577 ms / 72 MB | 425 ms / 107 MB | **322 ms** / 160 MB | 730 ms | 772 ms |
| 1,000,000 | 1,000,000 | 658 ms | 549 ms | **461 ms** / 153 MB | 697 ms | 811 ms |

**Other workloads**

| Workload | Size | PriorityQueue | RadixHeap | KeyedRadixHeap |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N random priorities, dequeue all | 1,000 | **11.6 µs** | 33.4 µs | 50.1 µs |
| Enqueue N random priorities, dequeue all | 100,000 | 8.5 ms / 4.0 MB | **6.4 ms** / 11.0 MB | 10.7 ms / 19.1 MB |
| 1,000 timer reschedules and fires | 1,000 timers | 57 µs (lazy deletion) | **53 µs** | 77 µs |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** (lazy deletion) | 2.39 ms | 3.54 ms |

**Use it when** priorities are integers that never go below the last one dequeued (Dijkstra, event simulation)
and the queue is large: on a million-vertex graph it is 1.4–1.8× faster than `PriorityQueue` with lazy deletion,
best of all with small weights, because the priorities then share most of their high bits and entries move
between few buckets. At 10,000 vertices decrease-key is the faster way to use it; at a million, lazy
deletion is, because an extra enqueue is O(1) here.

**Don't use it when**

- the queue is small: at 1,000 entries plain enqueue and dequeue are 3× slower than the BCL heap;
- memory is tight: lazy deletion with it allocated 2.1–2.2× what the BCL queue did;
- you need lookup by element: `KeyedRadixHeap` gives up the advantage (slower than the BCL queue on the large
  Dijkstra runs). Keep handles in an array and use `RadixHeap` instead;
- entries are rescheduled at random in a large queue: in the timer workload at 100,000 timers it was 1.9× slower
  than the BCL queue with lazy deletion.

`--filter "*UpdatablePriorityQueue*"`

---

## `RadixTree<TValue>`

A dictionary of string keys stored as a radix tree: a trie in which chains of single-child nodes are merged into
one edge labelled with a string. It does everything `Dictionary<string, TValue>` does, keeps the keys in ordinal
order, and answers questions about prefixes that a hash table can only answer by scanning every key.

Typical uses: autocomplete and type-ahead (`EnumeratePrefix`), "how many keys start with…" (`CountPrefix`), URL and
command routing (`TryGetLongestPrefix`), tokenizers that need every vocabulary entry the input starts with
(`EnumeratePrefixesOf`), spelling suggestions (`FindWithinEditDistance`), and dropping a whole namespace of keys at
once (`RemovePrefix`).

### Example

A small web shop that routes URLs by the longest registered prefix, autocompletes product names and suggests
spellings. `FindWithinEditDistance` returns the closest matches first.

```csharp
var routes = new RadixTree<string>
{
    ["/"] = "Home page",
    ["/products/"] = "Product page",
    ["/products/featured/"] = "Featured products",
    ["/account/"] = "Account page",
    ["/account/orders/"] = "Order history",
};

foreach (string path in (string[])["/products/featured/summer", "/products/1042", "/account/orders/7",
                                   "/account/settings", "/blog/news"])
{
    routes.TryGetLongestPrefix(path, out string? route, out string? handler);   // O(path length)
    output.WriteLine($"{path,-26} -> {route,-20} {handler}");
}

var products = new RadixTree<int>   // product name -> stock level
{
    ["laptop"] = 12, ["laptop bag"] = 30, ["laptop stand"] = 8, ["lamp"] = 15, ["clamp"] = 7,
    ["desk"] = 4, ["desk lamp"] = 9, ["monitor"] = 6, ["monitor arm"] = 11,
};
// …
foreach (string typo in (string[])["labtop", "lamb", "moniter"])
{
    var suggestions = products.FindWithinEditDistance(typo, maxDistance: 2)   // closest first
                              .Select(m => $"{m.Key} (distance {m.Distance})");
    output.WriteLine($"Did you mean, for '{typo}': {string.Join(", ", suggestions)}");
}
```

Full example: [`RadixTreeExample.cs`](samples/Lacuna.Collections.Samples/Examples/RadixTreeExample.cs). Run it with `dotnet run --project samples/Lacuna.Collections.Samples -- RadixTree`.

### API and complexity

```csharp
var routes = new RadixTree<string>
{
    ["/"] = "home",
    ["/api"] = "api root",
    ["/api/users"] = "users",
    ["/api/users/me"] = "current user",
    ["/api/orders"] = "orders",
};

int apiRoutes = routes.CountPrefix("/api");                        // 4, in O(prefix length)
foreach (var (path, name) in routes.EnumeratePrefix("/api/u")) { }  // /api/users, /api/users/me

routes.TryGetLongestPrefix("/api/users/42/orders", out string? route, out string? handler);
                                                                    // "/api/users", "users"

var words = new RadixTree<int> { ["apple"] = 1, ["apply"] = 2, ["ample"] = 3, ["maple"] = 4 };
var suggestions = words.FindWithinEditDistance("aple", 1);          // ample, apple, maple (distance 1 each)

routes.RemovePrefix("/api/");                                       // removes 3 keys in O(prefix length)
```

m is the length of a key, p of a prefix, t of a text, k the number of results.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<KeyValuePair<string, TValue>>)` | O(1), O(total key length) | The collection constructor throws on a duplicate key |
| `Add`, `TryAdd`, `this[key]` (get and set) | O(m) | `Dictionary` semantics: `Add` throws on a duplicate, the getter throws `KeyNotFoundException` |
| `TryGetValue`, `ContainsKey`, `Remove`, `Remove(key, out value)` | O(m) | All but `Remove(key, out value)` also take a `ReadOnlySpan<char>`, so no string needs to be allocated |
| `TryGetValue(span, out actualKey, out value)` | O(m) | Returns the stored key instance, for interning |
| `Count`, `Clear()` | O(1) | |
| `CountPrefix`, `ContainsPrefix` | O(p) | Every node stores how many keys are below it |
| `EnumeratePrefix` | O(p) + O(1) amortized per result | In ordinal order |
| `RemovePrefix` | O(p) | Detaches the matching subtree without visiting it |
| `TryGetLongestPrefix` | O(min(t, longest key)) | Returns the stored key, so `key.Length` is the match length |
| `EnumeratePrefixesOf(text)` | O(min(t, longest key)) total | Every key the text starts with, shortest first (a `ref struct` enumerator) |
| `FindWithinEditDistance(word, d)` | Visits only branches still within d | Levenshtein distance. Returns a `List<EditDistanceMatch>` (`Key`, `Value`, `Distance`), closest first, ties in ordinal order |
| `GetEnumerator()`, `Keys`, `Values` | O(1) amortized per step | Ordinal order (`string.CompareOrdinal`) |

### .NET conventions followed

- Implements `IDictionary<string, TValue>` and `IReadOnlyDictionary<string, TValue>`, with `Dictionary`'s exception
  types and messages, `TryAdd`, `Remove(key, out value)`, and live `Keys` and `Values` collections.
- The `ReadOnlySpan<char>` overloads play the role of `Dictionary`'s `AlternateLookup`.
- Versioned struct enumerators (overwriting a value does not invalidate them, as with `Dictionary`), nullable
  annotations, XML docs on every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

### Design choices

- **Labels are slices of the keys, not copies.** An edge label is a slice (string, start, length) of a stored key, and
  a node that holds a value keeps the caller's key string. Adding a key allocates its node, a second node if a label
  has to be split, and the parent's child arrays when it gains its first child or outgrows them; never a string.
  Enumeration, `TryGetLongestPrefix` and `FindWithinEditDistance` return the stored strings and allocate no string
  per result.
- **Merging is free.** Each label's source string spells the whole path from the root, so a label's start is also the
  node's depth. When a removal leaves a node with no value and one child, the two merge by widening the child's slice
  backwards. Like splitting, merging never builds a string.
- **Subtree counts.** Each node records how many keys are at or below it. That makes `CountPrefix` O(p) however many
  keys match, and lets `RemovePrefix` detach a whole subtree and fix up the counts on the path above it.
- **Children in two parallel sorted arrays.** First characters are kept in a `char[]` beside the `Node[]`, so choosing
  the next edge is one vectorized `IndexOf` over a few characters, and sorted order makes enumeration ordinal.
- **Edit-distance search shares work across prefixes.** One dynamic-programming row is computed per character on the
  path, so keys that share a prefix share those rows. A branch is abandoned as soon as its whole row exceeds the
  limit. Rows and the traversal stack come from `ArrayPool`, and the walk is iterative, so very long keys cannot
  overflow the call stack.
- **Ordinal only.** A trie compares character by character, so culture-aware or case-insensitive comparison would need
  folded keys. That is left out of this version.

### Benchmarks

N distinct words built from 20 syllables (2 to 6 per word), so that they share prefixes like a real vocabulary.
Compared with `Dictionary<string, int>` (the baseline for lookups and building), a sorted `string[]` searched by
hand (the baseline for prefix queries), a `SortedSet<string>` view and `SortedDictionary<string, int>`. All
comparisons are ordinal. Per query unless marked total.

| Operation | N | RadixTree | Alternatives |
| --- | ---: | ---: | --- |
| Count keys with a 4-character prefix | 1,000 | **16 ns** | 41 ns (sorted array, two binary searches); 125 ns (`SortedSet` view) |
| Count keys with a 4-character prefix | 100,000 | **17 ns** | 131 ns (sorted array); 2,770 ns (`SortedSet` view) |
| Keys within edit distance 1 of a typo | 1,000 | **3.3 µs** | 12.4 µs (Levenshtein against every key, with a length filter) |
| Keys within edit distance 1 of a typo | 100,000 | **9.8 µs** | 1,940 µs (same brute force) |
| Keys within edit distance 2 of a typo | 100,000 | **114 µs** | 4,230 µs (same brute force) |
| Longest key a text starts with | 1,000 | **28 ns** | 36 ns (`Dictionary` span lookup of each prefix, longest first) |
| Longest key a text starts with | 100,000 | 105 ns | **63 ns** (same) |
| First 10 keys with a prefix | 100,000 | 274 ns | **88 ns** (sorted array, binary search then scan); 270 ns (`SortedSet` view) |
| `TryGetValue`, half misses | 1,000 | 35 ns | **4.5 ns** (`Dictionary`); 70 ns (`SortedDictionary`) |
| `TryGetValue`, half misses | 100,000 | 119 ns | **7.5 ns** (`Dictionary`); 313 ns (`SortedDictionary`) |
| Add N words (total) | 100,000 | 27.3 ms / 13.5 MB | **3.9 ms / 8.1 MB** (`Dictionary`); 32.3 ms / 5.3 MB (`SortedDictionary`) |

**Use it when** you need prefix counts, prefix enumeration or removal, or approximate matches on a set of keys that
changes. Counting is constant time however many keys match: at 100,000 keys it is 8× faster than binary searching
a sorted array and 160× faster than a `SortedSet` view. Edit-distance search is 4–200× faster than checking every
key, and the gap grows with N.

**Don't use it when**

- you only look keys up exactly: `Dictionary` is 8–16× faster and builds 7× faster in less memory. The tree is still
  2–2.6× faster than `SortedDictionary` at lookups;
- the keys never change and you read runs of them: a sorted array returns "the first 10 keys with a prefix" 3×
  faster, because scanning adjacent strings beats walking nodes;
- the keys are short and you need only the longest prefix match of a text: probing a `Dictionary` at each length
  won at 100,000 keys.

`--filter "*RadixTree*"`

---

## Licence

Lacuna.Collections is released under the [MIT licence](LICENSE).
