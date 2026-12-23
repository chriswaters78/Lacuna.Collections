# Interval heaps: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`IntervalHeap<TElement, TPriority>`](../interval-heap.md) or [`KeyedIntervalHeap<TElement, TPriority>`](../keyed-interval-heap.md).

## How it works

A double-ended priority queue: like `PriorityQueue<TElement, TPriority>`, but you can peek or remove
the entry with the lowest **or** the highest priority, in O(1) and O(log n). It's an *interval heap*,
an implicit binary tree in an array whose nodes each hold a low and a high entry. The lows form a
min-heap, the highs a max-heap, and each node's [low, high] interval contains its children's.

Every `Enqueue` returns a [`PriorityQueueHandle`](../priority-queues.md), so an entry's priority can be
changed, or the entry removed, in O(log n) without searching. `KeyedIntervalHeap` is the same queue with each
element queued at most once, so you can work by element instead of by handle. Both have two options:

- **Bounded** (`maxCount`): the queue never holds more than `maxCount` entries. When it is full, an
  enqueue keeps the lowest entries: it evicts the highest one if the new entry is lower, and otherwise
  drops the new one. This is a "keep the k smallest" filter whose contents you can still read from
  either end.
- **Stable** (`stable: true`): equal priorities leave the min end in enqueue order (FIFO). The max
  end returns the latest of equal entries, so `DequeueMax` gives exactly the reverse of `DequeueMin`.

## Bounded queues and the element index

In a bounded `KeyedIntervalHeap` the element index follows the heap: an evicted element, or a new one that was
turned away, is no longer `Contains`. `Enqueue` and `EnqueueOrUpdate` return a `default` handle for a new
element that was turned away, and `TryEnqueue` returns `false`. `EnqueueOrDecrease` and `EnqueueAndEvict` say
what happened with an [`EnqueueResult`](../priority-queues.md), and `EnqueueAndEvict` reports the
evicted element.

## Design choices

- **Priorities stay in the heap array.** Each heap position holds the priority and a slot index; the
  element, the entry's current position and a generation live in a separate slot table. Comparisons
  only touch the heap array, and a handle (slot, generation) finds its entry in O(1).
- **Freed slots are reused LIFO.** Freeing a slot bumps its generation, so a stale handle never matches a
  later entry in the same slot.
- **One repair routine.** Updating a priority, removing an arbitrary entry and evicting the highest
  entry all put an entry at some position and call the same repair, which sifts it up whichever heap
  it now violates, or trickles it down and then up the other heap if it crossed sides on the way.
- **Bounded eviction is in place.** When a full queue admits a new entry, it takes the evicted entry's
  position and is repaired from there: one O(log n) pass, not a removal and an insertion. Ties with the
  highest entry are rejected, which in stable mode is exactly what the enqueue order says.
- **Stable mode is nearly free when it's off.** Enqueue sequence numbers live in a separate array that
  only stable queues allocate, and are read only when two priorities compare equal. An updated entry
  keeps its original sequence number.
- **No `Remove(TElement)`, `EnqueueDequeue` or `DequeueEnqueue`.** `PriorityQueue` has an O(n)
  remove-by-element and combined push-pop operations. Handles (and `RemoveAll`) cover the first, and
  the push-pops would need a min and a max form each; bounded mode covers their main use, keeping the
  best k. For lookup and update by element, use `KeyedIntervalHeap`.
- **A reversed comparer turns the ends round.** To keep the highest scores, pass a comparer that puts higher
  first: the min end is then the best and the max end the worst kept. For what "decrease" means then, see
  [Shared interfaces and handles](../priority-queues.md).
- **The default comparer is devirtualized for value types**, as in `IndexableSkipList<T>`.

## .NET conventions

- Implements `IUpdatablePriorityQueue<TElement, TPriority>`, or `IKeyedPriorityQueue` for the keyed version, and
  follows the [shared handle rules](../priority-queues.md). The interface's `Peek`, `Dequeue`,
  `TryPeek` and `TryDequeue` act on the min end and are implemented explicitly, so the public
  surface always names the end it touches.
- `IntervalHeap`'s constructors accept every call that `PriorityQueue<TElement, TPriority>`'s do: `()`, `(int)`,
  `(IComparer?)`, `(int, IComparer?)`, `(IEnumerable<(TElement, TPriority)>)` and `(IEnumerable<...>, IComparer?)`.
  Every parameter other than the capacity or the collection is optional, so name what you set:
  `new IntervalHeap<string, decimal>(stable: true, maxCount: 3)`. `maxCount` is an `int?`, `null` for unbounded;
  the capacity constructor has none, so a queue made with it is unbounded. `KeyedIntervalHeap`'s constructors
  also take an optional `IEqualityComparer<TElement>?` after the comparer, as `KeyedPriorityQueue`'s do. A `null`
  comparer means the default one.
- `EnqueueRange`, `EnsureCapacity`, `TrimExcess`, `Capacity`, `UnorderedItems` and `Clear` behave like
  `PriorityQueue`'s, with the same exception types, parameter names and messages.
- Nullable annotations, `[MaybeNullWhen(false)]` on `Try` methods, XML docs on every public member, a
  `DebuggerDisplay` and a debugger proxy that lists the entries from lowest to highest.
- Not thread safe, like the other `System.Collections.Generic` types.

## Benchmark notes

The structure's page has a [short comparison with .NET](../interval-heap.md#performance). These are the full results.

`int` elements and priorities in the first two tables, compared with what you would otherwise build: two BCL
`PriorityQueue`s with lazy deletion (the baseline), or a `SortedSet` of (priority, id) pairs. Totals.

**Double-ended steady state: N entries, then 10,000 rounds of enqueue, dequeue min, enqueue, dequeue max**

| N | IntervalHeap | KeyedIntervalHeap | 2 × PriorityQueue, lazy deletion | SortedSet&lt;(priority, id)&gt; |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | **1.06 ms / 20 KB** | 1.41 ms / 50 KB | 1.28 ms / 506 KB | 2.04 ms / 984 KB |
| 100,000 | 4.23 ms / 1.9 MB | 5.72 ms / 4.8 MB | **3.75 ms** / 4.7 MB | 18.6 ms / 5.5 MB |

**Bounded top-k: keep the K smallest of 1,000,000 random values, then read them in order**

| K | IntervalHeap (`maxCount: K`) | PriorityQueue max-heap of K | SortedSet of K |
| ---: | ---: | ---: | ---: |
| 100 | 747 µs | **745 µs** | 1.68 ms |
| 10,000 | **5.98 ms** | 6.27 ms | 14.1 ms |

**As a plain min-queue** (the shared workloads described in [Updatable priority queues](updatable-priority-queues.md), `long` priorities)

| Workload | Size | PriorityQueue | IntervalHeap | KeyedIntervalHeap |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N, dequeue all | 100,000 | **8.5 ms** | 12.9 ms | 17.3 ms |
| Dijkstra, weights ≤ 100 | 1,000,000 vertices | **577 ms** (lazy deletion) | 892 ms | 1,020 ms |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** (lazy deletion) | 2.53 ms | 3.21 ms |

**Use it when** you take from both ends: at 1,000 entries it beats two BCL heaps kept in step with a twenty-fifth of
the memory, since lazy deletion leaves a dead entry in one heap for every dequeue from the other, and it can
change or remove an entry. `SortedSet` is 2–4.5× slower. For bounded top-k it matches a single BCL max-heap, the
usual trick, and also gives you the best of the K, handles and an eviction report.

**Don't use it when**

- you only take from one end: it is 1.5–2× slower than `PriorityQueue<,>`, and `IndexedPriorityQueue` is faster if
  you need handles;
- the queue is large and memory doesn't matter: at 100,000 entries the two BCL heaps were 13% faster, at 2.5× the
  memory. `KeyedIntervalHeap` adds about 35% for lookup by element.

`--filter "*IntervalHeap*"` (and `"*UpdatablePriorityQueue*"` for the min-queue table)
