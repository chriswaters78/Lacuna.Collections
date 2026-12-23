# `DoublyLinkedList<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`DoublyLinkedList<T>`](../doubly-linked-list.md).

## How it works

A doubly linked list that does what `LinkedList<T>` won't: circular navigation, moving nodes and
ranges between lists, O(1) splicing of whole lists, splitting, rotation, and in-place reverse,
sort and merge. Every operation relinks the existing nodes, so a node you hold a reference to (in a
dictionary, say) stays valid wherever it moves.

## Design choices

- **A ring with a sentinel.** The nodes always form a ring through one hidden sentinel node.
  `IsCircular` only changes whether `Next`/`Previous` step over the sentinel or stop at it, which
  the sentinel itself records, so navigation never has to look up the owning list. Rotating moves
  the sentinel, which is why `RotateTo` is O(1) and needs no special circular mode.
- **Safe ownership with O(1) splices.** `LinkedList<T>` stores the owning list in every node, so a
  splice would have to visit every moved node. Here each node points to an owner token, and the
  tokens form a union-find forest (path halving, union by rank). Splicing a whole list unions two
  roots in O(1), yet every node still reports the right `List`, and passing a node to the wrong
  list still throws. `DoublyLinkedListNode<T>.List` looks up the owner without changing anything; members that
  take a node, including `EnumerateFrom` and `EnumerateBackwardFrom`, may halve paths as they check it.
- **Splits visit only the smaller part.** `SplitAfter` walks outwards from the split point in both
  directions until one side ends. If the tail is larger, the new list takes over the existing
  ownership tree and only the head's nodes are re-owned.
- **Ranges are checked, not trusted.** A range move or reverse walks the range once to check that
  `last` follows `first` in the same list and that the destination is not inside it. C++'s
  `std::list::splice` leaves these cases undefined; here they throw and change nothing. That walk is
  why range moves are O(k). Moving all of another list is detected and done in O(1).
- **A fast stable sort.** `Sort` copies the values into pooled buffers and sorts them with the
  BCL's introsort, which is specialized for primitive keys. It then sorts each run of equal keys by
  original position, which makes the result stable, and relinks the nodes in one pass.

## .NET conventions

- Mirrors `LinkedList<T>`: the same constructors, the same member names and overloads for adding, removing and
  finding, `First`/`Last`, nodes (`new DoublyLinkedListNode<T>(value)`) with `List`, `Next`, `Previous`, `Value`
  and `ValueRef`, and the same
  `InvalidOperationException` when a node belongs to another list or an added node is already in one.
- Implements `ICollection<T>`, `IReadOnlyCollection<T>` and non-generic `ICollection`.
- `Sort` overloads and their exception behaviour match `List<T>.Sort` (a comparer that throws
  surfaces as `InvalidOperationException`), except that the sort is stable and a failed sort
  leaves the list unchanged.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe.

## Benchmark notes

The structure's page has a [short comparison with .NET](../doubly-linked-list.md#performance). These are the full results.

`int` values, compared with `LinkedList<int>` (the baseline) and, where it does the same job, `List<int>` or
`Queue<int>`. Per operation unless marked total.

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

**Use it when** you move nodes or whole runs between lists: splicing and splitting are 7–9× faster than moving
nodes one by one, node moves are 13% faster than `Remove` plus `AddFirst`, and the list can be circular.

**Don't use it when**

- you only add, remove at the ends and iterate: it costs the same as `LinkedList<T>`, and `List<T>` or `Queue<T>`
  is 3–7× faster;
- you need a fast sort: copying the values out, sorting the array and writing them back is 10–20% faster, although
  `Sort` is stable and allocates nothing.

`--filter "*DoublyLinkedList*"`
