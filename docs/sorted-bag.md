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

A puzzle game's daily scores, where hundreds of games share each score.

```csharp
var scores = new SortedBag<int>();
scores.Add(40, 500);            // 500 games scored 40
scores.Add(55, 300);
// … 60, 70, 80, 90 and 100 …

int median = scores.GetMedian();                  // 55: the 735th of 1470 games
int p90 = scores.GetQuantile(0.90m);              // 80: the ⌈0.90 · 1470⌉-th

long beaten = scores.CountBelow(75);              // a new score of 75 beats 1260 games (86%)
scores.Add(75);

long first = scores.CountBelow(60) + 1;           // the 200 games at 60 are at positions 801…
long last = scores.CountAtOrBelow(60);            // … to 1000, counting up from the lowest
int hundredthBest = scores.GetAt(scores.TotalCount - 100);   // 80

scores.Remove(100, 15);                           // 15 flagged games
scores.RemoveBetween(0, 49);                      // 500 practice games; 40 leaves the bag

foreach ((int score, long games) in scores) { … } // 55×300, 60×200, 70×260, 75×1, 80×150, 90×45
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/SortedBagExample.cs), or run it:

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

Keeping the 95th percentile of a sliding window. With 100 different values it is about 3 times faster than the
alternatives, whatever the window size. With 10,000 it is 50 to 100 times faster than walking a `SortedDictionary` of
counts.

| W observations | D distinct values | SortedBag | IndexableSkipList of every copy | SortedDictionary of counts + walk |
| ---: | ---: | ---: | ---: | ---: |
| 10,000 | 100 | **166 ns** | 419 ns | 548 ns |
| 10,000 | 10,000 | 993 ns | **481 ns** | 50,200 ns |
| 1,000,000 | 100 | **183 ns** | 725 ns | 545 ns |
| 1,000,000 | 10,000 | **786 ns** | 2,990 ns (±30%) | 85,400 ns |

W is the size of the window and D the number of different values.

[How these were measured](benchmarks.md)

---

[Design notes](design/sorted-bag.md) · [Source](../src/Lacuna.Collections/SortedBag.cs) · [All structures](../README.md#whats-included)
