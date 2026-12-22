# `BacktrackingDisjointSet<T>`

[`DisjointSet<T>`](disjoint-set.md) with undo. Merge some groups, look at the result, then go back to how things were.

**Good for**

- puzzle solvers and searches that try something, then take it back
- "what if these two were connected?"
- networks where links are added and removed over time, when you know all the changes in advance

**Choose something else when**

- you never undo: [`DisjointSet<T>`](disjoint-set.md) is 15 to 35% faster and uses half the memory
- you want to undo merges in any order: this undoes the most recent first

## Example

The cheapest cabling between five offices, when two of the routes can't both be used. Each attempt is undone before the
next.

```csharp
var network = new BacktrackingDisjointSet<string>(offices);
// …
void Search(int next, int cost)
{
    explored++;
    if (cost >= bestCost) return;                                             // can't beat the best plan
    if (network.SetCount == 1) { (best, bestCost) = ([.. chosen], cost); return; }   // all connected
    if (next == links.Length) return;

    Link link = links[next];
    bool ductFree = link.Duct is null || !chosen.Exists(c => c.Duct == link.Duct);
    if (ductFree && !network.AreConnected(link.From, link.To))
    {
        int checkpoint = network.Checkpoint();
        network.Union(link.From, link.To);   // build it...
        chosen.Add(link);
        Search(next + 1, cost + link.Cost);
        chosen.RemoveAt(chosen.Count - 1);
        network.RollbackTo(checkpoint);      // ...and take it back, O(1)
    }

    Search(next + 1, cost);                  // or don't build it
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/BacktrackingDisjointSetExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- BacktrackingDisjointSet
```

## Quick tour

```csharp
var cities = new BacktrackingDisjointSet<string>(["Leeds", "York", "Hull", "Derby"]);

cities.Union("Leeds", "York");
int checkpoint = cities.Checkpoint();
cities.Union("York", "Hull");
cities.AreConnected("Leeds", "Hull");   // true
cities.SizeOf("Hull");                  // 3
int sets = cities.SetCount;             // 2: {Leeds, York, Hull} and {Derby}

cities.RollbackTo(checkpoint);          // undoes York–Hull, keeps Leeds–York
cities.AreConnected("Leeds", "Hull");   // false
sets = cities.SetCount;                 // 3
```

## Members

n is the number of items and k the number of merges undone.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(1) | Returns `false` if the element is already present. Cannot be undone |
| `Contains(T)` | O(1) | |
| `Find(T)`, `TryFind(T, out T)` | O(log n) | The representative changes only when a union or undo involves its set |
| `AreConnected(T, T)`, `SizeOf(T)` | O(log n) | |
| `Union(T, T)` | O(log n) | Returns `false` if already in one set, but is still recorded so every call pairs with one `Deunion` |
| `Deunion()`, `TryDeunion()` | O(1) | `Deunion` throws `InvalidOperationException` when there is nothing to undo |
| `Checkpoint()` | O(1) | Returns `UnionDepth`, the number of unions that can be undone |
| `RollbackTo(int)` | O(k) | Throws `ArgumentOutOfRangeException` for a checkpoint below 0 or above `UnionDepth` |
| `Count`, `SetCount`, `UnionDepth`, `Comparer`, `PathMode` | O(1) | |
| `Clear()` | O(n) | Removes elements and union history |
| `GetEnumerator()` | O(1) per step | Struct enumerator over the elements, not the sets |

Asking about an item that was never added throws `KeyNotFoundException`.

There's also an optional path mode, which changes how lookups work but not the answers. The default was fastest in
all our tests, so you can leave it alone. The [design notes](design/disjoint-sets.md) cover the others.

## Performance

A hand-written version with an undo log is about 1.4 to 1.7 times faster. This one is ready-made, tested and works with
any type.

| Workload (total) | N | BacktrackingDisjointSet | Hand-written union-find with an undo log |
| --- | ---: | ---: | ---: |
| Search: N/2 `Union`, then rounds of checkpoint, 16 `Union` + 16 `Find`, roll back | 10,000 | 1.42 ms | **1.05 ms** |
| Search, as above | 1,000,000 | 669 ms / 173 MB | **388 ms / 120 MB** |
| N random `Union`, then N `Find` (no undo) | 1,000,000 | 543 ms / 205 MB | **286 ms / 104 MB** (path halving) |

[How these were measured](benchmarks.md)

---

[Design notes](design/disjoint-sets.md) · [Source](../src/Lacuna.Collections/BacktrackingDisjointSet.cs) · [All structures](../README.md#whats-included)
