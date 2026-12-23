# `DisjointSet<T>`

Keeps track of which things belong together. Say that A goes with B, and B goes with C, and it can tell you that A and C
are in the same group. This is often called union-find.

**Good for**

- merging duplicate records that share an email or phone number
- finding connected groups in a network as links arrive
- minimum spanning trees (Kruskal's algorithm)

**Choose something else when**

- you need to undo a merge: use [`BacktrackingDisjointSet<T>`](backtracking-disjoint-set.md)
- your items are already numbered 0 to N − 1 and speed is critical: a hand-written version over an `int[]` is at least 10
  times faster

## Example

Finding out which sign-ups are the same person. Two that share an email address or phone number belong together, and so
does anything linked to either of them.

```csharp
using Lacuna.Collections;

var people = new DisjointSet<string>(["S1", "S2", "S3", "S4"]);   // four sign-ups, all separate to start with

people.Union("S1", "S3");    // the same email address
people.Union("S3", "S4");    // the same phone number

Console.WriteLine(people.AreConnected("S1", "S4"));   // True: both are linked to S3
Console.WriteLine(people.SizeOf("S1"));               // 3 sign-ups for that person
Console.WriteLine(people.SetCount);                   // 2 people in all
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/DisjointSetExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DisjointSet
```

## Members

n is the number of items. O(α(n)) is constant time in practice.

| Member | Time | Notes |
| --- | --- | --- |
| `Add(T)` | O(1) | Returns `false` if the element is already present |
| `Contains(T)` | O(1) | |
| `Find(T)`, `TryFind(T, out T)` | O(α(n)) amortized | The representative changes only when a union involves its set |
| `AreConnected(T, T)`, `SizeOf(T)` | O(α(n)) amortized | |
| `Union(T, T)` | O(α(n)) amortized | Returns `false` if the elements were already in one set |
| `Count`, `SetCount`, `Comparer` | O(1) | |
| `Clear()` | O(n) | |
| `GetEnumerator()` | O(1) per step | Struct enumerator over the elements, not the sets |

Asking about an item that was never added throws `KeyNotFoundException`.

## Performance

With 100,000 items. Times are for one operation.

| Operation | `DisjointSet` | Dictionary of groups | Result |
| --- | ---: | ---: | --- |
| Add 100,000 items and merge 100,000 pairs | 9.3 ms | 22 ms | **2.4× faster** |
| Check whether two items are in the same group | 12 ns | 6.9 ns | 1.7× slower |

The alternative keeps a list for each group and moves the smaller list into the larger one. The time to merge varies by
up to 20% between runs. A version written by hand for one job can be up to 1.6 times faster than this one.

[How these were measured](benchmarks.md) · [More results](design/disjoint-sets.md)

---

[Design notes](design/disjoint-sets.md) · [Source](../src/Lacuna.Collections/DisjointSet.cs) · [All structures](../README.md#whats-included)
