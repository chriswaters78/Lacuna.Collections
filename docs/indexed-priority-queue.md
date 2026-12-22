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

Timers that are rescheduled and cancelled. The same item can be queued twice, because each entry has its own handle.

```csharp
// Element: what to do. Priority: when, in minutes from now. Stable, so equal times fire in order.
var timers = new IndexedPriorityQueue<string, int>(stable: true);

PriorityQueueHandle sessionTimeout = timers.Enqueue("Expire session for alice@example.com", 30);
PriorityQueueHandle reminder = timers.Enqueue("Send reminder to bob@example.com", 10);
timers.Enqueue("Heartbeat", 5);
timers.Enqueue("Heartbeat", 15);   // the same element again: fine, each has its own handle
timers.Enqueue("Rotate log files", 20);

// Minute 8: Alice is active again, so push her timeout back to 38. O(log n), found by handle.
timers.UpdatePriority(sessionTimeout, 38);
output.WriteLine($"Alice's session now expires at minute {timers.GetPriority(sessionTimeout)}");

// Minute 9: Bob replied, so cancel his reminder. The handle goes stale and stays stale.
timers.Remove(reminder);
output.WriteLine($"Reminder cancelled; handle still valid? {timers.Contains(reminder)}");

// Run the clock to minute 40, firing each timer when it falls due.
while (timers.TryPeek(out string? action, out int due) && due <= 40)
{
    timers.Dequeue();
    output.WriteLine($"minute {due,2}: {action}");
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/IndexedPriorityQueueExample.cs), or run it:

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

Rescheduling is 8 times faster than removing and re-adding with `PriorityQueue` at 100,000 entries. If you can live with
out-of-date entries in the queue, skipping them as they come out of a plain `PriorityQueue` is often faster still.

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

[How these were measured](benchmarks.md)

---

[Design notes](design/updatable-priority-queues.md) · [Source](../src/Lacuna.Collections/IndexedPriorityQueue.cs) · [All structures](../README.md#whats-included)
