# Plan: lock-free concurrent collections

Status: proposal, written 2026-12-19. Nothing is built. All six decisions were settled on 2026-12-19 (see
[Decisions](#decisions)): the `LockFree` prefix, open addressing for the hash table (a hash trie may come later),
a striped `Count` that is exact only when no write is in flight, the list parked, the stack and unbounded queue
gated on benchmarks, and Vyukov's ring first for the bounded queue.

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

Any counter kept beside a lock-free table is updated a moment after the entry changes, not in the same atomic
step. While writes are in flight, `Count` can be off by up to the number of them: a thread can find a key that
`Count` doesn't include yet, and a remove counted before its insert can briefly make the sum -1 (`Count` clamps it
to 0). One shared counter has the same flaw and also caps write scaling, so striped cells it is: padded `long`
cells picked by `Thread.GetCurrentProcessorId()`, more cells added on contention up to the processor count (Java's
`LongAdder`). The XML docs say plainly that `Count` is a moment-in-time estimate under concurrent writes, and steer
callers to `TryGetValue`, `TryRemove` or `TryDequeue`, whose answers are exact. `IsEmpty` reads the counter the same
way.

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
- `StripedCounter` (D3): padded `long` cells picked by `Thread.GetCurrentProcessorId() & mask`; more cells added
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
an `int` (present, removed, moved). A successful add or remove bumps the `StripedCounter` after its
compare-and-swap; copying a slot during a resize doesn't touch it.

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
`IsEmpty`, `Clear`, `ToArray`, enumeration and `GetAlternateLookup`; it implements `IReadOnlySet<T>` and
`ICollection<T>`. Not `ISet<T>`: `UnionWith` and friends can't be atomic, and the BCL avoided them for the same
reason.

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

### `LockFreeStack<T>` (gated)

A Treiber stack with an elimination array. Only a thread whose compare-and-swap on the head fails goes to the
array, so an uncontended stack costs the same as `ConcurrentStack`. It picks a random slot within a width that
grows on collisions and shrinks on timeouts, and waits a bounded number of spins for a partner. A push and a pop
that meet swap the item by compare-and-swap on the slot. Same API as `ConcurrentStack` (`Push`, `TryPop`,
`TryPeek`, `PushRange`, `TryPopRange`, `Count`, `IsEmpty`, `Clear`, `ToArray`, enumeration).

### `LockFreeQueue<T>` (gated)

LPRQ: a linked list of rings whose head and tail move by fetch-and-add. A ring that fills or starves is closed,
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
6. **Single-producer and single-consumer modes** for the bounded queue, and SCQ if it won (D6).

Phases 4 and 5 don't depend on 2 and 3 and could run alongside them.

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
- **`Count`.** Not linearizable by design (D3), so it stays out of the linearizability histories. Stress tests
  check that it is exact once all threads have stopped, and never negative while they run.
- **Forced resize.** Tables that start at their minimum size, high churn, tombstone-heavy mixes, and `Clear` in
  the middle of writes.
- **ARM64.** The stress and linearizability suites run on an ARM64 machine before each phase is done, and
  nightly once there's CI for it. x64's stronger memory model hides missing barriers.

A spike in phase 0 checks whether Microsoft Coyote's systematic testing still works on .NET 11. If it does, it
explores interleavings far more thoroughly than random stress. If not, skip it.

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
- **Allocation.** An entry per key, and a box per update for struct values, can hand the gains back to the garbage collector. Measure Gen0 collections, under workstation and server GC.
- **Noisy scaling** on a hybrid CPU (above).
- **Scope.** A lock-free sorted dictionary (a concurrent skip list, as Java's `ConcurrentSkipListMap`, building
  on this library's skip-list experience) is the natural next step, but it's a separate plan.
