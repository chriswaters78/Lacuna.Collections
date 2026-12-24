# Plan: lock-free concurrent collections

Status: phases 0, 1, 1b and 2 done (see the [phase 0](#phase-0-result), [phase 1](#phase-1-result), [phase
1b](#phase-1b-result) and [phase 2](#phase-2-result) results): the shared pieces, the test and benchmark harness,
`LockFreeBoundedQueue<T>`, and the hash engine with `LockFreeHashSet<T>`, whose growth was then made allocation-free
and 40–80% faster (see the [growth follow-up](#phase-2-follow-up-growth)). The bounded queue stays Vyukov's ring.
SCQ was measured against it in phase 1b, lost by D6's test, and was removed. The `LockFree` name means "never takes
a lock" (see D1), and the queue documents its one wait. Coyote is deferred. The set is strictly lock-free and has no
fingerprint array. Phase 3 is done: `LockFreeDictionary<TKey, TValue>` passes its gate's write targets by 3× and
13× with values of 4 bytes or less, which it packs into the table, misses the read target at 1 thread by a few
percent, and fails with larger or reference values (see the [phase 3 result](#phase-3-result)); shipping it is the
user's call; the user accepted it. Phase 4 is done: `LockFreeStack<T>` passes its gate, with 4.2× `ConcurrentStack` on
even push and pop at 8 threads and 1.8–2.7× above (see the [phase 4 result](#phase-4-result)). Phase 5 is done: `LockFreeQueue<T>` passes its gate, with
3.6× `ConcurrentQueue` on many to many at 8 threads and 4.0–4.7× above; it is a segmented array of single-use cells
rather than LPRQ, whose reused rings cost a quarter of single-thread throughput (see the [phase 5
result](#phase-5-result)). Phase 6 is done: the bounded queue has one mode, for one producer and one consumer, which
is 2.6× as fast as the default queue in that workload and wait-free; separate single-producer and single-consumer
modes were built, lost to the default queue, and were removed (see the [phase 6 result](#phase-6-result)). ARM64 runs are still outstanding. All six decisions were settled on
2026-12-19 (see [Decisions](#decisions)): the `LockFree` prefix, open addressing for the hash table (a hash trie may
come later), a striped `Count` that is exact only when no write is in flight, the list parked, the stack and
unbounded queue gated on benchmarks, and Vyukov's ring first for the bounded queue.

## Goal

Five concurrent collections: a hash set, a dictionary, a list, a queue and a stack. Every operation is lock-free
(some thread always makes progress, whatever the scheduler does) and linearizable (it appears to take effect at
one instant between its call and its return), unless its docs say otherwise.

The bar is the README's rule of thumb. A type ships when it fills a gap in the BCL, or when it beats the BCL type it
replaces on a workload people actually run. Two of the five (the stack and the unbounded queue) are up against BCL
types that are already close to the best known designs, so those two are gated on benchmarks and may not ship.

| Proposed type | Gap or gain | Gated? |
| --- | --- | --- |
| `LockFreeHashSet<T>` | The BCL has no concurrent set. People use `ConcurrentDictionary<T, byte>` | No |
| `LockFreeDictionary<TKey, TValue>` | Lock-free writes, no writer stall on resize, `Count` without stopping writers | Yes, against `ConcurrentDictionary` (see [Gates](#gates)) |
| `LockFreeAppendList<T>` | The BCL has no concurrent list. Lock-free append with indexed reads | Parked (D4) |
| `LockFreeBoundedQueue<T>` | The BCL has no lock-free bounded queue. `Channel.CreateBounded` and `BlockingCollection` take locks | No |
| `LockFreeStack<T>` | Elimination: pushes and pops that meet cancel out without touching the head | Yes, against `ConcurrentStack` |
| `LockFreeQueue<T>` | Fetch-and-add rings instead of compare-and-swap loops | Yes, against `ConcurrentQueue` |

## How System.Collections.Concurrent works today

Read from the dotnet/runtime main branch. `ConcurrentQueue`, `ConcurrentDictionary` and the padding helpers live in
`System.Private.CoreLib`; `ConcurrentStack` and `ConcurrentBag` live in `System.Collections.Concurrent`.

### `ConcurrentDictionary<TKey, TValue>`: lock-free reads, striped locks for writes

- **Layout.** A `Tables` object holds an array of buckets, each the head of a linked chain of `Node` objects (key,
  value, hash, next). A resize builds a new `Tables` and swaps it in.
- **Reads take no lock.** `TryGetValue` reads the volatile `_tables` field into a local and walks the chain
  through volatile `next` fields.
- **Writes take one stripe lock.** The locks are an `object[]`, `Environment.ProcessorCount` long by default. The
  parameterless and comparer-only constructors let the lock array double on each resize, up to `MaxLockNumber`
  (1,024).
- **Value updates** are written in place when `IsTValueWriteAtomic` is true (reference types, and primitives or
  enums no wider than `nint`). Otherwise the node is replaced, so a reader never sees a torn struct.
- **Resize stops every writer.** `GrowTable` takes all the locks. Readers carry on.
- **`Count`, `Keys`, `Values`, `ToArray`, `CopyTo` and `Clear` also take all the locks.** So polling `Count` from a
  monitoring thread stalls every writer each time. `IsEmpty` checks buckets without locks first.
- **Enumeration takes no lock and isn't a snapshot.** It may or may not see changes made while it runs.
- **`GetOrAdd(key, factory)` may run the factory more than once.** The factory runs outside the lock and the
  loser's value is thrown away.
- **String keys** start with a non-randomized comparer and switch to the randomized one when a chain gets too long
  (hash-flooding defence).
- **`GetAlternateLookup<TAlternateKey>`** is supported, as in `Dictionary`.

Weak spots: writers stall during resize and during `Count`; every entry is a separate node object, so a lookup
chases at least one pointer; there's no set.

### `ConcurrentQueue<T>`: a chain of bounded ring buffers

- **Layout.** A linked list of segments. Each segment is Dmitry Vyukov's bounded multi-producer multi-consumer
  ring: every slot holds the item and a sequence number that says whose turn it is. Segments start at 32 slots
  and double up to `MaxSegmentLength` (1,048,576).
- **Head and tail move by compare-and-swap** (`Interlocked.CompareExchange`), not fetch-and-add. Under contention,
  losers retry.
- **False sharing.** Head and tail sit in `PaddedHeadAndTail`, three cache lines wide, so they're on separate
  lines. The BCL's `CACHE_LINE_SIZE` is 128 bytes on ARM64 and 64 elsewhere.
- **A lock, rarely.** `_crossSegmentLock` is taken to add a segment, to step past an empty frozen segment, for
  `Count` across more than two segments, to snapshot, and to clear. So the queue isn't strictly lock-free, but the
  fast path is.
- **Preserved for observation.** Enumeration, `ToArray`, `CopyTo` and `TryPeek` mark segments so dequeued slots
  aren't cleared, and freeze the tail segment, so the next enqueue starts a new segment (back at 32 slots).

Weak spots: compare-and-swap retry loops on two hot words as cores go up; no bounded variant.

### `ConcurrentStack<T>`: a Treiber stack

- A linked list with a volatile `_head`, pushed and popped by compare-and-swap. Every push allocates a node, and
  the garbage collector rules out the ABA problem because a node can't be reused while anyone holds it.
- Contention: push spins with `SpinWait`; pop backs off exponentially, then yields a random 1 to 8 times.
- `PushRange` publishes a privately built chain with one compare-and-swap; `TryPopRange` takes several in one.
  `Count` is O(n). No locks anywhere.

Weak spot: one hot word. Throughput stays flat or falls as cores are added.

### `ConcurrentBag<T>` (not in scope)

Per-thread work-stealing queues through a `ThreadLocal`. The owning thread's push and pop are lock-free; stealing
locks the victim's queue; `Count`, `ToArray` and enumeration freeze the whole bag under every lock.

### What isn't there

No concurrent set or list. The usual stand-ins are `ConcurrentDictionary<T, byte>`, `lock` around a `List<T>`, or
`ImmutableList<T>` swapped with `ImmutableInterlocked` (copy on every write). Bounded producer-consumer goes through
`Channel.CreateBounded`, whose bounded channel takes a lock on every operation.

## State of the art

### Hash tables

| Design | Idea | Fit for .NET |
| --- | --- | --- |
| Split-ordered lists (Shalev and Shavit, JACM 2006) | One lock-free sorted list in bit-reversed hash order; the bucket array is shortcuts into it, so growing moves nothing | Works, but every lookup walks a linked list: slower than `ConcurrentDictionary` |
| `NonBlockingHashMap` (Cliff Click, 2007; in JCTools) | Open addressing. A slot's key is claimed once and never changes; removal writes a tombstone value. Resize copies slot by slot, and any thread that meets the copy helps | Good. The basis of the proposal |
| Java `ConcurrentHashMap` (JDK 8) | Compare-and-swap into empty bins, a lock on the bin head otherwise; many threads help a resize through forwarding nodes; size from striped counter cells | Its resize and counter ideas carry over directly |
| Growt (Maier, Sanders and Dementiev, PPoPP 2016, TOPC 2019) | Fast growable tables; compares migration strategies | Reference for migration |
| Ctrie (Prokopec et al., PPoPP 2012) | Lock-free hash array mapped trie with O(1) snapshots | Option B for D2 |
| Go `sync.Map` since 1.24 (`HashTrieMap`) | A concurrent hash trie: lock-free reads, per-node locks for writes, shrinks promptly | Shows a trie is a serious production choice |
| DLHT (Katsarakis et al., HPDC 2024) | Closed addressing in cache-line-sized buckets; lock-free index operations, deletes free slots at once, non-blocking resize; about 1.66 billion requests per second | The current high-water mark on CPUs. Its cache-line buckets and fingerprints are worth copying; its memory tricks need unmanaged memory |
| papaya (Rust, 2024) | Lock-free reads and writes with incremental resize, tuned for read-heavy loads | A recent practical design in a language without pointer tricks either |

What the fast designs share: open addressing or cache-line buckets with a few bits of each hash kept beside the
slot, so a probe rejects most mismatches without loading the entry; reads that never write shared memory; resize
spread over the threads that are writing anyway; a striped counter for size (which is only approximate while
writes are in flight: see D3).

### Queues

| Design | Idea | Fit for .NET |
| --- | --- | --- |
| Michael and Scott queue (PODC 1996) | Linked list, compare-and-swap on head and tail | Baseline. Slower than what the BCL already does |
| Vyukov bounded ring | Per-slot sequence numbers, compare-and-swap on the index | What `ConcurrentQueue` segments use. The plan's bounded queue |
| LCRQ (Morrison and Afek, PPoPP 2013) | Rings whose head and tail move by fetch-and-add, linked into a list | Needs double-width compare-and-swap, which .NET doesn't expose. Out |
| LPRQ (Romanov and Koval, PPoPP 2023) | LCRQ without double-width compare-and-swap; reported as fast as LCRQ and up to 1.6× faster than earlier designs that don't need it | The candidate for the unbounded queue |
| SCQ (Nikolaev, DISC 2019) and wCQ (SPAA 2022) | A bounded fetch-and-add ring using only single-width atomics; wCQ is wait-free | Candidate for the bounded queue's second variant |
| Kotlin channels (Koval, Khalanskiy and Alistarh, PPoPP 2023) | A segmented "infinite array" indexed by fetch-and-add | Same idea in a managed runtime |

The common thread is fetch-and-add: `Interlocked.Increment` never fails, so a contended index costs one atomic
instead of a retry loop.

### Stacks

- Treiber stack (1986): what `ConcurrentStack` is.
- Elimination backoff (Hendler, Shavit and Yerushalmi, SPAA 2004): a thread whose compare-and-swap fails tries a
  random slot in a small exchange array. A push and a pop that meet there swap the item and both finish without
  touching the head. It scales when pushes and pops are mixed, and costs nothing when the head isn't contended.
- Flat combining (Hendler et al., SPAA 2010): one thread applies everyone's queued operations. Fast, but blocking,
  so out of scope.
- Relaxed stacks (time-stamped, k-LIFO) change the semantics. Out of scope.

### Lists

- Lock-free dynamically resizable arrays (Dechev, Pirkelbauer and Stroustrup, OPODIS 2006): storage in buckets of
  doubling size, so growth never copies; push and pop at the end through descriptors; read and write by index.
- A wait-free vector (Feldman, Valera-Leon and Dechev, 2016) extends that.
- Append-only bucketed vectors, as in Rust's `boxcar`: fetch-and-add reserves an index, the bucket is allocated
  on first use, and a per-slot flag says the value is written.
- Insert and remove at an arbitrary index have no practical lock-free design: every later element moves. Java's
  answer is `CopyOnWriteArrayList`. This plan doesn't attempt it (see D4).

## What .NET changes about the published algorithms

- **The garbage collector removes ABA and memory reclamation.** Most papers spend pages on hazard pointers or
  epochs; we need neither, as long as we never pool nodes. The cost moves to allocation, so the designs below
  avoid an allocation per operation where they can.
- **No pointer tagging.** Harris's lists and Click's table hide state in a pointer's low bits; managed references
  can't do that. Use private sentinel objects (`Tombstone`, `Moved`), marker nodes (as Java's
  `ConcurrentSkipListMap` does), or a separate state field.
- **No double-width compare-and-swap.** Rules out LCRQ and anything else that needs one.
- **Compare-and-swap only on references and integers.** A generic `TKey` or `TValue` that is a struct can't be
  swapped atomically. Write it once before publishing (never torn, since nobody can read it yet), or hold it in an
  object and swap the reference.
- **Torn structs.** A struct wider than a pointer can be read half-written. The same rule as
  `ConcurrentDictionary`'s `IsTValueWriteAtomic` applies.
- **Memory model.** dotnet/runtime's `docs/design/specs/Memory-model.md`: `Volatile.Read` is acquire,
  `Volatile.Write` is release, `Interlocked` is a full fence. ARM64 is weaker than x64, so tests that only run on
  x64 miss whole classes of bugs.
- **Padding.** The BCL's padding helpers are internal, so we keep our own constants: 64 bytes on x64, 128 on
  ARM64, laid out with `[StructLayout(LayoutKind.Explicit, Size = …)]`.
- **`Thread.GetCurrentProcessorId()`** is cheap and picks a striped-counter cell with little contention.
- **AOT.** Nothing here needs reflection; the library stays `IsAotCompatible`.

## Decisions

**Decided (D1): the `LockFree` prefix, in `Lacuna.Collections`.** `LockFreeHashSet<T>`,
`LockFreeDictionary<TKey, TValue>` and so on. No clash with the BCL's `ConcurrentDictionary`, `ConcurrentQueue` or
`ConcurrentStack` in files that import both namespaces. The name is a promise: a test fails if any `LockFree*` type
calls a lock (see [Conventions](#conventions-for-every-type)).

**What `LockFree` promises (decided by the user, 2026-12-19, after [phase 1b](#phase-1b-result)).**

- **The rule.** No `LockFree*` type ever takes a lock: no `Monitor`, `Lock`, `SpinLock`, semaphore,
  reader-writer lock or wait handle, in the type or in any internal helper it calls. The IL test enforces it.
- **The name does not promise strict lock-freedom**, in which no thread ever waits for another thread's operation.
- **The one exception today is `LockFreeBoundedQueue<T>`.** A call waits (spins, then yields) when another thread
  has claimed the call's slot but not yet written it. That operation is already in flight, so the wait ends as soon
  as it finishes. `ConcurrentQueue<T>` and crossbeam's `ArrayQueue` wait in the same way.
- **Why it is accepted.** Compared with the strictly lock-free SCQ ring that phase 1b measured, the queue gets about
  3–5× the throughput, exact "full" and "empty" answers, `TryPeek` and an atomic `TryDequeueRange`.
- **What it costs.** Under contention, the slowest 0.1% of calls take 26–94 µs, against about 1 µs for SCQ.
- **For future types.** Any `LockFree*` type that waits like this must say so in the same way: in its XML
  `<remarks>`, on each member that can wait, and in its README section, with when it waits, what that costs and why
  it is accepted.

**Decided (D2): open addressing (option A).** The hash trie (B) is worth coming back to as a second type, for
its prompt shrinking, lack of any resize and exact snapshots. Three lock-free candidates were compared. Java's
`ConcurrentHashMap` and Go's `HashTrieMap` both lock on writes, so D1 rules out copying them as they are.

| | A. Open addressing (Click), chosen | B. Lock-free hash trie (Ctrie) | C. Split-ordered list |
| --- | --- | --- | --- |
| Lookup | Hash, one array slot, one entry: about 2 cache misses, like `ConcurrentDictionary`. A fingerprint array beside the slots can make most misses cost 1 | One node per level, about 4 hops at a million keys (16- or 32-way nodes). Likely slower than `ConcurrentDictionary` | A walk along a linked list from a bucket's sentinel. Slowest |
| Insert and remove | One compare-and-swap on the slot or the entry's state | Copies the branch node it changes (an array of up to 32 references) and swaps it in: an allocation of a few hundred bytes per write | One compare-and-swap, plus a marker node per removal, because .NET can't hide a mark bit in a reference |
| Growth | The whole table is copied, but in chunks by whichever threads are writing. No writer stops; a writer may copy one chunk (about 1,024 slots) on top of its own work. Two tables in memory until the copy ends | One node at a time. No copy, no latency spike, no doubling of memory | The bucket array doubles; entries never move |
| Shrinking | Never on its own (nor does `ConcurrentDictionary`). `Clear` resets it | As keys are removed | Never |
| Removed keys | Leave tombstones until the next copy. A remove-heavy workload triggers same-size copies | Space is freed at once | Freed at once |
| Memory per entry | The entry object (about 32 to 40 bytes) plus 8 to 16 bytes of slot array | The entry plus its share of branch nodes. More than A | The entry node, plus sentinels and markers |
| Enumeration | Weakly consistent, each key at most once (as `ConcurrentDictionary`) | Can be an exact snapshot: a Ctrie snapshot is O(1) | Weakly consistent |
| Sensitivity to poor hashes | High: linear probing clusters, so a hash mixer is required, and attacker-chosen keys with a weak custom comparer cause long probes | Low: a collision only adds depth or a short collision list | Medium |
| Prior art in a managed runtime | `NonBlockingHashMap` in JCTools (JVM), years in production | Scala's `TrieMap` (JVM) | Textbook and research code |
| Hardest part | The resize state machine. The most intricate code in the plan | Its generation-checked compare-and-swap (GCAS), which snapshots rely on | Marker nodes and recursive sentinel initialisation |

In short: A should match `ConcurrentDictionary` on reads and beat it on writes, at the cost of the most intricate
resize. B never has a resize at all and can give exact snapshots, but it probably reads slower than
`ConcurrentDictionary` and allocates a branch node on every write. C is simplest to prove, but too slow to be worth
shipping. Choose B only if consistent snapshots (`ToArray`, enumeration) or prompt shrinking matter more than raw
speed.

**Decided (D3): `Count` is a striped counter: cheap, never blocks, and exact only when no write is in flight.**
Decided on 2026-12-19, replacing an earlier choice of an exact count, to keep the design simple. This applies to
the set and the dictionary; the queues and the stack keep the BCL's semantics, which are the same in practice.

A counter kept beside a lock-free table can't change in the same atomic step as an entry. So a write counts a key just
before it makes it live, and stops counting it just after it removes it: the counter is never below the number of live
keys. Each cell keeps what was added and what was subtracted apart, on one cache line. Reading all the subtracted
totals and then all the added ones gives a number that is at least the true count at one instant. `IsEmpty` is "that
number is 0", so it is never true while a key is present throughout. `Count` is the plain sum, a better estimate: it is
off by up to the number of changes made to the counter while it is read, which can be many if the reader loses its processor
halfway. (That can be [more than the number of writes](proofs/striped-counter.md#how-far-off-count-can-be).)
It uses the other number if the sum isn't positive, and is limited to the slots of the tables in use. (Until
2026-12-23 the counter changed just after the entry, and `IsEmpty` was `Count` being 0, so it could be true with items
present.) One shared counter has the same delay and also caps write scaling, so striped cells it is: padded
cells picked by `Thread.GetCurrentProcessorId()`, more cells added on contention up to the processor count (Java's
`LongAdder`). The XML docs say plainly that `Count` is a moment-in-time estimate under concurrent writes, and steer
callers to `TryGetValue`, `TryRemove` or `TryDequeue`, whose answers are exact.

If an exact, lock-free `Count` is ever needed, Sela and Petrank's "Concurrent Size" (OOPSLA 2022) is the method:
per-thread insert and delete counters, operations that help count any change they come across before going on,
and a wait-free snapshot of the counters. It costs 1% to 20% on other operations, an allocation per remove and
re-add, and a registry of thread numbers. It would be an opt-in struct policy on the engine, so the default pays
nothing.

**Decided (D4): the list is parked.** `LockFreeAppendList<T>` is out of this plan's phases. Its design below is
kept for when it comes back.

**Decided (D5): the stack and the unbounded queue are gated.** Each is built, then shipped only if it meets its
gate. Otherwise, the result goes in this document and the code is deleted.

**Decided (D6): Vyukov's ring first.** SCQ is benchmarked behind the same API and kept only if it wins at 8 or more
threads.

## Design

### Shared pieces (internal)

- `Padded<T>`-style structs and cache-line constants.
- `StripedCounter` (D3): padded pairs of `long` (added, subtracted) picked by
  `Thread.GetCurrentProcessorId() & mask`; more cells added
  on contention, up to the processor count.
- `Backoff`: bounded exponential spin with a random component.
- A hash mixer (multiply by 2⁶⁴/φ and take the top bits). `int.GetHashCode()` is the identity, and linear probing
  clusters badly on sequential keys without one.
- Test-only race widening: calls to an internal `ConcurrencyHooks.Point()` between the steps of each algorithm,
  compiled away in Release. In stress tests it yields or spins at random, which makes rare interleavings common.

### `LockFreeHashSet<T>` and `LockFreeDictionary<TKey, TValue>`: one engine

An internal `LockFreeHashTable<TKey, TValue, TPolicy>`. `TPolicy` is a static-abstract struct policy, as in
`SkipListEngine`; the set's policy stores no value, so the JIT removes every value branch.

**Layout.** A table object holds a power-of-two array of slots, each a reference to an `Entry` (hash, key and a
volatile `State` field), and a `Next` field for the table being copied into. Optionally, a parallel `byte[]` of
hash fingerprints (measured in phase 2, kept only if it pays).

**Slot rules (Click).** A slot is claimed by compare-and-swap from null to a new entry, and its key never changes
for the life of that table. Removal swaps the entry's `State` to a private `Tombstone` object. Adding the same key
again reuses the slot by swapping `State` back. Two threads adding one key can never claim two slots, which is the
duplicate bug that tombstone reuse in open addressing usually causes.

**State.** For a reference-type `TValue`, `State` holds the value itself (the private sentinels can't collide
with user values). For a struct `TValue`, it holds a box, so an update allocates, as `ConcurrentDictionary` does
for non-atomic values. Specialising small primitives to write in place is a later optimisation. The set's state is
an `int` (present, removed, moved). An add bumps the `StripedCounter` before its
compare-and-swap, and takes that back if it loses; a remove bumps it after. Copying a slot during a resize doesn't touch it.

**Lookup.** Hash, mix, probe linearly from the home slot: compare the hash, then the key, then read `State`. No
writes to shared memory.

**Resize.** Triggered when claimed slots (live plus tombstones) pass a load factor, or when a probe passes a
reprobe limit. The new table is installed by compare-and-swap on the old table's `Next`. Threads claim chunks of
about 1,024 slots with fetch-and-add on a copy cursor. For each slot: swap its `State` to `Moved` (freezing it),
then insert the live value into the new table. A writer that meets a frozen slot, or a table with `Next` set,
helps copy a chunk, then retries in the new table. Readers that meet `Moved` follow `Next`. When every chunk is
done, the root is swapped to the new table. A table that is mostly tombstones is copied to one of the same size.
It never shrinks on its own.

**`Clear`** is a copy into an empty table that drops every entry. That makes it O(capacity), but a write racing
with it is never lost: either it lands before its slot is frozen and is then cleared, or it lands in the new table.

**Enumeration** walks the table that was current when it started. For a frozen slot it looks the key up in the
newest table. Every key in a table has its own slot, so each key is returned at most once; keys added only to a
newer table may be missed. Weakly consistent, as `ConcurrentDictionary`'s is, and it never throws.

**API.** The dictionary mirrors `ConcurrentDictionary`, so swapping one for the other is a find-and-replace:
`TryAdd`, `TryGetValue`, `TryUpdate(key, newValue, comparisonValue)`, `TryRemove(key, out value)`,
`TryRemove(KeyValuePair)`, `GetOrAdd` (value, factory, factory with argument), `AddOrUpdate`, the indexer,
`ContainsKey`, `Count`, `IsEmpty`, `Clear`, `Keys`, `Values`, `ToArray`, `Comparer` and
`GetAlternateLookup<TAlternateKey>`; it implements `IDictionary<TKey, TValue>` and
`IReadOnlyDictionary<TKey, TValue>`. Factories may run more than once, as in the BCL.

The set has `Add` (returns `bool`), `Contains`, `Remove`, `TryGetValue(T equalValue, out T actualValue)`, `Count`,
`IsEmpty`, `Clear`, `ToArray`, enumeration and `GetAlternateLookup`; it implements `IReadOnlySet<T>`.
Not `ISet<T>`: `UnionWith` and friends can't be atomic, and the BCL avoided them for the same reason. Not
`ICollection<T>` either: `List<T>` and LINQ copy one by reading `Count` and then calling `CopyTo`, so a write in
between makes `ToList()` or `OrderBy` throw, or leaves default values in the copy. Without it they enumerate, which is
safe.

### `LockFreeAppendList<T>` (parked, D4)

Not in this plan's phases. The design is kept for when the list comes back.


- **Storage.** A fixed array of about 27 bucket references; bucket k holds 32·2ᵏ slots, so an index maps to a
  bucket and offset with one `BitOperations.Log2`, and growth never copies. Each slot is a `T` plus a ready flag.
- **`Add`.** `Interlocked.Increment` reserves an index. Allocate the bucket if it's missing (compare-and-swap; a
  loser drops its array, and allocating the next bucket when the current one is half full makes that race rare).
  Write the value, then set the ready flag with a release write. A slot is written once and never again, so no
  `T` can tear.
- **`AddRange`** reserves the whole block with one `Interlocked.Add`.
- **Indexer.** Returns the value if the slot is ready, otherwise throws (`TryGetValue` returns `false`).
  Wait-free. The index that `Add` returned is readable as soon as `Add` returns, from any thread.
- **`Count`** is the length of the ready prefix, pushed forward by whichever thread finishes a slot (each helps
  past any later slots already ready). A thread preempted between reserving and writing holds `Count` back
  until it resumes, but blocks nobody: other `Add` calls finish, and their indexes are readable.
- **Enumeration and `ToArray`** read `Count` once and return that prefix. Slots never change, so this is a true
  snapshot, for free.

### `LockFreeBoundedQueue<T>`

- Vyukov's ring with padded head and tail. Exact capacity, not rounded up to a power of two: the slot is the
  position modulo the capacity, using the multiply-based fast modulo that `Dictionary` uses.
- `TryEnqueue` returns `false` when full, `TryDequeue` and `TryPeek` return `false` when empty, `Count` is
  `tail − head` clamped to `[0, Capacity]` (approximate while in flight), `IsEmpty`, `Capacity`, and
  `TryDequeueRange(Span<T>)`.
- **No enumeration in version 1.** A consistent view of a ring under concurrent dequeues needs the BCL's freeze
  trick, which costs throughput for every user; so it doesn't implement `IProducerConsumerCollection<T>`.
- **No blocking.** Waiting for space or items is `System.Threading.Channels`' job; the remarks say so.
- Phase 7 adds single-producer and single-consumer modes through a struct policy, where one side uses a plain
  write instead of compare-and-swap. Single consumer with many producers (logging, actors) is the common case.
  (This was phase 6 in the list below. What was built differs: see the [phase 6 result](#phase-6-result).)

### `LockFreeStack<T>` (gated)

A Treiber stack with an elimination array. Only a thread whose compare-and-swap on the head fails goes to the
array, so an uncontended stack costs the same as `ConcurrentStack`. It picks a random slot within a width that
grows on collisions and shrinks on timeouts, and waits a bounded number of spins for a partner. A push and a pop
that meet swap the item by compare-and-swap on the slot. Same API as `ConcurrentStack` (`Push`, `TryPop`,
`TryPeek`, `PushRange`, `TryPopRange`, `Count`, `IsEmpty`, `Clear`, `ToArray`, enumeration).

### `LockFreeQueue<T>` (gated)

(Built differently: see the [phase 5 result](#phase-5-result).) LPRQ: a linked list of rings whose head and tail move by fetch-and-add. A ring that fills or starves is closed,
and a new one is appended Michael–Scott style. LPRQ's cells pair an index word with a value and swap them
separately, which is what removes the double-width compare-and-swap. A struct `T` must be written before the index
word publishes it; that ordering on ARM64 is the main research risk. Same API as `ConcurrentQueue`.

### Conventions for every type

- XML docs state each operation's guarantee: linearizable or not, lock-free or wait-free, and allocations.
- No `lock`, `Monitor`, `SpinLock`, `Mutex` or semaphore. A test reads the IL of every `LockFree*` type and fails
  if one is called.
- Enumeration never throws, is weakly consistent unless stated, and returns each element at most once.
- `DebuggerDisplay`, a debugger proxy, and `CheckInvariants` for quiescent states, as the other types have.
- A sample per public type (`SamplesSmokeTests.EveryPublicStructure_HasAnExample` requires one) and a README
  section in the usual layout.

## Phases (one commit each)

0. **Shared pieces and harness.** Padding, `StripedCounter`, `Backoff`, `ConcurrencyHooks`; the stress runner,
   the history recorder and linearizability checker, and the throughput runner (see below). Done when the
   checker catches a deliberately broken queue and a deliberately broken counter.
1. **`LockFreeBoundedQueue<T>`.** The smallest type, and well understood, so it shakes down the harness.
   Benchmarks against `Channel.CreateBounded` (`TryWrite`/`TryRead`) and a bounded `BlockingCollection`.
2. **Hash engine and `LockFreeHashSet<T>`.** Probing, claiming, tombstones, resize, striped `Count`,
   enumeration. The fingerprint array, kept if it pays. A full ARM64 stress run before phase 3.
3. **`LockFreeDictionary<TKey, TValue>`** on the engine: values, `TryUpdate`, `GetOrAdd`, `AddOrUpdate`,
   alternate lookup. Then the dictionary gate.
4. **`LockFreeStack<T>`**, then its gate.
5. **`LockFreeQueue<T>`**, then its gate.
6. **Single-producer and single-consumer modes** for the bounded queue. (SCQ lost in phase 1b and was removed.)

Phases 4 and 5 don't depend on 2 and 3 and could run alongside them.

## Phase 0 result

Built in commit 6344e53, as planned, with three deviations (below).

**Shared pieces** (`src/Lacuna.Collections/Internal/`):

- `CacheLine.Size` (128 bytes), `PaddedTotals` (two `long`s in 128 bytes, for arrays of counters) and
  `PaddedHeadAndTail` (384 bytes: head at 128, tail at 256, as the BCL lays out its own).
- `StripedCounter` (D3). Adds go to one base value until two collide on it. Then the counter allocates, once, a
  padded cell per processor (the processor count rounded up to a power of two) and spreads adds over the cells in
  use by `Thread.GetCurrentProcessorId()`. A failed compare-and-swap on a cell doubles the cells in use and adds
  with `Interlocked.Add`, which can't fail. `Sum()` is exact once adds stop.
- `Backoff`: `Spin()` after a lost compare-and-swap (a random spin whose limit doubles, capped), and `Snooze()`
  while waiting for another thread (`SpinWait.SpinOnce` without the 1 ms sleeps).
- `ConcurrencyHooks.Point()`, `[Conditional("DEBUG")]`, so the calls vanish from Release builds. A test turns it
  on per thread, so only its own workers are perturbed. On those threads, half the calls do nothing, a quarter spin
  up to 64 iterations, and the rest yield or sleep for 0 ms.

**Harness** (`tests/Lacuna.Collections.Tests/Concurrency/`):

- `StressRunner`: dedicated threads started together, a fixed duration (300 ms; `LACUNA_STRESS_MS` overrides),
  a seed written to the test output, and a random source per worker derived from it. `LACUNA_STRESS_SEED`
  replays a seed. Every failure (a worker's exception, the check after the run, or a run still going 60 s after
  the stop signal) is reported with the seed.
- `HistoryRecorder`: each thread appends to its own list, and the clock is one `Interlocked.Increment` before
  the call and one after the return, so real-time order is exact.
- `LinearizabilityChecker`: Wing and Gong's search with Lowe's cache of (operations done, state) pairs, following
  Porcupine's list manipulation; up to 64 operations per history. `CheckPartitioned` checks each key of a map or
  set separately. Specifications: a bounded queue (any capacity and starting contents, with range dequeues as
  prefixes), a counter, and one key of a set.
- `LinearizabilityRunner`: reuses its threads across runs, releases them together (a barrier, then a spin on a
  flag), turns the hooks on, and checks every history. About 10,000 short histories a second.
- `LockCallScanner` and `LockFreeConventionTests`: decode the IL of every `LockFree*` type, its nested types
  (lambdas included) and the shared pieces, follow calls into the library itself, and fail on any call into
  `Monitor`, `Lock`, `SpinLock`, `SemaphoreSlim`, `ReaderWriterLock(Slim)` or a `WaitHandle` (which covers `Mutex`
  and `Semaphore`). Four tests check that the scanner finds each kind of lock, including one in a helper and one
  in a lambda.

**The done test:** the checker catches a deliberately broken queue (peek, then dequeue whatever is at the front),
a broken counter (read, yield, write) and a broken set (check, then add). In one run it found 102, 79 and 131
violations in 300 histories of each. The correct versions (`ConcurrentQueue`, `Interlocked.Increment`, a
`ConcurrentDictionary` set) had 0 in 300 each. Eleven hand-written histories pin the checker's answers, among
them an "empty" dequeue after a completed enqueue, which is the answer Vyukov's original ring gives while an
earlier enqueue is in flight.

Tests: 31 new (11 hand-written histories, 6 recorded-run tests, 5 lock-scanner tests, 9 on the shared pieces and
the stress runner); 1,373 in all, all passing.

**Throughput runner** (`benchmarks/Lacuna.Collections.Benchmarks/Throughput/`):
`dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- throughput [--filter text]
[--threads 1,2,4,8,16] [--seconds 1] [--runs 5]`. Each candidate runs on dedicated threads for the given time, five
times after a warm-up, and the table shows the median operations per µs with the bytes allocated per operation
(`GC.GetTotalAllocatedBytes(precise: true)` across the run). Its first scenario is D3's counter, on the Core Ultra
7 255H (6 performance, 8 efficiency and 2 low-power cores; past 6 threads, some run on slower cores):

| Implementation | 1 thread | 2 | 4 | 8 | 16 |
| --- | ---: | ---: | ---: | ---: | ---: |
| `Interlocked.Increment` on one `long` | **250** | 47.5 | 34.8 | 34.9 | 33.3 |
| `StripedCounter` | 128 | **253** | **496** | **1,082** | **1,845** |

Increments per µs; neither allocates.

The striped counter is half the speed of one `Interlocked.Increment` on one thread (a read and a
compare-and-swap instead of one locked add), and 55 times faster at 16 threads, where a single shared word tops
out at 33 increments per µs.

**Deviations from the plan:**

- **128-byte padding on x64 too, not 64.** The library is built once for every architecture and
  `StructLayout.Size` must be a constant, so it can't follow the BCL's per-architecture `CACHE_LINE_SIZE`. 128 is
  also what crossbeam and Java's `@Contended` use on x64, because Intel's spatial prefetcher fetches lines in
  pairs. The cost is a few hundred bytes per queue.
- **The striped counter allocates all its cells on the first collision** and grows only the number in use. Java's
  `LongAdder` copies references to cell objects when it grows; with an array of padded structs, copying would
  lose adds in flight, and the full array is under 2 KB on a 16-thread machine.
- **No hash mixer yet.** Only the hash table needs it, so it moves to phase 2.

**Coyote spike: it works on .NET 11, and isn't adopted yet.** Microsoft Coyote 1.8.0 (December 2026) ships
`net11.0` builds of `Microsoft.Coyote` and `Microsoft.Coyote.Test`, and its `coyote` tool runs on .NET 11 without
roll-forward. A `net11.0` project with warnings as errors restored and built cleanly. Without binary rewriting,
`TestingEngine` found a racy counter's lost update on the first iteration, but also reported a false deadlock on a
correct `Interlocked` counter, because `await Task.WhenAll` isn't under its control. After `coyote rewrite`, the
racy counter failed on iteration 1 and the correct one passed 100 iterations. Coyote 1.8 also controls raw
`Thread`s and treats `Volatile` and `Interlocked` calls as scheduling points, which is what lock-free code needs.
It wasn't adopted in this phase. It would need its own test project, a rewrite step after each build (rewriting
changes the assembly in place, so never the packaged one), and its telemetry turned off
(`COYOTE_CLI_TELEMETRY_OPTOUT=1`). The library itself wouldn't reference it, so AOT compatibility is unaffected.
It is worth adopting before phase 2, where the resize state machine has the interleavings random stress is least
likely to reach.

## Phase 1 result

`LockFreeBoundedQueue<T>` (`LockFreeBoundedQueue.cs`, `.Diagnostics.cs` and `Internal/LockFreeBoundedQueueDebugView.cs`):
Vyukov's ring with padded head and tail, `TryEnqueue`, `TryDequeue`, `TryPeek`, `TryDequeueRange(Span<T>)`,
`Count`, `IsEmpty`, `Capacity` and `MaxCapacity`. No enumeration and no blocking. XML docs on every member give
its linearizability, progress guarantee and allocations. It has `DebuggerDisplay`, a debugger proxy and
`CheckInvariants`, a sample (a log pipeline) and a README section.

**Deviations from the plan:**

- **One wait, so not strictly lock-free.** Vyukov's ring as published answers "empty" when the slot at the head
  hasn't been written, even if a later enqueue has finished. That isn't linearizable: the checker rejects the
  history, and a test pins it. The queue does what `ConcurrentQueue` and crossbeam's `ArrayQueue` do. If the slot
  at the head isn't written but the tail has moved past it, an enqueue is in flight, so it waits for it (spin,
  then yield); "full" works the same way. Every answer, `false` included, is then linearizable. The cost: a thread
  suspended between claiming a slot and writing it holds up threads that reach that slot. No lock is taken, the
  IL test passes, and the XML docs and README say this plainly. A queue that is lock-free in the strict sense
  needs SCQ (phase 6), which is a reason to build it beyond the D6 benchmark.
- **No modulo at all, rather than Dictionary's fast modulo.** A position packs a lap number above the slot index
  (crossbeam's layout), so advancing is a compare and an add, and the stamps work even for capacity 1, which
  Vyukov's original stamps don't.
- **`TryDequeueRange` is atomic.** One compare-and-swap moves the head past the whole run of finished items, so
  the batch is linearizable as one operation. It returns fewer items than are present only when an enqueue in the
  run is still in flight.
- **`IsEmpty` is linearizable** (it agrees with `TryDequeue`), where the plan grouped it with the approximate
  `Count`.
- **`Backoff.Spin`'s cap is 256 iterations, not 64.** On the many-to-many and every-thread mixes at 8 and 16
  threads, no backoff gave about a tenth of the throughput of a 64 cap, and 256 gave up to twice that of 64.
  1,024 was better again in saturated runs, but lengthens the wait of a thread that lost (see open questions).

**Tests** (60 new; 1,433 in all; the full suite passed three times in a row):

- `LockFreeBoundedQueueTests` (18): arguments, capacities 1 to 100 over 10 laps of fill and part-drain, capacity
  1, range dequeues across the lap boundary and longer than the capacity, slots cleared (a `WeakReference` is
  collected), the debugger view, and `CheckInvariants` catching a corrupted stamp.
- `LockFreeBoundedQueueModelTests` (28): 20,000 random operations against a `Queue<T>` with a capacity check, for
  7 capacities × 4 seeds, with `CheckInvariants` every 250 steps.
- `LockFreeBoundedQueueConcurrencyTests`, stress (9): 1 to 8 producers and consumers, capacities 1 to 64, two
  with the hooks on. Consumers mix `TryDequeue`, `TryDequeueRange` and `TryPeek`, and a monitor thread checks
  that the tail never runs more than `Capacity` positions ahead of the head. After the run, every item has been
  dequeued exactly once, each consumer saw each producer's items in order, and `Count` matched what was left.
  About 0.3 to 4.8 million items go through each case in 300 ms.
- `LockFreeBoundedQueueConcurrencyTests`, linearizability (4): 2,000 histories each, with 3 or 4 threads of 6 to
  10 operations (every member but `Count`), capacities 1, 2, 3 and 5, queues prefilled at random, and the hooks
  on. 0 violations in 8,000 histories. The check has teeth: with `TryDequeue` changed back to Vyukov's original
  "not written means empty", three of the four cases fail (70, 95 and 209 of 2,000 histories). The capacity-1
  case can't show that bug, which needs two positions in flight.
- The sample's key output is pinned in `SamplesSmokeTests`.

**Not run: ARM64.** The plan asks for the stress and linearizability suites on an ARM64 machine before a phase is
done. No ARM64 machine was available, so they have run only on x64, whose stronger memory model can hide a
missing barrier. They must run on ARM64 before phase 2 starts. The code relies on `Volatile.Read` (acquire) for
every stamp and index, `Volatile.Write` (release) to publish a stamp, `Interlocked.CompareExchange` (a full
fence) to claim, and a full fence between `TryPeek`'s read of the item and its second read of the head.

**Benchmarks**, on the Core Ultra 7 255H (6 performance, 8 efficiency and 2 low-power cores, so with more than 6
threads some run on slower cores and scaling flattens for reasons outside the queue), .NET 11.0.1, workstation
GC, capacity 1,024, `long` items. Throughput runner, median of 5 one-second runs:

| Workload | Threads | LockFreeBoundedQueue | `Channel.CreateBounded` | Bounded `BlockingCollection` | Against `Channel` |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 producer to 1 consumer | 2 | **114** | 9.39 | 3.00 | 12× |
| Many producers to 1 consumer | 2 | **114** | 9.83 | 3.01 | 12× |
| | 4 | **98.1** | 6.78 | 2.80 | 14× |
| | 8 | **77.1** | 3.20 | 0.96 | 24× |
| | 16 | **42.6** | 1.58 | 0.02 | 27× |
| Many to many, half each | 2 | **112** | 11.2 | 3.11 | 10× |
| | 4 | **104** | 6.97 | 3.18 | 15× |
| | 8 | **85.3** | 4.44 | 1.95 | 19× |
| | 16 | **78.1** | 4.19 | 1.87 | 19× |
| Every thread enqueues, then dequeues; half full | 1 | **210** | 66.1 | 22.9 | 3.2× |
| | 2 | **180** | 31.6 | 6.00 | 5.7× |
| | 4 | **108** | 22.6 | 7.36 | 4.8× |
| | 8 | **75.0** | 21.9 | 3.94 | 3.4× |
| | 16 | **32.4** | 22.5 | 4.05 | 1.4× |

BenchmarkDotNet, one thread, per item (an enqueue and a dequeue):

| Operation | Burst of 1 | Burst of 1,024 |
| --- | ---: | ---: |
| `LockFreeBoundedQueue` `TryEnqueue`, `TryDequeue` | 10.2 ns | 17.4 ns |
| `LockFreeBoundedQueue` `TryEnqueue`, `TryDequeueRange` of 64 | 15.3 ns | 10.4 ns |
| `Channel.CreateBounded` `TryWrite`, `TryRead` (baseline) | 30.4 ns | 30.0 ns |
| Bounded `BlockingCollection` `TryAdd`, `TryTake` | 90.3 ns | 85.3 ns |
| `ConcurrentQueue` (unbounded) | 9.6 ns | 17.6 ns |
| `Queue<T>` (not thread safe) | **2.3 ns** | **2.2 ns** |

None allocates. "Burst" is how many items go in before they come out.

Items (or, in the last mix, operations) per µs; 0 bytes allocated per operation for every queue, except
`BlockingCollection` at 16 threads (2 B). The lock-free queue is 10–27× faster than `Channel.CreateBounded` when
producers and consumers are separate threads, and 1.4–5.7× faster when every thread does both. In the
every-thread mix at 16 threads, the head and tail are so contended that it falls to 1.4×. For reference, the
unbounded `ConcurrentQueue` in that mix managed 214, 16.9, 14.4, 11.4 and 9.18 operations per µs at 1 to 16
threads: on one thread it matches the lock-free queue, but from 2 threads on it is 3.5–11× slower. That mix
saturates the queue, which rewards this queue's randomized backoff after a lost race; `ConcurrentQueue` retries
at once. On one thread, an enqueue and a dequeue cost a third of `Channel`'s, the same as `ConcurrentQueue`, and
`TryDequeueRange` saves 40% when draining a backlog.

**Open questions:**

1. **Is the one wait acceptable under the `LockFree` name?** It matches `ConcurrentQueue` and is documented. The
   alternative is the original ring's spurious "empty" and "full" answers, which aren't linearizable. A strictly
   lock-free bounded queue means building SCQ in phase 6 whatever the D6 benchmark says.
2. **The backoff cap trades throughput against fairness.** Saturated throughput rose from no backoff to 64, 256
   and 1,024 iterations. The runner measures throughput only, so a latency percentile (the 99th percentile of one
   operation, as the plan asks for the hash table's writes) would show what the longer caps cost. The cap is
   shared by every type, so phase 2 should settle it.
3. **Coyote** (see phase 0): adopt it in a separate test project before phase 2? *Settled: deferred, the user's
   decision (see phase 1b).*

## Phase 1b result

**The SCQ code was removed after this result** (the user's decision, 2026-12-19: SCQ lost by D6's test, and the
bounded queue keeps Vyukov's ring and documents its wait; see D1). It can be found at commit `6a2e1ce`:
`Internal/ScqRing.cs`, `Internal/LockFreeScqBoundedQueue.cs`, its tests and its benchmark entries. The runner's
`--latency` and `--candidates` options and the strict full-queue linearizability test for Vyukov's ring were kept.

Phase 1b tested whether an SCQ ring (Nikolaev, DISC 2019, arXiv 1908.04511) could take over the bounded queue, so
that the `LockFree` name holds strictly: no operation ever waits for another thread's half-finished one. The user
approved building it. The public type is unchanged: SCQ is the internal `LockFreeScqBoundedQueue<T>`, measured
against Vyukov's ring.

**What was built.**

- `Internal/ScqRing.cs` is the paper's Figure 8, a ring of slot numbers below n in 2n entries.
  - An entry packs cycle, IsSafe and index into one `long`, and ⊥ is the all-ones index.
  - Head and tail move by `Interlocked.Increment`, and entries change by `CompareExchange`. A dequeuer consumes an
    entry with `Interlocked.Or`.
  - It has the threshold, `catchup` and Cache_Remap, so consecutive positions fall on different 128-byte lines.
- `Internal/LockFreeScqBoundedQueue.cs` is the paper's indirection (its Figure 4). `fq` holds free slot numbers and
  `aq` holds the ones in use, in order; the items live in a separate array.
  - **Enqueue:** take a slot from `fq` (none means full), write the item, add the slot to `aq`.
  - **Dequeue:** take a slot from `aq` (none means empty), read the item, clear it if `T` holds references, return
    the slot to `fq`.
- **Exact capacity.** The rings are sized for the next power of two, but only `capacity` slot numbers are ever put
  into `fq`. A test proves it at capacities 1, 3, 5, 17 and 100, over 200 laps from varied part-full starts.
- **The spin is optional.** Before invalidating an empty entry whose enqueuer already has its ticket, a dequeuer
  re-reads it up to `spin` times with `Thread.SpinWait(1)`. The spin is bounded, so it doesn't affect progress.
  Both 0 and 64 were measured.
- **The API is the same, minus three things:**
  - **No `TryPeek`:** a slot number can't be read without taking it.
  - **`TryDequeueRange` isn't atomic:** it's a loop of dequeues that stops at the first "empty", so other threads'
    dequeues can interleave.
  - **`Count` and `IsEmpty` scan the ring:** they are O(n) and exact only when no operation is in flight. Vyukov's
    `Count` is O(1) and its `IsEmpty` is linearizable.

**Deviations from the paper.**

- **Threshold.** The paper resets it to 3n − 1, which is enough only for at most n concurrent dequeuers. A queue of
  capacity 1 has n = 1, and 16 threads would break that assumption. The reset here is 2n + max(n, 1,024) − 1.
  - By the paper's own argument, that allows 1,024 concurrent dequeuers.
  - A larger threshold only lets a losing dequeuer retry longer before it answers "empty". Every give-up is still
    bounded, so the ring stays lock-free.
- **Memory ordering.** The paper assumes sequential consistency.
  - Every write to shared ring state is an `Interlocked` operation, a full fence in .NET. That includes the
    threshold reset, which the paper writes as a plain store.
  - Every read of an entry, the head, the tail or the threshold is a `Volatile.Read`.
  - The plain accesses are the item array's. An enqueuer writes `items[slot]` before `aq`'s fetch-and-add, a full
    fence. The dequeuer reads it after a `Volatile.Read` of the entry that saw that slot installed.
  - A dequeuer's read and clear of `items[slot]` come before `fq`'s fetch-and-add. The next enqueuer reaches the slot
    through `Interlocked.Or` on `fq`'s entry.
  - The diagnostics (`Occupied`, `CheckInvariants`) use plain reads and run only when nothing is in flight.
- **An experiment that was dropped: a read-only empty test.** A dequeuer can read the head, then the tail, and answer
  "empty" if tail ≤ head, without taking a ticket. This is the paper's own empty test, made read-only. It made
  1-to-1 slower (11 against 22–25 items per µs) and didn't help at 8 or 16 threads. Cache_Remap made no difference
  beyond noise either way, so it stays as the paper has it.

**Linearizability: SCQ's "full" answers aren't linearizable.** A "full" answer is decided in `fq` and an "empty" one
in `aq`, and a slot in transit is in neither. That gives two ways to get a history no order explains:

- **An in-flight enqueue.** It has taken the last free slot but not yet published it. Another enqueue sees "full",
  and a dequeue after that sees "empty".
- **An in-flight dequeue.** It has taken a slot from `aq` but not yet returned it to `fq`. An enqueue then sees
  "full" after the queue has become empty. The first counterexample the checker printed was this one.

This is a property of the indirection, not of this implementation. The paper's Figure 10, the version that checks
for full without indirection, says its own comparison is relaxed. The suites therefore run over all three queues,
with two kinds of check:

- **Strict:** a refused enqueue must find the queue full.
- **Relaxed:** a refused enqueue is accepted in any state, so SCQ's successful operations and "empty" answers are
  still checked exactly.

| Case | Vyukov | SCQ | SCQ + spin |
| --- | ---: | ---: | ---: |
| Every operation, 4 shapes × 2,000 histories (SCQ: relaxed spec; no peek, range or `IsEmpty`) | 0 / 8,000 | 0 / 8,000 | 0 / 8,000 |
| Capacity 64, so "full" never happens: strict spec, "empty" checked exactly | – | 0 / 4,000 | 0 / 2,000 |
| Capacity 1, 4 threads, 60% enqueues: strict spec | **0** / 2,000 | **1,751** / 2,000 | **1,569** / 2,000 |
| The same, Release build (no hooks) | 0 / 2,000 | 4 / 2,000 | 3 / 2,000 |

The last test asserts the failures only when the hooks are compiled in. Without them, a run sometimes sees none.

**The check has teeth for SCQ.** Three mutations, each run on the SCQ linearizability and stress cases:

- **Publish the slot before writing the item:**
  - every linearizability case fails (732–1,663 of 2,000 histories);
  - all 18 stress cases fail.
- **Skip invalidating an empty entry of an older cycle:**
  - every linearizability case fails (681–1,701 of 2,000);
  - 8 of the 18 stress cases fail.
- **Ignore the IsSafe bit:**
  - linearizability catches it only at capacities 1 to 3 (3–15 of 2,000), and not at capacities 5 or 64;
  - 6 or 7 stress cases fail in every run.

**Tests** (110 new: 1,543 in all; the full suite passed three times in a row in Debug and once in Release):

- `LockFreeScqBoundedQueueTests` (22):
  - the ring is FIFO over 50,000 operations, for n from 1 to 64, with and without the remap and the spin;
  - empty answers and refills;
  - the exact-capacity proof;
  - slots cleared;
  - `TryDequeueRange`;
  - 1,000 slots over 20 laps.
- `BoundedQueueKinds` puts the three queues behind one test interface. The model tests (84, up from 28), the stress
  tests (27, up from 9) and the linearizability tests now run over all three.
- 6 new linearizability cases: the full-heavy strict case for each queue, and three empty-only SCQ cases.
- The lock-call IL scan also starts from `ScqRing`.

**Not run: ARM64**, again. No ARM64 machine was available, so SCQ, like the Vyukov ring, has run only on x64.

**Benchmarks.** Same machine and settings as phase 1:

- capacity 1,024, `long` items;
- throughput is the median of 5 one-second runs;
- the oversubscribed and latency runs are 3 one-second runs each.

"CQ + count" is a `ConcurrentQueue` bounded by an interlocked count, the obvious way to bound one by hand.

| Workload | Threads | Vyukov | SCQ | SCQ + spin | `Channel.CreateBounded` | CQ + count |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 producer to 1 consumer | 2 | **108** | 22.2 | 35.7 | 11.4 | 14.0 |
| Many producers to 1 consumer | 2 | **109** | 21.8 | 28.7 | 10.1 | 15.0 |
| | 4 | **95.1** | 16.2 | 14.9 | 7.98 | 7.52 |
| | 8 | **65.9** | 3.21 | 4.84 | 4.14 | 5.38 |
| | 16 | **12.2** | 0.41 | 1.55 | 2.62 | 1.38 |
| | 32 (oversubscribed) | 0.96 | 0.08 | 0.93 | **1.18** | 0.41 |
| | 64 (oversubscribed) | **6.54** | 0.08 | 0.56 | 0.54 | 0.11 |
| Many to many, half each | 2 | **110** | 28.3 | 33.5 | 12.4 | 19.7 |
| | 4 | **101** | 10.7 | 15.2 | 7.28 | 9.71 |
| | 8 | **93.6** | 12.8 | 14.3 | 4.82 | 7.50 |
| | 16 | **52.1** | 11.5 | 12.5 | 4.82 | 5.94 |
| | 32 (oversubscribed) | **36.5** | 9.29 | 12.8 | 4.32 | 4.18 |
| | 64 (oversubscribed) | **18.7** | 8.26 | 11.5 | 4.65 | 2.52 |
| Every thread enqueues, then dequeues; half full | 1 | **196** | 45.6 | 47.0 | 68.0 | 106 |
| | 2 | **159** | 27.7 | 23.9 | 40.4 | 23.7 |
| | 4 | **93.7** | 26.6 | 31.5 | 21.6 | 14.2 |
| | 8 | **53.5** | 32.1 | 31.4 | 16.2 | 10.9 |
| | 16 | **49.7** | 36.7 | 39.2 | 19.0 | 9.92 |
| | 32 (oversubscribed) | **75.8** | 34.0 | 39.0 | 20.3 | 11.1 |
| | 64 (oversubscribed) | **52.9** | 35.2 | 35.5 | 18.7 | 9.81 |

None of these allocates. Vyukov's many-to-1 figure at 16 threads (12.2) is well below phase 1's 42.6; at that
count, the hybrid cores make runs vary a lot.

**SCQ is 3–5× slower than Vyukov in every mix and at every thread count.** On one thread, and in many-to-1 at 8 or
more threads, it is slower than `Channel`.

- **The cost is structural.** An item costs two ring operations each way, about eight atomic read-modify-writes per
  enqueue-dequeue pair, against Vyukov's two compare-and-swaps.
- **Many-to-1 collapses.** Many producers polling the nearly empty free ring keep invalidating the entries that the
  one consumer is returning.
- **The spin helps a little,** most in the 1-to-1 and oversubscribed cases.
- **The paper never compares SCQ with a Vyukov-style ring.** Its baselines are Michael–Scott, a combining queue,
  LCRQ, WFQueue and NCQ.

BenchmarkDotNet, one thread, per item (an enqueue and a dequeue):

| Operation | Burst of 1 | Burst of 1,024 |
| --- | ---: | ---: |
| Vyukov `TryEnqueue`, `TryDequeue` | **9.96 ns** | 15.9 ns |
| Vyukov `TryEnqueue`, `TryDequeueRange` of 64 | 13.1 ns | **9.31 ns** |
| SCQ | 42.3 ns | 42.5 ns |
| SCQ + spin | 43.9 ns | 42.3 ns |
| `Channel.CreateBounded` (baseline) | 26.0 ns | 24.6 ns |
| `ConcurrentQueue` (unbounded) | 9.86 ns | 15.5 ns |

**Latency is where SCQ wins.**

- **How it was measured.** The runner has a `--latency` option. Each thread times the first call of every batch of
  64 with `Stopwatch.GetTimestamp`, and the times go into a log-linear histogram per thread.
- **Resolution.** The timer's resolution is 100 ns, so "0.1" means at most a tick.
- **The cleanest comparison.** In producer-consumer mixes, most timed calls are instant "full" or "empty" answers, so
  their percentiles say little. The every-thread mix is mostly successful calls, so it compares best.

p99 / p99.9 latency of one call in that mix, in µs:

| Threads | Vyukov | SCQ | SCQ + spin | `Channel.CreateBounded` | CQ + count |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 2 | 0.1 / 9.6 | 0.3 / 0.4 | 0.3 / 0.4 | 2.3 / 5.8 | 0.3 / 0.6 |
| 4 | 0.5 / 25.6 | 0.4 / 0.4 | 0.4 / 0.4 | 4.8 / 9.5 | 1.4 / 2.7 |
| 8 | 3.9 / 66.1 | 0.4 / 0.6 | 0.5 / 0.7 | 6.0 / 198 | 13.9 / 45.1 |
| 16 | 25.6 / 93.9 | **0.8 / 1.0** | 0.7 / 1.0 | 6.0 / 486 | 6.6 / 72.3 |
| 32 (oversubscribed) | 1.5 / 56.1 | **0.6 / 0.8** | 0.7 / 0.9 | 5.8 / 1,229 | 6.1 / 57.4 |
| 64 (oversubscribed) | 2.5 / 56.3 | **0.6 / 0.9** | 0.6 / 0.9 | 5.8 / 3,072 | 12.8 / 134 |

The many-to-many mix tells the same story. At 8 threads, p99.9 is 32.4 µs for Vyukov, 1.7 for SCQ and 205 for
`Channel`.

**SCQ never waits, so its slowest calls are about 1 µs. Vyukov's slowest 0.1% take tens of µs from 4 threads up.**
Those calls are its waits for a half-finished operation plus `Backoff.Spin`. Both queues stay far below `Channel`'s
tail.

**The backoff cap** (phase 1's open question 2). Vyukov alone, in the every-thread mix, 3 one-second runs, with the
cap rebuilt each time:

| Cap (iterations) | Throughput, 8 / 16 threads | p99, 8 / 16 threads (µs) | p99.9, 8 / 16 threads (µs) |
| ---: | ---: | ---: | ---: |
| 64 | 31.7 / 30.0 | 8.0 / 9.3 | 22.8 / 24.7 |
| 256 (current) | 64.4 / 56.8 | 2.5 / 2.5 | 55.5 / 54.8 |
| 1,024 | 104 / 113 | 0.5 / 0.5 | 85.8 / 86.9 |

The results:

- **A longer cap buys throughput and a better p99, at the cost of p99.9.** It makes more threads give way, so more
  calls succeed at once and a few wait much longer.
- **Not all of the tail is backoff.** Even at 64, Vyukov's p99.9 stays above 20 µs.
- **The cap stays 256.** Phase 2 should weigh this table for the hash table's writes, which share `Backoff`.

**Recommendation: keep Vyukov's ring as the public `LockFreeBoundedQueue<T>`, and don't switch to SCQ.**

- **Switching costs throughput.** SCQ is 3–5× slower everywhere and slower than `Channel` in some mixes.
- **Switching costs guarantees.** It loses `TryPeek`, the atomic `TryDequeueRange`, the linearizable `IsEmpty` and
  the O(1) `Count`.
- **It trades one guarantee for another rather than adding one.** It gains strict lock-freedom but loses
  linearizable "full" answers.
- **D6's test isn't met.** SCQ doesn't win at 8 or more threads.
- **What SCQ offers is a short tail.** Its p99.9 under contention is about 1 µs, against Vyukov's 10–94 µs.

The user decides two things:

1. **The name.**
   - Option a: keep `LockFree` with the documented wait. This is what `ConcurrentQueue` and crossbeam's
     `ArrayQueue` do, and the tables above now measure the wait's cost.
   - Option b: reserve the name for strictly lock-free types, and rename or reword the bounded queue.
2. **What happens to SCQ.**
   - Option a: delete it, as D6 says for a loser.
   - Option b: keep it internal for phase 6 as a latency-first option, for example a second type or a constructor
     option for callers who care more about the worst call than the average.

**Decided by the user, 2026-12-19:**
1. Option a: keep the `LockFree` name, defined in D1, with the wait documented in the queue's XML docs and README
   section.
2. Option a: delete SCQ. It was deleted, and remains in commit `6a2e1ce`.

**Coyote is deferred (the user's decision).** The phase 0 spike showed Coyote 1.8.0 working on .NET 11. It is not
adopted for now, and the stress runner and linearizability checker remain the concurrency tests. The decision can be
revisited before a phase whose bugs random stress finds rarely. The IsSafe mutation above is an example of that kind
of bug.

## Phase 2 result

The engine, `LockFreeHashTable<TKey, TState, TPolicy>` (`Internal/LockFreeHashTable.cs`, with the mixer in
`Internal/HashMixer.cs`), and `LockFreeHashSet<T>` on it (`LockFreeHashSet.cs`, `.Enumeration.cs` and
`.Diagnostics.cs`). The set has `Add` (returns `bool`), `Contains`, `Remove`, `TryGetValue(equalValue, out
actualValue)`, `Count`, `IsEmpty`, `Clear`, `ToArray`, `CopyTo`, a struct enumerator, `Comparer`,
`GetAlternateLookup<TAlternate>` and `TryGetAlternateLookup`, and implements `IReadOnlySet<T>` (it first had
`ICollection<T>` too, removed because `ToList()` and `OrderBy` weren't safe during writes).
XML docs on every member give its linearizability, progress guarantee and allocations. It has `DebuggerDisplay`, a
debugger proxy, `CheckInvariants`, a sample (a crawler's seen set and interning) and a README section. The dictionary
(phase 3) hasn't started.

**Strictly lock-free.** No member of the set waits for another thread, during a resize or a `Clear` included. A
thread retries only because another thread's compare-and-swap succeeded, so the set needs no entry in D1's list of
waits. How a migration achieves that changed after the first version of this phase (see the
[growth follow-up](#phase-2-follow-up-growth)). Now a key's entry is shared by the old table and the new one, and
its state carries the generation of the newest table it is in. Copying a live entry raises that generation by
compare-and-swap and places the same entry in the new table; a dead entry is marked `Moved` (terminal) instead. A
thread that finds an entry mid-copy therefore uses its state at once: it never waits for the copier, never looks in
the next table before the key is there, and (unlike Click's design, which the first version followed) never has to
copy anything itself.

**The engine's shape, for phase 3.** `TState` is the state kept in each entry; the dictionary's will be a
reference (the value, or a box for a struct value) where the set's is an `int`. Three static-abstract struct
interfaces make the set pay nothing for values:

- `ILockFreeHashPolicy<TState>`: how a state is read, swapped and compared (`Same`, identity for a reference
  state), which states are live, the terminal `Moved` state, and a state's generation (read it, or replace it).
- `ILockFreeHashKey<TKey>`: a key to look for (hash, `Matches`, `ToKey`). It may be a `ref struct`, so alternate
  lookups (a `ReadOnlySpan<char>` against `string` keys) don't allocate.
- `ILockFreeHashUpdate<TState>`: what a write does (`TryCreate` for an absent key, given the table's generation,
  and `TryUpdate` from a current state, keeping its generation). `Add` and `Remove` are two small structs;
  `TryUpdate`, `AddOrUpdate` and `GetOrAdd` will be others.

For the set, the generation shares the `int` with the present bit. The dictionary's state is a reference, so the
generation has to live in the object the state points to: a small box of value and generation per write, which
`ConcurrentDictionary` also allocates for values it can't write atomically. Raising the generation during a copy
then allocates a box per live key, as Click's `Prime` wrapper does. Phase 3 should measure that against a
separate generation field. (Phase 3 found that a separate field can't work, and packs small values into a `long`
state instead: see the [phase 3 result](#phase-3-result).)

**Deviations from the plan:**

- **The fingerprint array was tried and dropped.** A variant B kept, per slot, the entry, its hash and its state
  in a 16-byte struct, with entries immutable and shared between tables (so a copy allocated nothing). It skipped
  other keys without reading their entries, which made misses in a million-key set up to 16% faster, but at 1,000
  keys hits were 23% and misses 47% slower, the 90/9/1 mix ran 20% slower on one thread and 30% slower on 16, and
  it used 8 to 20 more bytes per key. The plan's layout (a slot is a reference to an entry holding hash, key and
  state) stayed. Figures below.
- **The engine is `<TKey, TState, TPolicy>`, not `<TKey, TValue, TPolicy>`.** It knows only states; the
  dictionary's value lives in its state, as the plan's State paragraph already said.
- **A slot is never empty after a migration starts.** Copying a null slot seals it (a shared `Sealed` entry), so
  new keys go to the new table and a null always means absent.
- **Growth sizing.** A load growth doubles while a quarter of the table is live, and otherwise copies into a table
  of the same size, which clears the tombstones. A first version sized the new table as the live count × 4,
  rounded up to a power of two. Before it doubles, the count is confirmed against the table's own slots (up to 1,024
  of them), as a striped count read while others write can be far too high. Because the trigger is checked only after a
  collision (next point), it could fire
  just past a power of two and quadruple the table, which showed up as 50–60% more memory per key in some runs.
- **The load trigger is checked only after a collision**, or in tables of 64 slots or fewer. Summing the striped
  counter costs a pass over its cells, and with a good mixer collisions only become common near the trigger.
- **Reprobe limit `16 + length / 8`** slots (Click's is `10 + length / 4`). A probe-limit growth doubles
  only if half of the probe path is live. It used to double always, and a few keys under many writers grew a table to
  thousands of times the size it needed: see [After the review](#after-the-review).
- **Nobody but the copiers copies.** The brief said a thread that meets a frozen slot copies it, as in Click's
  design, and the first version did, so a lookup could write the new table and allocate. With shared entries
  there is nothing to finish: lookups never write, and the plan's "no writes to shared memory" holds throughout.
- **Enumeration walks only the tables that existed when it started.** The plan said "the table that was current
  at the start". Following `Next` without a bound let one enumeration run for 29 seconds under a stream of
  migrations (found by the stable-keys stress test; a regression test now starts a migration at every step).
  Every key present at the start has its slot in one of those tables. The cursor holds those tables' slot arrays, not
  the tables, so an enumerator left open doesn't keep later ones.
- **Re-adding keeps the first instance.** A slot's key never changes, so re-adding an item equal to a removed one
  keeps the removed instance until the table is next copied: `TryGetValue` and enumeration return that one where
  `HashSet<T>` would return the newer. Documented on `Add`.
- **`Clear` counts down per item** as the copy drops it, rather than resetting the counter, so a write racing with
  it keeps `Count` exact once all writes stop.
- **No backoff.** A lost compare-and-swap on a state is retried at once from the state the winner wrote, and a
  lost claim moves to the next slot, so there is nothing for `Backoff` to wait for. See the open questions.
- **Writers help only the root's migration**, and `Clear` finishes older migrations first, so tables are copied
  oldest-first. A placement that finds its probe path in the new table full moves the entry on to the table after
  (raising its generation again); only a very poor hash gets there. If that table were one `Clear` is emptying,
  the entry would be marked `Moved`: kept for safety, but it can't happen, because `Clear` installs its table only
  after every older copy is done. (Both paths were revisited after phase 6: see [the copy paths](#open-item-the-copy-paths-into-a-migrating-table).)

**Tests** (85 new, plus the sample's smoke case; 1,520 in all; the full suite passed three times in Debug and
twice in Release, after `-warnaserror` builds of the whole solution in both):

- `LockFreeHashSetTests` (31): constructors, comparer, `null` as an item, slot reuse, `TryGetValue` returning
  the set's instance, alternate lookups (default `string`, `OrdinalIgnoreCase`, a comparer without one refused),
  enumeration tolerating writes, an enumeration that ends even when every step starts a migration, `Reset`,
  `CopyTo`, not being an `ICollection<T>`, the set comparisons, argument checks, the debugger view. Hashing:
  200,000 sequential `int` keys and strided keys (no key further than 32 slots from home, mean under 1), a constant-hash comparer,
  and a tombstone-heavy churn that never grows a 16-slot table. A migration left part-way finishes by itself.
  `Clear` returns to the starting size.
- `LockFreeHashSetModelTests` (27): 30,000 random operations against `HashSet<T>` for `int` key spaces of 4 to
  1,000,000 × 3 seeds, strings under `OrdinalIgnoreCase`, struct tuples and `null`, with migrations left part-way
  at random and `CheckInvariants` every so often. `CheckInvariants` checks every table in the chain: slot states,
  hashes, no key twice in a table, probe distances within the limit with no gap, `Moved` only in migrating tables,
  every entry of a table that isn't migrating at its generation, every entry of a copied table moved on, every
  moved-on entry placed in the table its generation names, and `Count` against the live entries.
- `LockFreeHashSetConcurrencyTests` (27):
  - churn (8): 2 to 16 threads on 4 to 100,000 shared keys plus fresh keys mostly removed again, so the table
    grows from 8 slots and is copied over and over (two cases with the hooks on, two where a monitor also starts
    same-size migrations at random). Per key, adds minus removes is 0 or 1 and matches `Contains`; `Count` is
    exact once the threads stop.
  - stable keys (5): 500 keys never removed are always found by readers while writers churn and migrate.
  - one key, one slot (4): 2 to 8 threads add the same 64 keys, 300 rounds from a table on the edge of a resize:
    no table in the chain ever holds a key twice.
  - `Clear` (2): writes racing with `Clear` are either cleared or kept, never half-done, and `Count` is exact.
  - linearizability (8): 2,000 histories each, 3 or 4 threads of 8 to 10 operations on 2 or 3 keys, every run
    starting from a set on the edge of a resize, half with a migration already installed, some with `Clear` and
    some with further migrations started at random. 0 violations in 16,000 histories. The checks have teeth. In the
    first version, a reader that followed a frozen entry without copying it failed 8 cases, and a copy that
    overwrote a newer entry 7. In the current one: a late copier that ignores generations (and marks an entry moved
    after it was placed) failed 20 of the 85 hash-set tests; a reader that takes `Moved` for absent, 14; placement
    that isn't idempotent, 33; and a copier that leaves placing to whoever raised the generation (who may have
    stalled), 11 and 14 of the 27 concurrency tests in two runs.
- The IL no-lock test covers the set, the engine and the mixer. The sample's key output is pinned.

**Not run: ARM64.** Still no ARM64 machine, so the suites have run only on x64. The phase 1 note stands, and phase
2 adds to it: claims and state changes are `Interlocked.CompareExchange`, every read of a slot, a state or `Next`
is `Volatile.Read`, and an entry is fully built before the compare-and-swap that publishes it.

**Benchmarks** of the first version (the [growth follow-up](#phase-2-follow-up-growth) has the current figures),
on the same machine (6 performance, 8 efficiency and 2 low-power cores), .NET 11.0.1, workstation GC, `int` keys. Throughput runner, median of 5 one-second runs, operations per µs, on a set prefilled
with 2¹⁹ of 2²⁰ keys picked at random:

| Workload | Threads | LockFreeHashSet | `ConcurrentDictionary<int, byte>` | `lock` + `HashSet<int>` | Against `ConcurrentDictionary` |
| --- | ---: | ---: | ---: | ---: | ---: |
| 90/9/1 (`Contains`/`Add`/`Remove`) | 1 | 17.8 | 21.0 | **33.5** | 0.85× |
| | 2 | **40.0** | 35.7 | 25.4 | 1.1× |
| | 4 | **91.8** | 76.9 | 16.3 | 1.2× |
| | 8 | **177** | 131 | 18.3 | 1.4× |
| | 16 | **266** | 156 | 11.9 | 1.7× |
| | 32 | **279** | 149 | 10.3 | 1.9× |
| | 64 | **261** | 144 | 12.5 | 1.8× |
| 50/25/25 | 1 | 17.0 | 7.04 | **33.2** | 2.4× |
| | 2 | **29.4** | 13.4 | 20.6 | 2.2× |
| | 4 | **50.3** | 21.3 | 12.9 | 2.4× |
| | 8 | **108** | 25.8 | 7.32 | 4.2× |
| | 16 | **177** | 28.4 | 6.74 | 6.2× |
| | 32 | **184** | 32.2 | 9.52 | 5.7× |
| | 64 | **176** | 31.5 | 8.53 | 5.6× |
| 50/25/25 plus a thread polling `Count` | 2 | **14.1** | 1.22 | 12.9 | 12× |
| | 4 | **42.6** | 3.49 | 9.47 | 12× |
| | 8 | **92.3** | 5.50 | 6.58 | 17× |
| | 16 | **127** | 12.8 | 7.22 | 10× |
| | 64 | **115** | 11.2 | 8.10 | 10× |
| Growth from empty, sequential keys | 1 | 3.58 | 6.43 | **48.4** | 0.56× |
| | 4 | 4.81 | 6.07 | **23.9** | 0.79× |
| | 8 | 5.64 | 6.21 | **19.4** | 0.91× |
| | 16 | 5.03 | 6.02 | **19.0** | 0.84× |
| | 64 | 3.68 | 5.58 | **17.3** | 0.66× |

Allocation in the mixes is 0.2–3 bytes per operation for the set and 1–5 for `ConcurrentDictionary`; growing
costs 104–218 bytes per key added against 109–168.

The one loss that matters is growth. The growth mix adds sequential keys, which `ConcurrentDictionary` and
`HashSet` place in consecutive buckets while the mixer scatters them; with random keys (BenchmarkDotNet, below)
the set grows 9–21% faster than `ConcurrentDictionary`. Either way, each resize allocated a new entry for every
live key, because the entry held the state, and the set scaled little when growing (3.6 to 5.6 adds per µs). The
follow-up below fixed most of that.

Latency of one `Add` while sets grow, p99 / p99.9 in µs (`--latency`, 3 runs):

| Threads | LockFreeHashSet | `ConcurrentDictionary<int, byte>` | `lock` + `HashSet<int>` |
| ---: | ---: | ---: | ---: |
| 1 | 0.4 / 28 | 0.1 / 4.0 | 0.1 / 0.2 |
| 4 | 0.5 / 37 | 0.3 / 410 | 4.2 / 7.8 |
| 16 | 3.7 / 147 | 4.5 / 13,107 | 5.8 / 614 |
| 64 | 128 / 42,598 | 10,650 / 27,853 | 1,382 / 3,277 |

The 28 µs on one thread is a write that copies a whole 1,024-slot chunk. At 4 and 16 threads the set's slowest
calls are 10–90× shorter than `ConcurrentDictionary`'s, whose resize takes every lock. At 64 threads on 16
processors, preemption dominates every column.

BenchmarkDotNet, one thread, pinned to the performance cores, per operation (1,000 / 1,000,000 keys):

| Operation | LockFreeHashSet | `ConcurrentDictionary` | `HashSet` |
| --- | ---: | ---: | ---: |
| `Contains`, present | 1.93 / 7.96 ns | 1.22 / 6.65 ns | 1.83 / 5.24 ns |
| `Contains`, absent | 2.24 / 7.46 ns | 1.08 / 5.08 ns | 1.61 / 4.57 ns |
| `Remove`, then `Add` | 29.4 / 33.5 ns, 0 B | 38.8 / 47.4 ns, 40 B | 5.64 / 11.5 ns |
| Add 1,000 / 1,000,000 keys from empty | 55.1 µs / 267 ms | 60.7 µs / 338 ms | 5.19 µs / 25.6 ms |

A first run of this class looked up only 1,000 distinct keys at 1,000 keys while counting 4,096 operations, so
its 1,000-key hit and `Remove`-then-`Add` figures were about 4× too low; fixed before these runs.

The fingerprint variant (B), measured in the same process as A (the kept layout) and `ConcurrentDictionary`,
pinned to the performance cores, per lookup (1,000 / 1,000,000 keys; the 1,000-key figures have the 4× error
above, equally for all three):

| | A (kept) | B (fingerprint) | `ConcurrentDictionary` |
| --- | ---: | ---: | ---: |
| Hit | 0.48 / 8.09 ns | 0.59 / 7.66 ns | 0.31 / 7.43 ns |
| Miss | 2.43 / 6.71 ns | 3.57 / 5.61 ns | 1.08 / 5.23 ns |

In the throughput runner (same run, 1 / 16 threads): 90/9/1, A 23.2 / 277 against B 18.5 / 194; 50/25/25, A
15.9 / 164 against B 16.0 / 161. Memory per `int` key: B 57–80 bytes, A 49–60.

Memory per key once built (`-- memory`: live heap after a full compacting collection, keys not counted; the same
for `int` and `string` keys):

| Keys | LockFreeHashSet | `ConcurrentDictionary<T, byte>` | `HashSet<T>` |
| ---: | ---: | ---: | ---: |
| 1,000 | 48.6 B | 109 B | 31.0 B |
| 100,000 | 53.0 B | 52.9 B | 25.0 B |
| 600,000 | 60.0 B | 58.7 B | 17.9 B |
| 1,000,000 | 48.8 B | 51.2 B | 22.3 B |

**Open questions:**

- **Instance kept on re-add.** Swapping the entry on re-add would return the newer instance, but breaks "a slot's
  key never changes". Leave it documented, or have the dictionary (whose `TryUpdate` changes only the value) be
  the reference?
- **Memory.** 49–60 bytes per `int` key against 51–59 for `ConcurrentDictionary` (109 at 1,000 keys, where its
  per-processor lock array dominates).
- **The backoff cap (from phase 1).** The set's numbers don't bear on it: the set never spins, and its write mixes
  scale to 16 threads without any backoff. It stays a question for the bounded queue alone.
- **Growth.** Settled by the follow-up below, apart from sequential keys on one thread.
- **The `Count` cost on writes.** `Remove` then `Add` is 29 ns where `HashSet` is 5.6: two compare-and-swaps on
  the state and two interlocked increments of the striped counter. A counter cell owned by one thread could drop
  the latter.
- **A migration's tail.** Once every chunk is claimed, a thread that finds a chunk not marked done copies it again
  rather than wait for its owner. That is what keeps it lock-free, but a slow owner means chunks copied twice.
  Rare in the runs; not measured.

## Phase 2 follow-up: growth

Done on 2026-12-20, before phase 3, because growth was the set's one clear loss and the dictionary would inherit
it.

**Where the time went.** A temporary probe added 2²⁰ `int` keys to one set on one thread and compared a set that
grows from empty with one presized to hold them all (ns per add, sequential / random keys):

| | Presized | Growing | GC pauses while growing | Collections (gen 0 / 1 / 2) |
| --- | ---: | ---: | ---: | ---: |
| First version | 89 / 100 | 181 / 229 | 47 / 88 ms | 7 / 6 / 2 |
| Variant B (shared immutable entries) | 136 / 189 | 162 / 172 | 37 / 54 ms | 3 / 2 / 1 |
| Shared entries with generations (now) | 86 / 103 | 148 / 177 | 29 / 46 ms | 3 / 2 / 1 |
| `ConcurrentDictionary` | 55 / 158 | 137 / 334 | 61 / 114 ms | 9 / 8 / 2 |
| `HashSet` | | 12.5 / 37 | 0.6 / 1.0 ms | 1 / 1 / 1 |

Growing cost the first version 92–129 ns per add on top of the presized cost, and a third to a half of that was
garbage collection. Each resize allocated a new entry for every live key and left the old ones as garbage in older
generations. Variant B, whose copies allocated nothing, paid almost nothing to grow, but its 16-byte slots made
every add dearer.

**The change.** Entries are shared between tables, as in variant B, but keep their 8-byte slots and mutable
state. The freeze-copy-mark protocol became a generation in the state:

- Each table has a generation, one more than the table before it (modulo 2³⁰). A new entry takes its table's
  generation.
- Copying a slot moves a live entry on by raising its generation to the next table's (one compare-and-swap), then
  places the same entry there (claiming a slot, idempotently). A dead entry is marked `Moved`, which is terminal.
- Generations only rise, so a late or repeated copier can't confuse an old state with a new one. A copier that
  finds the generation already raised places the entry itself, in case whoever raised it stalled.
- An entry's state is the key's current state, whichever table it was found through. Readers just use it, and
  writers update the shared entry in place. Only `Moved`, a sealed slot or the reprobe limit send a thread on to
  the next table.
- A placement whose probe path in the next table is full (a very poor hash) moves the entry on to the table after
  that, raising its generation again.

Two side effects: readers never copy and never write (see the deviation above), and a migration allocates only
the new table.

Also tried, and dropped because the difference was within noise (144 against 148, 182 against 177): adding a
chunk's claims to the new table's counter once per chunk rather than once per key.

**Results** (same machine; the first-version figures are from the phase 2 run above, the others from one run on
2026-12-20, in which `ConcurrentDictionary` also ran up to 30% faster than before, so compare ratios):

| Growth from empty, sequential keys | Threads | First version | Now | `ConcurrentDictionary` now | Against it, before → now |
| --- | ---: | ---: | ---: | ---: | ---: |
| Adds per µs | 1 | 3.58 | 5.00 | 5.84 | 0.56× → 0.86× |
| | 2 | 4.12 | 6.25 | 5.45 | 0.66× → 1.1× |
| | 4 | 4.81 | 7.34 | 5.26 | 0.79× → 1.4× |
| | 8 | 5.64 | 8.03 | 5.46 | 0.91× → 1.5× |
| | 16 | 5.03 | 7.60 | 6.15 | 0.84× → 1.2× |
| | 32 | 4.09 | 7.38 | 5.61 | 0.71× → 1.3× |
| | 64 | 3.68 | 5.86 | 5.61 | 0.66× → 1.0× |

- **Allocation while growing:** 64–105 bytes per add, down from 104–218 (`ConcurrentDictionary`: 112–177).
- **Latency while growing,** p99.9: 26 µs at 1 thread (was 28), 31 at 4 (37), 94 at 16 (147), against
  `ConcurrentDictionary`'s 4.7, 691 and 14,746.
- **BenchmarkDotNet, one thread, random keys:** adding 1,000 keys takes 46.9 µs (was 55.1), and 1,000,000 take
  222 ms (was 267), with 63 MB allocated (was 95). `ConcurrentDictionary` takes 57.1 µs and 332 ms.
- **Unchanged:** lookups (1.81 / 7.49 ns present, 2.07 / 6.86 ns absent at 1,000 / 1,000,000 keys), memory per key
  (48.7–60.0 bytes), and the other mixes, within run-to-run noise.

**Still behind:** `HashSet<T>` under a lock grows 2–8× faster, and on one thread `ConcurrentDictionary` is still
ahead with sequential keys (0.86×). Both put key *n* in bucket *n*, while the mixer scatters sequential keys over
the table: presized, the set pays about 85 ns per add where `HashSet` pays 12.5, and scattered writes to a 16 MB
table are the likely cause. The mixer is the brief's choice; one that kept runs of sequential keys together would
give up its protection against keys that share low bits.

**Tests:** unchanged in number, all passing (the full suite five times: three in Debug, two in Release).
`CheckInvariants` now also checks generations and that every moved-on entry is placed where its generation says.
Four mutations of the new protocol were each caught (see the test list above).

## Phase 3 result

Done on 2026-12-20. `LockFreeDictionary<TKey, TValue>` is on the engine with `ConcurrentDictionary`'s whole public
surface: values, `TryUpdate`, both `TryRemove`s, three `GetOrAdd` and three `AddOrUpdate` overloads (the `TArg`
ones take `ref struct` arguments), `Keys`, `Values`, `ToArray`, and the alternate lookup. Factories run outside the
table and may run more than once, as in `ConcurrentDictionary`.

**Gate: passed for small values, failed for the rest.** With `int` values the write gates pass by a wide margin
(3.0× on the write-heavy mix and 13× on the `Count`-polling mix at 8 threads), and the read-heavy mix is within
10% from 2 threads up, but **0.87–0.90× at 1 thread** in three runs: a narrow miss of "within 10% at every thread
count". With values that can't be packed (`long`, references, larger structs) it fails outright: 0.17–0.38× of
`ConcurrentDictionary` on the read-heavy and write-heavy mixes, 0.05–0.22× on `AddOrUpdate` counting, and
0.32–0.40× growing; it still beats it (1.4× at 8 threads) only while a thread polls `Count`. (Removes of such values have since stopped allocating; see "Open item: larger dictionary values".) Whether to ship it on these terms is the user's call; the README documents
both representations, and says plainly to use `ConcurrentDictionary` for large or reference values.

| `<int, int>` against `ConcurrentDictionary<int, int>` | 1 | 2 | 4 | 8 | 16 | 64 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 90% `TryGetValue`, 9% set, 1% `TryRemove` | 0.90× | 0.92× | 0.96× | 0.98× | 1.3× | 1.3× |
| 50% `TryGetValue`, 25% set, 25% `TryRemove` | 1.1× | 1.3× | 2.0× | **3.0×** | 4.8× | 5.1× |
| The same, plus a thread polling `Count` | | 8.9× | 11× | **13×** | 12× | 8.6× |
| 50% `TryGetValue`, 50% `AddOrUpdate(+1)` | 0.98× | 1.0× | 1.0× | 0.98× | 1.0× | 1.0× |
| Growth from empty | 0.96× | 1.1× | 1.4× | 1.7× | 1.3× | 1.0× |
| `<int, long>` (boxed), read-heavy mix | 0.38× | 0.33× | 0.25× | 0.17× | 0.17× | 0.18× |
| `<int, long>` (boxed), write-heavy mix | 0.31× | 0.25× | 0.26× | 0.28× | 0.31× | 0.35× |

**Deviation: the value lives in the state, and packing it decides the speed.** The plan assumed "an entry per key,
and a box per update for struct values" (see Risks). That is what the first version did, for every value: an
immutable state object holding the value, presence and generation, replaced on each write. They have to change
together, because a copier decides between "removed, so mark it moved" and "live, so raise its generation" from
one read; with the generation in a separate field, a write landing between a copier's two reads could leave a
moved entry in a table with no next one. The alternative, Click's Prime box, allocates on every copy, which the
growth follow-up had just removed.

That first version failed the gate badly: 0.40× on the read-heavy mix at 1 thread, 0.18× at 8, and 0.32× on the
write-heavy mix at 8. A probe at 8 threads on the read-heavy mix found 997 ms of GC pause in 2 s (against 268 ms
for `ConcurrentDictionary`): each write puts a new young object into an old entry, so every gen 0 collection scans
the card table and promotes live states, and the replaced ones die in gen 2. Reads also took one more pointer
chase.

The fix is a second representation, chosen per `TValue` by a JIT-time constant: when `TValue` holds no references
and is at most 4 bytes, the state is a `long`. Bit 0 is "present", `Moved` is exactly 2, bits 2–31 hold the
generation and bits 32–63 the value's bytes. Writes allocate nothing, reads take the value from the entry, and
an equal state means an equal value, so ABA is harmless. Every operation is a generic method over the
representation (`IStates<TState>`), so both share one implementation and every test runs against both. Nothing
larger fits: .NET has no 128-bit compare-and-swap, and the generation needs the spare bits.

**Single-thread costs** (BenchmarkDotNet, `<int, int>`, 1,000 / 1,000,000 keys): reads are 2.14 / 8.27 ns
against 1.14 / 7.53; setting a present key 8.44 / 14.1 against 16.3 / 22.5; `AddOrUpdate(+1)` 10.5 / 18.0
against 15.2 / 22.3; adding 1,000,000 keys 226 ms and 64 MB against 341 ms and 102 MB. Memory per key once built is
the set's (48.7–60.0 bytes), against 51.2–110 for `ConcurrentDictionary`.

**The 1-thread read gap** is the engine's, not the dictionary's: the set shows the same 0.91×. See "Open item:
single-thread reads" below: three ways of shortening the lookup were measured, and none was kept.

**Tests:** about 30 API tests (including a reflection test that `ConcurrentDictionary`'s members all have
counterparts and that packing is chosen as documented), model tests against `Dictionary`, five stress tests (no
lost `AddOrUpdate` increment through resizes and removals; stable keys keep their values while the table migrates;
racing adds agree on one winner; `Clear` loses no write halfway) and a linearizability test over every operation
through resizes and `Clear`. The model and concurrency tests run once with `int` values (packed) and once with
`long` (boxed): 131 dictionary tests in all. Seven mutations were each caught by 32–81 of them: a replace that
ignores which state it expected, state reuse across generations, growth that drops a packed or a boxed value, a
packed generation read off by a bit, a value-matched remove that doesn't compare, and a revive with the wrong
generation. The set's enumerator and diagnostics now share the engine's cursor and invariant checks with the
dictionary.

**Still outstanding:** the ARM64 stress run asked for before phase 3. There is no ARM64 machine here, so the set
and the dictionary have only run on x64, whose memory model is stronger.

## Phase 4 result

Done on 2026-12-20. `LockFreeStack<T>` is a Treiber stack with Hendler, Shavit and Yerushalmi's elimination array
and `ConcurrentStack<T>`'s whole public surface, plus span overloads of the range methods and a struct enumerator.
Every member is linearizable, `Count` and the snapshots included, and the stack is strictly lock-free: no D1
exception is needed.

**Gate: passed.** On even push and pop it does 4.2× `ConcurrentStack`'s work at 8 threads, 2.7× at 16, 1.8× at 32
and 2.0× at 64 (at least 1.5× asked), 1.01× at 1 thread and 1.47× at 2 (within 10% asked).

| Against `ConcurrentStack<T>` | 1 | 2 | 4 | 8 | 16 | 32 | 64 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Even `Push` and `TryPop` (the gate) | 1.01× | 1.47× | 2.3× | **4.2×** | **2.7×** | **1.8×** | **2.0×** |
| Every thread pushes, then pops | 1.0× | 1.6× | 3.3× | 4.0× | 2.6× | 2.1× | 2.3× |
| 2/3 `Push`, 1/3 `TryPopRange` of 2 | 1.0× | 1.6× | 1.9× | 2.6× | 1.9× | 0.77× | 0.54× |
| Half `Push`, half `TryPopRange` of 8 | | 1.9× | 3.4× | 3.4× | 3.5× | 1.4× | 0.71× |

On one thread both cost 18.6 ns for a push and a pop, with one 32-byte node per push.

**Deviations from the design above.**

- **A per-thread contention hint.** The design sends a call to the array only after it loses a compare-and-swap on
  the top. Measured that way, the stack passed at 8 threads (3.9×) but fell to 1.1–1.7× from 12 threads up: every
  call still began on the hot word. Now a thread whose last call lost a race goes to the array first. One call of
  memory is enough; four cost up to half the throughput at 2 to 8 threads. The hint is a thread-static, so it
  follows a thread from one stack to the next; at worst that sends one call to the array needlessly.
- **Pops don't wait.** A push offers its node and waits; a pop checks four adjacent slots and leaves. Hendler's
  exchanger is symmetric, but a pop has nothing to offer.
- **The wait adapts, between 1.4 and 6 µs** (32 to 128 checks of 45 ns), doubling when an offer is taken and
  halving when one times out. A fixed 6 µs wait made pushes with no pops to meet (the other threads pop ranges) run
  at 0.28–0.47× of `ConcurrentStack` at 8 and 16 threads. Letting it fall to 2 checks halved throughput at 2
  threads, because there the wait matters mostly as backoff that leaves the top to the other thread: at low thread
  counts much of the gain is a thread stepping aside, not elimination.
- **One slot per processor, up to 16,** each on its own cache line, allocated by the first contended call (about
  2 KB). Half as many slots cost about half the throughput at 8 threads.

**Costs, stated in the README and the XML docs.** At 2 and 4 threads the slowest 0.1% of calls take 11–12 µs, a
push waiting in the array, against about 4 µs for `ConcurrentStack`; from 16 threads up the two are alike. With 32
or 64 threads on 16 processors and mostly pushes, a waiting push holds a processor other threads need, and the stack
runs at 0.54–0.77× of `ConcurrentStack`.

**Tests:** 33 stack tests. API tests (including a reflection test that every `ConcurrentStack` member has a
counterpart, and argument checks that throw what `ConcurrentStack` throws); model tests against `Stack<T>` with
some calls forced through the array; stress tests on 2 to 16 threads checking that every tagged item comes out
exactly once and that snapshots are real states, plus one where every call goes through the array (96–98% of items
changed hands there); and linearizability runs over every member, half of them forced through the array. The IL
test now names every `LockFree*` type it must cover. Seven planted bugs were each caught: a failed withdraw taken
for a timeout (8 tests failed), a pop that takes whatever is in a slot (7), a contended push with a stale `Next`
(10), a range pop that leaves its last item (16), a contended pop answering "empty" after a missed exchange (4) and
a torn `ToArray` (1). The seventh, a range push that links its chain once, hung the stress tests rather than
failing them; since the [test timeouts](#test-timeouts) it fails 10 of them at their limit.

**Still outstanding:** ARM64, as for the earlier phases.

## Phase 5 result

Done on 2026-12-20. `LockFreeQueue<T>` is an unbounded first-in, first-out queue with `ConcurrentQueue<T>`'s whole
public surface. It is not LPRQ, as the design above planned, but the segmented "infinite array" of the Kotlin
channels row in [Queues](#queues) (also Ramalhete and Correia's FAAArrayQueue): a linked list of arrays whose head
and tail positions move by fetch-and-add, each cell used once, so neither an enqueue nor a dequeue needs a
compare-and-swap on its cell. `Enqueue`, `TryDequeue`, `TryPeek` and `IsEmpty` are linearizable; `Count` and the
snapshots are weakly consistent. A dequeue or peek can wait for an enqueue in flight at its cell, which D1 allows and
the XML docs and README state.

**Gate: passed.** On many to many (even `Enqueue` and `TryDequeue` picked at random) it does 3.6×
`ConcurrentQueue`'s work at 8 threads, 4.7× at 16, 4.3× at 32 and 4.0× at 64 (at least 1.3× asked), 1.08× at 1
thread and 2.1× at 2 (within 10% asked). Two costs sit outside the gate, and the README and XML docs state both:
on one thread an enqueue followed at once by a dequeue runs at 0.7–0.77× of `ConcurrentQueue` (13.4 ns against
9.4, as `ConcurrentQueue` reuses its one segment and this queue allocates 16 bytes per item); and with 64 threads on
16 processors the slowest 0.1% of calls took 2.7 ms, a dequeue waiting for a preempted enqueue (`ConcurrentQueue`:
160 µs). Up to 16 threads its slowest calls took under 4 µs, where `ConcurrentQueue`'s took up to 160 µs.

| Against `ConcurrentQueue<T>` | 1 | 2 | 4 | 8 | 16 | 32 | 64 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Many to many (the gate) | **1.08×** | **2.1×** | 2.6× | **3.6×** | **4.7×** | **4.3×** | **4.0×** |
| Every thread enqueues, then dequeues | 0.77× | 2.6× | 3.4× | 4.4× | 5.5× | 5.1× | 5.1× |
| Half the threads enqueue, half dequeue | | 0.94× | 1.7× | 2.2× | 3.1× | 3.0× | 2.3× |

**Why not LPRQ.** LPRQ's paper isn't open (ACM refused automated access, and the artifact on Zenodo is a zip that
wasn't downloaded without the user's permission), so the first build followed LCRQ (Morrison and Afek, 2013) with
the double-width compare-and-swap replaced as LPRQ does: rings of 1,024 cells, each a word of cycle and state
beside the item. An enqueue took a position by fetch-and-add, claimed its cell by compare-and-swap, wrote the item
and published it; a dequeue took a position, took the item, or burned an empty cell of an earlier cycle by
compare-and-swap; a ring that filled or starved was closed and a new one appended. It passed the many-to-many target
easily (3.1× `ConcurrentQueue` at 8 threads, 3.9× at 16, 3.4× at 32) but ran at 0.74–0.8× on one thread: three
atomics per enqueue and dequeue pair to `ConcurrentQueue`'s two. Replacing the cell's compare-and-swap by a plain
write (unsafe, timing only) brought one thread to 1.05×: that compare-and-swap was the whole gap. It is what lets a
ring be reused: a cell must be claimed because a late dequeue may still be burning it. Bigger rings (16,384 cells)
didn't help.

**The segmented queue** never reuses a cell, so an enqueue needs no claim: fetch-and-add on the tail, write the
item, mark the cell ready. A dequeue whose position is past the tail moves the tail beyond it by compare-and-swap
and marks the skipped cells, so no enqueue can take them, then answers "empty". That compare-and-swap happens only
on an empty queue. The cost is memory: a new segment per 1,024 items, about 16 bytes per `long` item, where
`ConcurrentQueue` reuses its segments while they don't fill.

**Deviations from the design above.**

- **Segments, not rings.** As above.
- **Segments start at 32 cells and double up to 1,024**, as `ConcurrentQueue`'s do, so a small queue stays small.
- **The next segment is linked at the middle.** The enqueue at a segment's middle position links the next one, so
  the enqueues that later find the segment full move on instead of racing to allocate. Without it, every enqueue that found a segment full allocated one and all but one were thrown away: 64–110
  bytes per operation at 8 threads or more instead of 8.3, and 5–15% less throughput.
- **Dequeues help the tail.** A dequeue that moves the head to the next segment first moves the tail there if it
  lags, as in Michael and Scott's queue; otherwise the head could pass the tail once segments were linked early.
- **Peeks and snapshots preserve the segment,** as `ConcurrentQueue` does: after one, dequeues in that segment
  leave their items in place rather than clear them. Without it a peek could return a cleared cell: the clear can
  become visible before the state that says the item is taken. The planted bug below shows it on x64. `IsEmpty` doesn't
  preserve the segment: it reads only cell states.
- **`Count` is O(segments)** and weakly consistent: it adds each segment's tail minus head.

**Tests:** 35 queue tests. API tests (including a reflection test that every `ConcurrentQueue` member has a
counterpart, and argument checks that throw what `ConcurrentQueue` throws); model tests against `Queue<T>` with
segments of 1, 2, 3, 8 and 1,024 cells; a test that dequeued items are released unless a peek has looked at the
segment; stress tests on 2 to 16 threads with boxed tagged items, checking that each comes out exactly once, in
each producer's order, and that no peek returns a cleared cell; and linearizability runs over every member but
`Count`, including one where most dequeues land past the tail. Eight planted bugs were each caught: an "empty"
answer past the tail that doesn't move the tail (8 tests failed), a skip that marks only its own cell (1, at the
watchdog's limit: dequeues waited forever on unmarked cells), a cell marked ready before its item is written (14), a
used-up segment taken for an empty queue (23), a head that passes the tail (7), a peek that ignores enqueues in
flight (4), an enqueue that drops its item when another thread links the next segment (23), and a dequeue that
clears its cell while a peek reads it (4).

**Still outstanding:** ARM64, as for the earlier phases; here the order that matters is the item's write before
the ready mark (a release store) and its read after (an acquire load).

## Phase 6 result

Done on 2026-12-21. `LockFreeBoundedQueue<T>` has a second constructor, `new(capacity,
singleProducerSingleConsumer)`, and an `IsSingleProducerSingleConsumer` property. `true` is a promise that no two
enqueues overlap and no two dequeues (single or range) do. Then the head and tail move by plain writes; the producer
writes the item and its stamp before it moves the tail (since 2026-12-23, after: see [After the
review](#after-the-review)), and the consumer frees the slot before it moves the head.
Neither side can find the other in flight, so `TryEnqueue`, `TryDequeue` and `TryDequeueRange` make one pass and
return: wait-free. `TryPeek`, `IsEmpty` and `Count` stay safe on any thread, and every operation stays linearizable.
The default queue is unchanged apart from `TryPeek`, which now checks the slot's stamp as well as the head after
reading the item (the consumer frees the slot before it moves the head).

**The gate.** The plan set none for this phase. I judged it by this one, which the user may change: each mode must
beat the default queue clearly in the workload it is for (one to one for both promises, many to one for a single
consumer, one to many for a single producer), and the default queue must be no slower than before.

**Result: one mode passes; two failed and were removed.**

| Items per µs (median of 3–5 runs) | Threads | Default queue | With the promise | |
| --- | ---: | ---: | ---: | ---: |
| One producer and one consumer | 2 | 97–100 | **256–258** | **2.6×** |
| Single consumer only: many to one | 2 / 4 / 8 / 16 | 101 / 86 / 73 / 30 | 43 / 38 / 37 / 22 | 0.4–0.7× |
| Single producer only: one to many | 2 / 4 / 8 / 16 | 99 / 73 / 66 / 14 | 40 / 34 / 26 / 7.9 | 0.4–0.6× |
| Single producer, in the one-to-one mix | 2 | 99 | 45 | 0.45× |
| Single consumer, in the one-to-one mix | 2 | 99 | 37 | 0.37× |

On one thread (BenchmarkDotNet, an enqueue and a dequeue per item) the mode takes 2.4 ns at a burst of 1 and 2.1 ns at
1,024, against 10.0 and 16.8 ns for the default queue: `Queue<T>`'s 2.1–2.2 ns. The slowest 1% and 0.1% of calls in
the one-to-one mix stayed at 0.1 µs (the timer's resolution), as for the default queue.

**Why the one-sided modes lost.** With one promise, only that side's index stops using compare-and-swap; the other
side still claims positions by compare-and-swap and can still wait. The first build freed (or published) before
moving the index, so the other side never waited for the single thread. Two variants followed: moving the index
first, as the default queue does, and moving it with an interlocked exchange. The exchange came closest, at about
0.5–0.6× of the default queue. With the flags set but the default code paths, throughput returned to the default
queue's, so the loss is in the one-sided paths themselves. My reading, not measured further: the plain store of
the index lets the contended side see a stale index more often, so it retries or backs off more, and it backs off
randomly, as D5's backoff does. With both promises there is no contended side, nothing to retry, and every atomic
is gone, which is where the 2.6× comes from. The one-sided modes were removed, as SCQ was in phase 1b; the XML docs
and README say why there are none.

**The default queue is no slower.** A/B runs of HEAD (8432e19) against this change on the same machine, alternating:
on one thread 9.6–9.9 ns against 9.7–10.1 ns at a burst of 1, and 16.8–17.1 against 16.8–17.6 at 1,024; with
dequeues in ranges of 64, 14.9–15.2 against 14.8–14.9 and 10.0–10.2 against 10.1–10.5. The multi-threaded mixes
agreed within run-to-run variation, which on this machine is large (HEAD itself gave 4.5 and 5.3 items per µs in two
of its many-to-many and pairs runs, against about 100 in the others). Every thread enqueuing then dequeuing on one
thread came out 1–2% lower in all three rounds (204–207 against 209–211).

**Deviations from the design above.**

- **A constructor flag, not a struct policy.** A struct type parameter would have changed the type's name or added
  a second type; the flag costs one predictable branch per call, which the A/B runs don't show.
- **One mode, not two.** As above.
- **Positions in use can exceed the capacity** in the mode, by the batch being dequeued: the consumer frees slots
  before it moves the head. The items in the queue never exceed it, and the diagnostics and stress test allow for
  it.

**Breaking the promise.** The XML docs and README say: items can be lost or returned twice, a call that finds a slot
in a state the promise rules out throws `InvalidOperationException`, the queue doesn't check every call, the contents
are then undefined, and no call hangs. A test checks each of these. It runs 20 × 100 ms with two producers, then
with two consumers, on a queue of 4. It asserts that nothing else is thrown, that no thread is still in a call 2 s
after being told to stop, and that something went wrong. In Debug: two producers lost 17 items and threw 21 times;
two consumers threw 20 times. In Release: two producers lost 8 and threw 21 times; two consumers returned 8 items
twice and threw 20 times. Every run threw. The test runs in Debug and Release: with both promises no call can wait,
so a broken run can't strand a thread. (With the one-sided modes it could, and the test for those had to be
Debug-only.)

**Tests:** 113 bounded-queue tests (was 60). The model tests and the fill-and-drain test now run in both modes;
there are API tests for the constructor and property, and for a range dequeue across the lap boundary. In the mode:
stress tests with one producer, one consumer, and an observer thread that peeks, reads `IsEmpty` and `Count`, on
capacities 1, 2, 3, 64 and 1,024, with and without hooks, checking order, nothing lost or repeated, and the bound;
and linearizability runs on 2 to 4 threads where thread 0 alone enqueues, thread 1 alone dequeues, and every thread
peeks and reads `IsEmpty`. Seven planted bugs were each caught:

| Planted bug | Tests failed |
| --- | ---: |
| The consumer moves the head before freeing the slot | 4 |
| "Empty" without checking for an enqueue in flight (default queue) | 3 |
| A range frees the head's slot first instead of last | 4 |
| A range takes an item published since it counted for a broken promise (the first build's bug, which the tests found) | 13 |
| A peek checks only the head, not the slot's stamp | 4 |
| The producer moves the tail before writing the item | 14, one a default-queue stress test that timed out behind the threads the bug stranded |
| The producer takes a slot still holding the previous lap's item for a free one | 44 |

The first, third and fifth were caught only by the mode's linearizability runs.

The sixth must have broken more than its row says, and the exact change wasn't recorded. Moving the tail first is not a bug by
itself: on 2026-12-23 that change alone, made to this phase's commit (`4b82fe6`), passed all 113 of these tests. The queue
now does it (see [After the review](#after-the-review)).

**Still outstanding:** ARM64, as for the earlier phases. The orders that matter here, on the producer's side, are the
stamp's read and the tail's write before the item's write, and that before the stamp's release store; and on the consumer's the
item's read before the freeing stamp store and that before the head's.

## Open item: the copy paths into a migrating table

Done on 2026-12-21. Phase 2 left two paths of the copy untested: those that place an entry in a table that is itself
migrating. The first version's mutation of one went uncaught. In the current engine (generations, after the growth
follow-up) the paths are all in `Place`, and a probe that throws when reached showed which ones the tests reach:

| Route out of `Place` | Reached by the tests before | Now |
| --- | --- | --- |
| A sealed slot: the table it places in is migrating, so it moves on | Yes, 28 tests (the stacked-migration cases added in the growth follow-up) | Unchanged |
| The reprobe limit: the probe path in the next table is full | No | Tested: 11 new tests, 10 of which reached it in the run below |
| Moving on into a table a `Clear` is emptying | No | Shown unreachable; now a `Debug.Assert` |

**The reprobe limit is reachable, and now tested.** In a same-size migration the new table has the old one's limit,
and writes can claim slots in it before the chunk holding a cluster is copied, so the cluster's old entries no
longer fit. `HashCluster` (test code) sets that up deterministically. Negative keys all hash to one home in the
last chunk of a 4,096-slot table and fill 527 of the 528 slots the limit allows. A same-size migration starts, and
three writes each copy one of the first three chunks and add a new colliding key to the new table. The fourth write
copies the last chunk: the last two old entries run into the limit, a third table is installed from inside the
copy, and they are moved on to it. The tests:
- one deterministic test for the set and one for the dictionary (packed and boxed values), which check every key
  and value, `Count`, the invariants at each step, an update to a moved-on entry, and the finished migration;
- a racing version, 150 rounds per case: threads add new colliding keys while others remove and re-add, or
  `AddOrUpdate`, the old keys at the end of the cluster (the ones that get moved on). Keys at the start of the
  cluster must always be found with their values, and no increment may be lost while an entry's generation is
  raised twice. 3 cases for the set and 3 for each dictionary representation, with and without the hooks.

Four planted bugs on this route were each caught by both deterministic tests and 8 of the 9 racing cases: a
placement at the limit that drops the entry, one that places it in the next table without raising its generation,
one that moves on only if someone else installed the next table, and a probe that throws (checking reach). A fifth
plant, a copier that places an entry in the next table even when its generation names a later one, was not caught,
and can't be: that table is migrating, so `Place` seals or meets the limit there and moves the entry on to the
table its generation names. The walk to that table only saves the probe.

**Moving on into a `Clear`'s table can't happen.** `Clear` installs its table after the newest table only once it
has copied every older table to the end (`CopyAll`). A copy finishes only when each of its entries is placed, so any
placement still running is a late one whose entry is already in the table it places in. It finds that entry before
any sealed slot or the limit, since every slot on the path before the entry's was taken before the entry claimed
its own, and taken slots stay taken. The code it would run is `MoveOn`'s handling of a `Clear`'s table, which
`Clear`'s own copy needs and the tests reach, so there's nothing separate to delete. `Place` now asserts that it
never moves on into such a table, and its remarks give the argument above.

## Open item: single-thread reads

Done on 2026-12-22. **Nothing kept: the engine's lookup is unchanged.** Phase 3 put the read-heavy mix at 0.87–0.90×
of `ConcurrentDictionary` on one thread, against a gate of within 10% at every thread count, and blamed one
indirection more. There isn't one for packed states: a lookup reads the root table, its slot array and the entry,
whose state is a field, which matches `ConcurrentDictionary`'s tables, bucket array and node. What the engine adds
per lookup is a multiply for the hash, a bounds check, a comparison against the shared sealed entry, the reprobe
counter, and the entry handed back through an `out` parameter, which costs a write-barrier call on every hit. Three
variants removed those:

- **A home-slot fast path:** read the home slot inline and fall back to the full probe. Slower everywhere, since a
  miss at the home slot then probes twice: set hits at 1,000 keys went from 1.8 to 2.17 ns, dictionary misses from
  2.05 to 3.05 ns, and the read-heavy mix lost 5–15% at every thread count.
- **The entry returned in a register**, with no bounds check and the mask and limit in locals: one loop, no
  write-barrier call.
- **The same, plus a key matcher that calls no comparer** for value-type keys under the default comparer, so the
  probe loop holds no call (171 bytes of machine code, four saved registers instead of eight).

BenchmarkDotNet, one thread, `int` keys, 1,000 keys, two alternating rounds against the baseline (`65f236d`), in ns
per lookup:

| Lookup | Baseline | Register return | Plus comparer-free key | `ConcurrentDictionary` |
| --- | ---: | ---: | ---: | ---: |
| Set, present | 1.78–1.83 | 1.74 | 1.52–1.53 | 1.15–1.17 |
| Set, absent | 1.99–2.23 | 2.02 | 1.93–1.97 | 1.01–1.08 |
| Dictionary, present | 2.13–2.27 | 2.02 | 1.59 | 1.14–1.18 |
| Dictionary, absent | 2.06–2.33 | 2.05 | 3.77–4.42 | 1.00–1.07 |

At 1,000,000 keys all of them sit within noise of each other (7–8.5 ns), as memory latency dominates.

The variants win the hits in isolation, but the mix, which interleaves lookups (half of them misses) with writes,
got slower. Throughput runner, 90% reads, 9% writes, 1% removes, operations per µs at 1 / 2 / 4 threads, three
alternating rounds:

| Build | `LockFreeHashSet<int>` | `LockFreeDictionary<int, int>` |
| --- | --- | --- |
| Baseline | 25.4–26.0 / 50.5–51.9 / 105–107 | 23.3–24.9 / 44.8–47.9 / 96.8–98.8 |
| Register return | 24.2–25.3 / 45.6–48.8 / 93.6–98.7 | 22.3–22.9 / 45.0–46.1 / 91.7–94.8 |
| Plus comparer-free key | 20.7–22.9 / 40.6–45.3 / 83.3–91.4 | 16.4–22.0 / 41.4–43.6 / 83.9–87.6 |

`ConcurrentDictionary<int, byte>` ran at 27.5–29.0 / 51.5–55.3 / 94.4–105 in the same rounds. Since the gate is the
mix, every variant made it worse, and the source is back to `65f236d`'s.

**Where the gate stands** (unchanged code, re-measured in the same session, read-heavy mix, two runs of three):
against `ConcurrentDictionary` the set runs at 0.91–0.94× on one thread, 0.94–0.97× at 2, and 1.01–1.42× from 4
threads up; the dictionary `<int, int>` at 0.87–0.92× on one thread, 0.91–0.92× at 2 and 1.02–1.27× from 4 up. So
the 1-thread figure is a narrow miss that varies across the 10% line between runs, and 2 threads is at the line. The
write-heavy, `Count`-polling and growth figures are unchanged from phase 3, since the code is. A single-thread caller
that needs the last 10% of read speed is better served by `ConcurrentDictionary`, or by `Dictionary` with no
sharing; the README already says the lock-free types pay off under contention.

## Open item: larger dictionary values

Done on 2026-12-22. **One small gain kept; the gap stays.** `LockFreeDictionary` with a value it can't pack
(`long`, `double`, references, larger structs) ran at 0.05–0.40× of `ConcurrentDictionary`, because every write
allocates an immutable state object holding value, presence and generation. The question was whether a lock-free
scheme could cut that allocation.

**No 128-bit compare-and-swap.** The .NET 11.0.1 reference assemblies list `Interlocked.CompareExchange` for 8, 16,
32 and 64-bit integers, `float`, `double`, pointers and objects, and nothing wider. A `long` or `double` value
fills a 64-bit word, so the generation and presence bits have nowhere to go.

**Rejected, on paper:**
- *The value (or a box of it) as the state, with the generation in a separate field.* Unfreezing restores the
  same reference, so a remover can stamp a stale generation, and a late copier then marks a live entry moved: the
  ABA race phase 3 avoided by keeping the three together.
- *Recycling state objects.* Safe reuse needs to know that no reader still holds the old one: hazard pointers or
  epochs, a fence on every read, which would cost the reads more than the allocation costs the writes.
- *Two value slots per entry, flipped by a packed state.* A writer that read the slot index, stalled, and wrote
  late overwrites a value another write has since committed; stopping it needs a double-width compare-and-swap
  again.
- *Writing in place,* as `ConcurrentDictionary` does under its lock: without a lock, a reader can't tell a torn
  or half-published value from a committed one, and a copier can't freeze it without allocating.

**How much is the collector?** A gen 0 budget of 512 MB (`DOTNET_GCgen0size`) lifted `<int, long>` on the
read-heavy mix at 16 threads from 26–35 to 49–52 operations per µs, against 145–293 for `ConcurrentDictionary`
in the same runs: collection is a large part of the cost, but even with far fewer collections the boxed
dictionary stays at 0.17–0.36×. The rest is the extra pointer chase on reads, to a state object a writer on
another core has just made, and the card-marking write barrier on writes.

**Kept: removed states are shared.** Two removed states of one generation are equal in content, and the engine
already treats equal states as interchangeable (the packed representation compares them by value, which phase 3
showed makes ABA harmless). So `BoxedStates.Removed` hands out one shared object per generation for the first 64
generations, and a remove allocates nothing. A copier never makes removed states (a dead entry becomes `Moved`),
and `ReplaceUpdate` only ever expects a live one. Throughput runner, `<int, long>`, operations per µs at 1 / 2 /
4 / 8 / 16 / 64 threads, two alternating rounds of five runs:

| Mix | Before | After | `ConcurrentDictionary<int, int>` |
| --- | --- | --- | --- |
| 50% `TryGetValue`, 25% set, 25% `TryRemove` | 2.94–3.05 / 4.5 / 5.8–6.3 / 6.7–7.0 / 8.1–8.2 / 7.3–7.5 | 3.3–3.8 / 5.2–5.3 / 6.6–7.2 / 8.6 / 9.7–10.0 / 9.7–9.9 | 9.7 / 16.0–16.4 / 21–22 / 23–26 / 23–28 / 25–27 |
| The same, plus a thread polling `Count` | 2.8–3.4 / 4.6–4.9 / 6.6–6.7 / 7.0–8.5 / 7.4–7.7 | 3.7–4.5 / 6.3–7.7 / 8.0–10.6 / 9.6–13.8 / 9.9–14.0 | 1.2–1.8 / 3.2–4.5 / 5.6–6.1 / 8.5–12.1 / 9.7–11.4 |

Bytes per operation on the write-heavy mix fell from 17.7–25.4 to 12.7–21.0. The read-heavy mix (1% removes) and
the counting and growth mixes (none) are unchanged within the noise of the machine: one "after" round of the
counting and growth mixes ran 1.3–1.4× faster, but `ConcurrentDictionary` ran faster in that round too, and the
other round matched "before". A test checks that a remove of a boxed value allocates nothing (in Release; the
unoptimized Debug dictionary allocates 24 bytes per remove elsewhere, packed values included) and that a key
removed, re-added and removed again, which puts the very same shared state back, behaves as with fresh states.
Four planted bugs were each caught by 39–63 of the 139 dictionary tests: shared states with the wrong generation,
one shared state for every generation, shared states marked present, and live states shared too.

**Where that leaves it:** with large values the dictionary is still 0.3–0.4× of `ConcurrentDictionary` on the
write-heavy mix, 0.16–0.35× on the read-heavy one, and 0.05–0.25× counting; it wins only while a thread polls
`Count`. Writes that set a value still allocate, and nothing found removes that within strict lock-freedom. The
README's advice stands: use `ConcurrentDictionary` for those values.

## Test timeouts

Added on 2026-12-20, before phase 5, after the planted range-push bug hung the stack's stress tests. Every
multi-threaded test now has a time limit, set in one place, `Watchdog` (in the test harness):

- `StressRunner` and `LinearizabilityRunner` start one per run, so every stress and linearizability test of the
  bounded queue, set, dictionary and stack has a limit without an attribute. The three tests that make their own
  threads use it directly. A convention test reads the test assembly's IL and fails if any thread is started
  other than through `Watchdog.Worker`.
- **The limit** is 2 minutes beyond a run's own duration (`LACUNA_TEST_TIMEOUT_S` changes it). The slowest of
  these tests takes under 3 s in Debug on 16 processors, so a machine 40 times slower still passes.
- **On timeout** the test fails with its class, method, scenario and seed, what it was waiting for, and whether its
  workers stopped. Every wait in the harness, on the test's thread or a worker's, ends at the limit.
- **Stopping workers stuck in the library.** `ConcurrencyHooks` gives each worker a stop token. Once it is
  cancelled, the worker's next hook point, or its next `Backoff` spin, throws, so a livelocked loop leaves the
  library. That exists in Debug builds only, like the hooks, so Release pays nothing. In Release a stuck worker
  can't be stopped. It is left at the lowest priority, and every later multi-threaded test in the run fails at
  once, naming the test that left it, rather than run beside it.
- **Shown on the planted bug** (with the limit set to 15 s). In Debug, 10 stack tests failed at 15 s each and all
  their workers stopped. In Release, the first failed at 25 s (the limit plus 10 s for workers to stop) reporting
  7 threads it couldn't stop, and the other 10 failed at once, naming it. The full suite (1,691 tests) passes in
  Debug and Release.

## After the review

Done on 2026-12-23. A review of the finished branch, the tests it showed were missing, and a heap walk of every type in
a mixed workload (`-- memory-mixed` in the benchmarks project) found these. Each has a regression test.

| Where | What was wrong | Now |
| --- | --- | --- |
| `LockFreeBoundedQueue`, one producer and one consumer | `TryPeek` could return `true` with `null`: the slot was cleared while its stamp still said it held an item | The consumer stamps the slot `Clearing` first. The head can't move first instead, or the producer could reuse the slot before it is cleared. About 9% slower with reference items; others aren't cleared |
| `LockFreeBoundedQueue`, one producer and one consumer | `Count` could be too low: a peek could find an item while `Count` was 0. [The proof](proofs/bounded-queue-one-to-one.md#why-the-tail-moves-first) showed it | An enqueue moves the tail before it publishes the item, so `Count` can be too high but not too low |
| `LockFreeBoundedQueue`, one producer and one consumer | .NET's documentation didn't rule out a `TryPeek` that returned parts of two items; x64 does | A [write barrier](proofs/bounded-queue-one-to-one.md#why-the-enqueue-has-a-write-barrier) before the item is written. No instruction on x64 |
| `LockFreeBoundedQueue` | A call waiting for an unfinished operation spun without ever yielding | It spins, then yields |
| `LockFreeQueue` | `IsEmpty` preserved the segment, so up to 1,024 dequeued items stayed in memory | It reads only cell states |
| `LockFreeQueue` | `Count` could be 1 for a queue that was empty throughout: it counted a cell that a dequeue had closed. [The proof](proofs/queue.md#count) showed it | It reads the head again after the tail, so 0 and not 0 can both be relied on. About twice as long under heavy traffic, the same otherwise |
| `LockFreeQueue` | `Thread.Interrupt` on a thread waiting in `TryDequeue` lost the item it was waiting for. [The proof](proofs/queue.md#an-interrupted-dequeue) assumed that couldn't happen | That wait no longer notices interrupts; the next blocking call does |
| Hash types | A growth that ran out of memory blocked every later load growth, and the add that hit it threw though its key was in | At the load trigger it is skipped, and the next write tries again. At the probe limit it throws, and the key is not in |
| Hash types | 16 live keys under 8 writers grew a table to 65,536 slots | 128 slots (see the growth rules above) |
| Hash types | An open enumerator kept every later table, and could return a removed key object | It keeps only the slots it started on, and returns the key that is present |
| Hash types | If the thread that finished a copy was held up before it moved the root, nobody else moved it, and tables piled up: 1,252 in use for a set of two keys. [The proof](proofs/hash-table.md#the-fault) showed it | Any write that finds nothing left to copy moves the root, and so does `Clear`. Writes are no slower |
| Hash types | With a very poor hash, removing or updating an absent key could allocate a table, or throw if there was no memory for one | It answers "absent", and only a write that adds the key grows the table |
| Hash types | `IsEmpty` could be true with items present, and `Count` could be far above the table's size | See D3 above. 0-4% slower writes |
| `Enqueue`, `Add`, `Remove` | An allocation that failed after the operation took effect made it look as if it hadn't | They succeed |
| `LockFreeHashSet`, `LockFreeDictionary` | `ToList()` threw or left default items while others wrote | The set no longer implements `ICollection<T>`; the dictionary has its own `ToList()` |

**The price of small tables staying small.** They are copied more often: 8 threads replacing 1,000 keys do about 11
million a second, where a table that had doubled by accident did about 19 to 22. At 20,000 keys there is no difference.

**Accepted, not fixed.** Removed keys stay until the next copy: at a steady size 1 to 3 for each live one, and more after
a burst. An idle, emptied set of 50,000 keys of 2 KB each kept 96.5 MB. Structs of about 80 bytes or more put
`LockFreeQueue`'s segments on the large object heap, which only full collections clean up.

## Tests

Lock-free code fails rarely and far from the cause, so each type gets five layers:

- **Model tests**, single-threaded, against the BCL equivalent, like the existing `*ModelTests`.
- **Stress tests with conservation checks.** Producers tag items with their thread and sequence number. No item is
  lost or duplicated; a queue keeps each producer's items in order; a bounded queue never holds more than its
  capacity; a set or dictionary ends in the state a sequential replay predicts when threads use disjoint keys.
  Seeds are logged so a failure can be replayed.
- **Linearizability checks.** Record timestamped histories of short runs (3 or 4 threads, about 10 operations
  each, 2 or 3 keys) and search for a sequential order that matches the model (Wing and Gong, with Lowe's
  pruning). Maps and sets are checked one key at a time, which keeps the search small. Thousands of runs per
  test, with `ConcurrencyHooks` widening the races. Elimination in the stack and resize in the hash table are
  where this matters most.
- **A model and a proof.** For `LockFreeBoundedQueue<T>`, in [its default
  mode](proofs/bounded-queue.md) and [with one producer and one consumer](proofs/bounded-queue-one-to-one.md), for
  [`LockFreeStack<T>`](proofs/stack.md), for [the hash table](proofs/hash-table.md) under the set and the dictionary, where it
  found [a fault](proofs/hash-table.md#the-fault), since fixed, for [the striped counter](proofs/striped-counter.md) they count
  with, and for [`LockFreeQueue<T>`](proofs/queue.md), where the work
  found [another](proofs/queue.md#an-interrupted-dequeue), also fixed. Each has a
  model with one step per shared access, an invariant, and tests that check every state. A second checker runs them all on a
  memory that reorders.
- **`Count`.** Not linearizable by design (D3), so it stays out of the linearizability histories. Stress tests
  check that it is exact once all threads have stopped, and never negative while they run.
- **Forced resize.** Tables that start at their minimum size, high churn, tombstone-heavy mixes, and `Clear` in
  the middle of writes.
- **ARM64.** The stress and linearizability suites run on an ARM64 machine before each phase is done, and
  nightly once there's CI for it. x64's stronger memory model hides missing barriers.

A spike in phase 0 checks whether Microsoft Coyote's systematic testing still works on .NET 11. If it does, it
explores interleavings far more thoroughly than random stress. If not, skip it. (It works; adopting it is deferred,
the user's decision: see phase 1b.)

## Benchmarks

BenchmarkDotNet measures single-thread latency, which stays as it is. It isn't built for multi-threaded
throughput, so phase 0 adds a runner in the benchmarks project that runs a fixed mix on 1, 2, 4, 8 and 16 threads
for a fixed time and reports operations per microsecond (median of 5 runs) and bytes allocated per operation.

| Type | Mixes | Baselines |
| --- | --- | --- |
| Set and dictionary | 90% read, 9% add, 1% remove; 50% read, 50% write; a thread polling `Count`; growth from empty, with the 99th-percentile latency of a write | `ConcurrentDictionary` (and `<T, byte>` for the set), `lock` plus `Dictionary`/`HashSet` |
| Bounded queue | 1 producer and 1 consumer, many to one, many to many | `Channel.CreateBounded`, bounded `BlockingCollection` |
| Stack and unbounded queue | Even push and pop, push-heavy, pairs | `ConcurrentStack`, `ConcurrentQueue` |

The benchmark machine (Core Ultra 7 255H) mixes performance and efficiency cores, so scaling past about 6 threads
will look flat for reasons that have nothing to do with the structure. Report those figures as they are, and run
the gates on a homogeneous machine too (a server or an ARM64 box) before claiming a scaling result.

### Gates

- **Dictionary:** within 10% of `ConcurrentDictionary` on the read-heavy mix at every thread count, and at least
  1.5× faster on the write-heavy mix or the `Count`-polling mix at 8 threads or more. If it fails, the set can still
  ship (it fills a gap); the dictionary is dropped and the result recorded here.
- **Stack:** at least 1.5× `ConcurrentStack` on even push and pop at 8 threads or more, and within 10% at 1 and 2.
- **Unbounded queue:** at least 1.3× `ConcurrentQueue` on many to many at 8 threads or more, and within 10% at 1
  and 2.

## Risks

- **Correctness.** The usual failure is a bug that shows once a week on ARM64 in production. The five test layers
  are the mitigation; the linearizability checker and the ARM64 runs aren't optional.
- **Beating `ConcurrentDictionary`'s reads is hard.** They're already lock-free. The realistic wins are writes,
  `Count` and resize. If reads lose by more than 10%, the fingerprint array is the first fix.
- **Allocation.** An entry per key, and a box per update for struct values, can hand the gains back to the garbage collector. Measure Gen0 collections, under workstation and server GC. (It did: see the [phase 3 result](#phase-3-result). Small values are now packed into the entry; larger ones still allocate per write.)
- **Noisy scaling** on a hybrid CPU (above).
- **Scope.** A lock-free sorted dictionary (a concurrent skip list, as Java's `ConcurrentSkipListMap`, building
  on this library's skip-list experience) is the natural next step, but it's a separate plan.
