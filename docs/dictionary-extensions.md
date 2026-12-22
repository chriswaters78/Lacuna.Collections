# `DictionaryExtensions`

`GetOrAdd`, `AddOrUpdate` and `TryUpdate` for the ordinary `Dictionary<TKey, TValue>`. `ConcurrentDictionary` already has
the first two; these bring them to the dictionary you already use, with nothing new to adopt.

**Good for**

- counting: `counts.AddOrUpdate(word, 1, (_, n) => n + 1)`
- grouping into lists
- caching results the first time they're needed
- counting words straight from a span of text, without creating a string each time

**Choose something else when**

- it's the hottest loop in your program: `CollectionsMarshal.GetValueRefOrAddDefault` is 14 to 23% faster, but easier to
  get wrong

## Example

Counting the words in some text and noting which lines they're on.

```csharp
var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
var linesByWord = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
var countLookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
var lineLookup = linesByWord.GetAlternateLookup<ReadOnlySpan<char>>();

int wordsRead = 0;
for (int i = 0; i < lines.Length; i++)
{
    ReadOnlySpan<char> line = lines[i];
    foreach (Range range in line.SplitAny(" ,."))
    {
        ReadOnlySpan<char> word = line[range];
        if (word.IsEmpty) continue;
        wordsRead++;

        countLookup.AddOrUpdate(word, 1, static (_, n) => n + 1);   // one lookup, no string if seen before
        List<int> seenOn = lineLookup.GetOrAdd(word, static _ => []);
        if (seenOn.Count == 0 || seenOn[^1] != i + 1) seenOn.Add(i + 1);
    }
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/DictionaryExtensionsExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DictionaryExtensions
```

## Quick tour

```csharp
using Lacuna.Collections;

var counts = new Dictionary<string, int>();
counts.AddOrUpdate(word, 1, static (_, n) => n + 1);           // count occurrences

var byCustomer = new Dictionary<int, List<Order>>();
byCustomer.GetOrAdd(order.CustomerId, static _ => []).Add(order);   // group

var cache = new Dictionary<int, long>();
long Fib(int n) => n < 2 ? n : cache.GetOrAdd(n, k => Fib(k - 1) + Fib(k - 2));   // memoize, even recursively

prices.TryUpdate("ABC", 101.5m);                                // set only if present
```

## Members

"Time" counts how many times the key is looked up: when it's there / when it's missing.

| Member | Time | Notes |
| --- | --- | --- |
| `GetOrAdd(key, value)` | 1 / 1 | Returns the existing value, or adds and returns `value` |
| `GetOrAdd(key, valueFactory)` | 1 / 2 | The factory runs only when the key is missing |
| `GetOrAdd(key, valueFactory, factoryArgument)` | 1 / 2 | Lets the factory be a `static` lambda; `factoryArgument` can be a span |
| `AddOrUpdate(key, addValue, updateValueFactory)` | 1 / 1 | Returns the value now stored |
| `AddOrUpdate(key, addValueFactory, updateValueFactory)` | 1 / 2 | |
| `AddOrUpdate(key, addValueFactory, updateValueFactory, factoryArgument)` | 1 / 2 | |
| `TryUpdate(key, newValue)` | 1 / 1 | Returns `false`, and adds nothing, when the key is missing |
| On `Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey>`: `GetOrAdd(key, value)`, `GetOrAdd(key, valueFactory)`, `AddOrUpdate(key, addValue, updateValueFactory)`, `TryUpdate(key, newValue)` | as above | The alternate key (for example `ReadOnlySpan<char>`) is converted to `TKey` only when an entry is added |

## Performance

Updating a count is 5 to 8% faster than looking it up and then setting it. Counting words from spans is 45% faster, with
3% of the memory allocation, when most words repeat.

| Workload | 1,000 distinct | 100,000 distinct |
| --- | ---: | ---: |
| Count: `TryGetValue`, then set | 522 µs | 1.73 ms |
| Count: `AddOrUpdate(key, 1, (_, n) => n + 1)` | 481 µs | 1.64 ms |
| Count: `CollectionsMarshal.GetValueRefOrAddDefault(...)++` | **404 µs** | **1.49 ms** |
| Group into lists: `TryGetValue`, then `Add` | 844 µs | **8.46 ms** |
| Group into lists: `GetOrAdd(key, _ => [])` | **817 µs** | 8.83 ms |
| Count words (`string` keys): `ToString()`, `TryGetValue`, then set | 3.13 ms / 4.6 MB | 10.9 ms |
| Count words: span `AlternateLookup`, `TryGetValue`, then set | 2.12 ms / 0.14 MB | 8.53 ms |
| Count words: span `AlternateLookup.AddOrUpdate` | **1.73 ms / 0.14 MB** | **8.21 ms** |

[How these were measured](benchmarks.md)

---

[Design notes](design/dictionary-extensions.md) · [Source](../src/Lacuna.Collections/DictionaryExtensions.cs) · [All structures](../README.md#whats-included)
