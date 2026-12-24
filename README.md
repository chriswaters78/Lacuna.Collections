# Lacuna.Collections

Data structures that .NET doesn't come with. A *lacuna* is a gap, and these fill some of the gaps in
`System.Collections.Generic`.

They help when you'd otherwise have to loop through everything: finding the median of a changing list, checking whether
a booking clashes, or totalling any range of dates.

```csharp
using Lacuna.Collections;

var times = new IndexableSkipList<int> { 120, 95, 130, 900, 110 };   // always sorted

int median = times[times.Count / 2];      // 120, the middle value
int within = times.UpperBound(120);       // 3 of them took 120 ms or less
times.Remove(900);                        // stays sorted, and stays fast with a million items
```

## What's included

Each name links to a page with an example, the full list of members and speed comparisons.

### Sorted collections

| Structure | What it does |
| --- | --- |
| [`IndexableSkipList<T>`](docs/indexable-skip-list.md) | A sorted list you can change quickly. Get the item at any position, or the position of any value |
| [`SortedBag<T>`](docs/sorted-bag.md) | A sorted collection that counts repeats. Medians and percentiles over millions of values |
| [`IndexableSortedDictionary<TKey, TValue>`](docs/indexable-sorted-dictionary.md) | A sorted dictionary that can find the nearest key, the 500th entry, or everything between two keys |
| [`AggregatingSortedDictionary<TKey, TValue, TOp>`](docs/aggregating-sorted-dictionary.md) | The same, plus the sum, minimum, maximum or average over any range of keys |
| [`SortedMultiMap<TKey, TValue>`](docs/sorted-multi-map.md) | A sorted dictionary where a key can have several values |

### Priority queues

All of these let you change or remove an entry while it's waiting. [Compare them](docs/priority-queues.md).

| Structure | What it does |
| --- | --- |
| [`IndexedPriorityQueue<TElement, TPriority>`](docs/indexed-priority-queue.md) | Update or cancel an entry with the handle you got when you added it |
| [`KeyedPriorityQueue<TElement, TPriority>`](docs/keyed-priority-queue.md) | Update or cancel an entry by naming the item |
| [`IntervalHeap<TElement, TPriority>`](docs/interval-heap.md) | Take from either end, lowest or highest. Can be capped to keep only the best N |
| [`KeyedIntervalHeap<TElement, TPriority>`](docs/keyed-interval-heap.md) | The same, updated by naming the item. Good for leaderboards |
| [`RadixHeap<TElement, TPriority>`](docs/radix-heap.md) | Fast when priorities are whole numbers that only go up, as in route finding and simulations |
| [`KeyedRadixHeap<TElement, TPriority>`](docs/keyed-radix-heap.md) | The same, updated by naming the item |

### Totals over ranges

These have a fixed length, like an array.

| Structure | What it does |
| --- | --- |
| [`FenwickTree<T>`](docs/fenwick-tree.md) | Change any number and add up any range, both quickly |
| [`RangeFenwickTree<T>`](docs/range-fenwick-tree.md) | Add an amount to a whole range at once, and add up any range |
| [`SegmentTree<T, TOp>`](docs/segment-tree.md) | The minimum, maximum, or anything else you can combine, over any range |
| [`LazySegmentTree<T, TAction, TPolicy>`](docs/lazy-segment-tree.md) | The same, when you also change whole ranges at once |

### Lists and buffers

| Structure | What it does |
| --- | --- |
| [`Deque<T>`](docs/deque.md) | A list that's fast at both ends |
| [`CircularBuffer<T>`](docs/circular-buffer.md) | Keeps the last N items and forgets the rest |
| [`DoublyLinkedList<T>`](docs/doubly-linked-list.md) | A linked list you can join, split, rotate and sort in place |

### Finding and grouping

| Structure | What it does |
| --- | --- |
| [`IntervalTree<TKey, TValue>`](docs/interval-tree.md) | Finds overlaps: booking clashes, or the price in force on a date |
| [`RadixTree<TValue>`](docs/radix-tree.md) | A text dictionary for autocomplete, prefix routing and spelling suggestions |
| [`DisjointSet<T>`](docs/disjoint-set.md) | Tracks which things are connected or belong together |
| [`BacktrackingDisjointSet<T>`](docs/backtracking-disjoint-set.md) | The same, with undo |

### Shared between threads

Any number of threads can use these at once, and they never take a lock. They're for collections that several threads
are busy in together. [Compare them](docs/lock-free.md) with each other and with .NET's own.

| Structure | What it does |
| --- | --- |
| [`LockFreeBoundedQueue<T>`](docs/lock-free-bounded-queue.md) | A queue with a size limit that says it's full instead of making you wait |
| [`LockFreeQueue<T>`](docs/lock-free-queue.md) | `ConcurrentQueue`, but faster when many threads share it |
| [`LockFreeStack<T>`](docs/lock-free-stack.md) | `ConcurrentStack`, but faster when many threads share it. Good for pools |
| [`LockFreeHashSet<T>`](docs/lock-free-hash-set.md) | A set that several threads can change at once, which .NET doesn't have |
| [`LockFreeDictionary<TKey, TValue>`](docs/lock-free-dictionary.md) | `ConcurrentDictionary`, but faster when many threads set and remove small values |

### Extensions

| Extension methods | What they do |
| --- | --- |
| [`DictionaryExtensions`](docs/dictionary-extensions.md) | `GetOrAdd` and `AddOrUpdate` for the ordinary `Dictionary` |
| [`OrderStatisticExtensions`](docs/order-statistics.md) | Weighted medians, percentiles and ranks for `AggregatingSortedDictionary` |
| [`ThresholdSearchExtensions`](docs/threshold-searches.md) | Find the first, last or every value above or below a limit |

`SegmentTree` and `AggregatingSortedDictionary` can work out sums, averages, spreads, price candles and more.
[Aggregates](docs/aggregates.md) lists what's built in and shows how to add your own.

## Which one do I need?

| I want to... | Use |
| --- | --- |
| keep a running median or percentile | `IndexableSkipList`, or `SortedBag` if values repeat a lot |
| look up the price on a given date | `IndexableSortedDictionary` |
| total or average any range of dates | `AggregatingSortedDictionary` |
| check whether a booking clashes | `IntervalTree` |
| reschedule or cancel a queued job | `KeyedPriorityQueue` |
| keep the top 10 of a long stream | `IntervalHeap` |
| keep the last 100 events | `CircularBuffer` |
| suggest words as someone types | `RadixTree` |
| merge duplicate customer records | `DisjointSet` |
| pass work between busy threads | `LockFreeQueue`, or `LockFreeBoundedQueue` for a size limit |
| have several threads each claim different items | `LockFreeHashSet` |

## When not to use them

If you only add, look up and loop, stay with the built-in collections. They're usually 1.5 to 2 times faster at that. The
gains come when the collection keeps changing *and* you need an answer that would otherwise mean checking every item.

With 100,000 items:

| Task | This library | Built-in alternative |
| --- | ---: | ---: |
| Update a rolling median | 0.6 µs | 9.8 µs with a sorted `List` |
| Find a key's rank in a sorted dictionary | 0.1 µs | 451 µs with `SortedDictionary` |
| Find a clashing booking | 0.1 to 0.3 µs | 66 to 218 µs checking a `List` |
| Look up a key in a sorted dictionary | slower | `SortedDictionary` is about 1.5 times faster |

Each structure's page says when something else is the better choice. [Benchmarks](docs/benchmarks.md) has the full
results.

## Getting started

The package isn't on NuGet yet. For now, clone the repository and reference the project:

```powershell
git clone https://github.com/chriswaters78/Lacuna.Collections.git
dotnet add reference Lacuna.Collections/src/Lacuna.Collections/Lacuna.Collections.csproj
```

You need the .NET 11 SDK. The version is 0.1.0, so names and methods may still change.

Like most built-in collections, these aren't safe to change from several threads at once, and changing one while you
loop over it usually throws an exception. The ones whose names start with `LockFree` are the exception: they're made for
[sharing between threads](docs/lock-free.md).

To see an example running, name a structure, or use `all`:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- IntervalTree
```

## Working on the library

| Folder | Contents |
| --- | --- |
| `src` | The library |
| `tests` | Unit tests. Run them with `dotnet test` |
| `samples` | At least one small program for each structure |
| `benchmarks` | Speed comparisons. See [Benchmarks](docs/benchmarks.md) for how to run them |
| `docs` | A page for each structure |
| [`docs/design`](docs/design/README.md) | How each structure works inside, and why it was built that way |

## Licence

[MIT](LICENSE)
