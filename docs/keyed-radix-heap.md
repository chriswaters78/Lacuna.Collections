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

The shortest route across a warehouse floor, with the grid cell as the key.

```csharp
var cost = new Dictionary<(int R, int C), int> { [start] = 0 };
var cameFrom = new Dictionary<(int R, int C), (int R, int C)>();
var frontier = new KeyedRadixHeap<(int R, int C), int>();
frontier.Enqueue(start, 0);

while (frontier.TryDequeue(out var cell, out int soFar))
{
    if (cell == end) break;
    foreach (var (dr, dc) in (ValueTuple<int, int>[])[(-1, 0), (1, 0), (0, -1), (0, 1)])
    {
        (int R, int C) next = (cell.R + dr, cell.C + dc);
        if (next.R < 0 || next.R >= rows || next.C < 0 || next.C >= cols || floor[next.R][next.C] == '#') continue;

        int step = floor[next.R][next.C] == '~' ? 4 : 1;
        if (cost.TryGetValue(next, out int known) && known <= soFar + step) continue;

        cost[next] = soFar + step;
        cameFrom[next] = cell;
        frontier.EnqueueOrDecrease(next, soFar + step);   // add it, or lower its cost: O(1)
    }
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/KeyedRadixHeapExample.cs), or run it:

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

See the [`RadixHeap` page](radix-heap.md#performance), which measures both.

[How these were measured](benchmarks.md)

---

[Design notes](design/radix-heaps.md) · [Source](../src/Lacuna.Collections/KeyedRadixHeap.cs) · [All structures](../README.md#whats-included)
