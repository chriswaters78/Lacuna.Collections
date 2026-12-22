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

A rate limiter that allows five requests in any ten seconds.

```csharp
private readonly CircularBuffer<double> _accepted = new(limit);   // times of the last `limit` accepted requests

public bool TryAccept(double now, out double retryAt)
{
    if (_accepted.IsFull && now - _accepted.PeekFirst() < windowSeconds)
    {
        retryAt = _accepted.PeekFirst() + windowSeconds;
        return false;
    }

    _accepted.AddLast(now);   // when full, overwrites the oldest time, which is now outside the window
    retryAt = now;
    return true;
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/CircularBufferExample.cs), or run it:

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

Adding is 3 to 4 times faster than keeping a `Queue<T>` trimmed to size.

| Operation | N | CircularBuffer | Queue | Deque |
| --- | ---: | ---: | ---: | ---: |
| Add to a full buffer, dropping the oldest | 1,000 | **0.57 ns** | 2.39 ns | 1.89 ns |
| Add to a full buffer, dropping the oldest | 100,000 | **0.64 ns** | 1.97 ns | 1.21 ns |
| Sum the contents (total) | 1,000 | **69 ns** (`GetSpans`, vector sum); 447 ns `foreach` | 428 ns `foreach` | – |
| Sum the contents (total) | 100,000 | **5.8 µs** (`GetSpans`, vector sum); 45.6 µs `foreach` | 43.5 µs `foreach` | – |
| Read the element at a random position | 1,000 | **0.53 ns** | 434 ns (`ElementAt`) | – |
| Read the element at a random position | 100,000 | **0.66 ns** | 37,600 ns (`ElementAt`) | – |

[How these were measured](benchmarks.md)

---

[Design notes](design/circular-buffer.md) · [Source](../src/Lacuna.Collections/CircularBuffer.cs) · [All structures](../README.md#whats-included)
