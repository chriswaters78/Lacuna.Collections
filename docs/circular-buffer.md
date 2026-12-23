# `CircularBuffer<T>`

Keeps the last N items and forgets the rest. When it's full, adding an item replaces the oldest. It never grows, and
never allocates memory after it's created.

**Good for**

- the last 100 log lines
- moving averages
- rate limiting: how many requests in the last ten seconds?
- audio and sensor samples

**Choose something else when**

- it needs to grow, or nothing should be dropped automatically: use [`Deque<T>`](deque.md) or `Queue<T>`

## Example

A rate limiter that allows three requests in any ten seconds. It only has to remember the last three it accepted.

```csharp
using Lacuna.Collections;

var accepted = new CircularBuffer<int>(3);   // when each request was accepted, in seconds

foreach (int now in new[] { 0, 2, 5, 7, 11 })
{
    // If there have been three, and the oldest was under ten seconds ago, it's too soon.
    bool tooSoon = accepted.IsFull && now - accepted.PeekFirst() < 10;
    if (!tooSoon)
    {
        accepted.AddLast(now);               // when full, this replaces the oldest
    }

    Console.WriteLine($"{now} s: {(tooSoon ? "refused" : "accepted")}");
}

// Prints:
// 0 s: accepted
// 2 s: accepted
// 5 s: accepted
// 7 s: refused
// 11 s: accepted
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/CircularBufferExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- CircularBuffer
```

## Quick tour

```csharp
var recent = new CircularBuffer<int>(capacity: 3);
recent.AddLast(1);
recent.AddLast(2);
recent.AddLast(3);                          // full: 1, 2, 3
bool full = recent.AddLast(4, out int dropped);   // true, dropped 1; now 2, 3, 4
int newest = recent[^1];                    // 4; recent[0] is the oldest
foreach (int x in recent.EnumerateBackward()) { }   // 4, 3, 2

// Sum without copying: the contents as two spans, oldest first.
recent.GetSpans(out ReadOnlySpan<int> first, out ReadOnlySpan<int> second);

recent.SetCapacity(2);                      // keeps the newest: 3, 4
```

## Members

n is the number of items. Item 0 is the oldest.

| Member | Time | Notes |
| --- | --- | --- |
| `new(capacity)`, `new(capacity, IEnumerable<T>)` | O(capacity), O(capacity + m) | The second keeps the last `capacity` of m elements |
| `Count`, `Capacity`, `IsFull`, indexer get and set | O(1) | Index 0 is the oldest. Setting an element invalidates enumerators, as in `List<T>` |
| `AddLast(item)`, `AddLast(item, out overwritten)` | O(1) | When full, overwrites the oldest; the second form returns it and `true` |
| `AddFirst(item)`, `AddFirst(item, out overwritten)` | O(1) | When full, overwrites the newest |
| `RemoveFirst`, `RemoveLast`, `PeekFirst`, `PeekLast` | O(1) | Throw `InvalidOperationException` when empty |
| `TryRemoveFirst`, `TryRemoveLast`, `TryPeekFirst`, `TryPeekLast` | O(1) | Return `false` when empty |
| `GetSpans(out first, out second)` | O(1) | Read-only views of the storage, oldest first; valid until the next change |
| `IndexOf`, `Contains` | O(n) | `EqualityComparer<T>.Default`, vectorized for primitives via `Array.IndexOf` |
| `SetCapacity(int)` | O(min(n, capacity)) | Keeps the newest elements if they don't all fit |
| `Clear()` | O(n), or O(1) | O(1) when `T` holds no references. Keeps the capacity |
| `GetEnumerator()`, `EnumerateBackward()` | O(1) per step | Struct enumerators, oldest first and newest first |
| `ToArray()`, `CopyTo(T[], int)` | O(n) | Oldest first, in at most two block copies |

## Performance

With the last 1,000 items. Times are for one operation.

| Operation | `CircularBuffer` | `Queue` | Result |
| --- | ---: | ---: | --- |
| Add an item and drop the oldest | 0.48 ns | 2.2 ns | **4.6× faster** |
| Read the newest item | 0.56 ns | 1.1 µs | **1,900× faster** |
| Read the item at a position | 0.72 ns | 465 ns | **650× faster** |

`Queue` can only reach the newest item, or one in the middle, by looping.

[How these were measured](benchmarks.md) · [More results](design/circular-buffer.md)

---

[Design notes](design/circular-buffer.md) · [Source](../src/Lacuna.Collections/CircularBuffer.cs) · [All structures](../README.md#whats-included)
