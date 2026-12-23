# Updatable priority queues: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`IndexedPriorityQueue<TElement, TPriority>`](../indexed-priority-queue.md) or [`KeyedPriorityQueue<TElement, TPriority>`](../keyed-priority-queue.md).

## How it works

Priority queues whose entries can be **re-prioritized and removed in O(log n)**. The base class
library's `PriorityQueue<TElement, TPriority>` cannot change a priority at all, and its `Remove`
is a linear scan by element equality.

- `IndexedPriorityQueue` gives you a `PriorityQueueHandle` from `Enqueue`. Keep it to change or
  remove that entry later. There's no hashing, and the same element can be queued more than once.
- `KeyedPriorityQueue` lets you use the element itself as the key, so you can call
  `EnqueueOrDecrease(vertex, distance)` or `UpdatePriority(jobId, due)` without keeping a handle.
  It adds one dictionary lookup per call, and each element can be queued at most once.

Both mirror `PriorityQueue<,>`, apart from its remove-by-element, so either can replace it. The handles and the
interfaces they share with the other queues in this library are described under
[Shared interfaces and handles](#shared-interfaces-and-handles).

## Shared interfaces and handles

All six queues in this library (these two, [`IntervalHeap`](../interval-heap.md)
and [`RadixHeap`](../radix-heap.md) and their keyed versions)
implement the same interfaces, so code can be written against whichever level it needs. The interfaces are listed in [Working with the priority queues](../priority-queues.md#writing-code-that-works-with-any-of-them).

Every queue's `Enqueue` returns a `PriorityQueueHandle`, and every queue follows the same rules for it:

- A handle records the queue that issued it, a slot and a generation. When an entry leaves the queue (dequeued,
  removed, evicted or cleared), its slot's generation changes, so the old handle goes stale and stays stale
  when the slot is reused. A handle from another queue is always rejected.
- Members that only ask a question (`Contains`, `TryGetPriority`, `Remove`) return `false` for a stale or
  foreign handle. Members that need a live entry throw `ArgumentException` naming `handle`.
- `default(PriorityQueueHandle)` is never valid; `handle.IsDefault` tells you a handle was never assigned.

The keyed queues add element rules: enqueueing an element that is already queued throws `ArgumentException`
(`TryEnqueue` returns `false` instead), and a member that needs a queued element throws `KeyNotFoundException`.

"Decrease" and "lower" are in the comparer's order: towards the front of the queue. With a comparer that puts
the largest value first, `TryDecreasePriority` and `EnqueueOrDecrease` keep the larger value.

An enqueue that might do something other than add an entry says what it did with an [`EnqueueResult`](../priority-queues.md#what-happened-to-my-entry).

Only `IntervalHeap` and `KeyedIntervalHeap` can be bounded, and only they have `EnqueueAndEvict`.

## Design choices

- **4-ary array heap, like the BCL's.** The heap array holds `(priority, slot)` pairs, so a sift
  compares priorities without leaving the array. Each slot holds the element, the entry's current
  heap position, a generation number and an enqueue sequence number. A sift writes each moved entry's new
  position back to its slot. Nothing else is added to the hot path.
- **Stale handles stay stale after `TrimExcess`.** It raises the starting generation for slots created later,
  so dropping slots can't bring an old handle back to life.
- **Optional stable ties.** Pass `stable: true` and entries with equal priorities are dequeued in
  the order they were enqueued, at a cost of at most about 5% on plain enqueue/dequeue. Changing an entry's priority keeps its
  original place in that order. Without the option, ties come out in no particular order, as in
  the BCL.
- **The keyed queue is a dictionary in front of the indexed one.** The dictionary maps element to
  handle and is used only at the API boundary, never during a sift, so the handle members cost almost nothing
  extra (removing by handle also removes the element from the dictionary). All three keyed queues share one
  internal keyed layer (`KeyedIndex`), which also follows a bounded queue's evictions. `KeyedPriorityQueue` also
  uses the indexed heap's internal bulk append and root replacement, so its `EnqueueRange` still builds the heap
  in O(n + m), and `EnqueueDequeue` and `DequeueEnqueue` replace the minimum in place.
- **Merging is deliberately left out.** Handles from the absorbed queue can't stay valid, and an
  array heap merges in O(n + m) anyway. Use `EnqueueRange`.
- **The default comparer is devirtualized for value types**, as in the BCL and `IndexableSkipList`.

## .NET conventions

- Constructors accept every call that `PriorityQueue<TElement, TPriority>`'s do: `()`, `(int initialCapacity)`,
  `(IComparer?)`, `(int, IComparer?)`, `(IEnumerable<(TElement, TPriority)>)` and `(IEnumerable<…>, IComparer?)`.
  `stable` is an optional last parameter, and every parameter other than the capacity or the collection is
  optional, so name what you set: `new IndexedPriorityQueue<string, int>(stable: true)`. `KeyedPriorityQueue` also takes
  an optional `IEqualityComparer<TElement>?` after the comparer, and has an `(IEqualityComparer<TElement>?)`
  constructor. A `null` comparer means the default one. The collection constructors build the heap in O(n).
- `Enqueue`, `Dequeue`, `Peek`, the `Try` forms, `EnqueueDequeue`, `DequeueEnqueue`, `EnqueueRange`,
  `UnorderedItems`, `EnsureCapacity`, `TrimExcess` and `Clear` behave like `PriorityQueue<,>`'s, with the same
  exception types and parameter names. There is no `Remove(TElement, out, out, IEqualityComparer?)`: remove by
  handle, by element on the keyed queue, or with `RemoveAll`.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public member, a
  `DebuggerDisplay` and a debugger proxy that lists the entries in priority order.
- Not thread safe, like the other `System.Collections.Generic` types.

## Benchmark notes

The structure's page has a [short comparison with .NET](../indexed-priority-queue.md#performance). These are the full results.

`int` elements, `long` priorities, all queues against the BCL `PriorityQueue<int, long>` (the baseline). The
workloads are shared by every updatable queue (`UpdatablePriorityQueue*Benchmarks`); the interval and radix heaps
appear in their own sections. Totals.

Dijkstra runs from vertex 0; each vertex has an edge to the next and 7 random out-edges. The BCL queue has no
decrease-key, so it enqueues duplicates and skips stale ones (lazy deletion); the indexed queue relaxes through a
handle per vertex, the keyed queue with `EnqueueOrDecrease`. The timer workload reschedules a random timer and
fires the earliest at each step; the BCL options are lazy deletion with a version stamp per timer, or
`PriorityQueue.Remove` (a linear scan) and `Enqueue`.

| Workload | N | PriorityQueue | IndexedPriorityQueue | KeyedPriorityQueue |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N random priorities, dequeue all | 1,000 | **11.6 µs** | 27.4 µs (stable: 27.2 µs) | 49.4 µs |
| Enqueue N random priorities, dequeue all | 100,000 | **8.5 ms / 4.0 MB** | 11.5 ms / 10.0 MB (stable: 11.6 ms) | 16.1 ms / 18.1 MB |
| Dijkstra, sparse random graph, weights ≤ 100 | 10,000 vertices | 1.32 ms (lazy deletion) | **1.30 ms** | 1.55 ms |
| Dijkstra, weights ≤ 1,000,000 | 10,000 vertices | 1.44 ms | **1.24 ms** | 1.50 ms |
| Dijkstra, weights ≤ 100 | 1,000,000 vertices | **577 ms / 72 MB** | 772 ms / 99 MB | 902 ms / 122 MB |
| Dijkstra, weights ≤ 1,000,000 | 1,000,000 vertices | **658 ms** | 811 ms | 907 ms |
| 1,000 timer reschedules and fires | 1,000 timers | **57 µs** lazy; 159 µs `Remove` | 60 µs | 84 µs |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** lazy; 12.6 ms `Remove` | 1.51 ms | 2.45 ms |

**Use it when** you need to change, remove or read the priority of a queued entry and don't want stale duplicates:
schedulers that cancel and reschedule, A* open sets, simulations. It is 8× faster than `PriorityQueue.Remove` at
100,000 entries, it never holds more than one entry per item, and it can be stable. `KeyedPriorityQueue` lets you
do the same by element instead of by handle.

**Don't use it when**

- you never change or remove entries: plain enqueue and dequeue are 1.4–2.4× faster with `PriorityQueue<,>`, which
  uses 40% of the memory;
- lazy deletion is acceptable: it beat decrease-key by 17–20% in the timer workload at 100,000 timers and by
  1.2–1.3× on Dijkstra with a million vertices (decrease-key won at 10,000 vertices). The price is a queue that
  grows with every reschedule or relaxation, and a version stamp per item to recognize the dead entries. For
  Dijkstra with integer weights, use `RadixHeap<TElement, TPriority>`;
- you only need lookup by element for convenience in a hot loop: the keyed queue costs 15–80% more than handles.

`--filter "*UpdatablePriorityQueue*"`
