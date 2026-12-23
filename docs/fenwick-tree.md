# `FenwickTree<T>`

A fixed-length list of numbers where you can change any number and add up any range, both quickly. A plain array makes
the adding slow, and an array of running totals makes the changing slow. This does well at both, in the same memory as
the array.

**Good for**

- running totals that keep getting corrected: sales by day, bytes by hour
- "on which day did we pass 100 orders?"
- counting how many values so far are smaller than this one
- picking at random with weights

**Choose something else when**

- the numbers never change: an array of running totals answers instantly
- you add the same amount to a whole range at once: use [`RangeFenwickTree<T>`](range-fenwick-tree.md)
- you want a minimum, maximum or anything other than a sum: use [`SegmentTree`](segment-tree.md)

## Example

Orders for each day of a week. Totals stay right when an earlier day is corrected.

```csharp
using Lacuna.Collections;

var orders = new FenwickTree<int>([12, 9, 15, 7, 11, 4, 3]);   // Monday to Sunday

Console.WriteLine(orders.PrefixSum(3));      // 36: the first three days
Console.WriteLine(orders.RangeSum(5, 2));    // 7: two days, starting from Saturday

orders.Add(1, -2);                           // two of Tuesday's orders were cancelled
Console.WriteLine(orders.PrefixSum(3));      // 34

// On which day did the week reach 40 orders?
Console.WriteLine(orders.LowerBound(40));    // 3: Thursday, counting Monday as 0
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/FenwickTreeExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- FenwickTree
```

## Quick tour

```csharp
var sales = new FenwickTree<int>([5, 3, 0, 8, 2]);

sales.Add(2, 4);                    // values are now 5, 3, 4, 8, 2
int firstThree = sales.PrefixSum(3);    // 12
int middle     = sales.RangeSum(1, 3);  // 15  (3 + 4 + 8)
int lastTwo    = sales.RangeSum(^2..);  // 10
sales[4] = 7;                       // sets a value (adds the difference)
int reached13  = sales.LowerBound(13);  // 3: running totals are 5, 8, 12, 20, 27
```

## Members

n is the length and k the size of a range. The length is fixed when you create it. It works with any number type,
including `decimal` and `Complex`.

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | All values zero |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Built in place, not by n updates |
| `Count` | O(1) | Fixed at construction |
| `Add(int index, T delta)` | O(log n) | Point update |
| `this[int]` get | O(1) on average | |
| `this[int]` set | O(log n) | Adds the difference from the current value |
| `PrefixSum(int count)` | O(log n) | Sum of the first `count` values; 0 ≤ `count` ≤ `Count` |
| `RangeSum(int index, int count)`, `RangeSum(Range)` | O(log n) | `Range` accepts `^` indexes |
| `LowerBound(T)`, `UpperBound(T)` | O(log n) | First index whose running total is ≥ / > a target; needs non-negative values |
| `Clear()` | O(n) | Sets every value to zero; the length is unchanged |
| `GetEnumerator()` | O(1) per step on average | Struct enumerator; values in index order |
| `CopyTo` (3 overloads), `ToArray()` | O(log n + k) / O(n) | Point values, not the internal partial sums |

## Performance

With 100,000 numbers. Times are for one operation.

| Operation | `FenwickTree` | An array | Result |
| --- | ---: | ---: | --- |
| Read one number | 1.4 ns | 0.51 ns | 2.8× slower |
| Change one number | 15 ns | 3.6 ns | 4.1× slower |
| Add up a range | 7.4 ns | 2.7 µs | **370× faster** |
| Find where the running total reaches x | 74 ns | 18 µs | **240× faster** |

The array's sum uses the processor's vector instructions, so it's about as fast as adding up gets. If the numbers never
change, an array of running totals is faster still.

[How these were measured](benchmarks.md) · [More results](design/fenwick-trees.md)

---

[Design notes](design/fenwick-trees.md) · [Source](../src/Lacuna.Collections/FenwickTree.cs) · [All structures](../README.md#whats-included)
