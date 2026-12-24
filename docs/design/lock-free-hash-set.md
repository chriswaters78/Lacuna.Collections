# `LockFreeHashSet<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`LockFreeHashSet<T>`](../lock-free-hash-set.md).

## How it works

An open-addressing hash table after Cliff Click's: an array of slots searched in order from an item's hash. A slot is
claimed once by compare-and-swap and its item never changes, so removing an item only changes its entry's state. When
the table fills up, the threads that write copy it into a new one between them, a piece at a time.
[`LockFreeDictionary`](lock-free-dictionary.md) uses the same table.

[Why the hash table is right](proofs/hash-table.md) and [why its counter is](proofs/striped-counter.md) give the full
arguments, with the models that check them.

## Guarantees

- **Linearizable item operations.** `Add`, `Remove`, `Contains` and `TryGetValue` each take effect at one instant
  between call and return, and their `false` answers are as exact as their `true` ones. The linearizability tests
  check this per key on thousands of recorded histories, including histories that run through a resize and a
  `Clear`.
- **No locks and no waiting, including during a resize.** A thread retries only because another thread's
  compare-and-swap succeeded. Growing copies the table in chunks shared by the writers, and an item's entry is shared by
  the old and new tables, so a thread that finds an item mid-copy uses it at once. Any writer can finish a stalled
  chunk, so a thread suspended mid-copy delays nobody. A test reads the IL and fails if the set, or anything in the
  library it calls, takes a lock. Unlike [`LockFreeBoundedQueue<T>`](lock-free-bounded-queue.md), nothing here waits for
  an operation in flight.
- **Two threads adding one item claim one slot.** A slot's item is fixed once claimed, a removal only marks it, and
  adding it again reuses the slot, so racing adds of one item always meet at one slot. The stress tests check that
  no table ever holds an item twice, through resizes.
- **`Count` is exact once writes stop,** and polling it never stops the writers. It adds up a striped counter, cell by
  cell, so while others write it can be off by about the number of writes made while it is read, and by more if they
  race for the same item. It is never more than the table's slots (two tables' while one is copied into the next), and 0
  only if the set was empty at an instant during the call.
- **`IsEmpty` is never true while some item is present throughout the call.**
- **`Clear` loses nothing halfway.** It copies the table into an empty one, dropping every entry: an `Add` racing
  with it is either cleared or kept, never half-applied.
- **Enumeration never throws** and returns each item at most once; an item present throughout is returned.
- **Copying is safe while other threads write**, except by spreading. `ToArray()`, `ToList()`, `OrderBy` and `new
  List<T>(set)` all enumerate the set once. From an `ICollection<T>` they would read `Count` and then call `CopyTo`, and
  a write in between makes that throw or leaves default values in the copy, as it can with `ConcurrentDictionary`; so
  the set doesn't implement `ICollection<T>`. Spreading it into an array or a list, as in `[.. set]`, is still unsafe,
  because the compiler sizes the result from `Count`: write `[.. set.ToArray()]`. LINQ's `Count()` method enumerates;
  the `Count` property doesn't.

### Each member

The operations on one item are expected O(1). "Copies" means that while the table is growing, a write also copies one
chunk of up to 1,024 slots into the new table. Copying moves the items' entries, so it allocates nothing.

| Member | Linearizable | Progress | Allocates |
| --- | --- | --- | --- |
| `Add(item)` | Yes | Lock-free | A 32-byte entry when the item has no slot; nothing when re-adding a removed item. Copies |
| `Remove(item)` | Yes | Lock-free | Nothing. Copies |
| `Contains(item)`, `TryGetValue(item, out actual)` | Yes | Lock-free | Nothing; never writes shared memory, even during a resize |
| `Count`, `IsEmpty` | No: exact when no write is in flight. `IsEmpty` is true only if it was empty at an instant during the call | Wait-free | Nothing |
| `Clear()` | Each item at an instant during the call | Lock-free | An empty table of the starting size. O(capacity) |
| Enumeration, `ToArray()`, `CopyTo` | Weakly consistent | Lock-free | Enumeration nothing (a struct enumerator); the others their array |
| `Overlaps`, `IsSupersetOf` | Each lookup | Lock-free | Nothing |
| `IsSubsetOf`, `IsProperSubsetOf`, `IsProperSupersetOf`, `SetEquals` | Against a weakly consistent copy | Lock-free | A `HashSet<T>` copy |
| `GetAlternateLookup<TAlternate>()` | As the set's members | Lock-free | The comparer's `Create`, only for a new item |
| `Comparer` | | Wait-free | Nothing |

## Design choices

- **Cliff Click's table.** Open addressing with linear probing over a power-of-two array. Each slot points to an
  entry holding the hash, the item and a state; the slot is claimed once by compare-and-swap and never changes, and
  removal swaps the state, so the probe sequences never break and nothing needs a lock.
- **Mixed hashes.** The hash code is multiplied by 2⁶⁴/φ and the top bits pick the slot, so `int` keys in sequence,
  or with equal low bits, don't cluster (`int.GetHashCode()` is the identity). Tested with 200,000 sequential keys:
  the mean distance from home is under one slot. The price is that sequential keys lose the locality they have in
  `HashSet<T>` and `ConcurrentDictionary`, where key *n* lands in bucket *n*.
- **Resize by load or by probe length.** When claimed slots (live and removed) reach half the table, or an insert
  probes 16 + length/8 slots without finding room, a new table is installed. It is twice the size if a quarter
  of the table is live, or if half of the slots just probed are, and the same size otherwise, which clears out the
  removed entries. It never shrinks on its own; `Clear` returns to the starting size. If several threads keep replacing
  a few thousand items or fewer, a larger starting capacity means fewer copies.
- **An open enumerator keeps the table it started on in memory,** but no later ones.
- **Cooperative, incremental copying that moves entries.** Writers claim 1,024-slot chunks by fetch-and-add and
  copy them; the root moves to the new table once every chunk is done. An entry's state carries a generation:
  copying a live entry raises it to the new table's by compare-and-swap and puts the same entry in the new table,
  and a removed entry is marked moved instead. Generations only rise, so any number of threads can copy a slot
  without confusing an old state with a new one. Since the entry is shared, its state is always the item's current
  state: readers never wait for the copier, never help, and never write. An earlier version froze each entry and
  copied it into a new one, which allocated as much again as the items while growing and made growth 30–45%
  slower.
- **No fingerprint array.** A variant that kept each slot's hash beside it, so a lookup could skip other items
  without reading their entries, made misses in a million-item set about 16% faster but everything else slower, and
  used 8–20 more bytes per item, so it was dropped.
- **`Count` from a striped counter** (decision D3), one padded cell per processor, so writers on different cores
  never share a cache line for it.
- **Re-adding keeps the first instance.** Because a slot's item never changes, re-adding an item that was removed
  keeps the instance the slot already holds until the table is next copied, so `TryGetValue` can return an equal,
  earlier instance where `HashSet<T>` would return the newer one.

## .NET conventions

- `HashSet<T>`'s shapes: `bool Add`, `TryGetValue(equalValue, out actualValue)`, `Comparer`, constructors taking a
  capacity, a comparer and a collection, `null` as an ordinary item, and `GetAlternateLookup`/`TryGetAlternateLookup`
  (the default `string` comparer accepts `ReadOnlySpan<char>`, as `HashSet<string>`'s does).
- `IReadOnlySet<T>`, not `ISet<T>` or `ICollection<T>`. `ISet<T>`'s `UnionWith`, `ExceptWith` and the rest would be
  many operations pretending to be one, and `ICollection<T>` would make copying the set unsafe (see
  [Guarantees](#guarantees)).
- XML docs on every member stating its linearizability, progress guarantee and allocations. Nullable annotations,
  a `DebuggerDisplay` and a debugger type proxy that lists the items.

## Benchmark notes

The structure's page has a [short comparison with .NET](../lock-free-hash-set.md#performance), measured on the finished
code on 2026-12-24. The fuller results below were taken as each type was built, up to 2026-12-22, before the fixes
listed in [After the review](lock-free-collections.md#after-the-review). Those fixes made writes 0–4% slower. They also
stopped small tables from growing by accident, so they are copied more often: 8 threads replacing 1,000 keys do about 11
million a second, where a table that had doubled did 19 to 22.

`int` items. Multi-threaded figures come from the throughput runner (`-- throughput`): the median of five 1-second
runs, in operations per µs, on a set prefilled with 2¹⁹ of 2²⁰ possible keys picked at random. The machine has 6
performance, 8 efficiency and 2 low-power cores, so past 6 threads some run on slower cores, and 32 and 64 threads
oversubscribe it. Run-to-run noise here is larger than in the single-thread tables: `ConcurrentDictionary`'s own
figures moved by up to 30% between sessions.

| Workload | Threads | LockFreeHashSet | `ConcurrentDictionary<int, byte>` | `lock` + `HashSet<int>` | Against `ConcurrentDictionary` |
| --- | ---: | ---: | ---: | ---: | ---: |
| 90% `Contains`, 9% `Add`, 1% `Remove` | 1 | 26.8 | 29.6 | **46.9** | 0.91× |
| | 2 | 50.3 | **55.0** | 25.8 | 0.91× |
| | 4 | 96.9 | **98.3** | 15.5 | 0.99× |
| | 8 | **195** | 174 | 13.3 | 1.1× |
| | 16 | **327** | 227 | 12.2 | 1.4× |
| | 64 | **327** | 220 | 10.9 | 1.5× |
| 50% `Contains`, 25% `Add`, 25% `Remove` | 1 | 17.4 | 14.0 | **36.0** | 1.2× |
| | 4 | **62.9** | 27.4 | 13.8 | 2.3× |
| | 8 | **115** | 32.5 | 10.7 | 3.5× |
| | 16 | **196** | 34.1 | 10.1 | 5.7× |
| | 64 | **194** | 32.0 | 9.75 | 6.1× |
| The same, plus one thread polling `Count` | 4 | **42.0** | 4.08 | 9.85 | 10× |
| | 8 | **94.6** | 6.72 | 8.53 | 14× |
| | 16 | **163** | 12.7 | 8.93 | 13× |
| Growth from empty: sequential new keys, a fresh set every 2²⁰ | 1 | 5.00 | 5.84 | **40.9** | 0.86× |
| | 2 | 6.25 | 5.45 | **26.7** | 1.1× |
| | 8 | 8.03 | 5.46 | **15.4** | 1.5× |
| | 16 | 7.60 | 6.15 | **14.8** | 1.2× |
| | 64 | 5.86 | 5.61 | **13.9** | 1.0× |

In the mixes the set allocates 0.1–2.6 bytes per operation (an entry for each new item, and the tables), against
0.6–5.8 for `ConcurrentDictionary`. Growing costs 64–105 bytes per item added, against 112–177.

Latency of one `Add` while sets grow from empty (p99 / p99.9, µs; one call per batch of 64 timed):

| Threads | LockFreeHashSet | `ConcurrentDictionary<int, byte>` | `lock` + `HashSet<int>` |
| ---: | ---: | ---: | ---: |
| 1 | 0.4 / 26 | 0.1 / 4.7 | 0.1 / 0.4 |
| 4 | 0.4 / **31** | 0.4 / 691 | 5.3 / 40 |
| 16 | 3.8 / **94** | 8.0 / 14,746 | 6.3 / 768 |
| 64 | 40 / 12,288 | 8,602 / 22,938 | 1,178 / 2,765 |

On one thread a set grows with no one to share the copying, so a write now and then copies a chunk of 1,024 slots:
that is the 26 µs. With several threads, `ConcurrentDictionary`'s resize takes every lock and stops every writer,
while this set's writers share the copy, so its slowest calls are 20–160× shorter at 4 and 16 threads. At 64
threads on 16 processors, preemption dominates every column.

On one thread (BenchmarkDotNet, random keys, run on the performance cores), per operation:

| Operation | 1,000 items | 1,000,000 items |
| --- | ---: | ---: |
| `Contains`, present: LockFreeHashSet | 1.81 ns | 7.49 ns |
| `ConcurrentDictionary.ContainsKey` (baseline) | **1.19 ns** | 7.73 ns |
| `HashSet.Contains` | 1.71 ns | **5.78 ns** |
| `Contains`, absent: LockFreeHashSet | 2.07 ns | 6.86 ns |
| `ConcurrentDictionary.ContainsKey` | **1.03 ns** | 5.21 ns |
| `HashSet.Contains` | 1.52 ns | **4.68 ns** |
| `Remove` then `Add`: LockFreeHashSet | 25.2 ns | 32.2 ns |
| `ConcurrentDictionary` `TryRemove` then `TryAdd` (40 B) | 37.2 ns | 45.7 ns |
| `HashSet` | **5.13 ns** | **11.5 ns** |
| Add 1,000 / 1,000,000 items to an empty set: LockFreeHashSet | 46.9 µs / 65 KB | 222 ms / 63 MB |
| `ConcurrentDictionary.TryAdd` | 57.1 µs / 201 KB | 332 ms / 99 MB |
| `HashSet.Add` | **4.96 µs / 57 KB** | **24.1 ms / 41 MB** |

Memory per item once built (`-- memory`: live heap after a full compacting collection, keys not counted):

| Items | LockFreeHashSet | `ConcurrentDictionary<T, byte>` | `HashSet<T>` |
| ---: | ---: | ---: | ---: |
| 1,000 | 48.7 B | 109 B | **31.0 B** |
| 100,000 | 53.0 B | 52.9 B | **25.0 B** |
| 600,000 | 60.0 B | 58.7 B | **17.9 B** |
| 1,000,000 | 48.8 B | 51.2 B | **22.3 B** |

The same for `int` and `string` items: each item has a 32-byte entry, and the table holds 2 to 4 slots of 8 bytes
per item, or up to 8 once items have come and gone. Removed items stay in memory, with anything they refer to, until
the table is next copied, so a set that shrinks from a peak and goes idle keeps them until `Clear`.

**Use it when** several threads write to one set: with a quarter of the calls adding and a quarter removing, it
does 2.3–6× the work of `ConcurrentDictionary<T, byte>` from 4 threads up, and polling `Count` alongside costs it
little where it stalls `ConcurrentDictionary`, whose `Count` takes every lock. Growing from empty, it keeps up with
`ConcurrentDictionary` on one thread and passes it from two, with its slowest adds 20–160× shorter. No call waits
for another, so a thread preempted mid-call holds up nobody.

**Don't use it when**

- one thread does the work, or the set is mostly read by a few threads: `ConcurrentDictionary` reads up to twice
  as fast on one thread and `HashSet<T>` faster still. The set pulls ahead on reads only from about 8 threads;
- the set is built once by one thread and then only read: a `HashSet<T>` (or a `FrozenSet<T>` made from it)
  builds about 9× faster;
- you need a snapshot: enumeration is weakly consistent, as `ConcurrentDictionary`'s is;
- you need `UnionWith` and the like as one step: no concurrent set can give that without a lock.

`--filter "*LockFreeHashSet*"` for the single-thread classes, `-- throughput --filter "Hash set"` for the mixes
(add `--latency` for the latency table), and `-- memory` for memory per item.
