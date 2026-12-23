# `SortedBag<T>`

A sorted collection that counts repeats. A million response times in whole milliseconds might be only a few hundred
different values, so it stores each value once with a count, and still answers questions about all million of them.

**Good for**

- medians, percentiles and other quantiles
- score distributions: how many games scored less than this one?
- sliding windows over values that repeat

**Choose something else when**

- values rarely repeat: [`IndexableSkipList<T>`](indexable-skip-list.md) is about twice as fast
- items that compare as equal are still different, and you need each one back:
  [`IndexableSkipList<T>`](indexable-skip-list.md) keeps them all
- the weights aren't whole numbers: see [order statistics](order-statistics.md)

## Example

A game's scores for one day. Hundreds of games share each score, so each score is added once with a count.

```csharp
using Lacuna.Collections;

var scores = new SortedBag<int>();
scores.Add(40, 300);    // 300 games scored 40
scores.Add(60, 400);
scores.Add(80, 250);
scores.Add(100, 50);

Console.WriteLine(scores.TotalCount);           // 1000 games
Console.WriteLine(scores.GetMedian());          // 60
Console.WriteLine(scores.GetQuantile(0.90m));   // 80: 90% of games scored this or less
Console.WriteLine(scores.CountBelow(80));       // 700 games scored less than 80

scores.Remove(100, 10);                         // ten of the top scores were cheating
Console.WriteLine(scores.CountOf(100));         // 40
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/SortedBagExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- SortedBag
```

## Members

d is the number of different values. Counts and positions are `long`, so a bag can hold more than two billion copies.

| Member | Time | Notes |
| --- | --- | --- |
| `SortedBag()`, `SortedBag(IComparer<T>?)` | O(1) | A `null` comparer means `Comparer<T>.Default` |
| `SortedBag(IEnumerable<T>)`, `SortedBag(IEnumerable<T>, IComparer<T>?)` | O(m log d) | Counts the copies of each element |
| `Count` | O(1) | Distinct values: the number of entries enumeration returns |
| `TotalCount` | O(1) | All copies |
| `Comparer`, `Min`, `Max` | O(1) | `Min` and `Max` are the default value when empty, as in `SortedSet<T>` |
| `long Add(T item)`, `long Add(T item, long count)` | O(log d) | Returns the new count. A count of zero changes nothing |
| `AddRange(IEnumerable<T>)` | O(m log d) | |
| `bool Remove(T item)` | O(log d) | One copy; `false` if there was none |
| `long Remove(T item, long count)` | O(log d) | Up to `count` copies; returns how many were removed |
| `long SetCount(T item, long count)` | O(log d) | Returns the previous count. `SetCount(x, 0)` removes every copy |
| `long RemoveBetween(T lowerValue, T upperValue)` | O(log d + k) | Every copy of k values; returns the copies removed |
| `Clear()` | O(d) | |
| `Contains(T)`, `long CountOf(T)` | O(log d) | |
| `TryGetValue(T equalValue, out T actualValue)` | O(log d) | The value kept for equal ones: the first added |
| `TryGetMin`, `TryGetMax` | O(1) | |
| `TryGetFloor`, `TryGetCeiling`, `TryGetPredecessor`, `TryGetSuccessor` | O(log d) | Over the distinct values |
| `T GetAt(long index)` | O(log d) | The copy at a zero-based position, from 0 to `TotalCount - 1` |
| `long CountBelow(T)`, `long CountAtOrBelow(T)` | O(log d) | Copies `< x` and `≤ x`: the positions of x's first copy and one past its last |
| `long CountBetween(T lowerValue, T upperValue)` | O(log d) | Copies in an inclusive range |
| `GetQuantile(double p)`, `GetQuantile(decimal p)` | O(log d) | The ⌈p · N⌉-th smallest copy, 0 < p ≤ 1; throws on an empty bag |
| `GetMedian()` | O(log d) | The ⌈N / 2⌉-th smallest copy: the lower middle when N is even |
| `GetEnumerator()` | O(1) per step | `(value, count)` pairs in ascending order; a struct enumerator |

## Performance

With a million values, 10,000 of them different. Times are for one operation.

| Operation | `SortedBag` | `SortedDictionary` | Result |
| --- | ---: | ---: | --- |
| Add a value and remove it | 392 ns | 201 ns | 1.9× slower |
| Count how often a value occurs | 41 ns | 34 ns | 1.2× slower |
| Find the median | 28 ns | 17 µs | **590× faster** |
| Count the values below x | 168 ns | 15 µs | **91× faster** |

The dictionary has to walk through its counts to find the median. If you only add, remove and count single values, a
dictionary of counts is faster.

[How these were measured](benchmarks.md) · [More results](design/sorted-bag.md)

---

[Design notes](design/sorted-bag.md) · [Source](../src/Lacuna.Collections/SortedBag.cs) · [All structures](../README.md#whats-included)
