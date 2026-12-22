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

Merging sign-ups that share an email address, so each person is counted once.

```csharp
(string Id, string[] Emails)[] signUps =
[
    ("S1", ["alice@example.com", "alice.w@example.com"]),
    // …
    ("S3", ["alice.w@example.com", "ali@example.com"]),
    // …
    ("S5", ["ali@example.com"]),
    // …
];

var people = new DisjointSet<string>(signUps.Select(s => s.Id));   // each sign-up starts as its own person
var firstUserOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
int merges = 0;

foreach (var (id, emails) in signUps)
{
    foreach (string email in emails)
    {
        if (!firstUserOf.TryAdd(email, id) && people.Union(id, firstUserOf[email]))   // false if already merged
        {
            merges++;
        }
    }
}
// …
output.WriteLine($"S5 and S1 are the same person? {people.AreConnected("S5", "S1")}");   // linked only through S3
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/DisjointSetExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DisjointSet
```

## Quick tour

```csharp
var network = new DisjointSet<string>(["a", "b", "c", "d", "e"]);

network.Union("a", "b");
network.Union("c", "d");
network.Union("b", "d");
network.AreConnected("a", "c");    // true
network.SizeOf("d");               // 4
int sets = network.SetCount;       // 2: {a, b, c, d} and {e}
network.Union("a", "d");           // false: already in the same set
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

This is about convenience more than speed. A hand-written version was 10% faster at 10,000 items and about 1.5 times
faster at a million.

| Workload (total) | N | DisjointSet | BacktrackingDisjointSet | Hand-written union-find | `int[]` union-find |
| --- | ---: | ---: | ---: | ---: | ---: |
| N random `Union`, then N `Find` | 10,000 | 0.79 ms | 1.17 ms | 0.71 ms | **0.07 ms** |
| N random `Union`, then N `Find` | 1,000,000 | 455 ms / 110 MB | 543 ms / 205 MB | 286 ms / 104 MB | **18 ms / 4.8 MB** |
| Tallest tree union by size allows, then N `Find` | 10,000 | 0.68 ms | 0.88 ms | **0.60 ms** | – |
| Tallest tree union by size allows, then N `Find` | 1,000,000 | 245 ms / 110 MB | 335 ms / 173 MB | **164 ms / 104 MB** | – |

[How these were measured](benchmarks.md)

---

[Design notes](design/disjoint-sets.md) · [Source](../src/Lacuna.Collections/DisjointSet.cs) · [All structures](../README.md#whats-included)
