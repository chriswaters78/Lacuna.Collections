# `IndexableSortedDictionary<TKey, TValue>`

A sorted dictionary that can also answer "what was the last entry before this key?", "which entry is 500th?" and "what
lies between these two keys?". `SortedDictionary` has to scan for all of those.

**Good for**

- values that apply from a date: "what did this cost on 3 March?"
- order books and price ladders
- paging a sorted index by position
- event logs that you read and prune by time range

**Choose something else when**

- you only look keys up and list them in order: `SortedDictionary` is about 1.5 times faster at lookups
- it's built once and then only read: `SortedList` is much faster
- a key can have several values: use [`SortedMultiMap`](sorted-multi-map.md)
- you need sums, minimums or averages over a range of keys: use
  [`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md)

## Example

A price list, where each price applies from a date until the next change.

```csharp
using Lacuna.Collections;

var prices = new IndexableSortedDictionary<DateOnly, decimal>
{
    [new(2026, 1, 1)] = 10.00m,
    [new(2026, 3, 15)] = 10.50m,
    [new(2026, 6, 1)] = 9.99m,
};

// What was the price on 10 April? It's the last change on or before that date.
var april = new DateOnly(2026, 4, 10);
prices.TryGetFloor(april, out var current);
Console.WriteLine(current.Value);                           // 10.50

// When does it change next?
prices.TryGetSuccessor(april, out var next);
Console.WriteLine($"{next.Value} from {next.Key:d MMMM}");   // 9.99 from 1 June

// How many changes were there from January to March?
Console.WriteLine(prices.CountBetween(new(2026, 1, 1), new(2026, 3, 31)));   // 2
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/IndexableSortedDictionaryExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IndexableSortedDictionary
```

## Quick tour

```csharp
var prices = new IndexableSortedDictionary<DateOnly, decimal>
{
    [new(2026, 1, 5)] = 101.2m, [new(2026, 1, 2)] = 100.0m,
    [new(2026, 1, 9)] = 99.1m,  [new(2026, 1, 7)] = 102.5m,
};

prices.TryGetFloor(new(2026, 1, 8), out var asOf);       // (7 Jan, 102.5): the last price on or before 8 Jan
var opening = prices.Min;                                // (2 Jan, 100.0), O(1)
int rank    = prices.IndexOfKey(new(2026, 1, 7));        // 2
var middle  = prices.GetKeyAtIndex(prices.Count / 2);    // 7 Jan
int inWeek  = prices.CountBetween(new(2026, 1, 3), new(2026, 1, 7));                // 2
foreach (var (day, price) in prices.EnumerateBetween(new(2026, 1, 3), new(2026, 1, 7))) { }

ref decimal p = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(prices, new(2026, 1, 12), out _);
p = 98.4m;                                               // added with one search
prices.RemoveBetween(DateOnly.MinValue, new(2026, 1, 5)); // drops 2 and 5 Jan
```

## Members

n is the number of entries, k the size of a range and m the size of a batch. Times are averages.

| Member | Time | Notes |
| --- | --- | --- |
| `this[TKey]` get / set | O(log n) | The setter adds or replaces with one search. The getter throws `KeyNotFoundException` |
| `Add`, `TryAdd` | O(log n) | `Add` throws on a duplicate key. `TryAdd` returns `false` and searches only once |
| `AddRange(IEnumerable<KeyValuePair>)` | O(m log n) or O(n + m log m) | Large batches are sorted and merged in one pass. A duplicate key throws and leaves the dictionary unchanged |
| `Remove(TKey)`, `Remove(TKey, out TValue)` | O(log n) | The second returns the removed value from the same search |
| `TryRemoveMin`, `TryRemoveMax` | O(log n) | Pop the smallest or largest entry |
| `RemoveAt(int)` | O(log n) | |
| `RemoveRange(int, int)`, `RemoveBetween(TKey, TKey)` | O(log n + k) | By index range or inclusive key range. `RemoveBetween` returns the count removed |
| `Clear()` | O(1) | |
| `Count`, `Comparer` | O(1) | |
| `TryGetValue`, `ContainsKey` | O(log n) | |
| `ContainsValue`, `IndexOfValue` | O(n) | |
| `Min`, `Max`, `TryGetMin`, `TryGetMax` | O(1) | `Min` and `Max` return `default` when empty, like `SortedSet<T>.Min` and `Max` |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Entry with the largest key ≤ / smallest key ≥ a key |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Entry with the largest key < / smallest key > a key |
| `IndexOfKey(TKey)` | O(log n) | -1 if absent, as in `SortedList` |
| `LowerBound`, `UpperBound` | O(log n) | Index of the first key ≥ / > a key; also the rank of the key |
| `CountBetween(TKey, TKey)` | O(log n) | Inclusive |
| `GetAt`, `GetKeyAtIndex`, `GetValueAtIndex`, `SetValueAtIndex` | O(log n) | Names follow `OrderedDictionary<,>.GetAt` and `SortedList<,>` |
| `GetEnumerator()`, `Reverse()` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateBetween(TKey, TKey)`, `EnumerateRange(int, int)` | O(log n) + O(1) per step | Struct enumerables with a `Count`; not live views |
| `Keys`, `Values` | O(1) | Live views that implement `IReadOnlyList<T>` and read-only `IList<T>`. `Keys[i]` and `Keys.IndexOf` are O(log n) |
| `CopyTo(KeyValuePair<TKey, TValue>[], int)` | O(n) | |
| `IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault` | O(log n) | `ref` to the value, adding a default entry if needed: one search for add-or-update |
| `IndexableSortedDictionaryMarshal.GetValueRefOrNullRef` | O(log n) | `ref` to the value, or a null ref |
| `IndexableSortedDictionaryMarshal.GetValueRefAtIndex` | O(log n) | `ref` to the value at an index |

## Performance

With 100,000 entries. Times are for one operation.

| Operation | `IndexableSortedDictionary` | `SortedDictionary` | Result |
| --- | ---: | ---: | --- |
| Look up a key | 179 ns | 108 ns | 1.7× slower |
| Remove a key and add it back | 401 ns | 336 ns | 1.2× slower |
| Find the last entry at or before a key | 172 ns | 665 µs | **3,900× faster** |
| Read the entry at a position | 147 ns | 930 µs | **6,300× faster** |
| Add up the 100 entries after a key | 2.0 µs | 684 µs | **340× faster** |

`SortedDictionary` can only find a neighbour, a position or a range by looping from the start. If you only look keys up,
add and remove, it's the faster choice.

[How these were measured](benchmarks.md) · [More results](design/indexable-sorted-dictionary.md)

---

[Design notes](design/indexable-sorted-dictionary.md) · [Source](../src/Lacuna.Collections/IndexableSortedDictionary.cs) · [All structures](../README.md#whats-included)
