# `KeyedRadixHeap<TElement, TPriority>`

[`RadixHeap`](radix-heap.md) where you update entries by naming the item, not by keeping a handle. Each item can be in
it only once, and priorities still have to be whole numbers that only go up.

**Good for**

- shortest paths where the location itself, such as a grid cell, is the natural key

**Choose something else when**

- speed is the reason you want a radix heap: the lookup on each call uses up the advantage on large graphs, so use
  [`RadixHeap`](radix-heap.md) with an array of handles
- priorities can go down: use [`KeyedPriorityQueue`](keyed-priority-queue.md)

## Example

The quickest way across a room, from the top left to the bottom right. Each number is how many seconds that square takes
to cross. The square itself is the key, so there are no handles to keep.

```csharp
using Lacuna.Collections;

int[,] seconds =
{
    { 1, 1, 9 },
    { 9, 1, 9 },
    { 9, 1, 1 },
};
(int Row, int Column) start = (0, 0), end = (2, 2);

var queue = new KeyedRadixHeap<(int Row, int Column), int>();   // priority: seconds to get there
var done = new HashSet<(int Row, int Column)>();
queue.Enqueue(start, 0);

while (queue.TryDequeue(out var square, out int soFar))
{
    if (square == end)
    {
        Console.WriteLine(soFar);   // 4 seconds
        break;
    }

    done.Add(square);
    foreach (var (down, across) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
    {
        (int Row, int Column) next = (square.Row + down, square.Column + across);
        bool inside = next.Row is >= 0 and < 3 && next.Column is >= 0 and < 3;
        if (inside && !done.Contains(next))
        {
            // Adds the square, or lowers its time if this way is quicker.
            queue.EnqueueOrDecrease(next, soFar + seconds[next.Row, next.Column]);
        }
    }
}
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/KeyedRadixHeapExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- KeyedRadixHeap
```

## Members

It has every member of [`RadixHeap`](radix-heap.md#members), plus these, which take the item itself:

| Member | Time | Notes |
| --- | --- | --- |
| `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(1) | A call that would break the monotone rule throws `ArgumentOutOfRangeException` and leaves the queue and the element index unchanged |

## Performance

With a million entries. Times are for one operation.

| Operation | `KeyedRadixHeap` | `PriorityQueue` | Result |
| --- | ---: | ---: | --- |
| Take the next event and add a later one | 222 ns | 146 ns | 1.5× slower |
| Change when an event happens | 153 ns | 204 µs | **1,300× faster** |
| Shortest paths on a map with a million points | 606 ms | 613 ms | about the same |

The shortest-path test is Dijkstra's algorithm. This queue lowers an item's priority when it finds a shorter path;
`PriorityQueue` adds a new entry and skips the old one later. If you don't need to change entries,
[`RadixHeap`](radix-heap.md) is faster.

[How these were measured](benchmarks.md) · [More results](design/radix-heaps.md)

---

[Design notes](design/radix-heaps.md) · [Source](../src/Lacuna.Collections/KeyedRadixHeap.cs) · [All structures](../README.md#whats-included)
