# Working with the priority queues

There are six priority queues. All of them let you change or remove an entry while it's waiting, which .NET's
`PriorityQueue` can't do efficiently.

## Which one?

| You need | Update by handle | Update by item |
| --- | --- | --- |
| The lowest priority first | [`IndexedPriorityQueue`](indexed-priority-queue.md) | [`KeyedPriorityQueue`](keyed-priority-queue.md) |
| The lowest and the highest, or a size limit | [`IntervalHeap`](interval-heap.md) | [`KeyedIntervalHeap`](keyed-interval-heap.md) |
| Whole-number priorities that only go up | [`RadixHeap`](radix-heap.md) | [`KeyedRadixHeap`](keyed-radix-heap.md) |

If you never change or remove entries, .NET's own `PriorityQueue` is faster.

## Handles

`Enqueue` returns a `PriorityQueueHandle`, which is your ticket for that entry. Pass it to `UpdatePriority` or `Remove`
later.

- Once the entry has left the queue, its handle stops working for good. It never points at a different entry by
  accident.
- `Contains`, `TryGetPriority` and `Remove` return `false` for an old handle. Methods that need a live entry throw
  `ArgumentException`.
- A handle only works with the queue that issued it.
- `handle.IsDefault` tells you a handle was never assigned.

## Updating by item

The keyed queues find the entry from the item, so there's no handle to keep. Each item can be in the queue once:
`Enqueue` throws if it's already there, and `TryEnqueue` returns `false`.

"Decrease" always means *towards the front*. If your comparer puts high scores first, `EnqueueOrDecrease` keeps the
higher score.

## What happened to my entry?

`EnqueueOrDecrease` and `EnqueueAndEvict` return an `EnqueueResult`:

| Value | Meaning | Returned by |
| --- | --- | --- |
| `Added` | A new entry was added and nothing left the queue | `EnqueueOrDecrease`, `EnqueueAndEvict` |
| `Replaced` | A new entry was added, and a full bounded queue evicted its highest entry | `EnqueueAndEvict`; `EnqueueOrDecrease` on a bounded queue |
| `Rejected` | A full bounded queue turned the new entry away; nothing changed | `EnqueueAndEvict`; `EnqueueOrDecrease` on a bounded queue |
| `Decreased` | The element was already queued, and its priority was lowered | `EnqueueOrDecrease` |
| `Unchanged` | The element was already queued with a lower or equal priority; nothing changed | `EnqueueOrDecrease` |

Only `IntervalHeap` and `KeyedIntervalHeap` can have a size limit.

## Writing code that works with any of them

| Interface | Adds |
| --- | --- |
| `IPriorityQueue<TElement, TPriority>` | `Count`, `Comparer`, `Enqueue`, `Peek`, `Dequeue`, `TryPeek`, `TryDequeue`, `Clear` |
| `IUpdatablePriorityQueue<TElement, TPriority>` | `Enqueue` returning a handle; `Contains`, `GetElement`, `GetPriority`, `TryGetPriority`, `UpdatePriority`, `TryDecreasePriority` and `Remove`, all by handle |
| `IKeyedPriorityQueue<TElement, TPriority>` | `ElementComparer`; `Contains`, `TryGetHandle`, `TryGetPriority`, `UpdatePriority` and `Remove` by element; `EnqueueOrUpdate`, and `EnqueueOrDecrease` returning an `EnqueueResult`. Each element is queued at most once |

| Queue | Implements |
| --- | --- |
| `IndexedPriorityQueue`, `IntervalHeap`, `RadixHeap` | `IUpdatablePriorityQueue` |
| `KeyedPriorityQueue`, `KeyedIntervalHeap`, `KeyedRadixHeap` | `IKeyedPriorityQueue` |

---

[Design notes](design/updatable-priority-queues.md) · [All structures](../README.md#whats-included)
