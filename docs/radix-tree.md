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

A small web shop: routing, autocomplete and spelling suggestions.

```csharp
var routes = new RadixTree<string>
{
    ["/"] = "Home page",
    ["/products/"] = "Product page",
    ["/products/featured/"] = "Featured products",
    ["/account/"] = "Account page",
    ["/account/orders/"] = "Order history",
};

foreach (string path in (string[])["/products/featured/summer", "/products/1042", "/account/orders/7",
                                   "/account/settings", "/blog/news"])
{
    routes.TryGetLongestPrefix(path, out string? route, out string? handler);   // O(path length)
    output.WriteLine($"{path,-26} -> {route,-20} {handler}");
}

var products = new RadixTree<int>   // product name -> stock level
{
    ["laptop"] = 12, ["laptop bag"] = 30, ["laptop stand"] = 8, ["lamp"] = 15, ["clamp"] = 7,
    ["desk"] = 4, ["desk lamp"] = 9, ["monitor"] = 6, ["monitor arm"] = 11,
};
// …
foreach (string typo in (string[])["labtop", "lamb", "moniter"])
{
    var suggestions = products.FindWithinEditDistance(typo, maxDistance: 2)   // closest first
                              .Select(m => $"{m.Key} (distance {m.Distance})");
    output.WriteLine($"Did you mean, for '{typo}': {string.Join(", ", suggestions)}");
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/RadixTreeExample.cs), or run it:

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

Counting the keys with a prefix takes about the same time however many match. With 100,000 keys, finding near matches is
37 to 200 times faster than checking every key.

| Operation | N | RadixTree | Alternatives |
| --- | ---: | ---: | --- |
| Count keys with a 4-character prefix | 1,000 | **16 ns** | 41 ns (sorted array, two binary searches); 125 ns (`SortedSet` view) |
| Count keys with a 4-character prefix | 100,000 | **17 ns** | 131 ns (sorted array); 2,770 ns (`SortedSet` view) |
| Keys within edit distance 1 of a typo | 1,000 | **3.3 µs** | 12.4 µs (Levenshtein against every key, with a length filter) |
| Keys within edit distance 1 of a typo | 100,000 | **9.8 µs** | 1,940 µs (same brute force) |
| Keys within edit distance 2 of a typo | 100,000 | **114 µs** | 4,230 µs (same brute force) |
| Longest key a text starts with | 1,000 | **28 ns** | 36 ns (`Dictionary` span lookup of each prefix, longest first) |
| Longest key a text starts with | 100,000 | 105 ns | **63 ns** (same) |
| First 10 keys with a prefix | 100,000 | 274 ns | **88 ns** (sorted array, binary search then scan); 270 ns (`SortedSet` view) |
| `TryGetValue`, half misses | 1,000 | 35 ns | **4.5 ns** (`Dictionary`); 70 ns (`SortedDictionary`) |
| `TryGetValue`, half misses | 100,000 | 119 ns | **7.5 ns** (`Dictionary`); 313 ns (`SortedDictionary`) |
| Add N words (total) | 100,000 | 27.3 ms / 13.5 MB | **3.9 ms / 8.1 MB** (`Dictionary`); 32.3 ms / 5.3 MB (`SortedDictionary`) |

[How these were measured](benchmarks.md)

---

[Design notes](design/radix-tree.md) · [Source](../src/Lacuna.Collections/RadixTree.cs) · [All structures](../README.md#whats-included)
