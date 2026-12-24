# Why `LockFreeBoundedQueue<T>` is right

Covers the default mode: any number of producers and consumers. The one-producer, one-consumer mode follows a different
protocol and has [its own page](bounded-queue-one-to-one.md).

The argument has three parts:

1. an abstract model of the queue, with one step per access to shared memory;
2. an invariant that every step keeps, whatever other threads do;
3. the memory-ordering rule behind each fact one thread learns from another.

`BoundedQueueModel` in the test project is parts 1 and 2 as a program, and its tests check them exhaustively. Part 3 is an
argument by hand, and `WeakMemoryTests` checks it for a few calls.

## The abstract queue

**The queue is the positions from the head to the tail.** The item at position `p` is the one its enqueue was given. An
enqueue adds position `tail` at the end; a dequeue takes position `head` from the front.

Each operation takes effect at one step of its own:

| Operation | Takes effect at | Because at that step |
| --- | --- | --- |
| `TryEnqueue`, true | its compare-and-swap on the tail | the queue has room (G1, G2) |
| `TryEnqueue`, false | its read of the head | `head + lap == t` and `t <= tail`, so the queue is full |
| `TryDequeue`, `TryDequeueRange`, items | its compare-and-swap on the head | those positions are full, and are the first ones |
| `TryDequeue`, `TryDequeueRange`, `TryPeek`, `IsEmpty`, empty | its read of the tail | `tail == h` and `h <= head`, so the queue is empty |
| `TryPeek`, true | its second read of the head | the head hasn't moved, so the item is at the front and whole |
| `IsEmpty`, false | its second read of the head | the head hasn't moved, so its item is still there |

An item joins the queue when its position is claimed, before it is written. A thread that needs it before then waits, so
no answer ever contradicts that.

**`Count`** isn't linearizable, but it has an exact contract: it is never less than the queue's length at either of its
two reads, and never more than the capacity. Its lower clamp is never needed.

**`TryDequeueRange`** returns the first `n` items for some `n >= 1`, or 0 if the queue was empty. `n` is less than the
span's length only if it met a position not yet written.

## Slots

A slot serves one position at a time, and goes round these phases:

| Phase | Stamp | Item | Who may touch the item |
| --- | --- | --- | --- |
| Free for `p` | `p` | cleared, if `T` holds references | nobody |
| Writing `p` | `p` | being written | the enqueue that claimed `p` |
| Full with `p` | `p + 1` | whole | nobody may write it |
| Reading `p` | `p + 1` | being read, then cleared | the dequeue that claimed `p` |
| Free for `p + lap` | `p + lap` | | |

The phase is a ghost: the queue doesn't store it. *Free* to *Writing* is the compare-and-swap on the tail, *Full* to
*Reading* the one on the head, and the other two are the writes of the stamp.

## The invariant

**Shared memory (G).** `lap` is `_lapSize`.

- **G1.** The queue's length is between 0 and the capacity.
- **G2.** From the head to the tail, each slot is Writing or Full for its position.
- **G3.** From the tail to one capacity after the head, each slot is Free for its position `p`, or Reading `p - lap`.

**Each thread (L).** What it may rely on at its next step:

- A position it read from the tail is at most the tail. One it read from the head is at most the head.
- After a stamp told it that a slot was free: *if the tail is still that position*, the slot is still Free.
- After a stamp told it that a slot was full: *if the head is still that position*, the slot is still Full, and
  every part of the item it has read since is right. The same goes for each slot a range has counted.
- After it claimed a position: the slot is in its phase, and holds what it has written or not yet cleared.

**Each pair of threads (D).** No position is claimed by both.

**Why the "if" facts last.** Head and tail only grow. A slot leaves Free only when the tail passes its position, and
leaves Full only when the head does. So while the tail or head is unmoved, so is the phase.

**Why every step keeps the invariant.** Only these steps change shared memory:

| Step | Why G holds after it | Why other threads' facts hold |
| --- | --- | --- |
| Claim on the tail | L says the slot is Free, so by G3 it is less than a capacity past the head, and there is room | The tail moved past `p`, so facts that depend on "the tail is still `p`" ask nothing |
| Write half an item | The slot is Writing, about which G says nothing of the item | Only its owner relies on a Writing slot's item |
| Stamp `p + 1` | L says the item is whole | Nobody else relied on this slot |
| Claim on the head | L says those slots are Full, so they become Reading, and G3 takes them over | The head moved, so facts that depend on it ask nothing |
| Clear half an item | The slot is Reading | A peek that saw it Full relies on it only if the head is still `p`, and it isn't |
| Stamp `p + lap` | L says the item is cleared, as G3 needs | Nobody else relied on this slot |

Every other step only reads, and a failed compare-and-swap does too.

**Why it covers any number of threads.** G is about shared memory, L about one thread and D about two. A step changes
shared memory and one thread. So it can break only G, its own L, another thread's L, or its own D with another. Checking
every pair of threads checks all of those.

**Why it covers any number of operations.** Steps only compare positions, so only differences between them matter. The
model shifts all positions down whenever the head passes a lap. A position a thread read more than about two laps ago is
kept as "old"; it matches no stamp, head or tail, exactly as before. (A range that is counting from an old position can
match one more stamp in the model than it could in the queue. That only adds behaviour, and its claim still fails.)

**Any capacity.** The table above uses nothing about the capacity except `lap > capacity`, which keeps `p`, `p + 1` and
`p + lap` apart. The checks run for the small capacities below.

## What was checked

On 2026-12-23, at `cc35d7a`, all passing.

**The invariant is inductive.** From every state that satisfies it, reachable or not, every step of a thread is taken
beside every other thread the invariant allows. This is the check that covers any number of threads.

| Capacity | Shared states | Steps | Pairs of threads | |
| --- | ---: | ---: | ---: | --- |
| 1, 2 | up to 1,208 | up to 236,810 | up to 725,380 | items cleared and not |
| 3 | 35,616 | 11,205,879 | 49,299,660 | not cleared, spans of 4 |
| 4 | 200,000 | 83,088,192 | 482,138,196 | cleared, spans of 2: run once, 27 s in Debug |

**Every reachable state,** with threads that keep starting any operation they like. A thread that only reads can't affect
another, so one is enough.

| Capacity | Threads that write | States | |
| --- | ---: | ---: | --- |
| 1 | 3 | 672,245 | |
| 2 | 2 | 573,179 | |
| 2 | 3 | 20,144,572 | run once: 28 s |
| 3 | 2 | 2,988,093 | |

**Progress.** In each of those states, each call was run with every other thread stopped. It finished within 16 steps, or
it was waiting for a slot another thread had claimed. Each such slot has exactly one thread working on it. So a call
waits only for an operation in flight, never for space or items.

**The checks find bugs.** Seven planted bugs were each caught by both checks: "empty" without looking at the tail, "full"
without looking at the head, stamping before writing, freeing before clearing, claiming without looking at the stamp,
peeking without looking at the head again, and laps one capacity apart (Vyukov's original, with a capacity of 1).

## Memory ordering

The model interleaves steps and never reorders them. .NET does reorder, so each fact learned from another thread needs a
rule. "Happens before" is the usual relation: program order, plus a release write seen by an acquire read, plus full
fences, and transitive.

| Fact | Rule |
| --- | --- |
| A dequeue or peek that reads stamp `p + 1` sees the whole item | The item is written before the stamp's `Volatile.Write`, and read after its `Volatile.Read` |
| An enqueue writes only after the last dequeue has finished with the slot | The dequeue reads and clears before its `Volatile.Write` of the stamp; the enqueue writes after reading it |
| A peek that read part of a cleared item sees that the head has moved | The clear comes after the dequeue's compare-and-swap on the head, a full fence. The peek's `MemoryBarrier` is between reading the item and the head |
| The same, for an item of the next lap | That enqueue read the stamp the dequeue wrote after moving the head, and its own compare-and-swap is a full fence before it writes the item |
| "The tail was `t`" and "the head was `h`" stay true as "at least" | Writes to one location are seen in one order, and both only grow |
| "Empty" and "full" | The reads of the head, stamp and tail are `Volatile.Read`, so they happen in order |

A second checker runs these operations on a memory that does reorder:
[what it covers and assumes](bounded-queue-one-to-one.md#memory-ordering-checked).

**Two assumptions** that .NET's
[memory model](https://github.com/dotnet/runtime/blob/main/docs/design/specs/Memory-model.md) doesn't spell out:

- **Happens-before is transitive** through three threads (the fourth row).
- **"Empty" and "full" name an instant** only if all processors agree on the order of writes to the head and the tail. Without that, the
  answer still never contradicts anything that happened before the call. x64 gives that order.

## The other obligations

- **Failure.** No call allocates or runs a caller's code, and nothing can throw between a claim and its last stamp. A call
  that waits can be interrupted (`Thread.Interrupt`), but calls wait only before they claim anything.
- **Memory.** The storage is fixed. By G3 a free slot holds no reference, so an item is released by the time its dequeue
  returns.
- **Limits.** Positions are assumed not to overflow, which takes at least 2^62 operations.

## Keeping the model true to the code

Each step of the model is one shared access in `LockFreeBoundedQueue.cs`:

| Code | Steps |
| --- | --- |
| `TryEnqueue` | `EnqReadTail`, `EnqReadStamp`, then `EnqClaim`, `EnqWrite0`, `EnqWrite1`, `EnqPublish`; or `EnqReadHead` |
| `TryDequeue` | `DeqReadHead`, `DeqReadStamp`, then `DeqClaim` and `Release`; or `DeqReadTail` |
| `Release` | `Take0`, `Take1`, `Clear0`, `Clear1`, `Release` |
| `TryDequeueRange` | `RangeReadHead`, `RangeCount` for each slot, then `RangeClaim` and `Release` for each; or `RangeReadStamp`, `RangeReadTail` |
| `TryPeek` | `PeekReadHead`, `PeekReadStamp`, `PeekRead0`, `PeekRead1`, `PeekStampAgain`, `PeekHeadAgain`; or `PeekReadTail` |
| `IsEmpty` | `EmptyReadHead`, `EmptyReadStamp`, then `EmptyHeadAgain` or `EmptyReadTail` |
| `Count` | `CountReadHead`, `CountReadTail` |

An item is two halves, so that torn reads show. `WaitOrRetry` can read the head or tail twice; the model has the last
read, the only one used. Spinning and yielding change nothing shared.

**A change to any shared access in the default mode needs the same change to the model first.** Nothing enforces that yet.

## Still open

1. **Memory ordering is checked only for a few calls,** not for any number. "Empty" and "full" aren't checked there.
2. **The link from code to model is by reading.** The hook points could replay the model's schedules against the queue.

## Things the model shows about the code

- **A peek's second look at the stamp isn't needed in the default mode.** The head alone is enough: the model without it passes.
  Only the one-to-one mode needs it.
- **`IsEmpty`'s remarks are misleading.** They say an item in flight "doesn't count until the enqueue finishes". It does
  count: `IsEmpty` waits for it, and never answers "empty" because of it.
