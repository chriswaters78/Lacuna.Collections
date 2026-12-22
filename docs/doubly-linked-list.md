# `DoublyLinkedList<T>`

A linked list that can do what .NET's `LinkedList<T>` can't: join two lists instantly, split one, move a run of items,
rotate, sort in place, or loop round in a circle. Items never move in memory, so a node you're holding stays valid
wherever it ends up.

**Good for**

- least-recently-used caches
- round-robin scheduling
- cutting and pasting runs of items
- building a list in pieces, then joining them

**Choose something else when**

- you only add, remove at the ends and loop over it: `List<T>`, `Queue<T>` or [`Deque<T>`](deque.md) is several times
  faster
- you need to reach items by position: a linked list has to walk there

## Example

A cache that drops the entry used longest ago.

```csharp
private readonly Dictionary<TKey, DoublyLinkedListNode<(TKey Key, TValue Value)>> _nodes = [];
private readonly DoublyLinkedList<(TKey Key, TValue Value)> _recency = new();
// …
public bool TryGet(TKey key, out TValue value)
{
    if (_nodes.TryGetValue(key, out var node))
    {
        _recency.MoveFirst(node);   // O(1): now the most recently used
        value = node.Value.Value;
        return true;
    }

    value = default!;
    return false;
}

/// <summary>Adds an entry and returns the key it evicted, if any.</summary>
public TKey? Add(TKey key, TValue value)
{
    _nodes[key] = _recency.AddFirst((key, value));
    if (_recency.Count <= capacity) return default;

    DoublyLinkedListNode<(TKey Key, TValue Value)> oldest = _recency.Last!;
    _recency.Remove(oldest);         // O(1): the least recently used
    _nodes.Remove(oldest.Value.Key);
    return oldest.Value.Key;
}
```

See the [whole program](../samples/Lacuna.Collections.Samples/Examples/DoublyLinkedListExample.cs), or run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- DoublyLinkedList
```

## Quick tour

```csharp
// Round robin: a circular list whose First is the current turn.
var players = new DoublyLinkedList<string>(["ann", "bob", "cat"]) { IsCircular = true };
string afterCat = players.Last!.Next!.Value;     // "ann": Next wraps around
players.Rotate(1);                               // bob, cat, ann

// Move to front for an LRU cache: O(1), and the node keeps its identity.
var recent = new DoublyLinkedList<int>([1, 2, 3, 4]);
recent.MoveFirst(recent.Find(3)!);               // 3, 1, 2, 4

// Splice a whole list in O(1), then split it off again.
var tail = new DoublyLinkedList<int>([5, 6]);
recent.SpliceLast(tail);                         // 3, 1, 2, 4, 5, 6; tail is now empty
DoublyLinkedList<int> back = recent.SplitAfter(recent.Find(4)!);   // back: 5, 6

// Cut a range and paste it elsewhere, in this list or another.
recent.MoveFirst(recent.Find(2)!, recent.Last!); // 2, 4, 3, 1
recent.Sort();                                   // 1, 2, 3, 4 (stable, relinks nodes)
```

## Members

n is the number of items, k the size of a range, m the size of the other list, and p and s the sizes of the two parts of
a split.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<T>)` | O(1), O(n) | |
| `Count`, `First`, `Last` | O(1) | `First` and `Last` are nodes, `null` when the list is empty |
| `AddFirst`, `AddLast`, `AddBefore`, `AddAfter` | O(1) | Value and node overloads, as in `LinkedList<T>` |
| `Remove(node)`, `RemoveFirst`, `RemoveLast`, `TryRemoveFirst`, `TryRemoveLast` | O(1) | A removed node is detached and can be added again |
| `Remove(T)`, `Find`, `FindLast`, `Contains` | O(n) | `EqualityComparer<T>.Default` |
| `RemoveAll(Predicate<T>)`, `Clear()` | O(n) | |
| `MoveFirst`, `MoveLast`, `MoveBefore`, `MoveAfter` (one node) | O(1) | The node may be in this list, another list, or none |
| `MoveFirst`, `MoveLast`, `MoveBefore`, `MoveAfter` (`first`, `last`) | O(k) | A range from this list or another; O(1) when it is all of another list |
| `SpliceFirst`, `SpliceLast`, `SpliceBefore`, `SpliceAfter` | O(1) | Moves every node of another list and leaves it empty |
| `SplitAfter(node)` | O(min(p, s)) | Returns the nodes after `node` as a new list; only the smaller part is visited |
| `Merge(source[, comparer])` | O(n + m) | Stable merge of two sorted lists |
| `Sort()`, `Sort(IComparer<T>)`, `Sort(Comparison<T>)` | O(n log n) | Stable; relinks nodes; pooled buffers. `Sort()` and `Sort(IComparer<T>)` allocate nothing |
| `Reverse()`, `Reverse(first, last)` | O(n), O(k) | In place |
| `Rotate(int)`, `RotateTo(node)` | O(min(k, n − k)), O(1) | Chooses which node is `First` |
| `Swap(first, second)` | O(1) | |
| `IsCircular` | O(1) | When `true`, `Next` and `Previous` wrap around instead of returning `null` |
| `GetEnumerator()`, `EnumerateBackward()`, `EnumerateFrom(node)`, `EnumerateBackwardFrom(node)` | O(1) per step | Struct enumerators; the last three return a `TraversalEnumerable`. In a circular list `EnumerateFrom` and `EnumerateBackwardFrom` wrap around, visiting each element once |
| `CopyTo(T[], int)` | O(n) | |

## Performance

Joining and splitting lists is about 7 times faster than moving items one by one.

| Operation | N | DoublyLinkedList | LinkedList | List or Queue |
| --- | ---: | ---: | ---: | ---: |
| Move a node to the front (LRU) | 100,000 | **8.8 ns** | 10.1 ns | – |
| Round robin: move the current item to the back | 100,000 | 7.7 ns (`Rotate(1)`) | 10.0 ns | **1.9 ns** (`Queue` Dequeue + Enqueue) |
| Join two halves and split them again (total) | 1,000 | **1.0 µs** | 9.4 µs (node by node) | – |
| Join two halves and split them again (total) | 100,000 | **141 µs** | 939 µs | – |
| Sort (total) | 1,000 | 86 µs | **77 µs** (copy out, `Array.Sort`, write back) | – |
| Sort (total) | 100,000 | 5.5 ms / 0 B | **4.6 ms** / 0.4 MB | – |
| `AddLast` N values (total) | 100,000 | 1.11 ms / 4.6 MB | 1.13 ms / 4.6 MB | **0.16 ms / 1.0 MB** (`List.Add`) |
| `foreach` over all (total) | 100,000 | 117 µs | 116 µs | **32 µs** (`List`) |

[How these were measured](benchmarks.md)

---

[Design notes](design/doubly-linked-list.md) · [Source](../src/Lacuna.Collections/DoublyLinkedList.cs) · [All structures](../README.md#whats-included)
