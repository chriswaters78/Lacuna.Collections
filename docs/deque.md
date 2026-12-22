# `Deque<T>`

A list that's fast at both ends. Add or remove at the front or the back, and still reach any item by its position. .NET
has nothing like it: `Queue<T>` and `Stack<T>` each work from one end, and `List<T>` has to move everything to change
the front.

**Good for**

- the highest or lowest value in a sliding window
- undo history with a limit: add at one end, drop the oldest from the other
- work queues where urgent items go to the front

**Choose something else when**

- you mostly read by position or loop over it: `List<T>` is about 1.5 to 2 times faster
- you always want to keep exactly the last N items: use [`CircularBuffer<T>`](circular-buffer.md)

## Example

The busiest minute of the last five, updated as each minute arrives.

```csharp
var candidates = new Deque<int>();   // minutes, oldest first, with strictly decreasing request counts

for (int minute = 0; minute < requests.Length; minute++)
{
    while (candidates.TryPeekLast(out int last) && requests[last] <= requests[minute])
    {
        candidates.RemoveLast();          // beaten by this minute: never the peak again
    }

    candidates.AddLast(minute);
    if (candidates.PeekFirst() <= minute - Window)
    {
        candidates.RemoveFirst();         // fell out of the window
    }

    int peak = candidates.PeekFirst();
    // …
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/DequeExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- Deque
```

A second sample is an
[undo history that forgets its oldest edit](../samples/Lacuna.Collections.Samples/Examples/DequeUndoHistoryExample.cs).

## Quick tour

```csharp
var deque = new Deque<int>([3, 4, 5]);
deque.AddFirst(2);                  // 2, 3, 4, 5
deque.AddLast(6);                   // 2, 3, 4, 5, 6
int first = deque.RemoveFirst();    // 2; the deque is 3, 4, 5, 6
int last = deque.RemoveLast();      // 6; the deque is 3, 4, 5
int middle = deque[1];              // 4: O(1) by index
deque.Insert(1, 9);                 // 3, 9, 4, 5: only the 3 moves
deque.Rotate(1);                    // 9, 4, 5, 3
foreach (int x in deque.EnumerateBackward()) { }   // 3, 5, 4, 9
```

## Members

n is the number of items and m the number added or removed.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(int capacity)`, `new(IEnumerable<T>)` | O(1), O(1), O(n) | |
| `Count`, `Capacity`, indexer get and set | O(1) | Setting an element invalidates enumerators, as in `List<T>` |
| `AddFirst`, `AddLast` | Amortized O(1) | The array doubles when full |
| `RemoveFirst`, `RemoveLast`, `PeekFirst`, `PeekLast` | O(1) | Throw `InvalidOperationException` when empty |
| `TryRemoveFirst`, `TryRemoveLast`, `TryPeekFirst`, `TryPeekLast` | O(1) | Return `false` when empty |
| `AddRange(IEnumerable<T>)` | O(m) | Appends; an `ICollection<T>` is copied in bulk after growing at most once |
| `Insert(index, item)`, `RemoveAt(index)` | O(min(index, n − index)) | Moves only the shorter side, so both are O(1) near either end |
| `RemoveRange(index, count)` | O(min(index, n − index − count)) | Plus O(count) to clear the slots when `T` holds references. Removing a prefix or suffix moves nothing |
| `Rotate(int count)` | O(min(k, n − k)) | Moves k = count mod n elements from the front to the back (negative: back to front). O(1) when `Count == Capacity` |
| `IndexOf`, `Contains`, `Remove(T)` | O(n) | `EqualityComparer<T>.Default`, vectorized for primitives via `Array.IndexOf` |
| `Clear()` | O(n), or O(1) | O(1) when `T` holds no references. Keeps the capacity |
| `EnsureCapacity(int)`, `TrimExcess()`, `TrimExcess(int)` | O(n) if resized | As in `Queue<T>` and `List<T>` |
| `GetEnumerator()`, `EnumerateBackward()` | O(1) per step | Struct enumerators |
| `ToArray()`, `CopyTo(T[], int)` | O(n) | First to last, in at most two block copies |

## Performance

Adding and removing at both ends is 6 times faster than with `LinkedList<T>`. Inserting near the front of 100,000 items
is 270 times faster than with `List<T>`.

| Operation | N | Deque | LinkedList | Queue, List or a scan |
| --- | ---: | ---: | ---: | ---: |
| Sliding-window maximum, window 100 (total) | 1,000 | **2.0 µs** / 184 B | 13.3 µs / 48 KB | 19.9 µs (vectorized rescan of the window) |
| Sliding-window maximum, window 100 (total) | 100,000 | **0.72 ms** / 184 B | 1.82 ms / 4.8 MB | 2.13 ms |
| Add at a random end, remove from a random end | 1,000 | **2.6 ns** / 0 B | 16.0 ns / 48 B | – |
| Add at a random end, remove from a random end | 100,000 | **3.0 ns** / 0 B | 19.0 ns / 48 B | – |
| `AddFirst` N values (total) | 1,000 | **1.7 µs** / 8 KB | 6.2 µs / 47 KB | – |
| `AddFirst` N values (total) | 100,000 | **0.42 ms** / 1.0 MB | 1.40 ms / 4.6 MB | – |
| FIFO: `AddLast` + `RemoveFirst` | 100,000 | **1.40 ns** | – | 1.89 ns (`Queue` Enqueue + Dequeue) |
| `Insert` + `RemoveAt` among the first 16 | 1,000 | **34 ns** | – | 61 ns (`List`) |
| `Insert` + `RemoveAt` among the first 16 | 100,000 | **34 ns** | – | 9,020 ns (`List`) |
| `Insert` + `RemoveAt` at random indexes | 1,000 | 64 ns | – | **39 ns** (`List`) |
| `Insert` + `RemoveAt` at random indexes | 100,000 | **2.2 µs** | – | 4.4 µs (`List`) |
| Read at a random index | 100,000 | 0.73 ns | – | **0.46 ns** (`List`) |
| `foreach` over all (total) | 100,000 | 47 µs | 118 µs | **32 µs** (`List`) |

[How these were measured](benchmarks.md)

---

[Design notes](design/deque.md) · [Source](../src/Lacuna.Collections/Deque.cs) · [All structures](../README.md#whats-included)
