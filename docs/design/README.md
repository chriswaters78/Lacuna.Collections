# Design notes

These are for anyone working on the library, or curious about how it works. They cover the algorithms, the trade-offs,
how closely each type follows .NET's own collections, and the details behind the benchmarks.

To use the library, start with the [README](../../README.md) instead.

| Notes | Covers |
| --- | --- |
| [Indexable skip list](indexable-skip-list.md) | `IndexableSkipList` |
| [Sorted bag](sorted-bag.md) | `SortedBag` |
| [Indexable sorted dictionary](indexable-sorted-dictionary.md) | `IndexableSortedDictionary` |
| [Aggregating sorted dictionary](aggregating-sorted-dictionary.md) | `AggregatingSortedDictionary`, `OrderStatisticExtensions`, `ThresholdSearchExtensions` |
| [Sorted multimap](sorted-multi-map.md) | `SortedMultiMap` |
| [Updatable priority queues](updatable-priority-queues.md) | `IndexedPriorityQueue`, `KeyedPriorityQueue`, and the handles all six queues share |
| [Interval heaps](interval-heaps.md) | `IntervalHeap`, `KeyedIntervalHeap` |
| [Radix heaps](radix-heaps.md) | `RadixHeap`, `KeyedRadixHeap` |
| [Fenwick trees](fenwick-trees.md) | `FenwickTree`, `RangeFenwickTree` |
| [Segment trees](segment-trees.md) | `SegmentTree`, `LazySegmentTree`, and the ready-made monoids |
| [Doubly linked list](doubly-linked-list.md) | `DoublyLinkedList` |
| [Deque](deque.md) | `Deque` |
| [Circular buffer](circular-buffer.md) | `CircularBuffer` |
| [Disjoint sets](disjoint-sets.md) | `DisjointSet`, `BacktrackingDisjointSet` |
| [Interval tree](interval-tree.md) | `IntervalTree` |
| [Radix tree](radix-tree.md) | `RadixTree` |
| [Lock-free bounded queue](lock-free-bounded-queue.md) | `LockFreeBoundedQueue` |
| [Lock-free queue](lock-free-queue.md) | `LockFreeQueue` |
| [Lock-free stack](lock-free-stack.md) | `LockFreeStack` |
| [Lock-free hash set](lock-free-hash-set.md) | `LockFreeHashSet`, and the hash table it shares with `LockFreeDictionary` |
| [Lock-free dictionary](lock-free-dictionary.md) | `LockFreeDictionary` |
| [Dictionary extensions](dictionary-extensions.md) | `DictionaryExtensions` |

## Proofs

Why the lock-free collections give right answers however their threads interleave. Each page has an argument, a model
that the tests check exhaustively for small cases, and a list of what isn't covered. Start with the bounded queue: it
explains the approach and the words the others use.

- [Bounded queue](proofs/bounded-queue.md), and [with one producer and one consumer](proofs/bounded-queue-one-to-one.md)
- [Queue](proofs/queue.md)
- [Stack](proofs/stack.md)
- [Hash table](proofs/hash-table.md), under the set and the dictionary
- [Striped counter](proofs/striped-counter.md), which counts their items

## Plans

Working documents, kept as a record of what was decided and when.

- [Aggregating sorted dictionary](aggregating-sorted-dictionary-plan.md)
- [Lock-free collections](lock-free-collections.md)
