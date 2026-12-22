# `KeyedIntervalHeap<TElement, TPriority>`

A two-ended priority queue where you update entries by naming the item. It's [`IntervalHeap`](interval-heap.md) without
the handles, and each item can be in it only once.

**Good for**

- live leaderboards: one entry for each player, with their best score
- "top N" lists where the same item can improve its place

**Choose something else when**

- items can repeat, or you don't mind keeping handles: use [`IntervalHeap`](interval-heap.md), as looking items up adds
  about 35% to the time
- you only take from one end: use [`KeyedPriorityQueue`](keyed-priority-queue.md)

## Example

A top-three leaderboard. The comparer puts the highest score first, so "decrease" here means moving up the board.

```csharp
// Higher scores are better, so reverse the comparer: the "min" end is the leader.
var highestFirst = Comparer<int>.Create((a, b) => b.CompareTo(a));
var top3 = new KeyedIntervalHeap<string, int>(highestFirst, stable: true, maxCount: 3);
// …
foreach (var (player, score) in results)
{
    // "Decrease" means "move towards the front", which with this comparer is a higher score.
    string outcome = top3.EnqueueOrDecrease(player, score) switch
    {
        EnqueueResult.Added => "on the board",
        EnqueueResult.Replaced => "on the board, 3rd out",   // the old 3rd place was evicted
        EnqueueResult.Decreased => "personal best",
        EnqueueResult.Unchanged => "not a personal best",
        _ => "turned away",                                   // EnqueueResult.Rejected
    };
    top3.TryPeekMax(out _, out int third);   // O(1): third place, the score a newcomer must beat
    string toBeat = top3.Count < top3.MaxCount ? "places still open" : $"score to beat {third}";
    output.WriteLine($"{player,-14} {score}: {outcome,-21} leader {top3.PeekMin()}, {toBeat}");
}

output.WriteLine($"Bob still listed? {top3.Contains("Bob Example")}");

// Dan is disqualified: remove by name, no handle needed.
top3.Remove("Dan Example");
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/KeyedIntervalHeapExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- KeyedIntervalHeap
```

## Members

It has every member of [`IntervalHeap`](interval-heap.md#members), and takes the same `maxCount` and `stable` options.
These extra members take the item itself:

| Member | Time | Notes |
| --- | --- | --- |
| `ElementComparer`, `Contains(e)`, `TryGetHandle`, `TryGetPriority(e)` | O(1) | |
| `EnqueueOrUpdate`, `EnqueueOrDecrease`, `TryEnqueue`, `UpdatePriority(e, p)`, `Remove(e)`, `Remove(e, out p)` | O(log n) | See the notes below |

When the queue is full:

- an item that is pushed out or turned away is no longer in the queue, so `Contains` returns `false`
- `EnqueueOrDecrease` and `EnqueueAndEvict` tell you what happened with an
  [`EnqueueResult`](priority-queues.md#what-happened-to-my-entry)
- `TryEnqueue` returns `false` for an item that was turned away, and `Enqueue` and `EnqueueOrUpdate` return an empty
  handle

`EnqueueRange` adds items one at a time, so it is O(m log n).

## Performance

See the [`IntervalHeap` page](interval-heap.md#performance), which measures both.

[How these were measured](benchmarks.md)

---

[Design notes](design/interval-heaps.md) · [Source](../src/Lacuna.Collections/KeyedIntervalHeap.cs) · [All structures](../README.md#whats-included)
