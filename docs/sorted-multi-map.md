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

A conference timetable where several sessions can start at the same time.

```csharp
var agenda = new SortedMultiMap<TimeOnly, string>();
agenda.Add(new(9, 0), "Keynote (Main hall)");
agenda.AddRange(new(10, 0), ["Intro to caching (Room A)", "Data modelling (Room B)"]);
agenda.Add(new(11, 30), "Hands-on lab (Room A)");
agenda.Add(new(10, 0), "Accessibility clinic (Room C)");   // joins the other 10:00 sessions
agenda.AddRange(new(13, 0), ["Lightning talks (Main hall)", "Office hours (Room B)"]);
agenda.Add(new(16, 0), "Closing panel (Main hall)");
// …
// Range query: everything starting from 10:00 to 12:00 inclusive.
output.WriteLine("Starting 10:00-12:00: " + string.Join("; ",
    agenda.EnumerateBetween(new(10, 0), new(12, 0)).Select(p => $"{p.Key:HH:mm} {p.Value}")));

// "What's next?" for someone checking the app at 11:15: the first slot at or after now.
var now = new TimeOnly(11, 15);
if (agenda.TryGetCeiling(now, out TimeOnly nextSlot, out var nextSessions))
{
    output.WriteLine($"At {now:HH:mm} the next slot is {nextSlot:HH:mm}: {string.Join(", ", nextSessions)}");
}

// A session is cancelled: remove that one pair; the other sessions at 13:00 stay.
agenda.Remove(new(13, 0), "Office hours (Room B)");
output.WriteLine($"After the cancellation 13:00 has {agenda.CountOf(new(13, 0))} session(s); afternoon total {agenda.CountBetween(new(12, 0), new(18, 0))}");
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/SortedMultiMapExample.cs), or run it:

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

| Operation | Values per key | SortedMultiMap | Flat skip list of pairs | SortedDictionary&lt;K, List&lt;V&gt;&gt; |
| --- | ---: | ---: | ---: | ---: |
| Add 100,000 pairs (total) | 1 | 21.4 ms / 7.4 MB | **19.9 ms / 6.4 MB** | 34.4 ms / 12.2 MB |
| Add 100,000 pairs (total) | 16 | 10.6 ms / 1.6 MB | 19.6 ms / 6.4 MB | **7.1 ms / 1.6 MB** |
| `ContainsKey` | 1 | 133 ns | 134 ns | **80 ns** |
| `ContainsKey` | 16 | 34.5 ns | 118 ns | **17.0 ns** |
| Look up a key and sum its values | 1 | 130 ns | 222 ns | **78 ns** |
| Look up a key and sum its values | 16 | 61 ns | 270 ns | **27 ns** |
| Remove one pair and add it back | 1 | **314 ns** | 453 ns | 529 ns |
| Remove one pair and add it back | 16 | 163 ns | 616 ns | **84 ns** |
| Remove a key and add its values back | 1 | **351 ns** | 571 ns | 366 ns |
| Remove a key and add its values back | 16 | 277 ns | 2,600 ns | **257 ns** |
| Pair rank (`LowerBound`) | 1 | 141 ns | **121 ns** | O(n), not offered |
| Pair rank (`LowerBound`) | 16 | **38 ns** | 132 ns | O(n), not offered |
| `foreach` over all pairs (total) | 1 | 1.35 ms | **1.25 ms** | 1.33 ms |
| `foreach` over all pairs (total) | 16 | 114 µs | 1,250 µs | **91 µs** |

When most keys have one value, adding is 1.6 times faster than a `SortedDictionary` of lists and uses 40% less memory.
With many values for each key, the `SortedDictionary` of lists is faster at adding and removing.

[How these were measured](benchmarks.md)

---

[Design notes](design/sorted-multi-map.md) · [Source](../src/Lacuna.Collections/SortedMultiMap.cs) · [All structures](../README.md#whats-included)
