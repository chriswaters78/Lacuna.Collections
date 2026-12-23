# `LazySegmentTree<T, TAction, TPolicy>`

A [`SegmentTree`](segment-tree.md) where one call can change a whole range: add 5 to all of these, or set all of those
to zero. You can still ask for the total, minimum or maximum of any stretch.

**Good for**

- bookings against limited capacity: is a dock free for the whole of this slot?
- pricing rules that apply to blocks of seats or dates
- schedules where later entries overwrite earlier ones

**Choose something else when**

- you change one value at a time: use [`SegmentTree`](segment-tree.md)
- you only add to ranges and sum ranges: [`RangeFenwickTree<T>`](range-fenwick-tree.md) is about 6 times faster
- the list is small (around 1,000) and changes cover long ranges: a plain loop over an array is faster

## Example

A loading bay with three docks, open for 12 hours. A lorry can book a slot only if a dock is free for all of it.

```csharp
using Lacuna.Collections;

// RangeAddMin: an update adds to a range, and a question gets the lowest value in a range.
var freeDocks = new LazySegmentTree<int, int, RangeAddMin<int>>(Enumerable.Repeat(3, 12));

freeDocks.Apply(2, 4, -1);    // from hour 2, for four hours: one lorry
freeDocks.Apply(4, 3, -2);    // from hour 4, for three hours: two lorries

Console.WriteLine(freeDocks.Aggregate(0, 4));    // 2: at least two docks are free in hours 0 to 3
Console.WriteLine(freeDocks.Aggregate(3, 4));    // 0: at some point in hours 3 to 6 the bay is full

freeDocks.Apply(4, 3, 2);     // the two lorries cancel
Console.WriteLine(freeDocks.Aggregate(3, 4));    // 2
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeRangePoliciesExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LazySegmentTreeRangePolicies
```

## Quick tour

```csharp
var tree = new LazySegmentTree<long, long, RangeAddSum<long>>([1, 2, 3, 4, 5]);
tree.Apply(1, 3, 10);                      // add 10 to [1, 4): 1, 12, 13, 14, 5
long sum = tree.Aggregate(0, 3);           // 26

var heights = new LazySegmentTree<int, int?, RangeAssignMin<int>>([5, 8, 6, 3, 9]);
heights.Apply(1..4, 7);                    // 5, 7, 7, 7, 9
int min = heights.Aggregate(1, 4);         // 7
```

## Ready-made policies

A policy says what an update does and what the tree keeps track of.

| Policy | Update (`TAction`) | Aggregate |
| --- | --- | --- |
| `RangeAddSum<T>` | add an amount (`T`) | sum |
| `RangeAddMin<T>`, `RangeAddMax<T>` | add an amount (`T`) | min, max |
| `RangeAssignSum<T>` | assign a value (`T?`; `null` = no change) | sum |
| `RangeAssignMin<T>`, `RangeAssignMax<T>` | assign a value (`T?`) | min, max |

`null` means "leave it as it is", which is why assigning uses `T?`.

## Defining your own

Write your own policy when an update isn't a plain "add" or "set". Here, a rule changes the price of a row of seats: it
multiplies each price, then adds a fee. The tree keeps the total price of any block of seats.

```csharp
using Lacuna.Collections;

var row = new LazySegmentTree<decimal, PriceRule, SeatPricing>([40m, 40m, 40m, 40m]);

row.Apply(0, 2, new PriceRule(Multiplier: 0.5m, Fee: 0m));    // the first two seats are half price
row.Apply(0, 4, new PriceRule(Multiplier: 1m, Fee: 5m));      // every seat has a booking fee of 5

Console.WriteLine($"{row.Aggregate(0, 2):0}");    // 50: two seats at 25
Console.WriteLine($"{row.Aggregate():0}");        // 140: two at 25 and two at 45

public readonly record struct PriceRule(decimal Multiplier, decimal Fee);

public readonly struct SeatPricing : IMonoidAction<decimal, PriceRule>
{
    // The total for no seats, and how to add two totals.
    public static decimal Identity => 0m;
    public static decimal Combine(decimal left, decimal right) => left + right;

    // The rule that changes nothing.
    public static PriceRule IdentityAction => new(1m, 0m);

    // Two rules as one: the older is applied first, then the newer.
    public static PriceRule Compose(PriceRule newer, PriceRule older) =>
        new(newer.Multiplier * older.Multiplier, newer.Multiplier * older.Fee + newer.Fee);

    // What a rule does to the total of a block of seats. Every seat pays the fee.
    public static decimal Apply(PriceRule rule, decimal total, int seats) =>
        total * rule.Multiplier + rule.Fee * seats;
}
```

A [longer version](../samples/Lacuna.Collections.Samples/Examples/LazySegmentTreeExample.cs) keeps the cheapest seat as
well as the total. The rules a policy must follow are in the XML documentation for `IMonoidAction`.

## Members

n is the length, which is fixed when you create it, up to 536,870,912 (2^29).

| Member | Time | Notes |
| --- | --- | --- |
| `new(int length)` | O(n) | Every element starts as the identity |
| `new(ReadOnlySpan<T>)`, `new(IEnumerable<T>)` | O(n) | Bottom-up build, no per-element updates |
| `Count` | O(1) | |
| `this[int]` get | O(log n) | |
| `this[int]` set | O(log n) | `tree[i] += x` works |
| `Aggregate()` | O(1) | The whole sequence; the identity when empty |
| `Aggregate(int index, int count)`, `Aggregate(Range)` | O(log n) | The identity for an empty range |
| `Apply(int index, int count, TAction)`, `Apply(Range, TAction)` | O(log n) | For one element pass a count of 1 |
| `MaxRight(int start, Predicate<T>)` | O(log n) | Largest `end` with `predicate(Aggregate(start..end))` |
| `MinLeft(int end, Predicate<T>)` | O(log n) | Smallest `start` with `predicate(Aggregate(start..end))` |
| `ToArray()`, `GetEnumerator()` | O(n) | Struct enumerator; pushes pending updates down first |

Even reading from a lazy tree can change its internals, so don't read one from several threads at once.

## Performance

With 100,000 numbers. Times are for one operation.

| Operation | `LazySegmentTree` | An array | Result |
| --- | ---: | ---: | --- |
| Read one number | 29 ns | 0.44 ns | 66× slower |
| Add to every number in a range | 212 ns | 3.8 µs | **18× faster** |
| Find the lowest in a range | 127 ns | 10 µs | **82× faster** |

The array's loops use the processor's vector instructions. Reading one number is slow here, because pending changes have
to be added in.

[How these were measured](benchmarks.md) · [More results](design/segment-trees.md)

---

[Design notes](design/segment-trees.md) · [Source](../src/Lacuna.Collections/LazySegmentTree.cs) · [All structures](../README.md#whats-included)
