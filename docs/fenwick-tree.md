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

Orders for each day of a month, with corrections to past days.

```csharp
// Orders on days 1 to 14 of a 30-day month; index 0 is day 1.
int[] firstTwoWeeks = [12, 9, 15, 7, 11, 4, 3, 14, 10, 13, 8, 12, 5, 2];
var orders = new FenwickTree<int>(30);
for (int day = 1; day <= firstTwoWeeks.Length; day++)
{
    orders.Add(day - 1, firstTwoWeeks[day - 1]);
}

output.WriteLine($"Month to date (days 1-14): {orders.PrefixSum(14)} orders");
output.WriteLine($"Week 2 (days 8-14):        {orders.RangeSum(7, 7)} orders");

// Late corrections touch past days: three orders on day 4 were cancelled, and day 9's count was
// re-imported. Each is one O(log n) update; every running total stays correct.
orders.Add(3, -3);
orders[8] = 16;   // sets day 9 by adding the difference
output.WriteLine($"After corrections, days 1-14: {orders.PrefixSum(14)} orders; day 4 now {orders[3]}, day 9 now {orders[8]}");

// A binary search over the running totals: the first day on which the month passed 100 orders.
int index = orders.LowerBound(100);
output.WriteLine($"The month reached 100 orders on day {index + 1} (running total {orders.PrefixSum(index + 1)}).");
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/FenwickTreeExample.cs), or run it:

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

With 100,000 numbers it is 17 to 330 times faster than either kind of array, depending on the mix of changes and sums.

**Changing one number and summing a range**

| N | Updates | FenwickTree | SegmentTree&lt;SumMonoid&gt; | Plain array | Prefix-sum array |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 10% | **3.1 ns** | 6.2 ns | 22.2 ns | 5.0 ns |
| 1,000 | 50% | **2.6 ns** | 5.6 ns | 13.0 ns | 19.8 ns |
| 1,000 | 90% | **2.0 ns** | 6.5 ns | 2.6 ns | 34.8 ns |
| 100,000 | 10% | **7.6 ns** | 38.4 ns | 2,240 ns | 494 ns |
| 100,000 | 50% | **10.0 ns** | 12.1 ns | 1,190 ns | 2,720 ns |
| 100,000 | 90% | 14.2 ns | **13.7 ns** | 246 ns | 4,710 ns |

**Creating it from existing numbers**

| N | `new FenwickTree(span)` | N × `Add` | `new SegmentTree(span)` | Prefix-sum array |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | **0.81 µs** | 2.1 µs | 0.92 µs | 1.5 µs |
| 100,000 | **135 µs** | 458 µs | 340 µs / 2.0 MB | 200 µs / 0.8 MB |

[How these were measured](benchmarks.md)

---

[Design notes](design/fenwick-trees.md) · [Source](../src/Lacuna.Collections/FenwickTree.cs) · [All structures](../README.md#whats-included)
