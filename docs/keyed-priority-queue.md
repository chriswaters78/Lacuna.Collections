# `KeyedPriorityQueue<TElement, TPriority>`

A priority queue where you change or remove an entry by naming the item: `UpdatePriority("T-104", 1)`. There are no
handles to keep, and each item can be in the queue only once.

**Good for**

- job and ticket queues where changes arrive with an ID
- pathfinding, where each location has one best distance so far

**Choose something else when**

- the same item can be queued more than once, or it's your busiest loop:
  [`IndexedPriorityQueue`](indexed-priority-queue.md) uses handles and avoids a dictionary lookup on each call
- you never change or remove entries: `PriorityQueue` is faster

## Example

Support tickets, where 1 is the most urgent. Changes arrive with a ticket number, so that's what you use to make them.

```csharp
using Lacuna.Collections;

var tickets = new KeyedPriorityQueue<string, int>();
tickets.Enqueue("T-101", 3);
tickets.Enqueue("T-102", 2);
tickets.Enqueue("T-103", 4);

tickets.UpdatePriority("T-103", 1);   // T-103 has become urgent
tickets.Remove("T-102");              // T-102 was solved by the customer

Console.WriteLine(tickets.Dequeue());           // T-103
Console.WriteLine(tickets.Dequeue());           // T-101
Console.WriteLine(tickets.Contains("T-101"));   // False
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/KeyedPriorityQueueExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- KeyedPriorityQueue
```

## Members

It has every member of [`IndexedPriorityQueue`](indexed-priority-queue.md#members), plus these, which take the item
itself:

| Member | Time | Notes |
| --- | --- | --- |
| `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(log n) | `UpdatePriority(e, p)` throws `KeyNotFoundException` for an element that isn't queued |

`Enqueue` throws if the item is already queued. Use `TryEnqueue`, `EnqueueOrUpdate` or `EnqueueOrDecrease` when it might
be. You can also pass an equality comparer to decide when two items are the same.

See [Working with the priority queues](priority-queues.md) for what `EnqueueOrDecrease` returns.

## Performance

With 100,000 entries. Times are for one operation.

| Operation | `KeyedPriorityQueue` | `PriorityQueue` | Result |
| --- | ---: | ---: | --- |
| Take the first entry and add a new one | 134 ns | 91 ns | 1.5× slower |
| Change an item's priority | 36 ns | 12 µs | **350× faster** |
| Check whether an item is queued | 2.5 ns | 30 µs | **12,000× faster** |

`PriorityQueue` has to search for an item before it can change or remove it. If you never change or cancel items,
`PriorityQueue` is faster. [`IndexedPriorityQueue`](indexed-priority-queue.md) changes them faster still, but you have
to keep a handle for each entry.

[How these were measured](benchmarks.md) · [More results](design/updatable-priority-queues.md)

---

[Design notes](design/updatable-priority-queues.md) · [Source](../src/Lacuna.Collections/KeyedPriorityQueue.cs) · [All structures](../README.md#whats-included)
