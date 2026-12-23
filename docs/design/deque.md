# `Deque<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`Deque<T>`](../deque.md).

## How it works

A double-ended queue: one array used as a ring, like `Queue<T>`, but open at both ends. `AddFirst`, `AddLast`,
`RemoveFirst` and `RemoveLast` are amortized O(1), the indexer is O(1), and it implements `IList<T>`. The BCL has no
deque. `Queue<T>` removes only from the front, `Stack<T>` only from the top, `List<T>` moves every element to
change the front, and `LinkedList<T>` allocates a node per element and can't index.

## Design choices

- **A ring, not blocks.** C++'s `std::deque` uses a map of fixed-size blocks, so pointers to elements survive
  growth. .NET code holds indexes, not pointers, so one ring buffer is simpler and gives the fastest indexer and
  enumerator. The cost is that growing copies every element once, as `List<T>` and `Queue<T>` do. Capacity is not
  rounded to a power of two, so `new Deque<T>(n)` and `TrimExcess` keep exactly the size asked for. Wrapping is a
  compare and subtract, not a mask.
- **Shift the shorter side.** `Insert`, `RemoveAt` and `RemoveRange` move the elements before the change towards the
  back, or the ones after it towards the front, whichever is fewer. Each move is at most three `Array.Copy` calls,
  one per stretch that wraps on neither side, so it runs at `memmove` speed.
- **Cheap rotation.** `Rotate` copies only the smaller part into the free slots at the other end. When the deque is
  full there are no free slots, and the ring only needs a new start, so rotation is O(1). `TrimExcess(Count)` makes it
  full on purpose.
- **No leaks.** Removed slots are cleared when `T` holds references, so the deque never keeps a removed object alive.
  For other types, clearing is skipped and `Clear` is O(1). The tests check every free slot after every operation.

## .NET conventions

- Names follow the BCL's two-ended type, `LinkedList<T>`: `AddFirst`, `AddLast`, `RemoveFirst`, `RemoveLast`.
  The `Peek` and `Try` forms follow `Queue<T>` (`TryRemoveFirst` is `TryDequeue` at the front), and `EnsureCapacity`
  and `TrimExcess` follow `Queue<T>` and `List<T>`. An empty deque throws the same message as an empty `Queue<T>`.
- Implements `IList<T>`, `IReadOnlyList<T>` and non-generic `ICollection`, with `List<T>`'s exceptions for indexes,
  ranges and `CopyTo`. `ICollection<T>.Add` adds at the end.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe, like the other
  `System.Collections.Generic` types.

## Benchmark notes

The structure's page has a [short comparison with .NET](../deque.md#performance). These are the full results.

`int` values, compared with `LinkedList<int>`, the BCL's only two-ended type, and with `Queue<int>` or `List<int>`
where those already do the job. Per operation unless marked total.

| Operation | N | Deque | LinkedList | Queue, List or a scan |
| --- | ---: | ---: | ---: | ---: |
| Sliding-window maximum, window 100 (total) | 1,000 | **2.0 µs** / 184 B | 13.3 µs / 48 KB | 19.9 µs (vectorized rescan of the window) |
| Sliding-window maximum, window 100 (total) | 100,000 | **0.72 ms** / 184 B | 1.82 ms / 4.8 MB | 2.13 ms |
| Add at a random end, remove from a random end | 1,000 | **2.6 ns** / 0 B | 16.0 ns / 48 B | – |
| Add at a random end, remove from a random end | 100,000 | **3.0 ns** / 0 B | 19.0 ns / 48 B | – |
| `AddFirst` N values (total) | 1,000 | **1.7 µs** / 8 KB | 6.2 µs / 47 KB | – |
| `AddFirst` N values (total) | 100,000 | **0.42 ms** / 1.0 MB | 1.40 ms / 4.6 MB | – |
| FIFO: `AddLast` + `RemoveFirst` | 100,000 | **1.40 ns** | – | 1.89 ns (`Queue` Enqueue + Dequeue) |
| `Insert` + `RemoveAt` among the first 16 | 1,000 | **34 ns** | – | 61 ns (`List`) |
| `Insert` + `RemoveAt` among the first 16 | 100,000 | **34 ns** | – | 9,020 ns (`List`) |
| `Insert` + `RemoveAt` at random indexes | 1,000 | 64 ns | – | **39 ns** (`List`) |
| `Insert` + `RemoveAt` at random indexes | 100,000 | **2.2 µs** | – | 4.4 µs (`List`) |
| Read at a random index | 100,000 | 0.73 ns | – | **0.46 ns** (`List`) |
| `foreach` over all (total) | 100,000 | 47 µs | 118 µs | **32 µs** (`List`) |

**Use it when** you work at both ends: against `LinkedList<T>` it is 6× faster per add-and-remove, 3× faster to
build, uses a fifth of the memory and allocates nothing per element. The monotonic sliding window is 2.5–6.6×
faster than with `LinkedList<T>` and 3–10× faster than rescanning the window with SIMD. Inserting and removing near
the front of a large list is 270× faster than `List<T>` at 100,000 elements. As a plain FIFO queue it matched
`Queue<T>` or beat it (by 25% in this run).

**Don't use it when**

- you mostly read by index or iterate: `List<T>` is 1.6–2× faster to index and 1.3–1.5× faster to enumerate,
  because the deque has to wrap its index;
- you insert and remove at random positions in small lists: `List<T>` is 1.6× faster at 1,000 elements, as one
  `memmove` beats the deque's bookkeeping. From about 10,000 elements, moving the shorter side wins (2× at 100,000).

`--filter "*Deque*"`
