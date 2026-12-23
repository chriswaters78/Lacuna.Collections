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

Undo history that remembers the last three edits. New edits go on the end, undo takes from the end, and the oldest drops
off the front.

```csharp
using Lacuna.Collections;

var history = new Deque<string>();
foreach (string edit in new[] { "add title", "add picture", "delete line", "change font" })
{
    history.AddLast(edit);
    if (history.Count > 3)
    {
        history.RemoveFirst();
    }
}

Console.WriteLine(history.RemoveLast());         // change font: the first thing to undo
Console.WriteLine(string.Join(", ", history));   // add picture, delete line
Console.WriteLine(history[0]);                   // add picture: any position is quick to read
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/DequeUndoHistoryExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DequeUndoHistory
```

Another sample finds [the busiest minute of the last five](../samples/Lacuna.Collections.Samples/Examples/DequeExample.cs).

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

With 100,000 items. Times are for one operation.

| Operation | `Deque` | `List` | Result |
| --- | ---: | ---: | --- |
| Read the item at a position | 1.1 ns | 0.73 ns | 1.4× slower |
| Add to the end and remove it | 1.3 ns | 1.1 ns | 1.2× slower |
| Add to the front and remove it | 1.9 ns | 11 µs | **5,700× faster** |

`List` has to move every item along to make room at the front. If you only work at the end, stay with `List`.

[How these were measured](benchmarks.md) · [More results](design/deque.md)

---

[Design notes](design/deque.md) · [Source](../src/Lacuna.Collections/Deque.cs) · [All structures](../README.md#whats-included)
