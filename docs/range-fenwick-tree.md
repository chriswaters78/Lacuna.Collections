# `RangeFenwickTree<T>`

Like [`FenwickTree<T>`](fenwick-tree.md), but one call can add an amount to a whole range of numbers, however long the
range is.

**Good for**

- occupancy: a booking adds rooms to every night of the stay
- capacity planning: a job uses 3 units for every hour it runs
- anything where changes cover stretches and you need totals over stretches

**Choose something else when**

- you only change one number at a time: [`FenwickTree<T>`](fenwick-tree.md) is about twice as fast
- you need the minimum or maximum of a range, or want to *set* a range, not add to it: use
  [`LazySegmentTree`](lazy-segment-tree.md)

## Example

Hotel bookings, with the number of room-nights in any period.

```csharp
var roomsBooked = new RangeFenwickTree<int>(14);     // two weeks of nights

Booking[] bookings =
[
    new("Alice Example", FirstNight: 0, Nights: 5, Rooms: 2),
    new("Example Ltd", FirstNight: 2, Nights: 3, Rooms: 6),
    new("Bob Example", FirstNight: 4, Nights: 7, Rooms: 1),
    new("Carol Example", FirstNight: 9, Nights: 2, Rooms: 3),
];
foreach (Booking b in bookings)
{
    roomsBooked.AddToRange(b.FirstNight, b.Nights, b.Rooms);   // O(log n), however long the stay
}

// Example Ltd cancels one of its six rooms: subtract it from the same nights.
roomsBooked.AddToRange(2, 3, -1);
// …
output.WriteLine($"Room-nights in week 1: {roomsBooked.RangeSum(0, 7)}");
output.WriteLine($"Room-nights in week 2: {roomsBooked.RangeSum(7..)}");
output.WriteLine($"Weekend of 12-13 June: {roomsBooked.RangeSum(5, 2)} room-nights");
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/RangeFenwickTreeExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- RangeFenwickTree
```

## Members

n is the length and k the size of a range. The length is fixed when you create it.

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | All values zero |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Built in place, not by n updates |
| `Count` | O(1) | Fixed at construction |
| `Add(int index, T delta)` | O(log n) | Point update |
| `AddToRange(int index, int count, T delta)`, `AddToRange(Range, T delta)` | O(log n) | Adds `delta` to every value in the range |
| `this[int]` get | O(log n) | |
| `this[int]` set | O(log n) | Adds the difference from the current value |
| `PrefixSum(int count)` | O(log n) | Sum of the first `count` values; 0 ≤ `count` ≤ `Count` |
| `RangeSum(int index, int count)`, `RangeSum(Range)` | O(log n) | `Range` accepts `^` indexes |
| `Clear()` | O(n) | Sets every value to zero; the length is unchanged |
| `GetEnumerator()` | O(1) per step on average | Struct enumerator; values in index order |
| `CopyTo` (3 overloads), `ToArray()` | O(log n + k) / O(n) | Point values, not the internal partial sums |

## Performance

Half the operations add to a range and half sum one. With 100,000 numbers it is 125 times faster than an array.

| N | RangeFenwickTree | LazySegmentTree&lt;RangeAddSum&gt; | Plain array |
| ---: | ---: | ---: | ---: |
| 1,000 | **7.1 ns** | 49 ns | 25 ns |
| 100,000 | **24 ns** | 139 ns | 3,010 ns |

[How these were measured](benchmarks.md)

---

[Design notes](design/fenwick-trees.md) · [Source](../src/Lacuna.Collections/RangeFenwickTree.cs) · [All structures](../README.md#whats-included)
