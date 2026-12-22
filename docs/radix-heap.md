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

A simulation of a job server. Each job has a timeout, which is cancelled if the job finishes first.

```csharp
var events = new RadixHeap<(Kind Kind, int Job), long>();   // priority: simulated time in ms
var timeouts = new PriorityQueueHandle[jobs.Length];
// …
long workerFreeAt = 0;
while (events.TryDequeue(out var e, out long now))   // events come out in time order
{
    string job = jobs[e.Job].Job;
    switch (e.Kind)
    {
        case Kind.Arrive:
            timeouts[e.Job] = events.Enqueue((Kind.Timeout, e.Job), now + TimeoutMs);
            workerFreeAt = Math.Max(now, workerFreeAt) + jobs[e.Job].Duration;   // queue behind earlier jobs
            events.Enqueue((Kind.Finish, e.Job), workerFreeAt);                  // never earlier than now
            output.WriteLine($"{now,5} ms  {job} arrives; will finish at {workerFreeAt} ms");
            break;
        case Kind.Finish:
            bool cancelled = events.Remove(timeouts[e.Job]);   // false if the timeout already fired
            output.WriteLine($"{now,5} ms  {job} finishes{(cancelled ? "; timeout cancelled" : ", but the client had already given up")}");
            break;
        case Kind.Timeout:
            output.WriteLine($"{now,5} ms  {job} TIMED OUT after {TimeoutMs} ms");
            break;
    }
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/RadixHeapExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- RadixHeap
```

## Quick tour

```csharp
var queue = new RadixHeap<int, long>();          // any built-in integer type, signed or unsigned
var handles = new PriorityQueueHandle[graph.VertexCount];
handles[source] = queue.Enqueue(source, 0);

while (queue.TryDequeue(out int u, out long d))  // LastDequeuedPriority is now d
{
    foreach (var (v, weight) in graph.Edges(u))
    {
        if (handles[v].IsDefault)
            handles[v] = queue.Enqueue(v, d + weight);           // d + weight >= d: allowed
        else if (queue.Contains(handles[v]))                     // not yet settled
            queue.TryDecreasePriority(handles[v], d + weight);   // O(1) relax step
    }
}

queue.Enqueue(-1, queue.LastDequeuedPriority - 1); // throws ArgumentOutOfRangeException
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

On a graph with a million points, Dijkstra runs 1.4 to 1.8 times faster than with `PriorityQueue`.

**Dijkstra's shortest paths**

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

"Lazy" means adding a duplicate entry and skipping the old one later, instead of changing its priority.

[How these were measured](benchmarks.md)

---

[Design notes](design/radix-heaps.md) · [Source](../src/Lacuna.Collections/RadixHeap.cs) · [All structures](../README.md#whats-included)
