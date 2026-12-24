# Benchmarks

Each structure is compared with what you'd most likely use without it: a built-in collection, or a few lines of your
own. Every structure's page has a short comparison with .NET, and the [design notes](design/README.md) have the full
results. This page shows the highlights and how to run the tests yourself.

Treat the figures as a guide to relative speed. They come from one laptop, and yours will differ.

## Biggest gains

With 100,000 items unless it says otherwise.

| Structure | Workload | This library | Alternative | Gain |
| --- | --- | ---: | ---: | ---: |
| [`IndexableSkipList<T>`](indexable-skip-list.md) | Rolling median step (remove, add, read the middle) | 619 ns | 9,750 ns sorted `List`; 451,000 ns `SortedSet` | 16× / 700× |
| [`IndexableSkipList<T>`](indexable-skip-list.md) | Element at an index, rank of a value, page of 20 | 66–96 ns | 158,000–209,000 ns `SortedSet` | 1,600–3,200× |
| [`IndexableSortedDictionary<TKey, TValue>`](indexable-sorted-dictionary.md) | Floor, rank of a key, key at an index | 62–102 ns | 147,000–585,000 ns `SortedDictionary` workarounds | 1,400–9,400× |
| [`AggregatingSortedDictionary<TKey, TValue, TOp>`](aggregating-sorted-dictionary.md) | Sum over a range of keys while keys are added and removed | 439–452 ns | 7,190–28,200 ns `SortedList` binary search + loop | 16–60× |
| [`SortedBag<T>`](sorted-bag.md) | Sliding-window p95 step (remove, add, read p95), 10,000 distinct values in a window of 10,000 or 1,000,000 | 786–993 ns | 50,200–85,400 ns `SortedDictionary` of counts + walk | 50–110× |
| [`FenwickTree<T>`](fenwick-tree.md) | Point update + range sum, any mix | 7.6–14 ns | 246–4,710 ns arrays | 17–330× |
| [`RangeFenwickTree<T>`](range-fenwick-tree.md) | Range add + range sum | 24 ns | 3,010 ns array | 125× |
| [`SegmentTree<T, TOp>`](segment-tree.md) | Point set + range min; range min of fixed values | 52 ns; 78 ns | 4,810 ns; 10,000 ns scan | 90×; 130× |
| [`LazySegmentTree<T, TAction, TPolicy>`](lazy-segment-tree.md) | Range add + range min | 172 ns | 6,620 ns scan | 38× |
| [`IntervalTree<TKey, TValue>`](interval-tree.md) | Find a clash, or everything at one moment or in a range | 70–250 ns | 66,300–218,000 ns `List` scan | 850–1,750× |
| [`IntervalTree<TKey, TValue>`](interval-tree.md) | Remove a booking and add one | 533 ns | 14,200 ns `List` | 27× |
| [`RadixTree<TValue>`](radix-tree.md) | Count the keys with a prefix | 17 ns | 131 ns sorted array; 2,770 ns `SortedSet` view | 8× / 160× |
| [`RadixTree<TValue>`](radix-tree.md) | Keys within edit distance 1 / 2 | 9.8 µs / 114 µs | 1,940 µs / 4,230 µs checking every key | 200× / 37× |
| [`IndexedPriorityQueue<TElement, TPriority>`](indexed-priority-queue.md) | 1,000 timer reschedules, vs `PriorityQueue.Remove` | 1.51 ms | 12.6 ms | 8× |
| [`DoublyLinkedList<T>`](doubly-linked-list.md) | Join two lists and split them again | 141 µs | 939 µs moving node by node | 7× |
| [`Deque<T>`](deque.md) | Insert and remove among the first 16 elements | 34 ns | 9,020 ns `List` | 270× |

## With several threads

For the [collections made for sharing between threads](lock-free.md), what matters is how much gets done when many
threads use one at once. Here 8 threads do nothing but use the same collection, and the figures are how many million
calls they complete a second between them. For the bounded queue, it's how many million items pass through.

| Structure | Workload | This library | Alternative | Gain |
| --- | --- | ---: | ---: | ---: |
| [`LockFreeBoundedQueue<T>`](lock-free-bounded-queue.md) | Half the threads add, half take | 87.2 | 5.35 `Channel.CreateBounded` | 16× |
| [`LockFreeQueue<T>`](lock-free-queue.md) | Add or take at random | 41.9 | 11.5 `ConcurrentQueue` | 3.6× |
| [`LockFreeStack<T>`](lock-free-stack.md) | Add or take at random | 49.8 | 11.0 `ConcurrentStack` | 4.5× |
| [`LockFreeHashSet<T>`](lock-free-hash-set.md) | Half search, half add and remove | 119 | 33.5 `ConcurrentDictionary<T, byte>` | 3.6× |
| | 90% search, 10% add and remove | 197 | 173 `ConcurrentDictionary<T, byte>` | 1.14× |
| [`LockFreeDictionary<TKey, TValue>`](lock-free-dictionary.md) | Half read, half set and remove, `int` values | 103 | 33.8 `ConcurrentDictionary` | 3× |
| | 90% read, 10% set and remove, `int` values | 177 | 170 `ConcurrentDictionary` | 1.04× |

The gain comes from threads changing the collection at the same moment. When they mostly read, or spend most of their
time on other work, there's little to choose between these and the .NET types.

## What making it safe to share costs

This is the time for one thread with nothing competing, in nanoseconds. Lower is better. It's the least you pay for
using a collection made for sharing, before threads get in each other's way.

| Work | Not for sharing | .NET, for sharing | This library |
| --- | ---: | ---: | ---: |
| Queue: add an item and take it out | 2.1 `Queue` | 9.4–17 `ConcurrentQueue` | 14–15 |
| Queue with a limit: the same | 2.1 `Queue` | 29 `Channel` | 9.7–17 |
| The same, with `singleProducerSingleConsumer` | 2.1 `Queue` | 29 `Channel` | 2.1–2.2 |
| Stack: add an item and take it out | 1.0–1.1 `Stack` | 19 `ConcurrentStack` | 19 |
| Set: find an item | 1.9 / 5.5 `HashSet` | 1.2 / 7.5 `ConcurrentDictionary` | 1.9 / 7.7 |
| Set: remove an item and add it back | 4.9 / 12 `HashSet` | 35 / 48 `ConcurrentDictionary` | 26 / 35 |
| Dictionary: read a value | 1.6 / 6.1 `Dictionary` | 1.1 / 7.7 `ConcurrentDictionary` | 2.1 / 8.0 |
| Dictionary: replace a value | 1.6 / 6.0 `Dictionary` | 16 / 25 `ConcurrentDictionary` | 9.3 / 14 |

The sets and dictionaries hold 1,000 / 1,000,000 `int` keys. For the queues, a range covers taking each item straight
out and letting 1,024 build up first.

- **Reading costs little or nothing extra:** at most 3 ns.
- **Changing costs 2 to 19 times as much**, though that's only 7 to 37 ns more each time. The exception is
  `singleProducerSingleConsumer`, which costs the same as a `Queue`.
- **Filling a set with a million items** takes 24 ms with `HashSet`, 320 ms with `ConcurrentDictionary` and 185 ms with
  `LockFreeHashSet`. If one thread builds it and nobody changes it afterwards, use `HashSet`.

**More threads don't make a queue or a stack faster.** One thread with a lock around a `Queue` makes 67 million calls a
second, and 8 threads sharing a `LockFreeQueue` make 42 million between them. Share one so that threads can split up the
work on each side of it, not to speed up the queue itself. A set or dictionary does get faster: 8 threads get about 3
times as much done as one thread with a lock around a `HashSet` or `Dictionary`, even when half the calls are changes.

## Smaller gains

- **[`RadixHeap`](radix-heap.md)** runs Dijkstra on a million-point graph 1.4 to 1.8 times faster than `PriorityQueue`.
- **[`Deque`](deque.md)** adds and removes at both ends 6 times faster than `LinkedList`, and doesn't allocate memory for
  each item.
- **[`CircularBuffer`](circular-buffer.md)** adds an item 3 to 4 times faster than a `Queue` kept at a fixed size.
- **[`IndexableSortedDictionary`](indexable-sorted-dictionary.md)** loops 3 times faster than `SortedDictionary` and finds
  the minimum twice as fast. It builds or updates 100,000 keys 4 to 14 times faster than `SortedList`.
- **[`SortedMultiMap`](sorted-multi-map.md)** adds 1.6 times faster than a `SortedDictionary` of lists when most keys have
  one value, and uses 40% less memory.
- **[`IntervalHeap`](interval-heap.md)** takes from both ends 2 to 4.5 times faster than a `SortedSet`.
- **[`DictionaryExtensions`](dictionary-extensions.md)** counts words from spans in 45% less time than creating a string
  for each word, with 3% of the memory allocation.

## When speed isn't the reason

- **[`DisjointSet`](disjoint-set.md)** and **[`BacktrackingDisjointSet`](backtracking-disjoint-set.md)** are slower than
  code written by hand for one job. .NET has nothing like them, and these are tested and work with any type.
- **[`IndexedPriorityQueue`](indexed-priority-queue.md)** and **[`KeyedPriorityQueue`](keyed-priority-queue.md)** let you
  change or cancel entries. If you can live with out-of-date entries in the queue, the built-in `PriorityQueue` is often
  faster.

## Running them

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- --filter "*"
```

The full set takes a long time, so you'll usually want one structure:

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- --filter "*RadixTree*"
```

To repeat the short comparisons on the structures' pages, which takes about ten minutes:

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- --filter "*Summary*"
```

The figures for several threads come from a separate runner:

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- throughput --filter "Queue"
```

Add `--threads 1,8` to choose the numbers of threads, or `--latency` to see how long the slowest calls take.

Benchmark classes are named after the structure and the task, such as `IndexableSkipListRollingMedianBenchmarks`. The
priority queues share the `UpdatablePriorityQueue...Benchmarks` classes.

## How they were measured

- **Machine:** Intel Core Ultra 7 255H (16 cores), Windows 11, .NET 11.0.1
- **Tool:** BenchmarkDotNet 0.15.8, running in-process, with 3 warm-up and 10 measured iterations
- **Variation:** about ±10% between runs for most tests, and up to double for the largest ones that allocate a lot of
  memory

The figures for several threads are the middle result of five runs of one second each. The laptop has 6 fast cores, 8
slower ones and 2 slower still, so past 6 threads some of them run on slower cores.

The one-thread costs of the collections made for sharing were measured on the fast cores only, with iterations of a
quarter of a second.

In the tables, **bold** marks the fastest, and "/ x MB" is the memory allocated. "Lazy deletion" means leaving
out-of-date entries in a `PriorityQueue` and skipping them as they come out.

The short comparisons on the structures' pages were measured separately on the same machine, at one size, with shorter
iterations (100 ms). Expect them to differ a little from the figures here, which also mix the operations differently.

Most of the figures on this page come from one run of everything. `SortedBag`, the disjoint sets and some of the
`AggregatingSortedDictionary` results come from later runs on the same machine. The
[design notes](design/README.md) describe the test data.
