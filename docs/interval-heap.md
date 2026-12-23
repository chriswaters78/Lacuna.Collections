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

Keeping the three cheapest quotes as they come in. Once there are three, a new quote has to beat the dearest of them.

```csharp
using Lacuna.Collections;

var cheapest = new IntervalHeap<string, decimal>(maxCount: 3);
cheapest.Enqueue("Ash", 120m);
cheapest.Enqueue("Birch", 95m);
cheapest.Enqueue("Cedar", 140m);
cheapest.Enqueue("Elm", 110m);     // cheaper than Cedar, so Cedar drops out
cheapest.Enqueue("Fir", 150m);     // dearer than all three, so it isn't kept

Console.WriteLine(cheapest.PeekMin());    // Birch: the best quote
Console.WriteLine(cheapest.PeekMax());    // Ash: the one to beat

foreach (var (supplier, price) in cheapest.ToOrderedArray())
{
    Console.WriteLine($"{supplier} {price}");
}

// Prints:
// Birch 95
// Elm 110
// Ash 120
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/IntervalHeapExample.cs). To run it:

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

With 100,000 entries. Times are for one operation.

| Operation | `IntervalHeap` | Built-in .NET | Result |
| --- | ---: | ---: | --- |
| Take the lowest and the highest, and add two entries | 196 ns | 332 ns (`SortedSet`) | **1.7× faster** |
| Change an entry's priority | 40 ns | 512 ns (`SortedSet`) | **13× faster** |
| Keep the lowest 100 of a million values | 922 µs | 995 µs (`PriorityQueue`) | about the same |
| Take only the lowest, and add a new entry | 137 ns | 86 ns (`PriorityQueue`) | 1.6× slower |

If you only take from one end, `PriorityQueue` is faster.

[How these were measured](benchmarks.md) · [More results](design/interval-heaps.md)

---

[Design notes](design/interval-heaps.md) · [Source](../src/Lacuna.Collections/IntervalHeap.cs) · [All structures](../README.md#whats-included)
