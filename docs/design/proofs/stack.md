# Why `LockFreeStack<T>` is right

The approach and the words are those of [the bounded queue's page](bounded-queue.md): an abstract stack, an invariant that every
step keeps, and a memory-ordering rule behind each fact one thread learns from another.

**In short:** the stack is right. Nothing in its code needed to change.

## The abstract stack

**A node stands for a list, for good.** Node `n` stands for its item followed by the list `n.Next` stands for, and null stands for
the empty list. Once a node has been on the stack, neither field ever changes. **The stack is the list that `_head` stands for.**

So the same reference always means the same list. That one fact carries most of the proof:

- **A compare-and-swap on the top is safe even if the top has moved and come back.** If the top is `h` again, the stack is again
  the list `h` stood for when the thread read it, so the link the thread worked out from `h` is still right.
- **A snapshot is one read of the top.** `ToArray`, `Count`, `CopyTo` and enumeration walk a list that can't change.
- **A range pop can count its items before it claims them.**

It holds because a node goes on the stack at most once, and because the garbage collector doesn't use a node's memory again while any
thread refers to it. Without a collector, this code would be wrong: see [what was checked](#what-was-checked).

Each operation takes effect at one step of its own:

| Operation | Takes effect at | Because at that step |
| --- | --- | --- |
| `Push`, `PushRange` | the compare-and-swap that puts the node on top | the node is linked to the list that is the stack |
| `Push`, taken from the array | the pop's compare-and-swap on the slot, just before the pop | the push hasn't returned, and its node was never on the stack |
| `TryPop`, `TryPopRange`, items | its compare-and-swap on the top | the nodes from `h` are the top of the stack, and the new top is the rest |
| `TryPop`, from the array | its compare-and-swap on the slot, just after the push | the pair leaves the stack as it was |
| `TryPop`, `TryPopRange`, `TryPeek`, empty; `IsEmpty` | its read of the top | the top is null |
| `TryPeek`, `ToArray`, `Count`, `CopyTo`, enumeration | its read of the top | that list is the stack |
| `Clear` | its exchange of the top | |

## The life of a node

| Phase | Where it is | Who may write it |
| --- | --- | --- |
| Private | nowhere another thread can find it | its push |
| Offered | in one slot of the elimination array | nobody |
| On the stack | in the list from the top | nobody |
| Gone | popped, or taken from its slot; other threads may still hold it | nobody |

A push moves its node from *Private* to *Offered* and back any number of times, and then once to *On the stack*; or a pop moves it from
*Offered* to *Gone*. Each of these is one compare-and-swap on one location, so only one thread can win it.

## The invariant

**Shared memory (S).**

- **S1.** The nodes from the top are the abstract stack. Each has been pushed once, has its item, and is linked to the node
  that was the top when it was pushed.
- **S2.** Each slot is empty or holds a node that has its item and hasn't been pushed. No node is in two slots.

**Each thread (L).** What it may rely on at its next step:

- A push that isn't in the array: its node is Private.
- A push that has offered its node: the node is still in that slot; or it has taken effect and is in no slot, for good.
- A node read from the top stands for a list for good. So a link read from it is still right.
- A node read from a slot has its item.

**Each pair of threads (D).** No node belongs to two pushes.

**Why every step keeps it.** Only these steps change shared memory:

| Step | Why S holds after it | Why other threads' facts hold |
| --- | --- | --- |
| Write a node's item or link | The node is Private, so it isn't in S | By D it isn't another push's, and no other thread relies on a Private node's link |
| Compare-and-swap a node onto the top | L says it is linked to `h`, and `h` is the top | Nobody relies on which node is on top |
| Compare-and-swap the top to the rest | The rest is the list below `h`, for good | The same. The popped nodes don't change |
| Exchange the top for null | The empty list | The same |
| Offer: a slot from null to the node | The node has its item and is Private | Nobody relies on a slot being empty |
| Take: a slot from the node to null | The slot is empty | The node's push relies on "still there, or taken": now it is taken |
| Withdraw: the same, by the push | The slot is empty | A pop that read the node relies only on its item. Its own compare-and-swap fails, unless the node has been offered there again, and then it may take it |

**Why it covers any number of threads:** as for the queue, a step can break only S, its own thread's L, one other thread's L, or its
own D with one other.

**Why it covers any depth.** A step looks at the top, a slot or one node, and S1 for a node follows from S1 for the one below it. The
checks run for the small depths below.

## Progress

**Lock-free.** Every time round its loop, a call tries a compare-and-swap on the top. That fails only if the top has changed since
the call read it, and the top changes only when an operation takes effect. The time in the array is bounded: a push looks at most
128 times and then withdraws, and a pop looks in at most four slots.

**Wait-free:** `TryPeek`, `IsEmpty` and `Clear` are one step on the top. A snapshot takes one more for each item.

## What was checked

On 2026-12-23, on `5c470ba`, all passing. `StackPrograms` describes each operation as a list of steps, one for each shared access, with
what the thread relies on before each. Three checks run it.

**The invariant is inductive** (`StackInductionTests`). From every state that satisfies it, reachable or not, every step of a thread is taken
beside every other thread the invariant allows. This is the check that covers any number of threads.

| Nodes | Slots | Range | Shared states | Steps | Pairs of threads | |
| ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 3 | 1 | 2 | 1,982 | 67,918 | 416,685 | |
| 3 | 2 | 2 | 3,440 | 138,284 | 854,577 | |
| 4 | 1 | 2 | 67,285 | 2,949,817 | 27,440,400 | |
| 4 | 2 | 3 | 136,581 | 6,973,523 | 63,002,983 | run once |

**Every reachable state** (`StackReachabilityTests`), with threads that never stop starting any operation they like, and one
that only reads. States that differ only in which node is which count as one.

| Threads that write | Deepest | Slots | Range | States | |
| ---: | ---: | ---: | ---: | ---: | --- |
| 2 | 3 | 1 | 2 | 290,535 | |
| 2 | 3 | 2 | 2 | 405,819 | |
| 2 | 4 | 1 | 3 | 1,248,357 | |
| 3 | 2 | 1 | 2 | 1,709,427 | run once |

**Lock-freedom** is checked on the same states: with the steps where an operation takes effect or begins left out, no path comes back to
where it was. All threads together take at most 28 steps
in a row in which no operation takes effect or begins.

**The checks find bugs.** Six planted bugs are caught:

- publishing a node before linking it;
- retrying a range with its old link;
- withdrawing an offer without checking that it is still there;
- taking an offer without checking the same;
- returning as soon as a node is offered;
- waiting for a partner without limit, which gives right answers but isn't lock-free.

A seventh case gives a popped node to a new push while another thread still holds it, as could happen without a garbage collector.
A pop then puts back a node that has gone. This is the ABA problem.

## Memory ordering

| Fact | Rule |
| --- | --- |
| A thread that reads a node from the top or a slot sees its item and link | The push writes them before its compare-and-swap, a full fence. The reader uses `Volatile.Read` |
| The same, for the nodes below it | Each push read the top with `Volatile.Read` before it linked to it, so what it saw passes on with its own node |
| A push that sees its slot changed knows that its node was taken | Only its push puts a node in a slot, and writes to one location are seen in one order |
| Every change to the top and the slots is by an interlocked operation | So each acts on the newest value |

`StackWeakMemoryTests` runs a few calls on a memory that reorders whatever `Volatile` and `Interlocked` don't forbid
([how it works](bounded-queue-one-to-one.md#memory-ordering-checked)):

| Threads | States | |
| --- | ---: | --- |
| 3 threads push one item each; a snapshot | 1,717,546 | |
| 2 threads push; 2 pops | 33,692 | |
| 2 pushes; 2 pops; a peek | 11,684 | |
| 2 threads each push and pop | 14,364 | |
| 2 threads push; 2 threads pop | 390,162 | run once |
| 3 pushes; 2 pops; a snapshot | 188,212 | run once |

Four smaller cases cover ranges and `Clear`. With plain reads of the top and the slots, the checker finds an item read before it was written.

**What it assumes.** The second row of the first table takes what one thread learned through a second thread to a third. .NET's
[memory model](https://github.com/dotnet/runtime/blob/main/docs/design/specs/Memory-model.md) comes close for a linked list. It says
that storing a reference is a release for the object's fields, and that reading through a reference isn't moved before reading
the reference. But it doesn't mention a third thread. The bounded queue rests on the same assumption, and x64 meets it.

## The other obligations

- **Failure.** Only allocation can fail: a push's nodes, and the elimination array the first time it is needed. Both come before
  the call has changed anything. Nothing throws while a node is on offer, or between a claim and copying the items.
- **The elimination array is made once.** Threads that race to make it all use the one whose compare-and-swap won.
- **Memory.** A thread that holds a node keeps it and every node below it, popped or not. Enumerators do so for as long as they are kept, as
  their remarks say.

## Keeping the model true to the code

| Code | Program in `StackPrograms` |
| --- | --- |
| `Push`, `PushContended`, `Exchanger.Offer` | `Push` |
| `PushRange` | `PushRange` |
| `TryPop`, `TryPopContended`, `Exchanger.TryTake` | `Pop` |
| `TryPopRange` | `PopRange` |
| `Clear` | `Clear` |
| `TryPeek`, `IsEmpty` | `Peek` |
| `ToArray`, `Count`, `CopyTo`, the enumerator | `Snapshot` |

**What the model leaves out.** Which slot a call picks, how wide the array is, how long a push waits, and whether a call goes to the
array first are hints. The programs try every choice, so no value of a hint can give a wrong answer. A push that looks at its slot
many times is one look at the last of those moments, and a pop that looks in four slots is one look in the slot that matters.

**A change to any shared access needs the same change to its program first.** Nothing enforces that yet.

## Still open

1. **Memory ordering is checked only for a few calls,** with one slot. "Empty" and "a snapshot is the stack at one instant" aren't checked
   there, only that a snapshot is a list that was on the stack.
2. **The link from code to model is by reading.**
3. **ARM64** hasn't been run.
