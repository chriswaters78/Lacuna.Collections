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

Support tickets, where every change arrives with a ticket number.

```csharp
// Element: the ticket id. Priority: severity (1 is most urgent), then the time opened.
var queue = new KeyedPriorityQueue<string, (int Severity, TimeOnly Opened)>();
queue.Enqueue("T-101", (3, new(9, 5)));
queue.Enqueue("T-102", (2, new(9, 10)));
queue.Enqueue("T-103", (2, new(9, 30)));
queue.Enqueue("T-104", (3, new(9, 40)));

// A customer escalates T-104 to severity 1. Found by id: no handle was kept.
queue.TryGetPriority("T-104", out var t104);
queue.UpdatePriority("T-104", (1, t104.Opened));

// Bob reset his own password, so T-102 is closed before anyone takes it.
queue.Remove("T-102");

// A duplicate submission of T-103 is refused: an element can be queued only once.
bool duplicateAdded = queue.TryEnqueue("T-103", (2, new(9, 45)));
output.WriteLine($"Duplicate T-103 added? {duplicateAdded}. Open tickets: {queue.Count}");
// …
// ...and Bob reopens T-102. EnqueueOrUpdate adds it, or updates it if it were still queued.
queue.EnqueueOrUpdate("T-102", (2, new(10, 15)));
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/KeyedPriorityQueueExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- KeyedPriorityQueue
```

## Quick tour

```csharp
// Dijkstra: no stale entries, no visited set.
var frontier = new KeyedPriorityQueue<int, long>();
frontier.Enqueue(source, 0);
while (frontier.TryDequeue(out int v, out long d))
    foreach ((int to, int w) in graph[v])
        if (d + w < dist[to]) { dist[to] = d + w; frontier.EnqueueOrDecrease(to, d + w); }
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

Looking items up by name costs 15 to 80% more than using handles. The
[`IndexedPriorityQueue` page](indexed-priority-queue.md#performance) compares both with `PriorityQueue`.

[How these were measured](benchmarks.md)

---

[Design notes](design/updatable-priority-queues.md) · [Source](../src/Lacuna.Collections/KeyedPriorityQueue.cs) · [All structures](../README.md#whats-included)
