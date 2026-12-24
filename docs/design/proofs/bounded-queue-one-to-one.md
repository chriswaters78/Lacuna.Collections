# Why `LockFreeBoundedQueue<T>` is right with one producer and one consumer

This is the mode chosen with `singleProducerSingleConsumer: true`. The default mode uses a different protocol: see
[its own page](bounded-queue.md), which also explains the approach and the words used here.

**In short:** the mode is right. Working through it led to two changes to the enqueue, both made on 2026-12-23: a
[write barrier](#why-the-enqueue-has-a-write-barrier) that `TryPeek` needs, and [moving the tail
first](#why-the-tail-moves-first), so that `Count` is never too low.

## The abstract queue

Here nothing is claimed. The producer owns the tail and the consumer owns the head, so the **stamp** decides:

| Operation | Takes effect at | Because at that step |
| --- | --- | --- |
| `TryEnqueue`, true | its write of stamp `t + 1` | the item is whole, and the slot was free |
| `TryEnqueue`, false | its read of the stamp | the slot still holds the item a lap before, so the queue is full |
| `TryDequeue`, `TryDequeueRange`, items | its write of stamp `h + lap` to the **head's** slot | the items are read; a range frees its other slots first |
| `TryDequeue`, `TryPeek`, `IsEmpty`, empty | its read of the stamp | nothing is published at the head |
| `TryDequeueRange`, 0 | its first read of a stamp | the same |
| `TryPeek`, true | its second read of the stamp | the head's slot hasn't been marked or freed, so the item is at the front and whole |
| `IsEmpty`, false | its read of the stamp | the head's item was there then, as the second read of the head confirms |

The tail moves before the item is published, and the head after its slot is freed. So the tail can be ahead of the queue's
back, and the head behind its front, but never the other way round.

**`Count`** therefore has the same contract as in the default mode: it is never less than the queue's length at either of its
two reads, and never more than the capacity. Its lower clamp is never needed.

## The invariant

- **I1.** The queue's length is between 0 and the capacity.
- **I2.** The tail is the queue's back, or one position past it from when the producer moves it until it publishes the item.
- **I3.** The head is the queue's front, or before it by the number of items just taken, while the consumer is about to move it.
- **I4.** Each slot, by its position `p` from the front:

| Slot | Stamp | Item |
| --- | --- | --- |
| Holds an item | `p + 1` | whole |
| Free | `p` | cleared, if `T` holds references; or being written, if it is at the queue's back |
| The first being taken | `p + 1`, then marked as being cleared | whole until marked |
| Another being taken by a range | `p + 1`, then `p + lap` | being cleared |

**Why it holds.** Only two threads write. The producer writes only the tail and free slots; the consumer writes only the head and
slots that hold items. A slot passes from one to the other only by its stamp.

**Why a range frees the head's slot last.** The producer can't get past the head's slot until it is free, so it can't reach the
slots freed before it. A peek looks only at the head's slot.

## What was checked

On 2026-12-23, on `cc35d7a` with the two changes above, all passing. `BoundedQueuePrograms` describes each operation as a list of steps, one for each
shared access, and two checkers run it.

**Every reachable state** (`OneToOneTests`), with steps that interleave and aren't reordered. There are three threads, and none ever stops
making calls: the producer, the consumer, and one that peeks and reads `IsEmpty` and `Count`. That last one writes nothing,
so it can't affect the others, and any number like it would each see what one can. So for these capacities this is every
case, for any number of calls.

| Capacity | Range | States, items cleared | States, not cleared |
| --- | ---: | ---: | ---: |
| 1 | 2 | 5,086 | 4,240 |
| 2 | 3 | 57,888 | 42,452 |
| 3 | 2 | 236,508 | |
| 3 | 4 | 270,177 | 186,584 |
| 4 | 3 | 791,840 | |

In every state:

- the invariant holds, and each answer is right at the step in the table above;
- no call by the producer or the consumer goes back a step, so both are **wait-free**;
- a peek or `IsEmpty` running alone finishes, unless the consumer is between marking the head's slot and moving the head.

**Planted bugs.** Five are caught: clearing without the mark (the bug fixed in `c3a6f24`), moving the head before freeing
the slot, freeing the head's slot first in a range, peeking without a second look at the stamp, and moving the tail after
publishing (the old order).

**Any capacity.** As in the default mode, the argument uses only `lap > capacity`. The checks cover the capacities above.

## Memory ordering, checked

`WeakMemoryTests` runs both modes on a memory that reorders whatever `Volatile` and `Interlocked` don't forbid. It tries every
order for a few calls. It checks that every item taken or peeked is whole and the right one, that items join and leave in
turn, that no two writes to one location are unordered, and that `Count` never finds the tail behind the head.

| Mode | Threads | Capacity | States |
| --- | --- | ---: | ---: |
| One-to-one | 3 enqueues; 3 dequeues; 2 peeks | 1 | 77,393 |
| One-to-one | 4 enqueues; a range and a dequeue; a peek | 3 | 44,423 |
| One-to-one | 3 enqueues; 3 dequeues; 2 counts | 1 | 8,140 |
| Default | 3 enqueues; 3 dequeues; a peek | 1 | 71,802 |
| Default | 2 and 2 enqueues; 2 and 1 dequeues | 1 | 586,990 |
| Default, run once | 2 and 1 enqueues; 2 ranges; a peek | 2 | 2,653,601 |
| Default, run once | 3 enqueues; 2 and 1 dequeues; a peek | 2 | 12,939,849 |

Leaving out any one of these is caught: the release when an item is published (both modes), the release when a slot is freed (both),
the peek's fence (both), the consumer's barrier between the mark and the clear (one-to-one), and the producer's barrier before
the item (one-to-one).

**What it assumes.** The memory is the usual model of release and acquire, as in C++. .NET's
[memory model](https://github.com/dotnet/runtime/blob/main/docs/design/specs/Memory-model.md) doesn't say that ordering
passes from one thread to a second and on to a third, and the checker assumes that it does. Without that, neither mode could be shown right. It
also doesn't check that "empty" and "full" name an instant, because on such a memory there may be none.

## Why the enqueue has a write barrier

`TryEnqueueSingle` reads the stamp that says its slot is free, then writes the item. Until 2026-12-23 there was nothing between
them. The checker finds this without the barrier, with a capacity of 1:

1. A peek reads the head and stamp `p + 1`, and half of the item.
2. The consumer takes that item and frees the slot.
3. The producer reads the freed stamp and writes half of the next item.
4. The peek reads that new half, and then **still sees the old stamp and head**. It returns half of each item.

Step 4 needs the peek to see the producer's write but not the consumer's earlier one. An acquire read orders the producer's own
later write after it, but doesn't make that write carry the news to a third thread.

- **On x64 it couldn't happen.** All processors see writes in one order.
- **On ARM64 it shouldn't have.** Its architecture makes a write visible to all other processors at once. The library hasn't been
  tested there.
- **.NET's documentation didn't rule it out.**
- **It affected only `TryPeek`**, in this mode, while the queue was in use. Enqueues and dequeues alone pass without a barrier.

`Volatile.WriteBarrier()` orders everything before it ahead of later writes. With it the mode rests on the same assumptions as
the default one, whose compare-and-swap does this job. On x64 it needs no instruction; on ARM64 it is a fence for each enqueue.

## Why the tail moves first

Until 2026-12-23 the producer published the item and then moved the tail. In between, the item was in the queue but `Count`
didn't include it: a thread could peek an item and then read a `Count` of 0. The consumer could even take the item
and move the head past the tail.

Now the tail moves before the item is written. Nothing else changes, because only the producer and `Count` read the tail in this mode:
an enqueue still takes effect at the stamp, and "empty" is still decided by the stamp. `Count` can be one too high
while an enqueue is in flight, as in the default mode.

## Keeping the model true to the code

| Code | Program in `BoundedQueuePrograms` |
| --- | --- |
| `TryEnqueueSingle` | `SingleEnqueue` |
| `TryDequeueSingle`, `ReleaseHeadSingle` | `SingleDequeue` |
| `TryDequeueRangeSingle`, `Release` | `SingleRange` |
| `TryPeek`, `IsEmpty`, `Count` | `SinglePeek`, `SingleIsEmpty`, `Count` |
| The default mode's operations | `Enqueue`, `Dequeue`, `Range`, `Peek` |

**A change to any shared access needs the same change to its program first.** Nothing enforces that yet.

## Things the model shows about the code

- **A peek's second look at the head isn't needed in this mode**, only its second look at the stamp. In the default mode it
  is the other way round. The code does both, which is right for either.
