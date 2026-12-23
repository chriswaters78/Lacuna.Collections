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

Trying out a new link between offices, then taking it back.

```csharp
using Lacuna.Collections;

var offices = new BacktrackingDisjointSet<string>(["Leeds", "York", "Hull", "Derby"]);
offices.Union("Leeds", "York");

// What if we also linked York and Hull?
int before = offices.Checkpoint();
offices.Union("York", "Hull");
Console.WriteLine(offices.AreConnected("Leeds", "Hull"));   // True

// Go back to how things were.
offices.RollbackTo(before);
Console.WriteLine(offices.AreConnected("Leeds", "Hull"));   // False
Console.WriteLine(offices.AreConnected("Leeds", "York"));   // True: this link came first, so it stays
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/BacktrackingDisjointSetExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- BacktrackingDisjointSet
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

With 100,000 items. Times are for one operation.

| Operation | `BacktrackingDisjointSet` | Dictionary of groups | Result |
| --- | ---: | ---: | --- |
| Try ten merges, then undo them | 196 ns | 7.5 ms | **38,000× faster** |
| Add 100,000 items and merge 100,000 pairs | 17 ms | 17 ms | about the same |
| Check whether two items are in the same group | 12 ns | 7.0 ns | 1.7× slower |

The alternative keeps a list for each group, and has to copy everything before an attempt so that it can go back. If you
never undo, use [`DisjointSet`](disjoint-set.md), which is faster.

[How these were measured](benchmarks.md) · [More results](design/disjoint-sets.md)

---

[Design notes](design/disjoint-sets.md) · [Source](../src/Lacuna.Collections/BacktrackingDisjointSet.cs) · [All structures](../README.md#whats-included)
