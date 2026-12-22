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

A price list where each price applies from a date.

```csharp
var prices = new IndexableSortedDictionary<DateOnly, decimal>
{
    [new(2026, 1, 1)] = 10.00m, [new(2026, 3, 15)] = 10.50m, [new(2026, 6, 1)] = 9.99m,
    [new(2026, 9, 1)] = 11.25m, [new(2026, 11, 20)] = 11.75m, [new(2027, 1, 1)] = 12.00m,
};

foreach (DateOnly orderDate in (DateOnly[])[new(2026, 2, 10), new(2026, 6, 1), new(2026, 12, 24)])
{
    prices.TryGetFloor(orderDate, out var current);   // the change in force on that date
    string next = prices.TryGetSuccessor(orderDate, out var change)
        ? $"next change {change.Key:yyyy-MM-dd} to {change.Value:0.00}"
        : "no later change";
    output.WriteLine($"Ordered {orderDate:yyyy-MM-dd}: {current.Value:0.00} (since {current.Key:yyyy-MM-dd}), {next}");
}

output.WriteLine($"First price {prices.Min.Value:0.00} on {prices.Min.Key:yyyy-MM-dd}; latest {prices.Max.Value:0.00} on {prices.Max.Key:yyyy-MM-dd}");
output.WriteLine($"Changes during 2026: {prices.CountBetween(new(2026, 1, 1), new(2026, 12, 31))}");
output.WriteLine($"The 2026-09-01 change was change number {prices.IndexOfKey(new(2026, 9, 1)) + 1} of {prices.Count}");
// …
// Keep only the last year of history, but keep the price that was in force at the cutoff.
var cutoff = new DateOnly(2026, 7, 1);
prices.TryGetFloor(cutoff, out var inForceAtCutoff);
int removed = prices.RemoveBetween(prices.Min.Key, inForceAtCutoff.Key.AddDays(-1));
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/IndexableSortedDictionaryExample.cs), or run it:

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

With 100,000 entries, finding the entry at or before a key, a key's rank or the entry at an index takes about 100 ns.
`SortedDictionary` takes over 1,000 times longer, because it has to scan.

| Operation | N | IndexableSortedDictionary | SortedDictionary | SortedList |
| --- | ---: | ---: | ---: | ---: |
| Floor (largest key ≤ x) | 100,000 | 102 ns | 471,000 ns (scan); 147,000 ns (extra `SortedSet` + `GetViewBetween`) | **30 ns** (hand-written binary search) |
| Rank of a key | 100,000 | 94 ns | 451,000 ns (scan) | **23 ns** (hand-written binary search) |
| Key at index | 100,000 | 62 ns | 585,000 ns (`ElementAt`) | **0.55 ns** |
| Range of about 100 keys, summed | 100,000 | 292 ns, 0 B | 466,000 ns (scan); 590 ns, 392 B (`SortedSet<KeyValuePair>` view) | **90 ns** |
| Pop the minimum, add a larger key | 1,000 | 89 ns | 86 ns (`First()` + `Remove`) | **50 ns** (`RemoveAt(0)`) |
| Pop the minimum, add a larger key | 100,000 | **128 ns** | 258 ns | 9,250 ns |
| Add-or-update, 4 per key (total) | 1,000 | **214 µs** | 331 µs | 331 µs |
| Add-or-update, 4 per key (total) | 100,000 | **74.2 ms** | 76.1 ms | 321 ms |
| Add N random keys (total) | 1,000 | 68 µs | **21 µs** | 67 µs |
| Add N random keys (total) | 100,000 | 19.5 ms / 6.4 MB | **13.3 ms / 4.6 MB** | 276 ms / 2.0 MB |
| `TryGetValue` | 1,000 | 11.4 ns | **7.8 ns** | 10.1 ns |
| `TryGetValue` | 100,000 | 90 ns | 56 ns | **45 ns** |
| `foreach` over all entries (total) | 100,000 | 259 µs | 792 µs | **42 µs** |

[How these were measured](benchmarks.md)

---

[Design notes](design/indexable-sorted-dictionary.md) · [Source](../src/Lacuna.Collections/IndexableSortedDictionary.cs) · [All structures](../README.md#whats-included)
