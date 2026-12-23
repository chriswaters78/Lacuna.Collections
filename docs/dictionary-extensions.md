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

Counting words, then grouping them by first letter.

```csharp
using Lacuna.Collections;

string[] words = ["the", "cat", "saw", "the", "cow", "and", "the", "bird"];

var counts = new Dictionary<string, int>();
foreach (string word in words)
{
    counts.AddOrUpdate(word, 1, (_, count) => count + 1);   // 1 the first time, then one more
}

Console.WriteLine(counts["the"]);   // 3

var byLetter = new Dictionary<char, List<string>>();
foreach (string word in counts.Keys)
{
    byLetter.GetOrAdd(word[0], _ => []).Add(word);          // makes the list the first time
}

Console.WriteLine(string.Join(", ", byLetter['c']));        // cat, cow

Console.WriteLine(counts.TryUpdate("dog", 5));              // False: "dog" isn't there, so nothing changes
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/DictionaryExtensionsExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DictionaryExtensions
```

## Counting words without creating strings

With a lookup by span, a word that's already in the dictionary doesn't need a new string.

```csharp
using Lacuna.Collections;

ReadOnlySpan<char> text = "the cat saw the dog";
var counts = new Dictionary<string, int>();
var bySpan = counts.GetAlternateLookup<ReadOnlySpan<char>>();

foreach (Range word in text.Split(' '))
{
    bySpan.AddOrUpdate(text[word], 1, (_, count) => count + 1);
}

Console.WriteLine(counts["the"]);   // 2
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

With a dictionary of 1,000 keys. Times are for one operation.

| Operation | With the extension | Built-in .NET | Result |
| --- | ---: | ---: | --- |
| Add one to a count | 2.3 ns | 4.2 ns (TryGetValue, then set) | **1.9× faster** |
| Get the list for a key | 2.9 ns | 2.8 ns (TryGetValue, then Add) | about the same |
| Count a word in some text | 11 ns | 30 ns (Substring, TryGetValue, then set) | **2.8× faster** |

These look the key up once instead of twice. Counting words from a span also avoids creating a string for each word.

[How these were measured](benchmarks.md) · [More results](design/dictionary-extensions.md)

---

[Design notes](design/dictionary-extensions.md) · [Source](../src/Lacuna.Collections/DictionaryExtensions.cs) · [All structures](../README.md#whats-included)
