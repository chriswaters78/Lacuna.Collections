# `LockFreeStack<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`LockFreeStack<T>`](../lock-free-stack.md).

## How it works

A Treiber stack, as `ConcurrentStack<T>` is: a linked list whose top moves by compare-and-swap. Under contention every
`ConcurrentStack` call fights for that one word. Here a push and a pop that collide can meet in an *elimination array*
instead and hand the item over directly, without touching the top (Hendler, Shavit and Yerushalmi, 2004).

[Why the stack is right](proofs/stack.md) gives the full argument, with the model that checks it.

## Guarantees

- **Linearizable, all of it.** Every member takes effect at one instant, `Count` and the snapshots included: nodes
  never change once pushed, so walking them from one read of the top sees the stack as it was at that read. A push
  and a pop that meet in the elimination array take effect together, push then pop, while both are in flight.
  The linearizability tests check every member on thousands of short histories, half of them forced through the
  elimination array.
- **Strictly lock-free.** No lock, and no thread ever waits for another thread's operation to finish. A push
  waiting in the elimination array waits for a partner only a bounded time, then withdraws; nobody waits for it. A
  test reads the IL and fails if the stack, or anything in the library it calls, takes a lock.
- **Nothing lost, nothing twice.** A node in the elimination array is taken by one pop or withdrawn by its push, by
  compare-and-swap, never both. Stress tests push tagged items on up to 16 threads and check that each comes out
  exactly once; in one, where every call goes through the array, 96–98% of the items change hands there.
- **The wait.** Under contention, a push may wait in the array for 1.4 to 6 µs (see [Benchmarks](#benchmark-notes)
  for what that does to the slowest calls). A thread whose last call met contention sends its next call, on any
  `LockFreeStack`, to the array first, so it may make one such wait even on an idle stack.

### Each member

| Member | Linearizable | Progress | Allocates |
| --- | --- | --- | --- |
| `Push(item)` | Yes | Lock-free | A 32-byte node (for `int`, `long` or a reference). Under contention, may wait up to about 6 µs for a pop to pair with |
| `TryPop(out item)` | Yes: `false` means empty at an instant | Lock-free | Nothing |
| `PushRange(items)`, `TryPopRange(items)` | Yes: all the items or none, adjacent | Lock-free | A node per item pushed |
| `TryPeek(out item)`, `IsEmpty` | Yes | Wait-free | Nothing |
| `Count` | Yes | Lock-free | Nothing. O(n), as `ConcurrentStack.Count` |
| `ToArray()`, `CopyTo`, enumeration | An exact snapshot | Lock-free | The array; enumeration nothing (a struct enumerator) |
| `Clear()` | Yes | Wait-free | Nothing |

## Design choices

- **Elimination only under contention.** A call goes to the array only after losing a compare-and-swap on the top,
  so an uncontended stack is a plain Treiber stack, as fast as `ConcurrentStack`.
- **A per-thread contention hint.** After losing a race, a thread's *next* call goes to the array first. Without
  it, every call still started with the hot word, and from 12 threads up the stack ran about 40% slower.
  Remembering for more than one call cost up to half the throughput at 2 to 8 threads.
- **Pushes wait, pops look.** A push offers its node in a random slot and waits; a pop checks four adjacent slots
  and takes any node it finds, never waiting. A pop has nothing to offer a waiting partner.
- **Adaptive width and wait.** Threads pick slots below a width that grows when an offer finds its slot busy and
  shrinks when one times out, up to one slot per processor (16 at most), each on its own cache line. The wait
  doubles when an offer is taken and halves when one times out, between about 1.4 and 6 µs. A fixed 6 µs wait
  made pushes with no pops to meet (because the other threads pop ranges, say) run at a third to a half of
  `ConcurrentStack`'s speed at 8 and 16 threads. Letting the wait fall below 1.4 µs halved throughput at 2 threads,
  where the wait matters less for pairing than as backoff that leaves the top to the other thread.
- **`Count` stays O(n).** It is linearizable, as `ConcurrentStack`'s is. A counter beside the stack would make
  every push and pop write a second hot word.

## .NET conventions

- `ConcurrentStack<T>`'s public surface: both constructors, `Push`, `PushRange` (array and part of an array),
  `TryPop`, `TryPopRange` (both), `TryPeek`, `Count`, `IsEmpty`, `Clear`, `ToArray`, `CopyTo`, and
  `IProducerConsumerCollection<T>` (`TryAdd`, `TryTake`) and `IReadOnlyCollection<T>`. A test compares the members
  by reflection. Added: span overloads of `PushRange` and `TryPopRange`, and a struct enumerator.
- `ICollection.SyncRoot` throws `NotSupportedException`, as `ConcurrentStack`'s does. `null` is an ordinary item.
- XML docs on every member stating its linearizability, progress guarantee and allocations. A `DebuggerDisplay`
  and a debugger type proxy that lists the items.

## Benchmark notes

The structure's page has a [short comparison with .NET](../lock-free-stack.md#performance), measured on the finished
code on 2026-12-24. The fuller results below were taken as each type was built, up to 2026-12-22, before the fixes
listed in [After the review](lock-free-collections.md#after-the-review). None of them changed how the stack works.

`long` items. Multi-threaded figures come from the throughput runner: the median of five 1-second runs, in calls per µs
(a pop that finds the stack empty counts), on stacks that start with 1,024 items. The machine and its caveats are as for
[`LockFreeHashSet<T>`](lock-free-hash-set.md#benchmark-notes): past 6 threads some threads run on slower cores, and 32
and 64 threads oversubscribe its 16 processors.

| Workload | Threads | LockFreeStack | `ConcurrentStack` | `lock` + `Stack` | Against `ConcurrentStack` |
| --- | ---: | ---: | ---: | ---: | ---: |
| Even `Push` and `TryPop`, picked at random | 1 | **103** | 102 | 67.0 | 1.0× |
| | 2 | **91.3** | 62.3 | 44.2 | 1.5× |
| | 4 | **71.5** | 30.7 | 19.7 | 2.3× |
| | 8 | **51.9** | 12.3 | 15.4 | 4.2× |
| | 16 | **23.6** | 8.87 | 16.8 | 2.7× |
| | 64 | **23.6** | 11.9 | 13.6 | 2.0× |
| Every thread pushes, then pops | 1 | **107** | **107** | 69.2 | 1.0× |
| | 2 | **96.5** | 60.9 | 39.5 | 1.6× |
| | 8 | **49.2** | 12.2 | 22.2 | 4.0× |
| | 16 | **24.5** | 9.47 | 21.7 | 2.6× |
| | 64 | **24.0** | 10.5 | 14.8 | 2.3× |
| Push-heavy: 2/3 `Push`, 1/3 `TryPopRange` of 2 | 1 | **84.1** | 80.8 | 67.3 | 1.0× |
| | 4 | **58.7** | 31.4 | 18.8 | 1.9× |
| | 8 | **38.4** | 14.9 | 15.4 | 2.6× |
| | 16 | **18.9** | 10.2 | 16.2 | 1.9× |
| | 32 | 15.0 | **19.6** | 15.4 | 0.77× |
| | 64 | 8.67 | **16.1** | 12.4 | 0.54× |
| Half the threads `Push`, half `TryPopRange` of 8 (items pushed per µs) | 2 | **70.2** | 36.9 | 15.5 | 1.9× |
| | 8 | **25.3** | 7.40 | 9.22 | 3.4× |
| | 16 | **23.2** | 6.55 | 9.47 | 3.5× |
| | 32 | **11.5** | 8.04 | 9.59 | 1.4× |
| | 64 | 5.59 | **7.87** | 7.03 | 0.71× |

Both stacks allocate one 32-byte node per push.

Latency of one call (p99 / p99.9, µs; one call per batch of 64 timed, 3 runs):

| Workload | Threads | LockFreeStack | `ConcurrentStack` | `lock` + `Stack` |
| --- | ---: | ---: | ---: | ---: |
| Even `Push` and `TryPop` | 2 | 0.2 / 11.7 | 1.1 / 4.3 | 1.9 / 3.3 |
| | 4 | 5.0 / 10.9 | 1.9 / 3.9 | 4.5 / 13.9 |
| | 16 | 2.7 / 7.0 | 3.2 / 6.2 | 5.6 / 691 |
| | 64 | 2.8 / 6.1 | 2.2 / 4.6 | 5.5 / 3,072 |
| Half `Push`, half `TryPopRange` | 4 | 2.0 / 10.9 | 1.9 / 4.2 | 4.5 / 9.0 |
| | 16 | 4.5 / 8.8 | 5.1 / 9.3 | 5.1 / 512 |
| | 64 | 5.1 / **10.5** | 9.3 / 614 | 5.4 / 3,072 |

The slowest calls are a push waiting in the elimination array: at 2 and 4 threads they take 11–12 µs at p99.9,
three times `ConcurrentStack`'s. From 16 threads up the two are alike.

On one thread (BenchmarkDotNet, per item), the two stacks cost the same: a `Push` and a `TryPop` take 18.6 ns
(18.6 for `ConcurrentStack`, 1.1 for `Stack<T>`), and `PushRange` plus `TryPopRange` of 64 take 5.0 ns per item for
both. `Count` over 1,000 / 100,000 items takes 0.84 / 146 µs (`ConcurrentStack`: 0.84 / 151). `ToArray` takes
1.95 / 354 µs and allocates the array alone, where `ConcurrentStack`'s builds a list first: 1.94 / 454 µs and three
times the memory.

**Use it when** several threads push and pop: from 2 to 16 threads it does 1.5–4× the work of `ConcurrentStack` on
every mix measured, and it is never slower on one thread.

**Don't use it when**

- many more threads than processors push and few pop: at 32 and 64 threads on 16 processors, a push waiting in the
  array holds a processor that other threads need, and the push-heavy mixes ran at 0.54–0.77× of
  `ConcurrentStack`;
- the slowest calls matter more than throughput at 2 to 4 threads: they are about 3× `ConcurrentStack`'s;
- one thread does the work: `Stack<T>` is 17× faster.

`--filter "*LockFreeStack*"` for the single-thread classes, `-- throughput --filter Stack` for the mixes (add
`--latency` for the latency table).
