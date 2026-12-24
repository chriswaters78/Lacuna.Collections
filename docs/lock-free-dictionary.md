# `LockFreeDictionary<TKey, TValue>`

A dictionary for **small values**, such as numbers and flags, that any number of threads can read and write at once. It
has the same methods as .NET's `ConcurrentDictionary`, which takes a lock for every write, and stops every writer when
it grows or you ask for its `Count`.

> **Check your value type first.** This is fast when values are 4 bytes or less and hold no references: `int`, `float`,
> `bool`, `char` and most enums. With anything else (`long`, `double`, `string`, any class) it's usually 2 to 20 times
> *slower* than `ConcurrentDictionary`, so use that instead.

**Good for**

- small numbers, flags or enum states that several threads keep setting and removing
- a dictionary that several threads change while something watches its `Count`
- keeping the slowest writes short while the dictionary grows

**Choose something else when**

- the values are larger than 4 bytes, or are strings or objects: use `ConcurrentDictionary`
- only one thread uses it: use `Dictionary`
- it's mostly read, by up to 8 threads: `ConcurrentDictionary` is as fast or a little faster
- most of the work is counting with `AddOrUpdate`: this works well, but `ConcurrentDictionary` is just as fast

## Example

Eight threads count visits to 50 pages. No visit is lost, even when two threads count the same page at once.

```csharp
using Lacuna.Collections;

var hits = new LockFreeDictionary<string, int>();

Parallel.For(0, 8, _ =>
{
    for (int i = 0; i < 1_000; i++)
    {
        hits.AddOrUpdate($"/page/{i % 50}", 1, (_, count) => count + 1);
    }
});

Console.WriteLine(hits.Count);           // 50
Console.WriteLine(hits["/page/7"]);      // 160
Console.WriteLine(hits.Values.Sum());    // 8000
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LockFreeDictionaryExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LockFreeDictionary
```

## Quick tour

```csharp
var stock = new LockFreeDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
stock.TryAdd("apples", 5);                          // true
stock.TryAdd("APPLES", 9);                          // false: already there
stock.TryUpdate("apples", 4, comparisonValue: 5);   // true: it was 5, so now it's 4
stock.GetOrAdd("pears", 1);                         // 1
stock.AddOrUpdate("pears", 1, (_, n) => n + 1);     // 2
stock["plums"] = 7;                                 // add or replace
stock.TryRemove("apples", out int removed);         // true, 4
stock.TryRemove(KeyValuePair.Create("plums", 6));   // false: plums is 7
```

## Members

n is the number of keys.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, and with a capacity, a collection or a comparer | O(1), or O(n) to copy | A `concurrencyLevel` is accepted, as in `ConcurrentDictionary`, and ignored |
| `TryGetValue`, `ContainsKey`, indexer get | O(1) | The indexer throws if the key isn't there |
| `TryAdd`, indexer set | O(1) | |
| `TryUpdate(key, newValue, comparisonValue)` | O(1) | Replaces the value only if it's still what you expect |
| `TryRemove(key, out value)`, `TryRemove(KeyValuePair)` | O(1) | The second removes the key only if it still has that value |
| `GetOrAdd`, `AddOrUpdate` | O(1) | Your function can run more than once if threads collide, so it should only work out the value |
| `IsEmpty`, `Count` | O(1) | `Count` can be slightly off while others write. `IsEmpty` is never `true` while a key stays in the dictionary |
| `Clear()` | O(n) | Removes the keys one after another, not in one step |
| `foreach`, `ToArray()`, `ToList()`, `Keys`, `Values` | O(n) | Safe while others write, but not a picture of one exact moment |
| `GetAlternateLookup<TAlternateKey>()`, `TryGetAlternateLookup` | O(1) | Look up by another type, such as a span instead of a string |
| `Comparer` | O(1) | |

**Call `ToArray()` before `OrderBy` or `new List<...>(...)`** if other threads might be writing. Otherwise the copy can
throw or have empty entries. [Sharing a collection between threads](lock-free.md) explains why, and how to use `Count`
safely.

Removed keys stay in memory until the dictionary next tidies up, which happens as you add more, or until you call
`Clear`.

## Performance

Millions of operations a second, for all the threads together. Higher is better.

| Work | Threads | `LockFreeDictionary` | `ConcurrentDictionary` | Result |
| --- | ---: | ---: | ---: | --- |
| Mostly read (90%) | 1 | 26.4 | 30.2 | 1.1× slower |
| Mostly read (90%) | 8 | 177 | 170 | About the same |
| Half read, half set and remove | 8 | 103 | 33.8 | **3× faster** |
| The same, while another thread reads `Count` | 8 | 84.3 | 6.74 | **13× faster** |
| Half read, half count with `AddOrUpdate` | 8 | 103 | 111 | About the same |
| Half read, half set and remove, with `long` values | 8 | 11.7 | 33.8 | **2.9× slower** |

These use `int` values, except the last row, which shows what happens when values are too big. Its
`ConcurrentDictionary` figure is for `int` values.

[How these were measured](benchmarks.md) · [More results](design/lock-free-dictionary.md#benchmark-notes)

---

[Design notes](design/lock-free-dictionary.md) · [Why it's right](design/proofs/hash-table.md) · [Source](../src/Lacuna.Collections/LockFreeDictionary.cs) · [All structures](../README.md#whats-included)
