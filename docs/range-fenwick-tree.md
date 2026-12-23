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

Rooms booked in a hotel over one week. One call adds a booking to every night of the stay.

```csharp
using Lacuna.Collections;

var rooms = new RangeFenwickTree<int>(7);    // seven nights, all starting at 0

rooms.AddToRange(0, 3, 2);                   // from night 0, for three nights: 2 rooms
rooms.AddToRange(2, 4, 5);                   // from night 2, for four nights: 5 rooms

Console.WriteLine(rooms[2]);                 // 7: both groups are here on night 2
Console.WriteLine(rooms.RangeSum(0, 7));     // 26 room-nights in the week

rooms.AddToRange(2, 4, -1);                  // the second group gives up one room
Console.WriteLine(rooms.RangeSum(0, 7));     // 22
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/RangeFenwickTreeExample.cs). To run it:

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

With 100,000 numbers. Times are for one operation.

| Operation | `RangeFenwickTree` | An array | Result |
| --- | ---: | ---: | --- |
| Read one number | 3.9 ns | 0.43 ns | 9.1× slower |
| Add to every number in a range | 48 ns | 3.7 µs | **76× faster** |
| Add up a range | 15 ns | 2.5 µs | **170× faster** |

The array's loops use the processor's vector instructions. If you only ever change one number at a time,
[`FenwickTree`](fenwick-tree.md) is faster.

[How these were measured](benchmarks.md) · [More results](design/fenwick-trees.md)

---

[Design notes](design/fenwick-trees.md) · [Source](../src/Lacuna.Collections/RangeFenwickTree.cs) · [All structures](../README.md#whats-included)
