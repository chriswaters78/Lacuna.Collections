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

The median of the last five request times. Each new request adds one value and drops the oldest.

```csharp
int[] latencies = [120, 95, 130, 900, 110, 105, 140, 98, 101, 125];
const int WindowSize = 5;

var window = new IndexableSkipList<int>();   // duplicates allowed by default
var arrivalOrder = new Queue<int>();          // which value leaves the window next

foreach (int ms in latencies)
{
    window.Add(ms);
    arrivalOrder.Enqueue(ms);
    if (arrivalOrder.Count > WindowSize)
    {
        window.Remove(arrivalOrder.Dequeue());   // removes one copy, O(log n)
    }

    // Select by rank: the median is the middle element. Unlike the mean, one 900 ms outlier
    // barely moves it.
    int median = window[window.Count / 2];
    // …
}

// Rank queries answer "how many?" without a scan: the count at or below a target is UpperBound.
int withinTarget = window.UpperBound(120);
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/IndexableSkipListExample.cs), or run it:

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

With 100,000 items, updating a rolling median is 16 times faster than with a sorted `List<T>` and 700 times faster
than with `SortedSet<T>`. The gap grows with size.

| Operation | N | IndexableSkipList | SortedSet | Sorted List |
| --- | ---: | ---: | ---: | ---: |
| Rolling median step (remove, add, read `[N/2]`) | 1,000 | 201 ns | 2,470 ns | **153 ns** |
| Rolling median step | 100,000 | **619 ns** | 451,000 ns | 9,750 ns |
| `this[i]` | 100,000 | 66 ns | 209,000 ns (`ElementAt`) | **0.44 ns** |
| Rank of a value (`LowerBound`) | 100,000 | 95 ns | 158,000 ns (`GetViewBetween().Count`) | **46 ns** |
| Page of 20 from an index | 100,000 | 96 ns | 208,000 ns (`Skip().Take()`) | **4.4 ns** |
| `Contains` | 1,000 | 15.5 ns | **7.6 ns** | 10.2 ns |
| `Contains` | 100,000 | 95 ns | 49 ns | **45 ns** |
| Add N values one at a time (total) | 1,000 | 65 µs | **19 µs** | 44 µs |
| Add N values one at a time (total) | 100,000 | 18.3 ms / 5.3 MB | **12.2 ms / 3.8 MB** | 129 ms / 1.0 MB |
| Build from N unsorted values (total) | 100,000 | 7.0 ms / 6.1 MB | 5.5 ms / 4.2 MB | **4.2 ms / 0.4 MB** |
| `foreach` over all (total) | 100,000 | 220 µs | 230 µs | **31 µs** |

[How these were measured](benchmarks.md)

---

[Design notes](design/indexable-skip-list.md) · [Source](../src/Lacuna.Collections/IndexableSkipList.cs) · [All structures](../README.md#whats-included)
