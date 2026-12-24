# `LockFreeQueue<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`LockFreeQueue<T>`](../lock-free-queue.md).

## How it works

`ConcurrentQueue` moves its head and tail by compare-and-swap, and under contention most threads lose and retry. Here
each enqueue and each dequeue takes its position with one fetch-and-add, which never fails, and then works on that cell
alone. The queue is a list of arrays whose cells are each used once (the "infinite array" of Kotlin's channels, and
Ramalhete and Correia's FAAArrayQueue). A full array is followed by a new one.

[Why the queue is right](proofs/queue.md) gives the full argument, with the model that checks it.

## Guarantees

- **Linearizable operations.** `Enqueue`, `TryDequeue`, `TryPeek` and `IsEmpty` each take effect at one instant, and
  a `false` from `TryDequeue` means the queue really was empty at an instant during the call. The linearizability
  tests check this on thousands of recorded histories per run, including ones where most dequeues find the queue
  empty and race the enqueues that would fill it. `Count` and the snapshots are exact only when no operation is in
  flight, but a `Count` of 0 means the queue was empty at an instant during the call, and any other that it wasn't.
- **No locks.** A test reads the IL and fails if the queue, or anything in the library it calls, takes a lock.
  `Enqueue` never waits for another thread.
- **A dequeue or peek can wait for an operation already in flight, as in `ConcurrentQueue`.**
  - **When:** an enqueue has taken the call's cell but not yet written its item, a few instructions' window. Or
    another dequeue, finding the queue empty, has closed the cell to enqueues but not yet marked it.
  - **What happens:** the call spins, then yields, until that thread finishes.
  - **What it doesn't wait for:** items. An empty queue answers `false` at once. A thread preempted mid-enqueue
    delays the dequeue that reaches its cell, so in the strict sense, where no thread ever waits for another, the
    queue is lock-free only between such moments.
  - **What it costs:** with no more threads than processors, the slowest 0.1% of calls took 0.1–3.9 µs, below
    `ConcurrentQueue`'s 0.1–160 µs. With 64 threads on 16 processors, all enqueuing and dequeuing, they took
    2.7 ms: preempted enqueues (`ConcurrentQueue`: 160 µs). See [Benchmarks](#benchmark-notes).
  - **Why it is accepted:** the strictly lock-free alternative, letting the dequeue close the cell by
    compare-and-swap, costs every enqueue a second atomic step. Built and measured here, that was a quarter of
    single-thread throughput and failed this queue's gate.
- **`Thread.Interrupt` doesn't lose an item.** A dequeue waiting for the cell it has claimed doesn't notice the
  interrupt; the thread's next blocking call does.
- **Each producer's items come out in its order, none lost or duplicated.** The stress tests check this with tagged
  items on up to 16 threads, with segments as small as one cell so threads cross segments constantly.

### Each member

| Member | Linearizable | Progress | Allocates |
| --- | --- | --- | --- |
| `Enqueue(item)` | Yes | Lock-free; never waits | Nothing, except a new segment every 1,024 items (about 16 KB for `long`) |
| `TryDequeue(out item)` | Yes: `false` means empty at an instant | Lock-free, but can wait for an operation in flight (see above) | Nothing |
| `TryPeek(out item)`, `IsEmpty` | Yes | As `TryDequeue` | Nothing |
| `Count` | No: exact when no operation is in flight, and right about whether the queue was empty | Never waits | Nothing. O(segments) |
| `ToArray()`, `CopyTo`, enumeration | No: weakly consistent | Never waits | The array; enumeration copies the queue to one first |
| `Clear()` | No: dequeues until empty | As `TryDequeue` | Nothing |

## Design choices

- **Cells used once.** An enqueue takes a position by fetch-and-add on the tail, writes the item and marks the cell
  ready: one atomic step. A dequeue takes a position by fetch-and-add on the head and waits for that cell. Rings
  that are reused (LCRQ, LPRQ) need a cell to be claimed by compare-and-swap, because a late dequeue may still be
  working on it. That was built first: it did 3–4× `ConcurrentQueue`'s work at 8 threads or more but 0.74× on one
  thread, and the extra compare-and-swap was the whole difference.
- **An empty queue costs one compare-and-swap.** A dequeue whose position is past the tail moves the tail beyond it,
  so no enqueue can take the cell (which no dequeue would then visit), marks the cells it skipped, and answers
  "empty". If the compare-and-swap fails, an enqueue may have taken the cell, so it looks again.
- **Segments of 32 cells doubling to 1,024**, as `ConcurrentQueue`'s grow, so a small queue stays small. The enqueue
  at a segment's middle links the next one, so the enqueues that later find the segment full move on rather than
  each allocate a segment and throw all but one away. Allocating at the full mark cost 64–110 bytes per operation at
  8 threads or more, against 8.3 now.
- **Peeks and snapshots preserve their segment**, as `ConcurrentQueue`'s do: after one, dequeues in that segment
  leave their items rather than clear them, so a reader never returns a cell another thread has just cleared.
- **`Count` reads positions.** It adds each segment's tail minus head: O(segments), and faster than
  `ConcurrentQueue`'s below about 10,000 items, but not linearizable.

## .NET conventions

- `ConcurrentQueue<T>`'s public surface: both constructors, `Enqueue`, `TryDequeue`, `TryPeek`, `Count`, `IsEmpty`,
  `Clear`, `ToArray`, `CopyTo`, enumeration, and `IProducerConsumerCollection<T>` (`TryAdd`, `TryTake`) and
  `IReadOnlyCollection<T>`. A test compares the members by reflection, and the argument checks throw what
  `ConcurrentQueue`'s throw.
- `ICollection.SyncRoot` throws `NotSupportedException`, as `ConcurrentQueue`'s does. `null` is an ordinary item.
- XML docs on every member stating its linearizability, progress guarantee and allocations, and on each member that
  can wait, when and why. A `DebuggerDisplay` and a debugger type proxy that lists the items head first.

## Benchmark notes

The structure's page has a [short comparison with .NET](../lock-free-queue.md#performance), measured on the finished
code on 2026-12-24. The fuller results below were taken as each type was built, up to 2026-12-22, before the fixes
listed in [After the review](lock-free-collections.md#after-the-review). `Count` now takes about twice as long under
heavy traffic, and the same otherwise.

`long` items. Multi-threaded figures come from the throughput runner: the median of five 1-second runs, in calls per µs
(a dequeue that finds the queue empty counts), on queues that start with 1,024 items. The machine and its caveats are as
for [`LockFreeHashSet<T>`](lock-free-hash-set.md#benchmark-notes): past 6 threads some threads run on slower cores, and
32 and 64 threads oversubscribe its 16 processors.

| Workload | Threads | LockFreeQueue | `ConcurrentQueue` | `lock` + `Queue` | Against `ConcurrentQueue` |
| --- | ---: | ---: | ---: | ---: | ---: |
| Even `Enqueue` and `TryDequeue`, picked at random | 1 | **143** | 133 | 67.1 | 1.08× |
| | 2 | **40.2** | 19.2 | 34.4 | 2.1× |
| | 4 | **38.6** | 14.6 | 15.6 | 2.6× |
| | 8 | **43.0** | 11.8 | 23.1 | 3.6× |
| | 16 | **44.9** | 9.53 | 21.4 | 4.7× |
| | 32 | **42.2** | 9.72 | 23.9 | 4.3× |
| | 64 | **39.1** | 9.80 | 18.3 | 4.0× |
| Every thread enqueues, then dequeues | 1 | 164 | **213** | 67.7 | 0.77× |
| | 2 | **45.7** | 17.5 | 29.4 | 2.6× |
| | 8 | **50.5** | 11.5 | 19.9 | 4.4× |
| | 16 | **51.5** | 9.39 | 19.8 | 5.5× |
| | 64 | **46.1** | 9.12 | 19.3 | 5.1× |
| Half the threads `Enqueue`, half `TryDequeue` (items enqueued per µs) | 2 | 89.0 | **94.2** | 16.0 | 0.94× |
| | 4 | **22.7** | 13.7 | 9.39 | 1.7× |
| | 8 | **19.8** | 8.98 | 5.83 | 2.2× |
| | 16 | **20.9** | 6.65 | 6.83 | 3.1× |
| | 32 | **21.8** | 7.24 | 7.54 | 3.0× |
| | 64 | **18.1** | 7.84 | 7.01 | 2.3× |

The queue allocates 8.2–9.0 bytes per call, a segment per 1,024 items (17–18 in the last mix, which counts only
enqueues); `ConcurrentQueue` almost none, as it reuses its segments.

Latency of one call (p99 / p99.9, µs; one call per batch of 64 timed, 3 runs):

| Workload | Threads | LockFreeQueue | `ConcurrentQueue` | `lock` + `Queue` |
| --- | ---: | ---: | ---: | ---: |
| Even `Enqueue` and `TryDequeue` | 2 | **0.3 / 0.3** | 0.6 / 1.0 | 2.0 / 5.1 |
| | 4 | **0.4 / 0.6** | 2.4 / 3.6 | 4.6 / 9.3 |
| | 16 | **1.6 / 3.9** | 62.3 / 160 | 5.8 / 538 |
| | 64 | 1.6 / 2,662 | 54.7 / **160** | 5.7 / 3,482 |
| Half `Enqueue`, half `TryDequeue` | 2 | 0.1 / 0.1 | 0.1 / 0.1 | 1.8 / 3.8 |
| | 4 | **0.2 / 0.4** | 2.7 / 4.5 | 4.1 / 14.6 |
| | 16 | **0.7 / 3.9** | 11.6 / 41.0 | 5.9 / 640 |
| | 64 | **0.6 / 1.4** | 11.7 / 83.7 | 5.8 / 2,765 |

At 64 threads on 16 processors the slowest 0.1% of the random mix's calls take 2.7 ms: dequeues waiting for an
enqueue that was preempted between taking its cell and writing it (see [Guarantees](#guarantees)).

On one thread (BenchmarkDotNet, per item), an `Enqueue` and a `TryDequeue` take 13.4 ns when each item is dequeued
at once (`ConcurrentQueue` 9.4, `Queue<T>` 2.2) and 14.7 ns when 1,024 go in before they come out (`ConcurrentQueue`
17.2), with 16 bytes allocated per item. `Count` takes 5.1 ns at 1,000 items and 144 ns at 100,000
(`ConcurrentQueue` 14 ns at both); `ToArray` 1.6 / 302 µs (`ConcurrentQueue` 2.5 / 314 µs).

**Use it when** several threads enqueue and dequeue: from 2 to 64 threads it does 2–5× the work of
`ConcurrentQueue` on the mixes where every thread does both, and 1.7–3.1× from 4 threads up when producers and
consumers are separate. Its slowest calls are also far faster up to 16 threads.

**Don't use it when**

- one thread does most of the work: `ConcurrentQueue` reuses its segments and is up to 30% faster there (6% with
  one producer and one consumer), and `Queue<T>` is 6× faster on one thread;
- allocation matters: it allocates about 16 bytes per item, where `ConcurrentQueue` allocates nothing in a steady
  state;
- many more threads than processors share it and the slowest calls matter: a preempted enqueue holds up the
  dequeue that reaches its cell;
- `Count` must be exact under concurrency, or `Clear` atomic.

`--filter "*LockFreeQueue*"` for the single-thread classes, `-- throughput --filter "Queue: many to many"` (and
`"Queue: half"`, `"every thread enqueues then dequeues"`) for the mixes; add `--latency` for the latency table.
