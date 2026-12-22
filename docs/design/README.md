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
| [Dictionary extensions](dictionary-extensions.md) | `DictionaryExtensions` |

## Plans

Working documents, kept as a record of what was decided and when.

- [Aggregating sorted dictionary](aggregating-sorted-dictionary-plan.md)
- [Lock-free collections](lock-free-collections.md)
