# `IndexableSortedDictionary<TKey, TValue>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`IndexableSortedDictionary<TKey, TValue>`](../indexable-sorted-dictionary.md).

## How it works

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

## Design choices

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

## .NET conventions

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

## Benchmark notes

The structure's page has a [short comparison with .NET](../indexable-sorted-dictionary.md#performance). These are the full results.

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
