# `RadixHeap<TElement, TPriority>`

A fast priority queue for whole-number priorities that only ever go up. Once you've taken out an entry with priority
100, you can't add one below 100. That suits anything that moves forward in time or distance.

**Good for**

- shortest paths on large maps and grids (Dijkstra)
- simulations with whole-number timestamps
- any loop that handles the next event and schedules later ones

**Choose something else when**

- a new entry might have a lower priority than the last one you took out: it throws, so use
  [`IndexedPriorityQueue`](indexed-priority-queue.md)
- the queue is small (around 1,000 entries): `PriorityQueue` is about 3 times faster
- entries are rescheduled at random: `PriorityQueue` was 1.9 times faster in our timer test
- memory is tight

## Example

A small simulation. The priority is the time in milliseconds, and each event can only schedule later ones.

```csharp
using Lacuna.Collections;

var events = new RadixHeap<string, long>();
events.Enqueue("Job starts", 100);
PriorityQueueHandle timeout = events.Enqueue("Job times out", 600);

while (events.TryDequeue(out string? what, out long now))
{
    Console.WriteLine($"{now} ms: {what}");
    if (what == "Job starts")
    {
        events.Enqueue("Job finishes", now + 250);   // always later than now
    }
    else if (what == "Job finishes")
    {
        events.Remove(timeout);                      // it finished in time
    }
}

// Prints:
// 100 ms: Job starts
// 350 ms: Job finishes
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/RadixHeapExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- RadixHeap
```

## Members

n is the number of entries, m the size of a batch, and C the gap between the highest priority in the queue and the last
one removed.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Empty, with a starting capacity, or from a collection |
| `Count`, `Capacity`, `Comparer` | O(1) | `Comparer` is always `Comparer<TPriority>.Default` |
| `Enqueue(TElement, TPriority)` | O(1) | Returns a `PriorityQueueHandle`. Throws `ArgumentOutOfRangeException` below `LastDequeuedPriority` |
| `EnqueueRange` (2 overloads) | O(m) | Not atomic: pairs before a rejected priority stay queued |
| `Dequeue()`, `TryDequeue` | O(log C) | Sets `LastDequeuedPriority` to the removed priority |
| `Peek()`, `TryPeek`, `PeekHandle()`, `TryPeekHandle` | O(1), or one scan of the lowest bucket | The scan is cached and reused by the next dequeue. Does not change `LastDequeuedPriority` |
| `EnqueueDequeue`, `DequeueEnqueue` | as `Enqueue` + `Dequeue` | `EnqueueDequeue` returns the new element at once when it is strictly lowest |
| `TryDecreasePriority(handle, p)` | O(1) | Returns `false` if `p` is not lower; the relax step of Dijkstra |
| `UpdatePriority(handle, p)` | O(1) | An increase can add O(log C) to later dequeues |
| `Remove(handle)`, `Remove(handle, out, out)` | O(1) | Returns `false` for a stale or foreign handle |
| `Contains`, `GetElement`, `GetPriority`, `TryGetPriority` | O(1) | |
| `LastDequeuedPriority` | O(1) | The lowest priority the queue accepts; `MinValue` when new or cleared |
| `RemoveAll(Func<TElement, TPriority, bool>)` | O(n) | A throwing predicate leaves the queue unchanged; doesn't change `LastDequeuedPriority` |
| `ToOrderedArray()` | O(n log n) | Lowest first, ties in enqueue order |
| `Clear()` | O(n) | Resets `LastDequeuedPriority`; every handle becomes stale |
| `UnorderedItems` | O(1) per step | Struct enumerator over `(Element, Priority)`, versioned |
| `EnsureCapacity`, `TrimExcess` | O(capacity) | Capacity counts handle slots |

Priorities can be any built-in integer type, signed or unsigned. Entries with equal priority leave in the order they
arrived.

See [Working with the priority queues](priority-queues.md) for how handles behave.

## Performance

With a million entries. Times are for one operation.

| Operation | `RadixHeap` | `PriorityQueue` | Result |
| --- | ---: | ---: | --- |
| Take the next event and add a later one | 67 ns | 150 ns | **2.2× faster** |
| Change when an event happens | 77 ns | 195 µs | **2,500× faster** |
| Shortest paths on a map with a million points | 363 ms | 614 ms | **1.7× faster** |

The shortest-path test is Dijkstra's algorithm. Both queues add a new entry when they find a shorter path, and skip the
old one later.

[How these were measured](benchmarks.md) · [More results](design/radix-heaps.md)

---

[Design notes](design/radix-heaps.md) · [Source](../src/Lacuna.Collections/RadixHeap.cs) · [All structures](../README.md#whats-included)
