# `SortedMultiMap<TKey, TValue>`

A sorted dictionary where a key can have more than one value. Keys are kept in order, and each key's values stay in the
order you added them.

**Good for**

- timelines where several things happen at once
- order books: each price has a queue of orders
- looking things up by a field that isn't unique
- "every event between 9:00 and 12:00"

**Choose something else when**

- you only look up exact keys: `SortedDictionary<TKey, List<TValue>>` is about twice as fast, or use a `Dictionary` if
  order doesn't matter
- there are no separate values, just repeated items: use [`IndexableSkipList<T>`](indexable-skip-list.md) or
  [`SortedBag<T>`](sorted-bag.md)

## Example

A conference timetable, where several talks can start at the same time.

```csharp
using Lacuna.Collections;

var talks = new SortedMultiMap<TimeOnly, string>();
talks.Add(new(9, 0), "Keynote");
talks.Add(new(10, 0), "Caching");
talks.Add(new(10, 0), "Data modelling");
talks.Add(new(13, 0), "Lightning talks");

Console.WriteLine(string.Join(", ", talks[new(10, 0)]));    // Caching, Data modelling

// It's 11:15. What's on next?
talks.TryGetCeiling(new(11, 15), out TimeOnly time, out var nextTalks);
Console.WriteLine($"{time:HH:mm} {string.Join(", ", nextTalks)}");   // 13:00 Lightning talks

// One talk is cancelled. The other one at 10:00 stays.
talks.Remove(new(10, 0), "Caching");
Console.WriteLine(talks.CountBetween(new(9, 0), new(12, 0)));   // 2 talks left this morning
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/SortedMultiMapExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- SortedMultiMap
```

## Quick tour

```csharp
var bids = new SortedMultiMap<decimal, string>();   // price level → orders, in arrival order
bids.Add(101.5m, "order-1");
bids.Add(101.0m, "order-2");
bids.Add(101.5m, "order-3");
bids.AddRange(100.5m, ["order-4", "order-5"]);

var best   = bids[101.5m];                      // order-1, order-3: a read-only view, no copy
int orders = bids.Count;                        // 5 pairs
int levels = bids.KeyCount;                     // 3 distinct keys
decimal top = bids.MaxKey;                      // 101.5, O(1)
bids.TryGetFloor(101.2m, out decimal level);    // 101.0
int near   = bids.CountBetween(100.5m, 101.0m); // 3 pairs, O(log n)
var first  = bids.GetAt(0);                     // [100.5, order-4]: select by pair index
bids.Remove(101.5m, "order-1");                 // removes one pair
bids.RemoveBetween(0m, 100.9m);                 // removes every level below 100.9: 2 pairs
```

## Members

`Count` is the number of pairs and `KeyCount` the number of different keys. In the table, n is `KeyCount`, k the number
of values for the key and m the size of a batch. Times are averages.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(key, value)` | O(log n) | Appends after the key's existing values |
| `AddRange(key, values)` | O(log n + m) | One search for the whole batch; an empty batch adds nothing |
| `AddRange(pairs)`, collection constructor | O(m log n) or O(n + m log m) | Large batches are stably sorted by key and merged in one pass |
| `Remove(key)` | O(log n) | Removes the key and all its values |
| `Remove(key, value)`, `Remove(key, value, IEqualityComparer<TValue>?)` | O(log n + k) | Removes the first equal value. A key's last value takes the key with it |
| `RemoveAt(int)` | O(log n + k) | By pair index |
| `RemoveBetween(lowerKey, upperKey)` | O(log n) | Does not depend on how many keys are removed. Returns the number of pairs removed |
| `Clear()` | O(1) | |
| `this[key]`, `GetValues(key)`, `TryGetValues(key, out …)` | O(log n) | A `ValueList` view (see below). Empty for a missing key, as with `ILookup` |
| `ContainsKey`, `CountOf(key)` | O(log n) | |
| `Contains(key, value)`, `Contains(key, value, IEqualityComparer<TValue>?)` | O(log n + k) | |
| `Count`, `KeyCount`, `MinKey`, `MaxKey`, `Comparer` | O(1) | `MinKey`/`MaxKey` return `default` when empty, like `SortedSet<T>.Min`/`Max` |
| `TryGetFloor`, `TryGetCeiling` | O(log n) | Largest key ≤ / smallest key ≥ a key; overloads also return its values |
| `TryGetPredecessor`, `TryGetSuccessor` | O(log n) | Largest key < / smallest key > a key; overloads also return its values |
| `GetAt(int)` | O(log n) | The pair at a position in enumeration order (select over pairs) |
| `LowerBound`, `UpperBound` | O(log n) | Index of the first pair with key ≥ / > a key, which is also a pair rank |
| `CountBetween(lowerKey, upperKey)` | O(log n) | Pairs with keys in the range |
| `GetKeyAtIndex(int)`, `IndexOfKey(key)` | O(log n) | Select and rank over distinct keys, named after `SortedList<TKey, TValue>`'s |
| `GetEnumerator()`, `Reverse()`, `Keys` | O(1) per step | Struct enumerators; no allocation in `foreach` |
| `EnumerateRange(int, int)`, `EnumerateBetween(lowerKey, upperKey)` | O(log n) + O(1) per step | Struct enumerables over pairs; not live views |
| `AsLookup()` | O(1) | A live `ILookup<TKey, TValue>` adapter |
| `CopyTo`, `ToArray()` | O(n + `Count`) | |

`map[key]` gives you a view of the key's values, not a copy. It stops working once the map changes, so call `ToArray()`
if you need to keep it.

## Performance

With 100,000 pairs, four to a key. Times are for one operation.

| Operation | `SortedMultiMap` | SortedDictionary of lists | Result |
| --- | ---: | ---: | --- |
| Add up one key's values | 98 ns | 32 ns | 3× slower |
| Add a pair and remove it | 247 ns | 257 ns | about the same |
| Find the first key at or after x | 98 ns | 79 µs | **810× faster** |
| Count the pairs between two keys | 234 ns | 81 µs | **350× faster** |

If you only fetch the values for a key you already know, a dictionary of lists is faster.

[How these were measured](benchmarks.md) · [More results](design/sorted-multi-map.md)

---

[Design notes](design/sorted-multi-map.md) · [Source](../src/Lacuna.Collections/SortedMultiMap.cs) · [All structures](../README.md#whats-included)
