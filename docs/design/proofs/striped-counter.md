# Why the striped counter is right

Covers `StripedCounter`, which counts the keys of `LockFreeHashSet<T>` and `LockFreeDictionary<TKey, TValue>`, and the claimed slots of
each of their tables. The approach and the words are those of [the bounded queue's page](bounded-queue.md): an abstract counter, an invariant
that every step keeps, and a memory-ordering rule behind each fact one thread learns from another.

**In short:**

- **The counter is right.** Every add counts once, and `IsEmpty` is never true while a key is there throughout. No code needed to change.
- **The documented limit on `Count`'s error was wrong,** and is corrected: [it can be off by more than the number of writes](#how-far-off-count-can-be).
- **One comment gave a wrong reason** for a step [that no answer depends on](#things-the-model-shows-about-the-code). It is corrected too.

## The abstract counter

**The value is everything added less everything subtracted.** Both only grow. They are kept in a base and, once two adds have
collided, in an array of cells as well. A total is the base's plus those of the cells in the installed array.

| Operation | Takes effect at |
| --- | --- |
| `Add` | its one successful compare-and-swap, or its `Interlocked.Add` if that failed |
| `Sum`, `UpperBound` | no one step: see below |

A reading looks at the totals one after another, so what it says is a range. Take what was changed during the call:

| Reading | At least | At most |
| --- | --- | --- |
| `Sum` | the value at the start, less what was subtracted meanwhile | the value at the start, plus what was added meanwhile |
| `UpperBound` | the value at the instant between its two passes | the same as `Sum` |

So with no add under way both are exact.

## The invariant

**Shared memory (S).**

- **S1.** The array is null or an installed one. It is set once.
- **S2.** The mask is a power of two less one, and less than the number of cells. Once an array is installed, it uses two cells or more, if there are two.
- **S3.** Every total in an array that isn't installed is 0.

**Each thread (L).** What it may rely on at its next step:

- An add on the base: its own array isn't installed.
- An add on a cell: the array is the installed one, and the cell is in it.
- An add that hasn't taken effect goes on to a step where it does. One that has never adds again.
- What an add has read of a total is at most what is there now, and less if it collided on it.
- A reading: each total it has read is at least what it was at the start, and at most what it is now. In `UpperBound`, what was
  subtracted is at most what it was between the passes, and what was added at least that. If it found no array, there was none, so by S3 the cells were 0.

**Each pair of threads (D).** No two threads make the same array.

**Why every step keeps it.** Only these steps change shared memory:

| Step | Why S holds after it | Why other threads' facts hold |
| --- | --- | --- |
| Add to a total | By L, it is the base's or an installed cell's | Totals only grow |
| Set or double the mask | It is a compare-and-swap from what the thread read, below the last cell | A cell that was in the array still is |
| Install an array | Null before, and the mask is set first. By D and S3 its cells are 0, so the value doesn't change | One that found null counts the cells as 0, as they were |

**The ranges follow** by adding up over the totals. For `UpperBound`, everything subtracted was read by the instant between the passes, and everything added
after it.

**Why it covers any number of threads:** as for the queue, a step can break only S, its own thread's L, or one other thread's.

**Progress.** `Add` has no loop, so it is wait-free: a compare-and-swap that fails is followed by an `Interlocked.Add`, which can't. A reading takes a
fixed number of steps.

**Failure.** Only the array can fail to be allocated. The add then goes to the base, and a later collision tries again. The model tries that at
every allocation.

## What the hash table makes of it

**`IsEmpty`.** A write counts a key before it goes live, and stops counting it after it has gone. So at every instant the value is at least the number of
live keys: [the hash table's model](hash-table.md#what-was-checked) checks that with a counter that is one number, which this page shows the real one
to be. If `UpperBound` is 0 or less, so was the value between the passes, and no key was live then.

**`Count` is 0** only if `IsEmpty` could be true, as it then uses `UpperBound`.

**`Count`'s limit.** It is never more than the slots of the tables in use. Every live key has one, so the limit only moves an estimate that is too
high nearer to the number of live keys.

### How far off `Count` can be

By at most the number of changes to the counter during the call, plus the number of writes under way. That is not the number of writes, as the documentation used to say.

**A write changes the counter once if it wins its key's compare-and-swap.** If it loses, it takes its count back and may try again, which is two more changes
each time. When several threads assign to one key while others add and remove it, each remove and add makes all of them lose, and count again.

This was run on the real dictionary, with hooks to hold the threads in step. It had 100 keys throughout, and one more that came and went. One thread added and removed that key 10
times while four others assigned to it, all between two of the reader's steps:

| Counted in | Writes | `Count` |
| --- | ---: | ---: |
| cells the reader hadn't come to, and taken back in one it had | 24 | 151 |
| the other way round | 24 | 50 |

It takes a reader that is held up halfway, and threads that change processor between counting and taking back. `IsEmpty` isn't affected, nor is a `Count` of 0.

## What was checked

On 2026-12-24, on `8103360`, in Release, all passing. `CounterPrograms` describes each operation as a list of steps, one for each shared access. An add may use any cell in use,
since a thread can change processor at any moment.

**The invariant is inductive** (`CounterInductionTests`). From every state that satisfies it, reachable or not, every step of a thread is taken beside every
other thread the invariant allows. The totals before a step go up to a limit. The code only adds to them and compares them with what they were, so
larger ones behave the same.

| Cells | Totals up to | Readings too | Shared states | Steps | Pairs |
| ---: | ---: | --- | ---: | ---: | ---: |
| 1 | 1 | yes | 52 | 13,245 | 56,617 |
| 1 | 2 | yes | 252 | 553,825 | 2,391,115 |
| 2 | 1 | yes | 200 | 248,930 | 1,569,702 |
| 2 | 2 | no | 2,205 | 263,376 | 1,541,342 |
| 4 | 1 | no | 6,156 | 804,146 | 7,999,136 |

**Every reachable state** (`CounterReachabilityTests`), for threads that make a few calls: `A` add, `S` subtract, `T` for `Sum`, `U` for `UpperBound`. Each add
has a power of two of its own as its amount, so the totals say which adds they hold.

| Threads | Cells | States | |
| --- | ---: | ---: | --- |
| `AS`, `AS`, `U` | 1 | 31,644 | |
| `AS`, `AS`, `T` | 1 | 21,122 | |
| `AS`, `AS`, `U` | 2 | 105,312 | |
| `AS`, `AS`, `T` | 2 | 76,624 | |
| `AS`, `SA`, `TU` | 2 | 121,531 | |
| `A`, `A`, `S`, `U` | 2 | 180,537 | |
| `AA`, `AA`, `T` | 2 | 72,072 | |
| `A`, `A`, `A`, `A` | 2 | 242,941 | |
| `AS`, `A`, `U` | 4 | 25,314 | |
| `A`, `A`, `A` | 4 | 5,003 | |
| `AS`, `AS`, `AS` | 2 | 664,332 | run once |
| `AS`, `AS`, `A`, `T` | 2 | 7,584,789 | run once |
| `AS`, `AS`, `A`, `U` | 2 | 10,155,724 | run once |
| `AA`, `AA`, `U` | 4 | 199,100 | run once |
| `AA`, `AS`, `A` | 4 | 282,501 | run once |

**The checks find bugs.** Each of these fails both:

- a thread that loses the race to install its array, and uses it all the same;
- an add that loses its compare-and-swap, and doesn't add again;
- an add that wins, but finds the other total changed, and does add again;
- doubling the cells in use past the end of the array;
- an `UpperBound` that reads what was added first.

## Memory ordering

| Fact | Rule |
| --- | --- |
| Every add counts once | Interlocked operations act on the newest value |
| A thread that finds an array finds its cells 0 or more | It is installed by a compare-and-swap, a full fence, after it is made. The reader uses `Volatile.Read` |
| An `UpperBound` that sees a key counted down sees it counted | The remove found the key live, and so knew of the count. The reader reads what was subtracted first, by `Volatile.Read` |
| An `UpperBound` sees every key counted before the call | The same, from the thread that found the key |

`CounterWeakMemoryTests` runs whole calls, with the cells being made, on a memory that reorders whatever `Volatile` and `Interlocked` don't forbid
([how it works](bounded-queue-one-to-one.md#memory-ordering-checked)). `A` adds the key, `R` removes it, `B` and `C` add others, and `E` is `IsEmpty`, with one more key there
throughout. `e` is `IsEmpty` with none, in a thread that has added or found `A`'s key.

| Threads | Cells | States | |
| --- | ---: | ---: | --- |
| `A`, `R`, `E` | 2 | 153 | |
| `A`, `B`, `e` | 2 | 1,341 | |
| `Ae`, `B` | 2 | 1,077 | |
| `AR`, `B`, `E` | 1 | 22,868 | |
| `AR`, `B`, `E` | 2 | 60,885 | |
| `AR`, `B`, `E` | 4 | 108,135 | |
| `A`, `B`, `R`, `E` | 2 | 74,609 | |
| `AR`, `BC`, `E` | 2 | 678,816 | |
| `AR`, `BC`, `E` | 4 | 1,720,904 | run once |
| `A`, `B`, `C`, `R`, `E` | 2 | 26,556,720 | run once |

It finds an `UpperBound` that reads what was added first.

**What it assumes** is what [the hash table does](hash-table.md#memory-ordering): what one thread learned from another, it passes on to a third.

## Keeping the model true to the code

| Code | Program in `CounterPrograms` |
| --- | --- |
| `Add`, `TryAdd`, `AddAnyway`, `TryCreateCells` | `Add` |
| `Sum` | `Sum` |
| `UpperBound` | `UpperBound` |

`CellsInUse` is only for tests, and isn't modelled. **A change to any shared access needs the same change to its program first.** Nothing enforces that yet.

## Things the model shows about the code

- **`UpperBound` needn't look for the cells twice.** Its comment said it had to, for an add whose removal the first pass saw. That can't happen: such an add used the
  cells, so its removal did too, and the first look found them. With one look the answer is right for the instant of that look. With two, it is for
  the instant between the passes, which is simpler to argue. The second look costs one read.
- **The mask needn't be set before the array is installed.** An add in between would use the first cell only.

## Still open

1. **Readings with four cells, or two and totals up to 2,** aren't in the induction. They are checked for the reachable states above, and the argument is
   the same for each total.
2. **Memory ordering is checked only for a few calls.** `Sum` isn't checked there.
3. **Totals are assumed not to overflow,** which takes 2^63 adds.
4. **The link from code to model is by reading.**
5. **ARM64** hasn't been run.
