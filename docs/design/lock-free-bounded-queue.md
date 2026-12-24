# `LockFreeBoundedQueue<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`LockFreeBoundedQueue<T>`](../lock-free-bounded-queue.md).

## How it works

A ring of slots that is allocated once. Each slot carries a stamp saying whose turn it is: the enqueue of one position,
or its dequeue. A thread claims a position by compare-and-swap on the tail or the head, writes or reads the slot, then
passes the turn on with the stamp. The BCL's bounded queues, `Channel.CreateBounded` and a bounded `BlockingCollection`,
take a lock on every operation.

[Why the default mode is right](proofs/bounded-queue.md) and [why the one-producer, one-consumer mode
is](proofs/bounded-queue-one-to-one.md) give the full arguments, with the models that check them.

## One producer, one consumer

`new LockFreeBoundedQueue<T>(capacity, singleProducerSingleConsumer: true)` takes a promise: no two calls to
`TryEnqueue` overlap, and no two calls to `TryDequeue` or `TryDequeueRange` do. One thread enqueues and one
dequeues, or the threads on a side take turns with a happens-before edge between them (a lock, an `await`, a
handoff). It's `Channel`'s `SingleWriter` and `SingleReader` together.

```csharp
// A game loop hands frames to the thread that encodes them. Only the loop enqueues; only the encoder dequeues.
var frames = new LockFreeBoundedQueue<Frame>(capacity: 8, singleProducerSingleConsumer: true);
```

With the promise the head and tail move by plain writes, not compare-and-swap, and a slot's stamp alone says whether it
holds an item. The producer moves the tail and then publishes the item, so `Count` is never too low, and the consumer
frees a slot before it moves the head. Neither side ever waits for the other: `TryEnqueue`, `TryDequeue` and
`TryDequeueRange` make one pass and return, wait-free. Every operation stays
linearizable, and `TryPeek`, `IsEmpty` and `Count` remain safe on any thread.

**Breaking the promise is a bug.** Two threads enqueuing (or dequeuing) at once can lose items or return one twice.
A call that finds a slot in a state the promise rules out throws `InvalidOperationException`. In the tests, every
100 ms run with two producers or two consumers threw, after losing up to a few items or returning a few twice. But
the queue doesn't check every call, so don't rely on the exception: after one, the contents are undefined. No call
hangs.

There's no mode for a single producer alone or a single consumer alone. Both were built and measured, and each ran
at 0.4–0.7× of the default queue in the very workloads it was for: many producers to one consumer, and one to many.
The default queue is the faster choice there. Only the two promises together remove every wait.

## Guarantees

- **Linearizable.** Every member but `Count` appears to take effect at one instant between its call and its return,
  and the `false` answers are as exact as the `true` ones: a failed `TryDequeue` means the queue really was empty.
  The linearizability tests check this on thousands of recorded histories per run.
- **No locks, no blocking, no allocation.** A thread that loses the race for a position retries at the next, and
  its loss means another thread succeeded. A test reads the IL and fails if the type, or anything in the library it
  calls, takes a lock.
- **A call can wait for an operation already in flight, as in `ConcurrentQueue`.** In a queue created for
  [one producer and one consumer](#one-producer-one-consumer), only `TryPeek` and `IsEmpty` can, and only for the
  few instructions between the consumer starting to clear a slot and moving the head.
  - **When:** another thread has claimed the call's slot but not yet written it. That is an enqueue that hasn't
    stored its item, or a dequeue that hasn't read the item and freed the slot.
  - **What happens:** the call spins, then yields, until that thread finishes.
  - **What it doesn't wait for:** space or items. A thread suspended mid-operation delays the threads that reach
    its slot, so in the strict sense, where no thread ever waits for another, the queue is lock-free only between
    such moments.
  - **What it costs:** under contention (4 to 64 threads all enqueuing and dequeuing, on 16 cores), the slowest 0.1%
    of calls took 26–94 µs. A strictly lock-free bounded queue (an SCQ ring, built and measured for comparison) kept
    them to about 1 µs.
  - **Why it is accepted:** that queue had a third to a fifth of this one's throughput, no `TryPeek`, no atomic
    `TryDequeueRange`, and "full" answers that weren't exact. Dropping the wait, as Vyukov's original ring does,
    would make "empty" and "full" answers wrong while another thread is in flight.
- **Each producer's items come out in its order.** That follows from linearizability, and the stress tests check
  it directly, along with no item lost or duplicated and the capacity never exceeded.
- **`Count` can be too high under concurrency, but not too low.** It reads the head and the tail one after the other.
  Use it for monitoring, and `TryDequeue` or `IsEmpty` to decide what to do.

### Each member

Only the constructors allocate. "Waits" means the one wait described above.

| Member | Linearizable | Progress | Notes |
| --- | --- | --- | --- |
| `new(capacity)` | | | Allocates the ring; 1 ≤ capacity ≤ `MaxCapacity` (`Array.MaxLength`) |
| `new(capacity, singleProducerSingleConsumer)` | | | `true` is a promise of one producer and one consumer at a time; see [One producer, one consumer](#one-producer-one-consumer) |
| `TryEnqueue(item)` | Yes | Lock-free; waits | `false` only if the queue was full at some instant during the call |
| `TryDequeue(out item)` | Yes | Lock-free; waits | `false` only if the queue was empty at some instant during the call. Clears the slot |
| `TryPeek(out item)` | Yes | Lock-free; waits | The item was at the front at some instant during the call |
| `TryDequeueRange(Span<T>)` | Yes, as one operation | Lock-free; waits | One compare-and-swap for the whole batch. Takes the run of finished items at the front, up to the span's length |
| `IsEmpty` | Yes | Lock-free; waits | Agrees with `TryDequeue` |
| `Count` | No | Wait-free | Tail less head, clamped to [0, `Capacity`]. Exact when no operation is in flight; otherwise it can be too high, but not too low |
| `Capacity` | | Wait-free | Fixed |
| `IsSingleProducerSingleConsumer` | | Wait-free | Whether the queue was created with that promise |

## Design choices

- **Vyukov's ring.** Each slot carries a stamp saying whose turn it is: the enqueue of a position or its dequeue. A
  thread claims a position by compare-and-swap on the tail or the head, writes or reads the slot, then hands the
  turn on with the stamp. It is what each segment of `ConcurrentQueue` uses. The alternative, SCQ (Nikolaev,
  2019), moves the head and tail by fetch-and-add and is lock-free in the strict sense. It was built and measured
  against this ring, and dropped: it was 3–5× slower and lost `TryPeek`, the atomic range dequeue and exact "full"
  answers. In exchange it had a much shorter tail, which [Guarantees](#guarantees) gives in figures.
- **Exact capacity without division.** A position packs a lap number above the slot index (crossbeam's
  `ArrayQueue`): the next position after the last slot is slot 0 of the next lap, so there's no modulo at all, and
  the stamps a slot cycles through (free, full, free one lap on) never collide, even with capacity 1.
- **Batch dequeue in one compare-and-swap.** `TryDequeueRange` counts the finished items at the front, then moves
  the head past all of them at once. Nobody else can change those slots until the head moves, so the batch is
  taken atomically.
- **Padded head and tail.** They sit 128 bytes apart with 128 bytes either side, so producers and consumers don't
  fight over one cache line. The slots themselves are packed: neighbouring slots share lines, as in the BCL.
- **Randomized backoff after a lost race.** A thread that loses a compare-and-swap spins for a random time, up to
  256 iterations of `Thread.SpinWait`, doubling each time it loses again. Without it, throughput at 8 or more
  threads fell to about a tenth.
- **No enumeration in version 1.** Showing a consistent view of a ring that others are dequeuing from needs
  `ConcurrentQueue`'s trick of keeping dequeued slots, which costs every user throughput.
- **Dequeued slots are cleared** when `T` holds references, so the queue doesn't keep items alive.

## .NET conventions

- `Try` methods with `[MaybeNullWhen(false)] out` parameters, as `ConcurrentQueue<T>`; `TryDequeueRange` takes a
  `Span<T>`, like `Channel` readers and `ConcurrentStack.TryPopRange` but without an array.
- `ArgumentOutOfRangeException` for a capacity below 1 or above `Array.MaxLength`.
- XML docs on every member stating its linearizability, progress guarantee and allocations. Nullable annotations,
  a `DebuggerDisplay` and a debugger type proxy that lists the items front first.
- No `IEnumerable<T>` or `IProducerConsumerCollection<T>` (see below), and no blocking `Enqueue` or `Dequeue`: for
  waiting, use `System.Threading.Channels`.

## Benchmark notes

The structure's page has a [short comparison with .NET](../lock-free-bounded-queue.md#performance), measured on the
finished code on 2026-12-24. The fuller results below were taken as each type was built, up to 2026-12-22, before the
fixes listed in [After the review](lock-free-collections.md#after-the-review). Of those, only one affects these
workloads: with one producer and one consumer, reference items are about 9% slower. These use `long`.

`long` items, capacity 1,024. Multi-threaded figures come from the throughput runner (`-- throughput`): the median of
five 1-second runs, in items transferred per µs (in the last mix, operations per µs). The machine has 6 performance,
8 efficiency and 2 low-power cores, so with more than 6 threads some run on slower cores and scaling flattens for
reasons that have nothing to do with the queue. No queue allocates per operation, except `BlockingCollection` at 16
threads (2 B).

| Workload | Threads | LockFreeBoundedQueue | `Channel.CreateBounded` | Bounded `BlockingCollection` | Against `Channel` |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 producer to 1 consumer | 2 | **114** | 9.39 | 3.00 | 12× |
| The same, `singleProducerSingleConsumer: true` | 2 | **257** | 10.9 | 4.33 | 24× |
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

On one thread (BenchmarkDotNet), per item, an enqueue and a dequeue:

| Operation | Burst of 1 | Burst of 1,024 |
| --- | ---: | ---: |
| `LockFreeBoundedQueue` `TryEnqueue`, `TryDequeue` | 10.2 ns | 17.4 ns |
| `LockFreeBoundedQueue` `TryEnqueue`, `TryDequeueRange` of 64 | 15.3 ns | 10.4 ns |
| The same with `singleProducerSingleConsumer: true`, `TryEnqueue`, `TryDequeue` | 2.4 ns | 2.1 ns |
| `Channel.CreateBounded` `TryWrite`, `TryRead` (baseline) | 30.4 ns | 30.0 ns |
| Bounded `BlockingCollection` `TryAdd`, `TryTake` | 90.3 ns | 85.3 ns |
| `ConcurrentQueue` (unbounded) | 9.6 ns | 17.6 ns |
| `Queue<T>` (not thread safe) | **2.3 ns** | **2.2 ns** |

None allocates. "Burst" is how many items go in before they come out. The single-producer, single-consumer rows
were measured in later runs than the rest, so their `Channel` and `BlockingCollection` figures come from those.

**Use it when** threads hand items to each other and must never block or allocate, and a fixed bound on the
backlog is a feature: with producers and consumers on separate threads it moved 10–27× as many items as
`Channel.CreateBounded` and 38–2,000× as many as a bounded `BlockingCollection`. Draining with `TryDequeueRange`
takes a whole backlog for one compare-and-swap. With exactly one producer and one consumer, the
`singleProducerSingleConsumer` promise makes it 2.6× faster again and wait-free, at the cost of a plain `Queue<T>`
on one thread.

**Don't use it when**

- a thread should wait for space or for items: use `Channel.CreateBounded` and its `WriteAsync`/`ReadAsync`. This
  queue has no waiting, so a consumer must poll, sleep, or be woken some other way;
- you need no bound: `ConcurrentQueue` grows as needed and is as fast on one thread;
- only one thread uses it: `Queue<T>` is 4–8× faster;
- you need to enumerate or snapshot the contents: it has no enumerator.

`--filter "*LockFreeBoundedQueue*"` for the single-thread class, and `-- throughput --filter "Bounded queue"` for the
multi-threaded mixes.
