# `CircularBuffer<T>`: design notes

How this works inside and why it was built this way. To learn how to use it, start with [`CircularBuffer<T>`](../circular-buffer.md).

## How it works

A fixed-capacity ring buffer: it holds at most `Capacity` elements, and adding to a full buffer overwrites the
element at the other end instead of growing. It always holds the most recent N items, never allocates after it is
created, and needs no trimming. Index 0 is the oldest element. `AddLast` overwrites the oldest when full, and
`AddFirst` the newest; their `out` overloads return the element they overwrote. The BCL has nothing like it: the usual
workaround is a `Queue<T>` with a `Dequeue` before every `Enqueue`, which can't index and grows if one is missed.

## Design choices

- **A separate type, not a mode of `Deque<T>`.** Overwriting at capacity and growing at capacity are different
  contracts, and a mode would put an extra check on every add. Without growth, an add to a full buffer is one store
  and one head move, and the capacity can't be exceeded by mistake.
- **Spans, not a copy.** `GetSpans` hands out the two stretches of the ring, so a moving average or a search can use
  span and vector code directly. They are read-only, so the buffer's order can't be corrupted through them.
- **Any capacity.** The capacity is exactly the one asked for, not rounded to a power of two, so a "last 1,000"
  buffer holds 1,000. Wrapping is a compare and subtract, as in `Deque<T>`.
- **No leaks.** Overwritten and removed slots are cleared when `T` holds references (an overwrite replaces the
  reference, so it needs no extra work). The tests check every free slot after every operation.

## .NET conventions

- Shares its names with `Deque<T>` (`AddFirst`, `AddLast`, `RemoveFirst`, `RemoveLast`, the `Peek` and `Try`
  forms), and its empty-buffer exception with `Queue<T>`. The overwriting add takes an `out` parameter for the element
  it replaced and returns whether it replaced one, the `Try` pattern's shape.
- Implements `IReadOnlyList<T>` and non-generic `ICollection`, like `Queue<T>`, but not `ICollection<T>`: an `Add`
  that may silently drop an element, and a `Remove(T)` from the middle, don't fit a fixed ring.
- Versioned struct enumerators, BCL-style argument validation, nullable annotations, XML docs on
  every public member, a `DebuggerDisplay` and a debugger type proxy. Not thread safe, like the other
  `System.Collections.Generic` types.

## Benchmark notes

The results are [on the structure's page](../circular-buffer.md#performance).

`long` values in a full buffer of N, compared with `Queue<long>` kept at N by a `Dequeue` before each `Enqueue` (the
baseline) and, for adds, with `Deque<long>` used the same way. Per operation unless marked total.

**Use it when** you keep the last N items: adding is 3–4× faster than `Queue<T>` (one store, against a dequeue and
an enqueue) and 2–3× faster than `Deque<T>`, reading the k-th most recent item is O(1) where `Queue<T>` can only
walk to it, and `GetSpans` lets SIMD code sum or scan the contents 6–8× faster than `foreach`.

**Don't use it when** you need the collection to grow, or to drop items only when you say so: use `Deque<T>` or
`Queue<T>`. Enumerating with `foreach` costs the same as `Queue<T>`, so a buffer you only fill and iterate gains
nothing but the guarantee that it stays at N.

`--filter "*CircularBuffer*"`
