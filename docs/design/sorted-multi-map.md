# `SortedMultiMap<TKey, TValue>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`SortedMultiMap<TKey, TValue>`](../sorted-multi-map.md).

## How it works

A map sorted by key in which a key can have any number of values: the .NET counterpart of C++'s
`std::multimap`. The BCL doesn't have one. `SortedSet<T>` rejects duplicates, and faking them
with a comparer that never returns 0 breaks `Remove` and `Contains`. `SortedDictionary<TKey,
List<TValue>>` works, but you manage the lists yourself: create one on a key's first value,
remove it when it empties, and you get no range or rank queries over the pairs. `Lookup<TKey,
TElement>` is immutable and unordered.

Keys are ordered by an `IComparer<TKey>`. Each key's values keep the order they were added, so
the map enumerates pairs by key and then by insertion order. `Count` is the number of pairs and
`KeyCount` the number of distinct keys.

## Value lists

`ValueList` is a `readonly struct` that implements `IReadOnlyList<TValue>`. Its `foreach`
doesn't allocate, `AsSpan()` returns the key's values as a `ReadOnlySpan<TValue>` over the
map's own storage, and `ToArray()` copies them. A view stays valid until the map next changes. After that its
members throw `InvalidOperationException`, as an enumerator would.

## Design choices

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

## .NET conventions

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

## Benchmark notes

The structure's page has a [short comparison with .NET](../sorted-multi-map.md#performance). These are the full results.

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
