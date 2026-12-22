# `RadixTree<TValue>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`RadixTree<TValue>`](../radix-tree.md).

## How it works

A dictionary of string keys stored as a radix tree: a trie in which chains of single-child nodes are merged into
one edge labelled with a string. It does everything `Dictionary<string, TValue>` does, keeps the keys in ordinal
order, and answers questions about prefixes that a hash table can only answer by scanning every key.

## Design choices

- **Labels are slices of the keys, not copies.** An edge label is a slice (string, start, length) of a stored key, and
  a node that holds a value keeps the caller's key string. Adding a key allocates its node, a second node if a label
  has to be split, and the parent's child arrays when it gains its first child or outgrows them; never a string.
  Enumeration, `TryGetLongestPrefix` and `FindWithinEditDistance` return the stored strings and allocate no string
  per result.
- **Merging is free.** Each label's source string spells the whole path from the root, so a label's start is also the
  node's depth. When a removal leaves a node with no value and one child, the two merge by widening the child's slice
  backwards. Like splitting, merging never builds a string.
- **Subtree counts.** Each node records how many keys are at or below it. That makes `CountPrefix` O(p) however many
  keys match, and lets `RemovePrefix` detach a whole subtree and fix up the counts on the path above it.
- **Children in two parallel sorted arrays.** First characters are kept in a `char[]` beside the `Node[]`, so choosing
  the next edge is one vectorized `IndexOf` over a few characters, and sorted order makes enumeration ordinal.
- **Edit-distance search shares work across prefixes.** One dynamic-programming row is computed per character on the
  path, so keys that share a prefix share those rows. A branch is abandoned as soon as its whole row exceeds the
  limit. Rows and the traversal stack come from `ArrayPool`, and the walk is iterative, so very long keys cannot
  overflow the call stack.
- **Ordinal only.** A trie compares character by character, so culture-aware or case-insensitive comparison would need
  folded keys. That is left out of this version.

## .NET conventions

- Implements `IDictionary<string, TValue>` and `IReadOnlyDictionary<string, TValue>`, with `Dictionary`'s exception
  types and messages, `TryAdd`, `Remove(key, out value)`, and live `Keys` and `Values` collections.
- The `ReadOnlySpan<char>` overloads play the role of `Dictionary`'s `AlternateLookup`.
- Versioned struct enumerators (overwriting a value does not invalidate them, as with `Dictionary`), nullable
  annotations, XML docs on every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

## Benchmark notes

The results are [on the structure's page](../radix-tree.md#performance).

N distinct words built from 20 syllables (2 to 6 per word), so that they share prefixes like a real vocabulary.
Compared with `Dictionary<string, int>` (the baseline for lookups and building), a sorted `string[]` searched by
hand (the baseline for prefix queries), a `SortedSet<string>` view and `SortedDictionary<string, int>`. All
comparisons are ordinal. Per query unless marked total.

**Use it when** you need prefix counts, prefix enumeration or removal, or approximate matches on a set of keys that
changes. Counting is constant time however many keys match: at 100,000 keys it is 8× faster than binary searching
a sorted array and 160× faster than a `SortedSet` view. Edit-distance search is 4–200× faster than checking every
key, and the gap grows with N.

**Don't use it when**

- you only look keys up exactly: `Dictionary` is 8–16× faster and builds 7× faster in less memory. The tree is still
  2–2.6× faster than `SortedDictionary` at lookups;
- the keys never change and you read runs of them: a sorted array returns "the first 10 keys with a prefix" 3×
  faster, because scanning adjacent strings beats walking nodes;
- the keys are short and you need only the longest prefix match of a text: probing a `Dictionary` at each length
  won at 100,000 keys.

`--filter "*RadixTree*"`
