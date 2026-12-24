# `LockFreeDictionary<TKey, TValue>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`LockFreeDictionary<TKey, TValue>`](../lock-free-dictionary.md).

## How it works

The same table as [`LockFreeHashSet<T>`](lock-free-hash-set.md), with each key's value kept in its entry's state.
`ConcurrentDictionary` reads without locking, but takes one of its locks for every write, and all of them to grow or to
read `Count`. Here every operation on one key is a compare-and-swap, and `Count` reads a striped counter.

[Why the hash table is right](proofs/hash-table.md) and [why its counter is](proofs/striped-counter.md) give the full
arguments, with the models that check them.

## Guarantees

- **Linearizable key operations,** including `TryUpdate`'s comparison, `TryRemove(pair)`'s and `AddOrUpdate`'s
  replacement. The linearizability tests check every operation per key on thousands of recorded histories that
  run through resizes and `Clear`, for packed and for boxed values.
- **No lost updates.** `AddOrUpdate` runs the update factory outside the table, then replaces the value only if the
  key still holds the state the factory saw; otherwise it runs the factory again. A stress test counts with it on
  many threads, through resizes and removals, and checks the totals.
- **Factories may run more than once,** and the value of a factory that loses a race is dropped, exactly as with
  `ConcurrentDictionary`. Keep them free of side effects, or store `Lazy<T>` values.
- **No locks and no waiting,** including during a resize: as for
  [`LockFreeHashSet<T>`](lock-free-hash-set.md#guarantees). A test reads the IL and fails if the dictionary, or anything
  in the library it calls, takes a lock.
- **`Count` is exact once writes stop,** and polling it never stops the writers. It is never more than the table's slots
  (two tables' while one is copied into the next), and `IsEmpty` is never true while some key is present throughout the
  call.
- **`Clear` loses nothing halfway.** **Enumeration never throws** and returns each key at most once, with a value it
  held during the enumeration.
- **Copy it with `ToArray()`, `ToList()`, `Keys` or `Values` while other threads write.** `new List<T>(dictionary)`,
  `OrderBy` and `[one, .. dictionary]` read the count first and copy second, so they can throw or leave empty pairs.
  Write `dictionary.ToArray().OrderBy(...)`.

### Each member

The operations on one key are expected O(1). "Allocates" assumes packed values: with others, every write that sets a
value also allocates a state object of 24 bytes or more. "Copies" means that while the table is growing, a write also
copies one chunk of up to 1,024 slots into the new table.

| Member | Linearizable | Progress | Allocates |
| --- | --- | --- | --- |
| `TryAdd`, indexer set | Yes | Lock-free | A 32-byte entry when the key has no slot; nothing when re-adding a removed key. Copies |
| `TryUpdate(key, new, comparison)` | Yes: compare and replace at one instant | Lock-free | Nothing |
| `TryRemove(key, out value)`, `TryRemove(pair)` | Yes | Lock-free | Nothing. Copies |
| `TryGetValue`, `ContainsKey`, indexer get | Yes | Lock-free | Nothing; never writes shared memory, even during a resize |
| `GetOrAdd(key, value or factory)` | Yes | Lock-free | As `TryAdd` when it adds |
| `AddOrUpdate(key, add, update)` | Yes: the update replaces exactly the value it was given | Lock-free | As `TryAdd` when it adds |
| `Count`, `IsEmpty` | No: exact when no write is in flight. `IsEmpty` is true only if it was empty at an instant during the call | Wait-free | Nothing |
| `Clear()` | Each key at an instant during the call | Lock-free | An empty table of the starting size. O(capacity) |
| Enumeration, `ToArray()`, `ToList()`, `Keys`, `Values` | Weakly consistent | Lock-free | Enumeration nothing (a struct enumerator); the others their copy |
| `GetAlternateLookup<TAlternate>()` | As the dictionary's members | Lock-free | The comparer's `Create`, only for a new key |

## Design choices

- **The set's engine,** with the state widened to hold a value: Cliff Click's open-addressing table, claimed slots
  that never change, mixed hashes, cooperative incremental resizing that moves entries by raising a generation
  (see [`LockFreeHashSet<T>`'s design](lock-free-hash-set.md#design-choices)).
- **Value, presence and generation change together.** A copier deciding between "removed, so mark it moved" and
  "live, so carry it to the next table" must see all three at once, or a write landing in between can strand a
  key in a table nothing reads any more. So they form one state, swapped by one compare-and-swap.
- **Packed or boxed, chosen by the JIT.** When `TValue` holds no references and is at most 4 bytes, the state is a
  `long`: presence, a 30-bit generation and the value's bits. Otherwise it is an immutable object. The choice is a
  constant for each `TValue`, so each instantiation compiles only one path. The first version boxed every value;
  each write then put a new object into an old entry, and at 8 threads the collector paused for about half the
  run, making the dictionary 3–14× slower than `ConcurrentDictionary`. Packing made `int` writes allocation-free
  and 20–50% faster than `ConcurrentDictionary`'s on one thread.
- **8-byte values can't be packed:** .NET has no 128-bit compare-and-swap, and the generation needs the spare bits.
  Writing the value in place, as `ConcurrentDictionary` does, would need a lock or a freeze that allocates when
  copying.

## .NET conventions

- `ConcurrentDictionary<TKey, TValue>`'s public surface: its constructors (a `concurrencyLevel` is accepted and
  ignored), `TryAdd`, `TryUpdate`, both `TryRemove`s, the three `GetOrAdd` and three `AddOrUpdate` overloads
  (including the `TArg` ones, which accept `ref struct` arguments), `Keys`, `Values`, `ToArray`, `IsEmpty`,
  `Comparer` and `GetAlternateLookup`/`TryGetAlternateLookup`. A test compares the two types' members by reflection.
- `IDictionary<TKey, TValue>` and `IReadOnlyDictionary<TKey, TValue>`, with `ICollection<KeyValuePair>` members
  implemented explicitly as `ConcurrentDictionary` does. `null` keys are rejected; the default `string` comparer
  accepts `ReadOnlySpan<char>`.
- XML docs on every member stating its linearizability, progress guarantee and allocations. Nullable annotations,
  a `DebuggerDisplay` and a debugger type proxy that lists the pairs.

## Benchmark notes

The structure's page has a [short comparison with .NET](../lock-free-dictionary.md#performance), measured on the
finished code on 2026-12-24. The fuller results below were taken as each type was built, up to 2026-12-22, before the
fixes listed in [After the review](lock-free-collections.md#after-the-review). Those fixes made writes 0–4% slower, and
constant replacement of keys in a small table about half as fast ([the figures](lock-free-hash-set.md#benchmark-notes)).

`int` keys. Multi-threaded figures come from the throughput runner: the median of five 1-second runs, in operations
per µs, on a dictionary prefilled with 2¹⁹ of 2²⁰ possible keys picked at random; "set" is the indexer. The machine
and its caveats are as for [`LockFreeHashSet<T>`](lock-free-hash-set.md#benchmark-notes). The last column compares
`LockFreeDictionary<int, int>` (packed) with `ConcurrentDictionary<int, int>`. `LockFreeDictionary<int, long>`
shows the boxed representation.

| Workload | Threads | `LockFreeDictionary<int, int>` | `ConcurrentDictionary<int, int>` | `lock` + `Dictionary` | `LockFreeDictionary<int, long>` | Against `ConcurrentDictionary` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 90% `TryGetValue`, 9% set, 1% `TryRemove` | 1 | 25.1 | 28.0 | **37.7** | 10.5 | 0.90× |
| | 2 | 48.4 | **52.6** | 21.7 | 17.1 | 0.92× |
| | 4 | 94.0 | **98.3** | 13.7 | 24.4 | 0.96× |
| | 8 | 168 | **171** | 14.5 | 29.9 | 0.98× |
| | 16 | **279** | 213 | 11.0 | 35.5 | 1.3× |
| | 64 | **277** | 217 | 10.4 | 39.7 | 1.3× |
| 50% `TryGetValue`, 25% set, 25% `TryRemove` | 1 | 15.8 | 14.2 | **34.9** | 4.37 | 1.1× |
| | 4 | **56.1** | 27.4 | 14.2 | 7.23 | 2.0× |
| | 8 | **99.5** | 33.6 | 13.8 | 9.52 | 3.0× |
| | 16 | **168** | 35.3 | 14.2 | 11.1 | 4.8× |
| | 64 | **164** | 32.1 | 11.3 | 11.2 | 5.1× |
| The same, plus one thread polling `Count` | 4 | **38.8** | 3.46 | 10.6 | 7.15 | 11× |
| | 8 | **83.4** | 6.20 | 11.5 | 8.81 | 13× |
| | 16 | **145** | 12.6 | 12.8 | 10.7 | 12× |
| 50% `TryGetValue`, 50% `AddOrUpdate(+1)` | 1 | 13.9 | 14.2 | **29.3** | 3.12 | 0.98× |
| | 8 | 101 | **103** | 11.3 | 7.15 | 0.98× |
| | 16 | **165** | 162 | 10.6 | 8.58 | 1.0× |
| Growth from empty: `TryAdd` of sequential new keys | 1 | 5.71 | 5.93 | **40.2** | 2.38 | 0.96× |
| | 2 | 6.30 | 5.81 | **26.4** | 2.59 | 1.1× |
| | 8 | 10.3 | 6.12 | **15.5** | 3.15 | 1.7× |
| | 16 | 8.67 | 6.46 | **15.4** | 3.39 | 1.3× |
| | 64 | 6.56 | 6.50 | **15.5** | 2.69 | 1.0× |

In the mixes `LockFreeDictionary<int, int>` allocates 0.1–2.6 bytes per operation, against 0.4–5.2 for
`ConcurrentDictionary`; `LockFreeDictionary<int, long>` allocates 4.5–34. Growing costs 67–109 bytes per key
added, against 113–172.

Since these figures were taken, a remove of a boxed value shares one state object per generation instead of
allocating one. Measured against the build before, in alternating runs on 2026-12-22, `LockFreeDictionary<int,
long>` does 13–33% more work on the write-heavy mix and 30–80% more while a thread polls `Count`, and allocates a
quarter less there (13–21 bytes per operation, from 18–25). The read-heavy, counting and growth mixes, which rarely
remove, are unchanged. It is still 0.3–0.4× of `ConcurrentDictionary` on the write-heavy mix.

Latency of one `TryAdd` while dictionaries grow from empty (p99 / p99.9, µs; one call per batch of 64 timed):

| Threads | `LockFreeDictionary<int, int>` | `ConcurrentDictionary<int, int>` | `lock` + `Dictionary` | `LockFreeDictionary<int, long>` |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 0.3 / 19 | 0.1 / 3.9 | 0.1 / 0.1 | 0.5 / 57 |
| 4 | 0.4 / **33** | 0.3 / 358 | 5.2 / 46 | 0.8 / 67 |
| 16 | 4.3 / **73** | 6.7 / 13,926 | 6.0 / 768 | 4.7 / 109 |
| 64 | 45 / 45,875 | 5,530 / 19,661 | 1,280 / 2,867 | 89 / 49,152 |

As with the set, writers share the copying, so the slowest adds at 4 and 16 threads are 10–190× shorter than
`ConcurrentDictionary`'s, whose resize stops every writer. At 64 threads on 16 processors, preemption dominates.

On one thread (BenchmarkDotNet, random keys, run on the performance cores), per operation, `<int, int>`:

| Operation | 1,000 keys | 1,000,000 keys |
| --- | ---: | ---: |
| `TryGetValue`, present: LockFreeDictionary | 2.14 ns | 8.27 ns |
| `ConcurrentDictionary` (baseline) | **1.14 ns** | 7.53 ns |
| `Dictionary` | 1.63 ns | **6.04 ns** |
| `TryGetValue`, absent: LockFreeDictionary | 2.09 ns | 7.30 ns |
| `ConcurrentDictionary` | **1.03 ns** | 5.69 ns |
| `Dictionary` | 1.52 ns | **5.02 ns** |
| Set a present key: LockFreeDictionary | 8.44 ns | 14.1 ns |
| `ConcurrentDictionary` | 16.3 ns | 22.5 ns |
| `Dictionary` | **1.60 ns** | **5.41 ns** |
| `AddOrUpdate(+1)`: LockFreeDictionary | **10.5 ns** | **18.0 ns** |
| `ConcurrentDictionary` | 15.2 ns | 22.3 ns |
| `TryRemove` then `TryAdd`: LockFreeDictionary | 28.4 ns | 38.6 ns |
| `ConcurrentDictionary` (40 B) | 37.9 ns | 46.2 ns |
| `Dictionary` | **4.92 ns** | **13.3 ns** |
| Add 1,000 / 1,000,000 keys to an empty dictionary: LockFreeDictionary | 50.5 µs / 65 KB | 226 ms / 64 MB |
| `ConcurrentDictionary.TryAdd` | 58.0 µs / 201 KB | 341 ms / 102 MB |
| `Dictionary.TryAdd` | **5.36 µs / 71 KB** | **26.3 ms / 53 MB** |

Memory per key once built (`-- memory`), `<int, int>`: 48.7, 53.0, 60.0 and 48.8 bytes at 1,000, 100,000, 600,000
and 1,000,000 keys, against 110, 52.9, 58.7 and 51.2 for `ConcurrentDictionary` and 38.8, 31.3, 22.4 and 27.9 for
`Dictionary`. With packed values an entry is 32 bytes, as in the set; a boxed value adds its state object.

**Use it when** several threads write small values: with a quarter of the calls setting and a quarter removing, it
does 2–5× the work of `ConcurrentDictionary` from 4 threads up, polling `Count` costs it little where it stalls
`ConcurrentDictionary`, and growth is up to 1.7× faster with far shorter stalls. Writes never block, so a thread
preempted mid-call holds up nobody.

**Don't use it when**

- the values are larger than 4 bytes or hold references: every write then allocates, and it runs at a sixth to
  two fifths of `ConcurrentDictionary`'s speed on the lookup mixes, and far slower on `AddOrUpdate` counting;
- one thread does the work, or the dictionary is mostly read by up to 8 threads: `ConcurrentDictionary`'s reads are
  up to twice as fast on one thread at small sizes, and it stays 2–10% ahead on the read-heavy mix up to 8 threads;
- the work is mostly `AddOrUpdate` on a few hot keys: it ties with `ConcurrentDictionary`, since both serialize on
  the key;
- you need a snapshot: enumeration is weakly consistent, as `ConcurrentDictionary`'s is.

`--filter "*LockFreeDictionary*"` for the single-thread classes, `-- throughput --filter Dictionary` for the mixes
(add `--latency` for the latency table), and `-- memory` for memory per key.
