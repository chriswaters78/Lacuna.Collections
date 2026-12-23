# `IndexableSkipList<T>`

A sorted list that stays fast while it changes. Items are always in order, duplicates are welcome, and you can jump to
any position or ask where a value ranks without walking the list.

**Good for**

- rolling medians and percentiles
- leaderboards: a player's rank, or the top 10
- paging through sorted data
- "what comes next after this?"

**Choose something else when**

- you only need to know whether a value is there: `SortedSet<T>` is about twice as fast
- the list is small (around 1,000 items) or rarely changes: a sorted `List<T>` is faster
- the same values repeat many times: [`SortedBag<T>`](sorted-bag.md) stores each one once, with a count
- each item is a key with a value: use [`IndexableSortedDictionary`](indexable-sorted-dictionary.md)

## Example

The median of the last five response times. Each new one goes in and the oldest drops out.

```csharp
using Lacuna.Collections;

int[] responseTimes = [120, 95, 130, 900, 110, 105, 140];   // in ms, in the order they arrived

var lastFive = new IndexableSkipList<int>();   // always sorted
for (int i = 0; i < responseTimes.Length; i++)
{
    lastFive.Add(responseTimes[i]);
    if (i >= 5)
    {
        lastFive.Remove(responseTimes[i - 5]);
    }
}

Console.WriteLine(string.Join(", ", lastFive));     // 105, 110, 130, 140, 900
Console.WriteLine(lastFive[lastFive.Count / 2]);    // 130: the median is the middle one
Console.WriteLine(lastFive.UpperBound(120));        // 2: how many took 120 ms or less
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/IndexableSkipListExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IndexableSkipList
```

## Quick tour

```csharp
var scores = new IndexableSkipList<int> { 70, 95, 82, 95, 60 };

int median = scores[scores.Count / 2];      // 82
int rank   = scores.LowerBound(90);         // 3 scores are below 90
int top    = scores.Max;                    // 95, O(1)
scores.TryGetCeiling(75, out int next);     // 82
foreach (int s in scores.EnumerateBetween(80, 100)) { }  // 82, 95, 95
scores.RemoveAt(0);                         // removes 60
```

## Members

n is the number of items, k the size of a range and m the size of a batch. Times are averages.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(log n) | Returns `false` only when duplicates are disallowed and an equal element exists |
| `AddRange(IEnumerable<T>)` | O(m log n) or O(n + m log m) | Large batches are sorted and merged in one pass |
| `Remove(T)` | O(log n) | Removes the first equal element |
| `RemoveAt(int)` | O(log n) | |
| `RemoveRange(int, int)` | O(log n + k) | |
| `RemoveBetween(T, T)` | O(log n + k) | Removes every element in an inclusive value range; returns the count removed |
| `RemoveAll(Predicate<T>)` | O(n) | |
| `Clear()` | O(1) | |
| `Count`, `Comparer`, `AllowDuplicates` | O(1) | |
| `this[int]` | O(log n) | Read-only; the `IList<T>` setter throws `NotSupportedException` |
| `Contains`, `IndexOf`, `LastIndexOf`, `BinarySearch` | O(log n) | `BinarySearch` returns `~insertionIndex` on a miss, like `List<T>` |
| `LowerBound`, `UpperBound` | O(log n) | Index of first element ≥ / > a value, which is also a rank |
| `CountOf(T)`, `CountBetween(T, T)` | O(log n) | |
| `TryGetValue` | O(log n) | Returns the stored element equal to a probe (useful with key comparers) |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Largest ≤ / smallest ≥ a value |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Largest < / smallest > a value |
| `Min`, `Max` | O(1) | Return `default` when empty, like `SortedSet<T>` |
| `GetEnumerator()`, `Reverse()` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateRange(int, int)`, `EnumerateBetween(T, T)` | O(log n) + O(1) per step | Struct enumerables; not live views |
| `GetRange(int, int)` | O(log n + k) | Returns a new list |
| `CopyTo` (3 overloads), `ToArray()` | O(log n + k) / O(n) | |

The `*Between` methods include both ends, and throw if the lower value is greater than the upper one. `EnumerateRange`
and `GetRange` throw if you ask for more items than there are, so shorten the count for the last page.

## Coming from C++'s `std::multiset`

| `std::multiset` | `IndexableSkipList<T>` | Time |
| --- | --- | --- |
| `insert(x)` | `Add(x)` | O(log n) |
| `count(x)` | `CountOf(x)` | O(log n) |
| `find(x)`, `contains(x)` | `Contains(x)`, `IndexOf(x)`, `TryGetValue(x, out …)` | O(log n) |
| `lower_bound(x)`, `upper_bound(x)` | `LowerBound(x)`, `UpperBound(x)` (indexes, so also ranks) | O(log n) |
| `equal_range(x)` | `EnumerateBetween(x, x)` | O(log n) + O(1) per step |
| `erase(iterator)`: one copy | `RemoveAt(index)`, or `Remove(x)` for the first equal copy | O(log n) |
| `erase(x)`: all copies | `RemoveBetween(x, x)`, which returns the count | O(log n + k) |

## Performance

With 100,000 values. Times are for one operation.

| Operation | `IndexableSkipList` | `SortedSet` | Result |
| --- | ---: | ---: | --- |
| Look up a value | 123 ns | 81 ns | 1.5× slower |
| Remove a value and add it back | 341 ns | 316 ns | about the same |
| Read the value at a position | 106 ns | 254 µs | **2,400× faster** |
| Count the values below x | 107 ns | 179 µs | **1,700× faster** |

`SortedSet` has no quick way to find a position, so it walks through the values. If you never need positions, stay with
`SortedSet`: its lookups are faster.

[How these were measured](benchmarks.md) · [More results](design/indexable-skip-list.md)

---

[Design notes](design/indexable-skip-list.md) · [Source](../src/Lacuna.Collections/IndexableSkipList.cs) · [All structures](../README.md#whats-included)
