# Why `LockFreeQueue<T>` is right

The unbounded queue. The approach and the words are those of [the bounded queue's page](bounded-queue.md): an abstract queue, an
invariant that every step keeps, and a memory-ordering rule behind each fact one thread learns from another.

**In short:**

- **Every answer is right.** `Enqueue`, `TryDequeue`, `TryPeek` and `IsEmpty` are linearizable.
- **One fault, found and fixed:** interrupting a thread that was waiting in `TryDequeue` [lost an item](#an-interrupted-dequeue).
- **`Count` was wrong for an empty queue,** and is fixed: [it could be 1 for a queue that was empty throughout](#count).
- **`TryPeek` and snapshots rest on one thing .NET doesn't promise,** but x64 and ARM64 do: [see `Preserve`](#preserve).

## The abstract queue

A segment is an array of cells, each used once. The head and tail of a segment only grow, so a cell is **taken by an enqueue** when
the tail passes it, and **taken by a dequeue** when the head does.

**The queue is the cells that an enqueue has taken and no dequeue has,** in order: by segment, then by position.

| Operation | Takes effect at | Because at that step |
| --- | --- | --- |
| `Enqueue`, cell not taken by a dequeue | its fetch-and-add on the tail | no later cell is in use, so it joins the end |
| `Enqueue`, linking a segment that holds its item | its compare-and-swap on the link | the same |
| `TryDequeue`, cell already taken by an enqueue | its fetch-and-add on the head | dequeues have taken every earlier cell, so it is the first |
| Both, when the dequeue took the cell first | [one instant, together](#handing-over) | the queue is empty |
| `TryDequeue`, `TryPeek`, `IsEmpty`, "empty", in a segment not used up | its last read, or its fetch-and-add, of the head | the tail hadn't passed it, so every cell in use was taken |
| The same, where there is no next segment | the read that finds none | dequeues have taken every cell of this segment |
| `TryPeek`, `IsEmpty`, an item | its last read of the head; or if the item came later, when it did | the item was the first |

### Handing over

Several dequeues can see the last item and go for it. One gets it; the others take cells past the tail. Such a dequeue closes its cell,
unless an enqueue takes the cell first. Then the item is **handed over**: enqueued and dequeued at one instant, when the queue is empty.

Usually that is when the enqueue takes the cell. But not always:

1. A segment has three cells and two items. Dequeues A, B and C each see the second item. A gets it, B takes the third cell, and C
   finds the segment used up. It moves the head segment and the tail segment on to the next.
2. Enqueue X read the tail segment before that, and is held up.
3. Enqueue Y begins, puts its item in the next segment, and returns.
4. X goes on. It takes the third cell of the old segment, so B gets X's item, although Y's was there first.

This is right, because X began before Y did. X's item went in and out just before Y's came. But **nothing in the queue decides that until step 4**:
if X had not come, B would have answered "empty". So no fixed step of the code is where X takes effect.

**Why there always is such an instant.** Take the instant just before the first item goes into the next segment.

- The old segment still has room, so enqueues can have moved on only because dequeues took all of it. So the queue is empty then.
- B has taken its cell by then, and hasn't returned.
- X has begun. An enqueue that begins later reads a later tail segment, and never comes here.

## Cells

| Phase | State | Tail past it | Head past it | Who may write it |
| --- | --- | --- | --- | --- |
| Free | empty | no | no | nobody |
| Waited for | empty | no | yes | nobody |
| Filling | empty | yes | either | the enqueue that took it |
| Ready | ready | yes | no | nobody |
| Emptying | ready | yes | yes | the dequeue that took it |
| Taken | taken | yes | yes | nobody |
| Closed | empty | yes | yes | the dequeue that closed it |
| Skipped | skipped | yes | yes | nobody |

## The invariant

A segment is **full** when its tail has reached its end, and **used up** when its head has. It is **over** when it is full; or used up,
with the tail segment past it. No enqueue that begins now gets a cell in a segment that is over, and nothing joins the queue there.

**Shared memory (S).**

- **S1.** The segments form a chain. The head segment is not past the tail segment.
- **S2.** Every segment before the head segment is used up. Every one before the tail segment is full or used up.
- **S3.** If a segment is in use, the one before it is over. No dequeue has taken a cell of a segment not in use.
- **S4.** Every cell is in one of the phases above. A ready cell has its item, unless a dequeue is emptying it. A dequeue that has taken
  a cell is still at work until the cell is Taken or Closed.

**Each thread (L).** What it may rely on at its next step:

- An enqueue at a segment: every earlier segment is over. If a later one was in use when it began, this one is full by now.
- An enqueue filling a cell: the cell is Filling, and it holds what the enqueue has written.
- An enqueue with a segment of its own: nobody else can find it.
- A dequeue or peek at a segment: every earlier one is used up.
- A dequeue that has taken a cell: the cell is its own. If no enqueue had it at that instant, the queue was empty then.
- A dequeue closing cells: each is Closed.
- A peek at a position: that was the head. Its item was the first, or the queue was empty.
- A peek or snapshot of items that hold references, from its read of the head on: the segment is marked preserved.

**Each pair of threads (D).** No two enqueues fill one cell or have one new segment. No two dequeues have one cell, or close one cell. No
dequeue is clearing a cell that a peek or snapshot may still read.

**Why every step keeps it.** Only these steps change shared memory:

| Step | Why S holds after it | Why other threads' facts hold |
| --- | --- | --- |
| Take a cell to enqueue | The cell was Free or Waited for: the tail hadn't passed it. If it is the first in its segment, L says the one before is over | The tail only grows |
| Write the item; mark the cell ready | The cell is Filling, and by D this enqueue's | Its dequeue relies only on finding the item once the cell is ready |
| Link a segment | It is empty, or holds one item and this one is full | Nobody relies on there being no next segment |
| Move the tail segment on | L: the old one is full or used up | Facts say "at least" |
| Move the head segment on | L: the old one is used up, and the tail segment is past it | The same |
| Take a cell to dequeue | It is the first not taken, in a segment in use | The head only grows. A peek there relies on what was so when it read the head |
| Clear, and mark the cell taken | The cell is Emptying, and by D this dequeue's | A peek that may read it has marked the segment before the head passed the cell, so the dequeue doesn't clear |
| Close cells | The tail was still where the dequeue read it, so no enqueue has them; the head is past them all | An enqueue relies only on cells it has |
| Skip a cell | It is Closed, and by D this dequeue's | The dequeue that took it was told "empty" is right by its own L |

**Why it covers any number of threads:** as for the other queue, a step can break only S, its own thread's L, one other thread's L, or its own D with one
other.

**Why it covers any number of segments and cells.** A step looks at one segment, the one after it, and the two segment references. What S says of
a segment is about itself and the one before. The checks run for the small sizes below. That segments double in size isn't used.

## What calls wait for

**An enqueue never waits,** and goes round only when a segment has filled.

**A dequeue or peek waits** only at a cell that the tail has passed and that is still empty. By S4 it is Filling, or Closed: an
enqueue or a dequeue is a few steps from marking it. Nobody waits for an item that hasn't got an enqueue.

**`Count`, `ToArray` and enumeration never wait,** but they follow the chain. While others keep adding segments faster than the call reads them, it goes on.

## The weaker answers

Exactly what each promises:

- **`ToArray`, `CopyTo`, enumeration.** Every item whose enqueue had finished when the call began and which nobody has dequeued by its end is there.
  Every item there was in the queue at some instant during the call. None is there twice, and they are in the queue's order.
- **`Clear`** is `TryDequeue` until it answers "empty".

### `Count`

- At least the number of items that were there throughout. At most the number that were there at some instant during the call.
- **0 only if the queue was empty at some instant** during the call.

**How it reads a segment:** the head, the tail, and the head again.

- **There are cells from the second head to the tail.** It counts them. Each was in the queue when the tail was read: an enqueue had taken it, and no
  dequeue had by then. It isn't a closed one, because the head passes a cell before it is closed.
- **There are none, and the head hasn't moved.** The segment had no item when the tail was read, so 0 is right.
- **There are none, and the head has moved.** An item may have come and gone unseen, so it reads the tail and the head again.
- **The head is at the end.** The segment is used up. Any items are in later ones.

So it never waits, but it can go round while dequeues keep emptying the segment. Each time round, a dequeue has taken a cell.

**One read of each isn't enough,** whichever comes first:

| Order | What goes wrong | |
| --- | --- | --- |
| Head, then tail | Two dequeues see the last item. One takes it, and `Count` reads the head. The other takes the next cell and closes it, which moves the tail. `Count` reads the tail, and answers 1. The queue was empty throughout | The code until 2026-12-24 |
| Tail, then head | There is one item. `Count` reads the tail. Another item comes, and the first goes. `Count` reads the head, and answers 0. The queue was never empty | The obvious fix, which is no better |

The model finds both, and `LockFreeQueueCountTests` checks both on the real queue. The third read takes `Count` from 1.9 to 2.0 ns when nothing else is running, and from about 0.2 to
0.4 µs while 8 threads add and remove items on a nearly empty queue.

## What was checked

On 2026-12-24, with the two faults on this page fixed, all passing. `QueuePrograms` describes each operation as a list of steps, one for each shared access.

**Every reachable state** (`QueueReachabilityTests`). The answers are checked in two ways:

- against the instants in the table above;
- **against linearizability itself.** The check keeps every order of the calls so far that explains all the answers. If none is left, it
  fails. This uses nothing from the argument on this page, which matters here because the handed-over case has no fixed step.

With threads that never stop starting any of their operations:

| Threads | Segments in use | Cells in each | States | |
| --- | ---: | ---: | ---: | --- |
| 2 enqueue and dequeue; 1 `IsEmpty` | 2 | 2 | 363,619 | |
| The same | 3 | 2 | 3,369,646 | run once |
| The same | 2 | 3 | 2,674,368 | run once |
| 3 enqueue and dequeue | 2 | 1 | 110,386 | |
| 2 enqueue and dequeue; 1 peeks | 2 | 1 | 146,137 | |
| The same | 2 | 2 | 1,618,244 | run once |
| 2 enqueue and dequeue; 1 takes snapshots | 2 | 1 | 122,516 | |
| The same | 2 | 2 | 875,890 | run once |
| 2 enqueue and dequeue; 1 counts | 2 | 2 | 8,271,037 | run once |

With each thread making a few calls in order (`U` enqueue, `O` dequeue, `E` `IsEmpty`), in segments of three cells. Here enqueues are handed over
late, as in the example above:

| Threads | States | Steps that hand over late | |
| --- | ---: | ---: | --- |
| `UUOOU`, `O`, `O`, `U` | 187,597 | 354 | |
| `UUOOUO`, `O`, `O`, `U` | 277,514 | 438 | |
| `UUOOU`, `O`, `O`, `U`, `E` | 5,455,964 | 11,784 | run once |

Two scripts with a snapshot or a count, `UUOO`, `UOO` and `S` (78,501 states) or `N` (44,604), pass too.

**Waiting** is checked on the same states. Whenever a call waits, another is at work on its cell. With the steps that wait, begin or take effect left out, no
path comes back to where it was.

**The invariant is inductive** (`QueueInductionTests`). From every state that satisfies it, reachable or not, every step of a thread is taken beside every
other thread the invariant allows. This is the check that covers any number of threads.

| Segments | Cells in each | Items hold references | Shared states | Steps | Pairs of threads | |
| ---: | ---: | --- | ---: | ---: | ---: | --- |
| 2 | 1 | yes | 2,048 | 287,219 | 39,364,187 | |
| 3 | 1 | no | 7,640 | 1,865,659 | 443,473,669 | |
| 2 | 2 | no | 32,195 | 6,606,213 | 1,339,017,180 | |
| 3 | 1 | yes | 99,448 | 24,761,971 | 5,961,235,675 | run once |
| 2 | 2 | yes | 259,918 | 51,991,488 | 10,248,094,516 | run once |

**The checks find bugs.** The two wrong ways to count above are caught, and so are seven other planted bugs:

- marking a cell ready before writing the item;
- answering "empty" without closing the cell, so that a later enqueue's item is lost;
- closing without checking that the tail hasn't moved;
- skipping only its own cell of those it closed, so that other dequeues wait for ever;
- answering "empty" at the end of a segment without looking for the next;
- losing the race to link a segment, and returning without adding the item;
- peeking without marking the segment preserved.

## Memory ordering

| Fact | Rule |
| --- | --- |
| A thread that sees a cell ready sees its item | The item is written before the state's `Volatile.Write`, and read after its `Volatile.Read` |
| A thread that finds a segment sees what was put in it first | It is linked by an interlocked operation, and found by `Volatile.Read` |
| Each cell goes to one enqueue and one dequeue | Fetch-and-add acts on the newest value |
| "Empty" | The head is read before the tail, by `Volatile.Read`, and both only grow |
| A dequeue doesn't clear an item a peek will read | [`Preserve`](#preserve) |

`QueueWeakMemoryTests` runs a few calls on a memory that reorders whatever `Volatile` and `Interlocked` don't forbid
([how it works](bounded-queue-one-to-one.md#memory-ordering-checked)). It checks that each item is whole, and that some order of the calls,
keeping each thread's own, explains every answer. In some cases a thread signals another when it is done, to check that the other then sees its items.

| Calls (`K` peek, `S` snapshot, `!` signal, `?` wait for it) | Cells in a segment | States | |
| --- | ---: | ---: | --- |
| `UU`, `O`, `K` | 1 | 89,718 | |
| `U`, `U`, `OO` | 1 | 27,960 | |
| `UO`, `UO` | 1 | 7,408 | |
| `U`, `O`, `S` | 1 | 2,694 | |
| `U`, `U!`, `?O` | 2 | 206 | |
| `UU`, `OO`, `K` | 1 | 3,103,337 | run once |
| `UO`, `UO`, `E` | 1 | 245,778 | run once |
| `UUU`, `OO` | 1 | 43,480 | run once |

Three smaller cases are in the tests, and three more were run once.

### `Preserve`

A peek marks its segment preserved, so that dequeues from then on leave their items in place. Then it reads the head. The mark must be visible to every dequeue that takes a
cell after that.

- **The peek that sets the mark** has a full fence between the two. That is enough by .NET's rules.
- **A peek that finds the mark set** goes on without a fence. It may have seen the mark before the dequeue can. Then the dequeue clears the
  item, and the peek returns `null`.

The checker finds this with two peeks and one dequeue, because .NET's
[memory model](https://github.com/dotnet/runtime/blob/main/docs/design/specs/Memory-model.md) doesn't say that all processors see a write at
once. On x64 and ARM64 they do: what one processor has seen from another, all can see. So it can't happen on either.

**A fence every time would settle it by .NET's own rules.** The checker passes with one. It takes `TryPeek` on items that hold references from 0.9 ns to 5.6 ns (one
thread, x64). Other items aren't affected. The code hasn't been changed.

**The other assumption** is the one all these types share: what one thread learned from another, it passes on to a third.

## An interrupted dequeue

The argument above assumes that a call that has taken a cell goes on to its last step. Until 2026-12-24 `Thread.Interrupt` could break that, and
**an item was lost:**

1. An enqueue takes a cell and is held up before it writes its item.
2. A dequeue takes the same cell and waits for the item. The wait was `Backoff.Snooze`, which calls `SpinWait.SpinOnce`, which sometimes calls
   `Thread.Sleep(0)`.
3. Another thread interrupts the dequeue's. `Sleep` throws `ThreadInterruptedException`, and it leaves `TryDequeue`.
4. The enqueue writes its item and returns. No dequeue will ever look at that cell again.

**Now that wait doesn't notice interrupts.** It is `Backoff.SnoozeThroughInterrupts`, which spins and calls `Thread.Yield`. The dequeue returns its item, and the
interrupt stays pending for the thread's next blocking call. `LockFreeQueueInterruptTests` checks both.

`TryPeek` and `IsEmpty` take nothing, so an interrupt can still end their wait with an exception. The other lock-free types never had the fault: the
[bounded queue](bounded-queue.md#the-other-obligations) waits only before it claims anything, and the stack and the hash table never call `Snooze`.

## The other obligations

- **Failure.** Only allocating a segment can fail, and [no wait can throw](#an-interrupted-dequeue) once a call has taken a cell. An enqueue that finds the tail segment full makes one before it adds anything, so if that throws, the item isn't in. The
  enqueue at the middle of a segment has added its item already, so it goes without, and a later one makes the segment.
- **Memory.** Nothing refers back, so a segment can be collected once the head and tail segments and every call have moved past it. A call that is held up keeps its
  segment and all later ones.
- **Limits.** Positions are assumed not to overflow, which takes 2^63 operations on one segment.

## Keeping the model true to the code

| Code | Program in `QueuePrograms` |
| --- | --- |
| `Enqueue`, `EnqueueSlow`, `Segment.TryEnqueue`, `TryLinkNext` | `Enqueue` |
| `TryDequeue`, `Segment.TryDequeue` | `Dequeue` |
| `TryPeek`, `Segment.TryPeek`, `FindHead`, `Preserve` | `Peek` |
| `IsEmpty`, `FindHead` | `IsEmpty` |
| `ToArray`, `ForEach`, `Preserve` | `Snapshot` |
| `Count`, `Length` | `Count` |

**What the model does differently:**

- All segments are the same size.
- `TryLinkNext` may find no memory, whenever it likes.
- An enqueue that loses the race to link empties its segment, where the code keeps it for the next attempt. Nobody else can see it.
- In the reachability check, a step that can't affect other threads, or be affected by them, is taken together with the one before.
- A head or tail past the end of its segment counts as at the end. Nothing tells them apart.

**A change to any shared access needs the same change to its program first.** Nothing enforces that yet.

## Things the model shows about the code

- **The dequeue needn't move the tail segment.** Its comment says this keeps the head from passing the tail. The model without that step is right too. Then an enqueue moves to the next segment only when this
  one is full, so nothing is handed over late, and every operation takes effect at a fixed step. An enqueue that finds the tail segment behind the head segment follows the links, as it
  does already. The price is that the old segment stays in memory until the next enqueue. This would make the proof simpler; it isn't needed for the queue to be right.

## Still open

1. **Memory ordering is checked only for a few calls.** The order of calls on different threads is checked there only where they signal.
2. **The model without the tail move** was checked for the reachable states above, not by induction or on a weak memory.
3. **The link from code to model is by reading.**
4. **`Count` isn't run on the weak memory.** Its reads are the ones that `IsEmpty` makes, in the same order.
5. **ARM64** hasn't been run.
