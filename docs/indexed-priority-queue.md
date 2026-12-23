# `IndexedPriorityQueue<TElement, TPriority>`

A priority queue that lets you change your mind. `Enqueue` gives you a handle; use it later to change that entry's
priority or take it out. .NET's `PriorityQueue` can't change a priority, and has to search for an entry to remove it.

**Good for**

- timers and jobs that get rescheduled or cancelled
- pathfinding (A\* and Dijkstra)
- simulations

**Choose something else when**

- you never change or remove entries: `PriorityQueue` is 1.4 to 2.4 times faster
- you'd rather look entries up by the item itself than keep handles: use
  [`KeyedPriorityQueue`](keyed-priority-queue.md)
- you need both the lowest and the highest entry: use [`IntervalHeap`](interval-heap.md)
- priorities are whole numbers that only go up: [`RadixHeap`](radix-heap.md) can be faster

## Example

Timers that can be put back or cancelled. `Enqueue` returns a handle, which is how you refer to that timer later.

```csharp
using Lacuna.Collections;

var timers = new IndexedPriorityQueue<string, int>();   // what to do, and at which minute
PriorityQueueHandle logOut = timers.Enqueue("Log Alice out", 30);
PriorityQueueHandle reminder = timers.Enqueue("Remind Bob", 10);
timers.Enqueue("Back up files", 35);

timers.UpdatePriority(logOut, 40);   // Alice is still active, so give them longer
timers.Remove(reminder);             // Bob has replied, so there's no need

while (timers.TryDequeue(out string? action, out int minute))
{
    Console.WriteLine($"{minute}: {action}");
}

// Prints:
// 35: Back up files
// 40: Log Alice out
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/IndexedPriorityQueueExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IndexedPriorityQueue
```

## Members

n is the number of entries and m the size of a batch.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Empty, with a starting capacity, or from a collection |
| `Count`, `Capacity`, `Comparer`, `IsStable` | O(1) | |
| `Enqueue` | O(log n) | Returns a handle |
| `Dequeue`, `TryDequeue` | O(log n) | |
| `Peek`, `TryPeek`, `PeekHandle`, `TryPeekHandle` | O(1) | |
| `EnqueueDequeue`, `DequeueEnqueue` | O(log n) | As `PriorityQueue<,>`, except that in a stable queue an existing entry wins a tie |
| `UpdatePriority(handle, p)` | O(log n) | Moves the entry towards the front or the back as needed |
| `TryDecreasePriority(handle, p)` | O(log n) | Lowers the priority only if `p` is lower: the Dijkstra/A* "relax" step |
| `Remove(handle)`, `Remove(handle, out element, out priority)` | O(log n) | Returns `false` for a stale handle |
| `Contains(handle)`, `GetElement`, `GetPriority`, `TryGetPriority` | O(1) | |
| `EnqueueRange` | O(n + m) or O(m log n) | Rebuilds the heap if the queue was empty or the batch is at least as large as the queue |
| `RemoveAll(match)` | O(n) | If `match` throws, the queue is unchanged; if it changes the queue, `InvalidOperationException` |
| `EnumerateOrdered()` | O(k log k) for the first k | Priority order without dequeuing; a cheap top k |
| `ToOrderedArray()` | O(n log n) | |
| `UnorderedItems` | O(1) per step | Like `PriorityQueue<,>.UnorderedItems` |
| `EnsureCapacity`, `TrimExcess` | O(n) | |
| `Clear()` | O(n) | Every handle goes stale |

You can create a queue empty, with a starting capacity, or from a list of items. A comparer is optional, and so is
`stable: true`, which makes entries with equal priority leave in the order they arrived.

See [Working with the priority queues](priority-queues.md) for how handles behave.

## Performance

With 100,000 entries. Times are for one operation.

| Operation | `IndexedPriorityQueue` | `PriorityQueue` | Result |
| --- | ---: | ---: | --- |
| Take the first entry and add a new one | 116 ns | 86 ns | 1.3× slower |
| Change an entry's priority | 24 ns | 12 µs | **490× faster** |
| Cancel an entry and add another | 31 ns | 12 µs | **390× faster** |

`PriorityQueue` has to search for an entry before it can change or remove it. If you never change or cancel entries, or
can skip out-of-date ones as they come out, `PriorityQueue` is the better choice.

[How these were measured](benchmarks.md) · [More results](design/updatable-priority-queues.md)

---

[Design notes](design/updatable-priority-queues.md) · [Source](../src/Lacuna.Collections/IndexedPriorityQueue.cs) · [All structures](../README.md#whats-included)
