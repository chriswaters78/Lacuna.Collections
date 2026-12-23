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

A top-three leaderboard with one entry for each player. The comparer puts the highest score first, so "decrease" means
moving up the board and `PeekMin` is the leader.

```csharp
using Lacuna.Collections;

var highestFirst = Comparer<int>.Create((a, b) => b.CompareTo(a));
var topThree = new KeyedIntervalHeap<string, int>(highestFirst, maxCount: 3);

topThree.EnqueueOrDecrease("Ann", 50);
topThree.EnqueueOrDecrease("Ben", 70);
topThree.EnqueueOrDecrease("Cat", 60);

Console.WriteLine(topThree.EnqueueOrDecrease("Dan", 65));   // Replaced: Dan is in and Ann is out
Console.WriteLine(topThree.EnqueueOrDecrease("Cat", 40));   // Unchanged: Cat has done better before
Console.WriteLine(topThree.EnqueueOrDecrease("Cat", 90));   // Decreased: a new best, so Cat moves up

Console.WriteLine(topThree.PeekMin());         // Cat: in the lead
Console.WriteLine(topThree.PeekMax());         // Dan: in third place
Console.WriteLine(topThree.Contains("Ann"));   // False
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/KeyedIntervalHeapExample.cs). To run it:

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

With 100,000 entries. Times are for one operation.

| Operation | `KeyedIntervalHeap` | `SortedSet` and `Dictionary` | Result |
| --- | ---: | ---: | --- |
| Take the lowest and the highest, and add two entries | 216 ns | 385 ns | **1.8× faster** |
| Change an item's priority | 52 ns | 604 ns | **12× faster** |
| Look up an item's priority | 6.3 ns | 2.4 ns | 2.7× slower |

The alternative is two collections that you have to keep in step yourself. [`IntervalHeap`](interval-heap.md) is a
little faster if you can keep a handle for each entry.

[How these were measured](benchmarks.md) · [More results](design/interval-heaps.md)

---

[Design notes](design/interval-heaps.md) · [Source](../src/Lacuna.Collections/KeyedIntervalHeap.cs) · [All structures](../README.md#whats-included)
