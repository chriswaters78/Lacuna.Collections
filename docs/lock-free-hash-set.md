# `LockFreeHashSet<T>`

A set that any number of threads can add to, remove from and search at once. .NET doesn't have one. The usual stand-in,
`ConcurrentDictionary<T, byte>`, takes a lock for every change, and stops every writer when it grows or you ask for its
`Count`.

**Good for**

- making sure each thing is handled once: pages in a crawler, messages, requests
- keeping track of live sessions or connections
- keeping one copy of each string
- any set that several threads change while something watches its size

**Choose something else when**

- one thread does the work: `HashSet<T>` is much faster
- the set is built once and then only read: use `HashSet<T>` or `FrozenSet<T>`
- it's mostly read, by only a few threads: `ConcurrentDictionary<T, byte>` is up to twice as fast at that
- you need to combine two sets in one step: it has no `UnionWith` or `ExceptWith`

## Example

Eight threads crawl a site. `Add` returns `true` for exactly one of them, so each page is visited once.

```csharp
using System.Collections.Concurrent;
using Lacuna.Collections;

static int[] LinksOn(int page) => [(page * 7 + 1) % 500, (page + 1) % 500];

var seen = new LockFreeHashSet<int>([0]);
var toVisit = new ConcurrentQueue<int>([0]);
int pending = 1;                         // pages found but not finished
int visits = 0;

Parallel.For(0, 8, _ =>
{
    while (Volatile.Read(ref pending) > 0)
    {
        if (!toVisit.TryDequeue(out int page)) { Thread.Yield(); continue; }

        Interlocked.Increment(ref visits);
        foreach (int link in LinksOn(page))
        {
            if (seen.Add(link))          // true for only one thread
            {
                Interlocked.Increment(ref pending);
                toVisit.Enqueue(link);
            }
        }

        Interlocked.Decrement(ref pending);
    }
});

Console.WriteLine($"{seen.Count} pages, {visits} visits");   // 500 pages, 500 visits
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LockFreeHashSetExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LockFreeHashSet
```

## Quick tour

```csharp
var set = new LockFreeHashSet<string>(StringComparer.OrdinalIgnoreCase);
set.Add("Apple");                          // true
set.Add("APPLE");                          // false: already there
set.Contains("apple");                     // true
set.TryGetValue("apple", out string? s);   // true, s is "Apple": the one the set holds
set.Remove("apple");                       // true
int count = set.Count;                     // 0

var lookup = set.GetAlternateLookup<ReadOnlySpan<char>>();
lookup.Add("a pear".AsSpan(2));            // true: makes the string "pear" only because it's new
```

## Members

n is the number of items.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, and with a capacity, a collection or a comparer | O(1), or O(n) to copy | |
| `Add(T)` | O(1) | `false` if an equal item was there |
| `Remove(T)` | O(1) | `false` if it wasn't there |
| `Contains(T)`, `TryGetValue(T, out T)` | O(1) | `TryGetValue` gives you the item the set holds |
| `IsEmpty`, `Count` | O(1) | `Count` can be slightly off while others write. `IsEmpty` is never `true` while an item stays in the set |
| `Clear()` | O(n) | Removes the items one after another, not in one step |
| `foreach`, `ToArray()`, `CopyTo(T[], int)` | O(n) | Safe while others write, but not a picture of one exact moment |
| `Overlaps`, `SetEquals`, `IsSubsetOf`, `IsSupersetOf`, `IsProperSubsetOf`, `IsProperSupersetOf` | O(n) | As in `HashSet<T>` |
| `GetAlternateLookup<TAlternate>()`, `TryGetAlternateLookup` | O(1) | Look up by another type, such as a span instead of a string |
| `Comparer` | O(1) | |

Two things to know about memory:

- **Removed items stay for a while.** They go when the set next tidies up, which happens as you add more. A set that
  empties and then sits idle keeps them until you call `Clear`.
- **It doesn't shrink,** except when you call `Clear`.

[Sharing a collection between threads](lock-free.md) explains how to use `Count` and copy the set safely.

## Performance

Millions of operations a second, for all the threads together. Higher is better.

| Work | Threads | `LockFreeHashSet` | `ConcurrentDictionary<T, byte>` | Result |
| --- | ---: | ---: | ---: | --- |
| Mostly search (90%) | 1 | 26.6 | 28.7 | About the same |
| Mostly search (90%) | 8 | 197 | 173 | 1.1× faster |
| Half search, half add and remove | 1 | 16.8 | 13.8 | 1.2× faster |
| Half search, half add and remove | 8 | 119 | 33.5 | **3.6× faster** |
| The same, while another thread reads `Count` | 8 | 99.4 | 6.15 | **16× faster** |
| Fill an empty set | 8 | 8.49 | 5.91 | 1.4× faster |

One thread using a `HashSet<T>` with a lock around it manages about 35 to 42 on the first two kinds of work, and it's
faster still without the lock, so sharing only pays off with several busy threads.

[How these were measured](benchmarks.md) · [More results](design/lock-free-hash-set.md#benchmark-notes)

---

[Design notes](design/lock-free-hash-set.md) · [Why it's right](design/proofs/hash-table.md) · [Source](../src/Lacuna.Collections/LockFreeHashSet.cs) · [All structures](../README.md#whats-included)
