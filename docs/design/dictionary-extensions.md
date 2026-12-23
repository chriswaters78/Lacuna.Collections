# `DictionaryExtensions`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`DictionaryExtensions`](../dictionary-extensions.md).

## How it works

`ConcurrentDictionary<TKey, TValue>` has `GetOrAdd` and `AddOrUpdate`; `Dictionary<TKey, TValue>` doesn't. The
usual replacement is `TryGetValue` followed by `Add` or an indexer set. For an update, or for an add with a fixed
value, that hashes the key and searches the table twice. These extension methods use `CollectionsMarshal` to find
the entry once and write through a reference to it. None of them searches more often than the hand-written code.
They work on any `Dictionary<TKey, TValue>`, with its own comparer, so there's no new collection type to adopt.

## Design choices

- **Factories run before the insert.** A one-lookup `GetOrAdd(key, factory)` would have to insert a placeholder
  and then call the factory while holding a reference into the table. A factory that touched the dictionary
  (memoized recursion, for example) could then resize it and the value would be written into the old array.
  Instead, the factory runs on a miss and a second lookup inserts the result. Misses already pay for the factory
  call and the insert, so the second lookup costs relatively little, and hits stay at one lookup. If the factory
  adds the same key itself, `GetOrAdd` keeps that value and `AddOrUpdate` overwrites it with its own result, so
  each method's return value is always what the dictionary holds.
- **Update delegates are guarded, cheaply.** `AddOrUpdate` calls `updateValueFactory` while it holds a reference
  to the entry, which is what keeps it at one lookup. If the delegate changes `Count` or the capacity, the method
  throws `InvalidOperationException` and stores nothing. The check costs two integer comparisons. It can't
  catch a delegate that removes the key *and* adds a different one (`Count` is unchanged and the new key can
  reuse the freed entry), so the documented rule is that update delegates must not add or remove entries.
  Reading the dictionary's private version field would close the gap, but it would tie the library to a private
  implementation detail.
- **No `HashSet<T>` equivalent.** `HashSet<T>.Add` already reports whether the item was new, so
  `Contains`-then-`Add` is never needed. A one-lookup "return the stored equal item" (interning) isn't possible
  through the public API, and a two-lookup helper measured within noise of writing it out by hand.

## .NET conventions

- Names, overloads and parameter names follow `ConcurrentDictionary<TKey, TValue>`. `TryUpdate` has no
  comparison value, because there is no race to guard against.
- Not thread safe, like `Dictionary<TKey, TValue>` itself.
- Argument validation throws `ArgumentNullException` with the BCL's parameter names; a `null` key is reported
  as `key` before any delegate runs.
- Nullable annotations and XML docs on every public member.

## Benchmark notes

The structure's page has a [short comparison with .NET](../dictionary-extensions.md#performance). These are the full results.

`int` keys unless stated; 100,000 operations over 1,000 or 100,000 distinct keys, starting from an empty
dictionary. With 1,000 distinct keys almost every operation finds its key; with 100,000, most add one and the
table resizes as it grows. The baseline in each group is the hand-written two-lookup pattern. Totals; the fastest
in each group is bold.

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

**Use them when** you update keys that are usually present: `AddOrUpdate` was 5–8% faster than `TryGetValue`
then set, and reads as one step. With span keys the gain is larger: looking words up as `ReadOnlySpan<char>`
avoids a string per word, and `AlternateLookup.AddOrUpdate` was 45% faster than `ToString()` with 3% of the
allocation when most words repeat (25% faster when most are new).

**Don't use them when**

- you want speed from `GetOrAdd(key, factory)`: it is a convenience. The hand-written pattern also finds an existing
  key with one lookup, and the two measured within noise of each other;
- it is the hottest loop: `CollectionsMarshal.GetValueRefOrAddDefault` is 14–23% faster again (no delegate call or
  modification check), at the price of a reference that any later change to the dictionary invalidates.

`--filter "*DictionaryExtensions*"`
