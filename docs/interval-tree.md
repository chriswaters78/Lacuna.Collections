# `IntervalTree<TKey, TValue>`

Stores things that have a start and an end, and quickly finds the ones that overlap. Ask "does this booking clash with
anything?" or "what was in force on this date?" without checking every entry.

**Good for**

- room and resource bookings
- prices, rates or policies that apply between two dates
- finding which range an IP address falls in

**Choose something else when**

- there are only a few entries and they change constantly: scanning a `List` is fine
- every interval is short and they rarely change: a sorted array can be faster

## Example

Bookings for a meeting room.

```csharp
using Lacuna.Collections;

var room = new IntervalTree<TimeOnly, string>();
room.Add(new(9, 0), new(10, 0), "Alice");
room.Add(new(10, 0), new(11, 30), "Bob");    // starts as Alice finishes, so it doesn't clash

// Can someone have the room from 11:00 to 12:00?
if (room.TryGetFirstOverlapping(new(11, 0), new(12, 0), out var clash))
{
    Console.WriteLine($"No, {clash.Value} has it until {clash.Key.End:HH:mm}");   // No, Bob has it until 11:30
}

// And from 11:30?
Console.WriteLine(room.AnyOverlapping(new(11, 30), new(12, 30)));   // False: it's free
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/IntervalTreeExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IntervalTree
```

## Quick tour

```csharp
var day  = new DateTime(2026, 3, 2);
var room = new IntervalTree<DateTime, string>();          // half-open [start, end)
room.Add(day.AddHours(9),  day.AddHours(10), "Stand-up");
room.Add(day.AddHours(10), day.AddHours(12), "Design review");
room.Add(day.AddHours(14), day.AddHours(15), "1:1");

room.AnyOverlapping(day.AddHours(10), day.AddHours(11));  // true: clashes with the design review
room.AnyOverlapping(day.AddHours(12), day.AddHours(14));  // false: 12:00 to 14:00 is free

foreach (var (slot, meeting) in room.EnumerateOverlapping(day.AddHours(9.5), day.AddHours(11)))
{
    // "Stand-up" (09:00 to 10:00), then "Design review" (10:00 to 12:00)
}

room.EnumerateContaining(day.AddHours(10));               // "Design review" only: 10:00 ends the stand-up
room.Remove(day.AddHours(10), day.AddHours(12), "Design review");
```

## Does the end count?

By default an interval includes its start but not its end, so a meeting that finishes at 10:00 doesn't clash with one
that starts at 10:00. If you need both ends included, pass `IntervalBounds.Closed`.

| `IntervalBounds` | Meaning | Touching `[1, 5]` and `[5, 9]` | `start == end` | Good for |
| --- | --- | --- | --- | --- |
| `HalfOpen` (default) | `[start, end)`: start included, end excluded | Don't overlap | Rejected: the interval would hold no points | Times and dates with a time of day, bookings, `Range`-style indexes |
| `Closed` | `[start, end]`: both included | Overlap at 5 | Allowed: a single point | Integers, IP address ranges, whole-day dates (`DateOnly`) |

An interval whose start is after its end is rejected with an `ArgumentException`. So is an empty one, where the start
equals the end and the end isn't included.

## Members

n is the number of entries, k the number a query returns, and d the number that share one interval.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IntervalBounds, comparer = null, valueComparer = null)` | O(1) | An empty tree |
| `new(collection, IntervalBounds, comparer = null, valueComparer = null)` | O(n), or O(n log n) if unsorted | Builds a perfectly balanced tree; equal intervals keep the order supplied |
| `Add(start, end, value)` | O(log n) | The same interval, and the same interval and value, can be added more than once |
| `Remove(start, end, value)` | O(log n + d) | Removes the first matching entry, in the order added; values are matched with `ValueComparer` |
| `Contains(start, end, value)` | O(log n + d) | |
| `Clear()` | O(1) | |
| `AnyOverlapping(start, end)`, `AnyContaining(point)` | O(log n) | Follows one root-to-leaf path. This is the booking clash check |
| `TryGetFirstOverlapping`, `TryGetFirstContaining` | O(log n) | Gets the first match in (start, end) order |
| `EnumerateOverlapping(start, end)`, `EnumerateContaining(point)` | O(log n) to the first match, then at most O(log n) per match | Results come in (start, end) order. Struct enumerable, no allocation, not a live view |
| `GetEnumerator()` | O(1) amortized per step | Entries come in (start, end) order, then the order added. Struct enumerator, no allocation |
| `Min`, `Max` | O(log n) | First and last entries in (start, end) order; `default` when empty |
| `Extent` | O(log n) | From the earliest start to the latest end; `default` when empty |
| `Count`, `Bounds`, `Comparer`, `ValueComparer` | O(1) | |
| `CopyTo`, `ToArray()` | O(n) | |

## Performance

With 100,000 bookings. Times are for one operation.

| Operation | `IntervalTree` | `List` | Result |
| --- | ---: | ---: | --- |
| Check whether a booking clashes | 77 ns | 160 µs | **2,100× faster** |
| Find everything on at one moment | 88 ns | 236 µs | **2,700× faster** |
| Remove a booking and add it back | 382 ns | 29 µs | **75× faster** |

The list has to be checked from the start each time. With a few dozen bookings, a list is fine.

[How these were measured](benchmarks.md) · [More results](design/interval-tree.md)

---

[Design notes](design/interval-tree.md) · [Source](../src/Lacuna.Collections/IntervalTree.cs) · [All structures](../README.md#whats-included)
