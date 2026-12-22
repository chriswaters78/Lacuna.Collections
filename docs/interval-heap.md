# `IntervalHeap<TElement, TPriority>`

A priority queue with two ends: look at or remove the lowest entry *or* the highest. It can also be capped at a fixed
size, so it keeps the best few and throws the rest away.

**Good for**

- keeping the best 10 of a long stream, while knowing the score to beat
- taking urgent work from one end and dropping the least important from the other
- searches that keep a limited list of candidates

**Choose something else when**

- you only take from one end: `PriorityQueue` is 1.5 to 2 times faster, and
  [`IndexedPriorityQueue`](indexed-priority-queue.md) is faster if you need to change entries
- you want to update entries by item, not by handle: use [`KeyedIntervalHeap`](keyed-interval-heap.md)

## Example

Keeping the three cheapest quotes from a stream. The cheapest is at one end, and the price to beat is at the other.

```csharp
// Bounded to three; stable, so of two equal prices the earlier quote is kept.
var shortlist = new IntervalHeap<string, decimal>(stable: true, maxCount: 3);

foreach (var (supplier, price) in quotes)
{
    string outcome = shortlist.EnqueueAndEvict(supplier, price, out _, out string? dropped, out decimal droppedPrice) switch
    {
        EnqueueResult.Added => "shortlisted",
        EnqueueResult.Replaced => $"shortlisted, replacing {dropped} ({droppedPrice})",
        _ => "rejected: not below the price to beat",   // EnqueueResult.Rejected
    };
    shortlist.TryPeekMax(out _, out decimal toBeat);   // O(1): the dearest quote still kept
    output.WriteLine($"{supplier} at {price,5}: {outcome,-44} price to beat {toBeat}");
}

// Award in order, cheapest first, from the min end.
output.WriteLine("Shortlist, cheapest first:");
while (shortlist.TryDequeueMin(out string? supplier, out decimal price))
{
    output.WriteLine($"  {supplier} {price}");
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/IntervalHeapExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IntervalHeap
```

## Quick tour

```csharp
var queue = new IntervalHeap<string, int>();
PriorityQueueHandle report = queue.Enqueue("report", 5);
queue.Enqueue("email", 1);
queue.Enqueue("backup", 9);

string next = queue.PeekMin();             // "email"
string last = queue.PeekMax();             // "backup"
queue.UpdatePriority(report, 0);           // "report" moves to the front
queue.DequeueMin();                        // "report"
queue.DequeueMax();                        // "backup"
```

## Options

Both are optional constructor arguments, and you can combine them:

- **`maxCount: 3`** keeps only the three lowest entries. Once it's full, a new entry either pushes out the highest or is
  turned away. To keep the three *highest*, pass a comparer that puts higher values first.
- **`stable: true`** makes entries with equal priority leave the low end in the order they arrived.

## Members

n is the number of entries and m the size of a batch.

| Member | Time | Notes |
| --- | --- | --- |
| Constructors | O(1), or O(n) from a collection | Empty, with a starting capacity, or from a collection |
| `Count`, `Capacity`, `Comparer`, `MaxCount`, `IsStable` | O(1) | `MaxCount` is `null` for an unbounded queue |
| `Enqueue(TElement, TPriority)` | O(log n) | Returns a handle; in a full bounded queue, `default` if the new entry was not admitted |
| `EnqueueAndEvict(..., out handle, out evictedElement, out evictedPriority)` | O(log n) | Returns an [`EnqueueResult`](priority-queues.md); on `Replaced` the evicted entry is in the `out` values, on `Rejected` the handle is `default` |
| `EnqueueRange` (2 overloads) | O(m) into an empty queue, else O(m log n) | Bulk build bottom-up; no handles returned. |
| `PeekMin`, `PeekMax`, `TryPeekMin`, `TryPeekMax` | O(1) | |
| `PeekMinHandle`, `PeekMaxHandle`, `TryPeekMinHandle`, `TryPeekMaxHandle` | O(1) | The handle of the entry each end would remove |
| `DequeueMin`, `DequeueMax`, `TryDequeueMin`, `TryDequeueMax` | O(log n) | |
| `Contains`, `GetElement`, `GetPriority`, `TryGetPriority` (by handle) | O(1) | |
| `UpdatePriority`, `TryDecreasePriority` (by handle) | O(log n) | Moves the entry towards whichever end it now belongs to |
| `Remove(handle)`, `Remove(handle, out element, out priority)` | O(log n) | `false` for a stale handle |
| `RemoveAll(Func<TElement, TPriority, bool>)` | O(n) | Rebuilds the heap once; a throwing predicate leaves the queue unchanged |
| `Clear()` | O(n) | Makes every outstanding handle stale |
| `ToOrderedArray()` | O(n log n) | Lowest first, ties in enqueue order when stable; reverse it for the max end's order |
| `UnorderedItems` | O(1) per step | Struct enumerator, versioned, like `PriorityQueue`'s |
| `EnsureCapacity`, `TrimExcess` | O(n) | `TrimExcess` keeps live handles valid |

See [Working with the priority queues](priority-queues.md) for how handles and `EnqueueResult` work.

## Performance

**Taking from both ends**

| N | IntervalHeap | KeyedIntervalHeap | 2 × PriorityQueue, lazy deletion | SortedSet&lt;(priority, id)&gt; |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | **1.06 ms / 20 KB** | 1.41 ms / 50 KB | 1.28 ms / 506 KB | 2.04 ms / 984 KB |
| 100,000 | 4.23 ms / 1.9 MB | 5.72 ms / 4.8 MB | **3.75 ms** / 4.7 MB | 18.6 ms / 5.5 MB |

**Keeping the lowest K of a million values**

| K | IntervalHeap (`maxCount: K`) | PriorityQueue max-heap of K | SortedSet of K |
| ---: | ---: | ---: | ---: |
| 100 | 747 µs | **745 µs** | 1.68 ms |
| 10,000 | **5.98 ms** | 6.27 ms | 14.1 ms |

**Used as an ordinary priority queue**

| Workload | Size | PriorityQueue | IntervalHeap | KeyedIntervalHeap |
| --- | ---: | ---: | ---: | ---: |
| Enqueue N, dequeue all | 100,000 | **8.5 ms** | 12.9 ms | 17.3 ms |
| Dijkstra, weights ≤ 100 | 1,000,000 vertices | **577 ms** (lazy deletion) | 892 ms | 1,020 ms |
| 1,000 timer reschedules and fires | 100,000 timers | **1.26 ms** (lazy deletion) | 2.53 ms | 3.21 ms |

[How these were measured](benchmarks.md)

---

[Design notes](design/interval-heaps.md) · [Source](../src/Lacuna.Collections/IntervalHeap.cs) · [All structures](../README.md#whats-included)
