# Radix heaps: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`RadixHeap<TElement, TPriority>`](../radix-heap.md) or [`KeyedRadixHeap<TElement, TPriority>`](../keyed-radix-heap.md).

## How it works

A priority queue for integer priorities that never go below the last priority dequeued. This is
the radix heap of Ahuja, Mehlhorn, Orlin and Tarjan, in the form that buckets each entry by the
highest bit in which its priority differs from the last one dequeued. Enqueueing and changing a
priority are O(1). A dequeue is O(log C) amortized, where C is the spread of the priorities in the
queue (for Dijkstra, the largest edge weight). Entries only ever move to lower buckets, so a
dequeue makes a handful of cheap bit operations instead of a chain of comparisons down a heap.

That rule, that priorities only rise, is the *monotone* property. It is exactly what Dijkstra's
algorithm with non-negative integer weights and discrete event simulation need: a new tentative
distance, or the time of a newly scheduled event, is never earlier than the one just processed.
The BCL's `PriorityQueue<TElement, TPriority>` has no such restriction, but it has no
decrease-key either. `RadixHeap` implements
`IUpdatablePriorityQueue<TElement, TPriority>`, so entries can be re-prioritized and removed
through the [handle](../priority-queues.md) `Enqueue` returns. `KeyedRadixHeap` is the same queue with
each element queued at most once, so you can work by element instead of by handle; it implements
`IKeyedPriorityQueue`.

## Design choices

- **Signed priorities are supported, at no cost.** The constraint is
  `IBinaryInteger<TPriority>, IMinMaxValue<TPriority>`, which covers every built-in integer type
  from `byte`/`sbyte` to `UInt128`/`Int128`, plus `nint`, `nuint` and `char`. Flipping the sign bit
  maps two's complement order onto unsigned order, and the flip cancels out of the XOR that picks
  a bucket (`(p ^ min) ^ (base ^ min) == p ^ base`), so signed types run the same code. This lets
  `RadixHeap<int, long>` drop into Dijkstra code that already uses `long` distances.
- **The monotone rule is enforced, not assumed.** `Enqueue`, `UpdatePriority`,
  `TryDecreasePriority`, `EnqueueRange`, `EnqueueDequeue` and `DequeueEnqueue` throw
  `ArgumentOutOfRangeException` (with the priority as `ActualValue`) rather than silently
  misordering. The bound is the last priority *dequeued*, not the current minimum: `Peek` finds
  the minimum without moving the buckets' base, so enqueueing below the peeked minimum (but at or
  above the last dequeued priority) is still allowed. `Remove` doesn't change the bound; `Clear`
  resets it.
- **Ties are first in, first out.** Each bucket keeps its entries in insertion order: entries that
  leave a bucket leave a dead slot behind instead of being swapped, new entries go at the end,
  and bucket 0 (the current minimum) is consumed from the front. Dead slots are dropped when a
  bucket is spread out, or by compaction once they make up half its array, so this stays O(1)
  amortized. An entry whose priority changes counts as newly enqueued for tie-breaking.
- **Buckets are arrays, not linked lists.** Finding a bucket's minimum and spreading it over the
  lower buckets read memory in order. An earlier version threaded entries through one slot array
  as linked lists: it beat the BCL heap on small graphs but lost to it at a million vertices,
  because every step was a cache miss. The array layout beats the BCL heap on Dijkstra at every graph size
  measured. Each handle names a slot that records its entry's bucket and position. Free slots are reused, and
  generations come from one per-queue counter, so a stale handle never matches a later entry.
- **Memory.** `Capacity` counts handle slots (12 bytes each). Bucket arrays grow on demand and
  keep their size between uses, so after a burst the buckets can hold more memory than the queue
  needs. `TrimExcess` shrinks the slot table (down to the last occupied slot, because handles pin
  slots) and every bucket.

## .NET conventions

- Mirrors `PriorityQueue<TElement, TPriority>`: constructors `()`, `(int initialCapacity)` and
  `(IEnumerable<(TElement, TPriority)>)`, which `KeyedRadixHeap` extends with an `IEqualityComparer<TElement>?`;
  `Enqueue`, `EnqueueRange` (both overloads), `Peek`,
  `TryPeek`, `Dequeue`, `TryDequeue`, `EnqueueDequeue`, `DequeueEnqueue`, `Clear`,
  `EnsureCapacity`, `TrimExcess`, `UnorderedItems` with the same exception types and parameter
  names. There are no comparer overloads: priorities are ordered by value.
- Implements `IUpdatablePriorityQueue<TElement, TPriority>`, or `IKeyedPriorityQueue` for the keyed version, and
  follows the [shared handle rules](../priority-queues.md).
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public
  member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

## Benchmark notes

The structure's page has a [short comparison with .NET](../radix-heap.md#performance). These are the full results.

`int` elements, `long` priorities, against the BCL `PriorityQueue<int, long>` (the baseline), in the shared
workloads described in [Updatable priority queues](updatable-priority-queues.md). In Dijkstra the radix heap runs both with decrease-key (a handle
per vertex) and, like the BCL queue, with lazy deletion. Totals.

**Dijkstra from vertex 0** (each vertex has an edge to the next and 7 random out-edges, integer weights in
[0, MaxWeight])

| Vertices | MaxWeight | PriorityQueue, lazy | RadixHeap | RadixHeap, lazy | KeyedRadixHeap | IndexedPriorityQueue |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10,000 | 100 | 1.32 ms | **0.93 ms** | 1.07 ms | 1.25 ms | 1.30 ms |
| 10,000 | 1,000,000 | 1.44 ms | **1.19 ms** | 1.53 ms | 1.50 ms | 1.24 ms |
| 1,000,000 | 100 | 577 ms / 72 MB | 425 ms / 107 MB | **322 ms** / 160 MB | 730 ms | 772 ms |
| 1,000,000 | 1,000,000 | 658 ms | 549 ms | **461 ms** / 153 MB | 697 ms | 811 ms |

**Other workloads**

| Workload | Size | PriorityQueue | RadixHeap | KeyedRadixHeap |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N random priorities, dequeue all | 1,000 | **11.6 µs** | 33.4 µs | 50.1 µs |
| Enqueue N random priorities, dequeue all | 100,000 | 8.5 ms / 4.0 MB | **6.4 ms** / 11.0 MB | 10.7 ms / 19.1 MB |
| 1,000 timer reschedules and fires | 1,000 timers | 57 µs (lazy deletion) | **53 µs** | 77 µs |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** (lazy deletion) | 2.39 ms | 3.54 ms |

**Use it when** priorities are integers that never go below the last one dequeued (Dijkstra, event simulation)
and the queue is large: on a million-vertex graph it is 1.4–1.8× faster than `PriorityQueue` with lazy deletion,
best of all with small weights, because the priorities then share most of their high bits and entries move
between few buckets. At 10,000 vertices decrease-key is the faster way to use it; at a million, lazy
deletion is, because an extra enqueue is O(1) here.

**Don't use it when**

- the queue is small: at 1,000 entries plain enqueue and dequeue are 3× slower than the BCL heap;
- memory is tight: lazy deletion with it allocated 2.1–2.2× what the BCL queue did;
- you need lookup by element: `KeyedRadixHeap` gives up the advantage (slower than the BCL queue on the large
  Dijkstra runs). Keep handles in an array and use `RadixHeap` instead;
- entries are rescheduled at random in a large queue: in the timer workload at 100,000 timers it was 1.9× slower
  than the BCL queue with lazy deletion.

`--filter "*UpdatablePriorityQueue*"`
