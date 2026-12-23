# Disjoint sets: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`DisjointSet<T>`](../disjoint-set.md), [`BacktrackingDisjointSet<T>`](../backtracking-disjoint-set.md).

## `DisjointSet<T>`: how it works

A disjoint-set (union-find) structure: elements are divided into sets, each element starts in a
set of its own, `Union` merges two sets and `Find` returns a set's representative. Sets are merged
by size and every find compresses the path it walks, so each operation takes O(α(n)) amortized
time (Tarjan, 1975). α is the inverse Ackermann function, which is at most 4 for any n that fits
in memory, so in practice this is constant time.

## `DisjointSet<T>`: design choices

- **Union by size, not rank.** Either gives the α(n) bound with path compression. Sizes are needed
  for `SizeOf` anyway, so ranks would be an extra field per element for no gain.
- **Full path compression.** A find walks to the root, then walks the path again pointing every
  node at the root. It is iterative, so deep trees can't overflow the stack.
- **Three fields per node** (value, parent, size), against nine in `BacktrackingDisjointSet<T>`,
  which needs union stamps and shortcut links to support undo.
- **`Find` changes links**, so even read-only-looking calls are not safe to make from several
  threads at once. The debugger view and the test diagnostics walk the tree without compressing it.

## `DisjointSet<T>`: .NET conventions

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

## `DisjointSet<T>`: benchmark notes

The structure's page has a [short comparison with .NET](../disjoint-set.md#performance). These are the full results.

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

## `BacktrackingDisjointSet<T>`: how it works

A disjoint-set (union-find) structure whose unions can be undone, most recent first. Each element
starts in a set of its own; `Union` merges two sets, `Find` returns a set's representative, and
`Deunion` undoes the latest union. `Checkpoint` and `RollbackTo` undo back to a saved point, which
is what a backtracking search needs: try a merge, explore, and take it back. If you never undo,
[`DisjointSet<T>`](../disjoint-set.md) is faster and smaller.

This is the *set union with backtracking* problem of Mannila and Ukkonen, as analysed by Westbrook
and Tarjan in "Amortized Analysis of Algorithms for Set Union with Backtracking" (SIAM J. Comput.,
1989). Ordinary union-find can't undo, because path compression rewrites links that an undo would
need.

## Path modes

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

## `BacktrackingDisjointSet<T>`: design choices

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

## `BacktrackingDisjointSet<T>`: .NET conventions

- The same as [`DisjointSet<T>`'s](../disjoint-set.md): `HashSet<T>`-style constructors, `IReadOnlyCollection<T>`,
  the `Try` pattern, BCL argument validation, the debugger view and no thread safety. `pathMode` is an optional
  last parameter of the comparer, capacity and collection constructors, and the comparer is optional too, so name
  what you set: `new BacktrackingDisjointSet<string>(pathMode: DisjointSetPathMode.Halving)`.
- Enumerators are invalidated by `Add`, but not by unions or undos, which don't change the elements. After
  `Clear` an enumerator simply ends.

## `BacktrackingDisjointSet<T>`: benchmark notes

The structure's page has a [short comparison with .NET](../backtracking-disjoint-set.md#performance). These are the full results.

`long` keys; every time is a total that includes adding the N elements. The baseline is the same hand-written
union-find as for `DisjointSet<T>`, without path halving, logging each union so that it can be rolled back. Plain
union-find workloads, against `DisjointSet<T>` too, are on the [`DisjointSet<T>` page](../disjoint-set.md).

| Workload (total) | N | BacktrackingDisjointSet | Hand-written union-find with an undo log |
| --- | ---: | ---: | ---: |
| Search: N/2 `Union`, then rounds of checkpoint, 16 `Union` + 16 `Find`, roll back | 10,000 | 1.42 ms | **1.05 ms** |
| Search, as above | 1,000,000 | 669 ms / 173 MB | **388 ms / 120 MB** |
| N random `Union`, then N `Find` (no undo) | 1,000,000 | 543 ms / 205 MB | **286 ms / 104 MB** (path halving) |

**Path modes** (the class against itself; total time at N = 1,000,000)

| Workload | None | Compression | Splitting | Halving |
| --- | ---: | ---: | ---: | ---: |
| N random `Union`, then N `Find` | **552 ms** | 754 ms | 632 ms | 635 ms |
| Search rounds, as on the structure's page | **652 ms** | 862 ms | 713 ms | 700 ms |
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
