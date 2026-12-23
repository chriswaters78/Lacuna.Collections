# `RadixTree<TValue>`

A dictionary with text keys that understands beginnings and near misses. Find every key that starts with "cam", the
longest key that a URL starts with, or the keys within two typos of "keybaord".

**Good for**

- autocomplete
- routing URLs or commands by prefix
- spelling suggestions
- counting or removing everything under a prefix

**Choose something else when**

- you only look up whole keys: `Dictionary` is 8 to 16 times faster
- the keys never change and you just list those with a prefix: a sorted array is faster

## Example

Search suggestions for a shop, where the value is how many are in stock.

```csharp
using Lacuna.Collections;

var products = new RadixTree<int>
{
    ["lamp"] = 15,
    ["laptop"] = 12,
    ["laptop bag"] = 30,
    ["monitor"] = 6,
};

// Someone has typed "lap".
foreach (var (name, stock) in products.EnumeratePrefix("lap"))
{
    Console.WriteLine($"{name}: {stock} in stock");
}

// Someone has typed "moniter". Allow for one wrong letter.
foreach (var match in products.FindWithinEditDistance("moniter", maxDistance: 1))
{
    Console.WriteLine($"Did you mean {match.Key}?");
}

// Prints:
// laptop: 12 in stock
// laptop bag: 30 in stock
// Did you mean monitor?
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/RadixTreeExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- RadixTree
```

## Quick tour

```csharp
var routes = new RadixTree<string>
{
    ["/"] = "home",
    ["/api"] = "api root",
    ["/api/users"] = "users",
    ["/api/users/me"] = "current user",
    ["/api/orders"] = "orders",
};

int apiRoutes = routes.CountPrefix("/api");                        // 4, in O(prefix length)
foreach (var (path, name) in routes.EnumeratePrefix("/api/u")) { }  // /api/users, /api/users/me

routes.TryGetLongestPrefix("/api/users/42/orders", out string? route, out string? handler);
                                                                    // "/api/users", "users"

var words = new RadixTree<int> { ["apple"] = 1, ["apply"] = 2, ["ample"] = 3, ["maple"] = 4 };
var suggestions = words.FindWithinEditDistance("aple", 1);          // ample, apple, maple (distance 1 each)

routes.RemovePrefix("/api/");                                       // removes 3 keys in O(prefix length)
```

## Members

m is the length of a key, p of a prefix, t of a text, and k the number of results.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<KeyValuePair<string, TValue>>)` | O(1), O(total key length) | The collection constructor throws on a duplicate key |
| `Add`, `TryAdd`, `this[key]` (get and set) | O(m) | `Dictionary` semantics: `Add` throws on a duplicate, the getter throws `KeyNotFoundException` |
| `TryGetValue`, `ContainsKey`, `Remove`, `Remove(key, out value)` | O(m) | All but `Remove(key, out value)` also take a `ReadOnlySpan<char>`, so no string needs to be allocated |
| `TryGetValue(span, out actualKey, out value)` | O(m) | Returns the stored key instance, for interning |
| `Count`, `Clear()` | O(1) | |
| `CountPrefix`, `ContainsPrefix` | O(p) | Every node stores how many keys are below it |
| `EnumeratePrefix` | O(p) + O(1) amortized per result | In ordinal order |
| `RemovePrefix` | O(p) | Detaches the matching subtree without visiting it |
| `TryGetLongestPrefix` | O(min(t, longest key)) | Returns the stored key, so `key.Length` is the match length |
| `EnumeratePrefixesOf(text)` | O(min(t, longest key)) total | Every key the text starts with, shortest first (a `ref struct` enumerator) |
| `FindWithinEditDistance(word, d)` | Visits only branches still within d | Levenshtein distance. Returns a `List<EditDistanceMatch>` (`Key`, `Value`, `Distance`), closest first, ties in ordinal order |
| `GetEnumerator()`, `Keys`, `Values` | O(1) amortized per step | Ordinal order (`string.CompareOrdinal`) |

## Performance

With 100,000 words. Times are for one operation.

| Operation | `RadixTree` | `Dictionary` | Result |
| --- | ---: | ---: | --- |
| Look up a word | 82 ns | 12 ns | 7.1× slower |
| Remove a word and add it back | 257 ns | 13 ns | 21× slower |
| List the words that start with six letters | 558 ns | 535 µs | **960× faster** |
| Count the words that start with six letters | 32 ns | 572 µs | **18,000× faster** |

`Dictionary` has to check every word to find the ones that start the same way. If you only look up whole words,
`Dictionary` is much faster.

[How these were measured](benchmarks.md) · [More results](design/radix-tree.md)

---

[Design notes](design/radix-tree.md) · [Source](../src/Lacuna.Collections/RadixTree.cs) · [All structures](../README.md#whats-included)
