# `IndexableSkipList<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`IndexableSkipList<T>`](../indexable-skip-list.md).

## How it works

A skip list in which each forward link also records how many elements it skips (its *width*).
With the widths it's an order-statistic collection. It keeps elements sorted like
`SortedSet<T>`, and it can also answer "what is the 50,000th element?" and "how many elements are
below x?" in O(log n). `SortedSet<T>` needs O(n) for both. A sorted `List<T>` answers them in
O(1)/O(log n) but needs O(n) to insert or remove.

## Using it as a multiset

There's no separate type, because `IndexableSkipList<T>` already is one. It allows duplicates by
default, keeps equal elements in insertion order (as `std::multiset` does), and adds rank and
select on top. The [structure's page](../indexable-skip-list.md#coming-from-cs-stdmultiset) maps each `std::multiset` operation to its equivalent.

For equal elements that are interchangeable and heavily repeated, [`SortedBag<T>`](../sorted-bag.md) stores each
distinct value once with a count, so its size is the number of distinct values, and it still answers rank, select
and quantiles over every copy. `IndexableSkipList<T>` keeps every element you added as it is, which matters when the
comparer looks at only part of an element.

## Design choices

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

## .NET conventions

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

## Benchmark notes

The structure's page has a [short comparison with .NET](../indexable-skip-list.md#performance). These are the full results.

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
