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

Booking a meeting room and refusing anything that clashes.

```csharp
var roomA = new IntervalTree<DateTime, string>();   // IntervalBounds.HalfOpen by default

(string Who, double From, double To)[] requests =
[
    ("Alice Example", 9, 10),
    ("Bob Example", 10, 11.5),     // back to back with Alice: allowed
    // …
];

foreach (var (who, from, to) in requests)
{
    DateTime start = day.AddHours(from), end = day.AddHours(to);
    if (roomA.TryGetFirstOverlapping(start, end, out var clash))   // O(log n)
    {
        var ((heldFrom, heldTo), holder) = clash;   // an entry is (interval, value); both deconstruct
        output.WriteLine($"REFUSED {who,-14} {start:HH:mm}-{end:HH:mm}: clashes with {holder} {heldFrom:HH:mm}-{heldTo:HH:mm}");
    }
    else
    {
        roomA.Add(start, end, who);
        output.WriteLine($"BOOKED  {who,-14} {start:HH:mm}-{end:HH:mm}");
    }
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/IntervalTreeExample.cs), or run it:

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

With 100,000 bookings, a search is 850 to 1,750 times faster than checking each one.

| Operation | N | IntervalTree | List scan | Sorted by start, bounded length |
| --- | ---: | ---: | ---: | ---: |
| Clash check: anything overlapping a 5-wide window? | 1,000 | 11.2 ns | 194 ns (stops at the first hit) | **7.6 ns** |
| Clash check | 100,000 | 70 ns | 66,300 ns | **40 ns** |
| Stabbing query: everything containing a point | 1,000 | 30 ns | 832 ns | **9.8 ns** |
| Stabbing query | 100,000 | 125 ns | 218,000 ns | **47 ns** |
| Overlap query: everything overlapping a 100-wide window (about 12 matches) | 1,000 | 96 ns | 956 ns | **14 ns** |
| Overlap query | 100,000 | 250 ns | 216,000 ns | **63 ns** |
| Churn step: remove the oldest booking, add a new one | 1,000 | 213 ns | **84 ns** | – |
| Churn step | 10,000 | **289 ns** | 1,160 ns | – |
| Churn step | 100,000 | **533 ns** | 14,200 ns | – |
| Build from N bookings (total) | 100,000 | 17.2 ms / 6.1 MB (`Add`); 14.6 ms / 9.9 MB (constructor) | **0.45 ms / 3.0 MB** | – |

[How these were measured](benchmarks.md)

---

[Design notes](design/interval-tree.md) · [Source](../src/Lacuna.Collections/IntervalTree.cs) · [All structures](../README.md#whats-included)
