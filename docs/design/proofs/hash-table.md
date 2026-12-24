# Why the lock-free hash table is right

Covers `LockFreeHashTable`, the engine of `LockFreeHashSet<T>` and `LockFreeDictionary<TKey, TValue>`. The approach and the words are
those of [the bounded queue's page](bounded-queue.md): an abstract model, an invariant that every step keeps, and a
memory-ordering rule behind each fact one thread learns from another.

**In short:**

- **No wrong answer was found,** and the invariant below holds at every size checked.
- **One fault was found and fixed:** [a thread that stopped at the wrong moment](#the-fault) kept old tables in use, so memory grew
  and every operation slowed down until it ran again.
- **One smaller thing was fixed too:** [removing a key that isn't there](#a-remove-that-allocated) could allocate a table.
- **A simpler migration was modelled too.** [The comparison](#the-simpler-design) favours keeping the present one.

## The abstract map

**The map is what the entries say.** A key is present if it has an entry that is live. An entry is shared by every table it has been
copied into, so its one state is the key's state, whichever table a thread found it in.

Each operation takes effect at one step of its own:

| Operation | Takes effect at | Because at that step |
| --- | --- | --- |
| Add, to a new entry | the compare-and-swap that puts it in a null slot | the key had no live entry |
| Add, update, remove, on an entry | the compare-and-swap on its state | that state was the key's |
| A lookup that finds the key; a write that changes nothing | the read, or failed compare-and-swap, of the state it decided on | that state was the key's |
| Any of them, "absent" | the read of a null slot | nobody can have put the key further on |
| The same, at the reprobe limit | the read that finds no next table | every slot the key could have is another key's |
| `Clear`, for each key | the copy's compare-and-swap that marks its entry `Moved` | the key goes from the map |

**Weaker answers, stated exactly:**

- **`Clear`** isn't one step. Each key is absent at some instant during the call, but not all at the same instant.
- **`Count`** is exact when no write is under way. Otherwise it is off by at most the number of changes to the counter during the call,
  plus the number of writes under way. [The counter's page](striped-counter.md) shows why, and why that can be more than the number of writes.
- **`IsEmpty`, true,** means there was an instant during the call when no key was there. False can also mean that a write is under way.
- **Enumeration** returns each key at most once, and every key that was there for the whole walk. A key added or removed meanwhile may or
  may not be returned.

## Tables, slots and entries

Tables form a chain. A table's number in it is its **generation**, and `Next` leads from each to the one after. The root is the
oldest that isn't known to be fully copied.

| Slot | Changes to |
| --- | --- |
| Null | an entry or `Sealed`, once |
| An entry, or `Sealed` | nothing, ever |

| Entry state | Means | Changes to |
| --- | --- | --- |
| Live, generation `g` | present, and in table `g` or on its way there | dead or another value, by a write; live with a later generation, or `Moved`, by a copy |
| Dead, generation `g` | removed | live, by a write; `Moved`, by a copy |
| `Moved` | the key isn't in this entry any more | nothing, ever |

A key's **path** in a table is the slots its probe visits, up to the reprobe limit. A table is **shut** to a key when nobody can put
the key in it any more: its path reaches `Sealed` or the key's own entry before any null, or is full of other keys and the table has a next one.

## The invariant

**Shared memory (S).**

- **S1.** The root is a table of the chain.
- **S2.** Only a table with a next one has sealed slots. An entry is the first thing on its key's path that isn't another key's, and it is in
  the table it was made for.
- **S3.** If a key has an entry in a table, every earlier table is shut to it. Any other entry it has in those is `Moved`.
- **S4.** A key has at most one entry that isn't `Moved`. That entry is in the table its generation names, or an earlier slot
  that holds it isn't marked copied yet, so whoever copies that slot will place it. The last table holds no `Moved` entry.
- **S5.** A slot marked copied is sealed, or its entry is `Moved` or in a later table. Only marked chunks are counted. The root has
  passed only tables that are all marked.
- **S6.** If a table's next one is a `Clear`'s, every table before it is all marked.
- **S7.** The abstract map is what the entries say.

**Each thread (L).** What it may rely on at its next step:

- Looking for a key in table `t`: every earlier table is shut to the key, and an entry there that isn't `Moved` is also in `t` or a later one.
  The slots it has passed are other keys'.
- Holding an entry: it is in the slot where the thread found it.
- Copying a slot: the table has a next one.
- Placing an entry in `t`: its generation is `t`, or it is in `t` already, or `t` is shut to it without holding it, and so
  has sent it on. Unless it is already there, `t`'s next table isn't a `Clear`'s.
- Marking a slot: S5 already holds for it.
- Moving the root on from `t`: all of `t` is marked.

**Each pair of threads (D).** No two threads count the same chunk.

**Why every step keeps it.** Only these steps change shared memory:

| Step | Why S holds after it | Why other threads' facts hold |
| --- | --- | --- |
| Claim a null slot for a new entry | L: earlier tables are shut and what they hold is `Moved` or would have been met here, so the key had no other entry. The slot is the first null | A thread that relied on passed slots passed only taken ones. A table that was shut stays shut |
| Seal a null slot | The table has a next one. The slot was null, so no entry is beyond it on a path | The same |
| Swap a state, in a write | The generation stays, so S2 to S6 don't notice. S7: map and state change together | Nobody relies on what a state says, only on its generation and on `Moved` |
| Raise a generation, in a copy | The slot being copied holds the entry and isn't marked, or the entry is placed already, so S4 holds | Generations only rise |
| Mark an entry `Moved` | It is dead, or `Clear` drops it: the map changes with it | `Moved` is for good |
| Place an entry | By L its generation is `t`. The slot is the first null, so S2 | As for a claim |
| Mark, count | L, D | Marks are for good |
| Move the root | L, S5 | A thread that starts at an older table finds its way from there |
| Install a next table | It is empty. For `Clear`, the older tables are all marked: S6 | "At the limit, no next table" is relied on at the read itself, not later |

**The claims this was to prove:**

- **Null means "absent".** By L the earlier tables are shut and hold nothing the thread missed, and by S2 no entry of the key is beyond a
  null. By S3 none is in a later table, since this one isn't shut.
- **Two threads that add one key meet at one slot.** Both stop at the first null on the same path, and only one can claim it. The other
  then finds the entry or a seal there.
- **A thread never meets a key's entry in a newer table without passing it in the older one.** This is S3 with L.
- **Every copy step can be repeated, however late.** A slot is sealed only if it is null. A generation is raised only from the one the copier's
  table has. A placement looks for the entry first, and by S2 it finds it before any null or seal.
- **`Place` never moves on into a table that `Clear` is emptying.** By S6 every older slot is marked by then, so by S4 the entry
  was placed, and the placement finds it.

**Why it covers any number of threads:** as for the queue, a step can break only S, its own thread's L, one other thread's L, or its own D with one other.

**Why it covers any number of keys.** To one key, any other is only a slot that is taken. So one key is modelled, and the others may take
or seal any slot and install any table at any moment. A smaller model with two real keys gives the same result.

**Tables and slots of any number** are covered by the argument above, which looks at one path, one table and those around it.
The checks run for the small sizes below.

## The fault

**What happened.** The thread that counts the last chunk moves the root. It was the only one that did, so if it was held up just before that, nobody
else could:

1. Thread A copies the last chunk of table 0 and marks it. The scheduler stops A before it adds to `ChunksDone`, or before it moves the root.
2. Every other write starts at table 0 and calls `HelpCopy`. No chunk is unmarked, so it returned.
3. The writes went on in table 1. It filled and got table 2, but writes only help to copy the root, so nobody copied table 1.
4. Table 2 filled and got table 3, and so on until A ran again.

Every answer was right. But each operation walked the whole chain, and none of the tables could be collected.

**How bad.** For a set that never holds more than two keys, with A held up by a test hook:

| Keys that came and went | Tables in use before the fix | After |
| ---: | ---: | ---: |
| 10 | 3 | 1 |
| 100 | 15 | 1 |
| 1,000 | 127 | 1 |
| 10,000 | 1,252 | 1 |

It also happened without hooks. In Release, 16 to 64 threads adding and removing new keys on 16 processors left up to 814 tables in use, and one root
stayed for up to 91 ms. Many runs never passed 4. With the fix the longest chain in 12 runs was 3, and throughput was the same within the noise: 8.2 to
12.8 million operations a second, against 8.3 to 12.5.

**The fix.** In `HelpCopy`, a thread that finds nothing left to copy calls `Promote` itself. That is safe because the root moves by a
compare-and-swap from this very table, and every chunk is marked (S5). In the model, one running thread now always finishes the copies.

`Clear` copies without `HelpCopy`, so at first it still left the root where it was. With A held up and nothing but calls to `Clear`, each added a table: 300 calls
left 302. So `CopyAll` calls `Promote` too, and now they leave 1. In the model, a `Clear` that runs alone always leaves only its own table in use. The figures for
speed above were measured before this second part, which costs each `Clear` one compare-and-swap for each table it copies.

**Tests.** `LockFreeStalledCopierTests` holds up a copier in the engine, in Debug, where the hooks are compiled in. Both its tests failed before their part of the
fix. `IfOnlyOneThreadMovesTheRoot_AndItStops_NobodyDoes` and `IfClearLeavesTheRoot_TablesPileUp` find the fault in models of the engine as it was.

## A remove that allocated

A write that reached the reprobe limit with no next table installed one, even if it couldn't add the key. So with a very poor hash, `Remove` or
`TryUpdate` on an absent key grew the table, though `Remove`'s remarks say that it doesn't allocate: with 528 keys of one hash code in a table of 4,096
slots, about 65 KB. Without memory for that it threw. The answer was right.

Now such a write answers "absent" there, as a lookup does. It reads `Next` after the probe, as a lookup must, and only a write that adds the key makes a table.
Two tests check it, one for the set and one for the dictionary. `RemoveStopsAtTheLimit` is the planted bug of not looking for a next table.

## Progress

**Lock-free.** A call goes round again only because a compare-and-swap failed, and so another thread's succeeded. Slots change once, generations only
rise, and each table is left for a later one. So if no other call takes effect, a call soon has nothing left to retry. Every call also finishes if all
other threads stop, wherever they stopped. The fault above didn't change that, but it let the work of one call grow without limit.

**Not wait-free,** lookups included: new tables could be installed as fast as a lookup follows them.

## Failure

This part is by reading the code.

| Can fail | What is left |
| --- | --- |
| A new entry, or a dictionary's new value | Nothing has changed |
| A next table at the load trigger | The key is in, and nothing is thrown. The next write tries again |
| A next table at the reprobe limit, in a write that adds a key | It throws, and has changed nothing |
| The same, or a raised dictionary value, in a copy | The chunk isn't marked, and `CopyFailed` lets another write take it at once. The write that was helping throws before its own work |
| `Clear`'s table | It throws before it has removed anything |
| The caller's comparer or hash code | They run only while a call looks for its key. Copying never calls them |

A count made for a compare-and-swap that failed is taken back before anything that can throw.

## What was checked

On 2026-12-23, on `5c470ba` with the fixes, in Release, all passing. `HashPrograms` describes each operation as a list of steps, one for each shared access, with what
the thread relies on before each. Every slot is a chunk of its own, which allows more orders than the code's 1,024.

**The invariant is inductive** (`HashInductionTests`). From every state that satisfies it, reachable or not, every step of a thread is taken beside every
other thread the invariant allows. A test also checks that this tries every state that can be reached.

| Design | Tables | Slots | Limit | Values | Shared states | Steps | Pairs | |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Present | 2 | 2 | 2 | 1 | 2,522 | 142,198 | 420,872 | |
| Present | 2 | 3 | 2 | 1 | 31,396 | 1,904,166 | 7,844,438 | |
| Present | 3 | 1 | 1 | 2 | 13,740 | 1,743,943 | 5,846,018 | |
| Present | 2 | 3 | 3 | 1 | 36,504 | 2,312,050 | 9,327,144 | run once |
| Present | 4 | 1 | 1 | 1 | 91,258 | 11,854,401 | 40,276,450 | run once |
| Present | 3 | 2 | 1 | 1 | 247,544 | 22,601,666 | 102,220,394 | run once |
| Present | 3 | 2 | 2 | 1 | 428,418 | 43,356,580 | 190,501,654 | run once |
| Before the fix | 3 | 2 | 2 | 1 | 428,418 | 36,992,380 | 154,273,766 | run once |
| Simpler | 3 | 2 | 2 | 1 | 18,841 | 1,614,856 | 4,310,319 | |
| Simpler | 3 | 3 | 3 | 1 | 425,101 | 43,210,357 | 165,590,239 | run once |
| Simpler | 4 | 2 | 2 | 1 | 320,455 | 40,881,886 | 110,425,135 | run once |

**Every reachable state** (`HashReachabilityTests`), with threads that never stop starting operations until the last table is in use. "Reader" is a
thread that looks keys up and enumerates.

| Design | Tables | Slots | Writers | Reader | States | |
| --- | ---: | ---: | ---: | --- | ---: | --- |
| Present | 2 | 2 | 1 | yes | 231,916 | |
| Present | 3 | 1 | 1 | yes | 169,003 | |
| Present | 3 | 1 | 2 | no | 311,457 | |
| Present | 3 | 2 | 1 | no | 509,422 | |
| Present, two real keys | 3 | 2 | 1 | no | 297,480 | |
| Present, two real keys | 2 | 2 | 2 | no | 656,304 | run once |
| Present | 3 | 1 | 3 | no | 9,687,066 | run once |
| Present, limit 1 | 3 | 2 | 2 | no | 15,934,136 | run once |
| Present | 3 | 2 | 1 | yes | 24,455,545 | run once |
| Present | 3 | 2 | 2 | no | 27,088,752 | run once |
| Before the fix | 3 | 2 | 2 | no | 24,497,883 | run once |
| Simpler | 2 | 2 | 1 | yes | 206,907 | |
| Simpler | 3 | 2 | 1 | no | 76,931 | |
| Simpler | 3 | 2 | 2 | no | 7,380,950 | run once |

- **The counter** is the live keys and those a write under way has counted, so it is never too low: 253,526 states with two tables of two slots and one writer, 413,365 with
  two tables of one slot and two writers, and once 10,619,177 with two of each. Here it is one number. [The counter's page](striped-counter.md) shows that the real one, with its cells, counts the same.
- **Lock-freedom,** and that each call finishes alone, for the present design and the simpler one, with three tables of two slots and one writer.

**The checks find bugs.** Twelve planted bugs give a wrong answer:

- taking `Moved` for "absent";
- leaving null slots unsealed;
- leaving the placing to whoever raised the generation;
- marking a dead entry `Moved` whatever its generation;
- raising a generation by a write, not a compare-and-swap;
- giving up a placement at the limit;
- a `Clear` that doesn't finish the older copies;
- marking a chunk before copying it;
- a remove that answers "absent" at the limit without looking for a next table;
- reading `Next` before the probe that reaches the limit;
- enumerating a later table without looking back, or taking `Moved` for "removed".

The first nine break the induction too. So does placing an entry in a later table without raising its generation, though no wrong answer came of it with three
tables. Counting a key after it is added is caught by the counter's check.

**One step isn't needed for right answers.** A write looks for a next table before it claims a null slot. Without that, the invariant still holds, as the copy finds
the entry. It only keeps new keys out of a table that is being copied.

## Memory ordering

| Fact | Rule |
| --- | --- |
| A thread that reads an entry from a slot sees its hash, key and first state | They are written before the compare-and-swap that puts it there, a full fence. The reader uses `Volatile.Read` |
| A thread that follows `Next` sees the table's fields | The same |
| A thread that finds `Sealed` or `Moved` finds a next table | Whoever wrote it had read `Next`, and wrote with a full fence. The reader reads it with `Volatile.Read`, and `Next` after it |
| A thread at the limit that finds no next table has missed nothing | It reads `Next` after the slots. An add past this table comes after `Next` was set |
| A thread that finds a chunk marked, or the root moved, finds the entries placed | Marks, counts and the root are written by interlocked operations after the placing, and read with `Volatile.Read` |
| A value in the dictionary is whole | It is part of the state, published by the compare-and-swap |
| `IsEmpty` never misses a key | A key is counted before it goes live, and counted down after it has gone. The counter reads what was subtracted before what was added. Checked [with the counter](striped-counter.md#memory-ordering) |
| Every change to a slot, state, `Next` or the root is by an interlocked operation | So each acts on the newest value |

`HashWeakMemoryTests` runs a few calls on a memory that reorders whatever `Volatile` and `Interlocked` don't forbid
([how it works](bounded-queue-one-to-one.md#memory-ordering-checked)). A `;` separates threads:

| Calls | Tables | States |
| --- | ---: | ---: |
| add, find; grow; copy | 2 | 1,879 |
| add; grow; copy; find twice | 2 | 6,827 |
| add, find; grow; copy; copy | 2 | 69,004 |
| add, remove, find; grow; copy | 2 | 4,611 |
| add, clear, find; copy | 2 | 82 |
| add, clear, find; copy; copy | 3 | 1,897 |
| add; add; grow; copy | 2 | 54,472 |
| add, find; grow twice; copy twice | 3 | 224,796 |
| add; add another key, grow; find twice | 2 | 1,426 |

It finds plain reads.

**What it assumes.** Several rows take what one thread learned through a second thread to a third, as the queue and the stack do.
.NET's memory model doesn't say so in words, and x64 gives it.

## The simpler design

An earlier review suggested one migration at a time: a table gets a next one only once it is the root, and a write that needs room first finishes the
copy under way. The review expected most of the logic for generations to go, and the
proof to be easier. It doesn't exist in code. The model says:

- **It works,** and the chain is never longer than two tables from the root.
- **The state space is smaller:** 18,841 shared states against 428,418 at three tables of two slots, about 23 times fewer. There is no walk along the
  generations, and `Place` never moves on.
- **It still needs generations.** Without them, a copier held up since an earlier migration marks `Moved` an entry that is already in the new table, and a
  key is lost. The planted bug finds it.
- **A very poor hash needs a new mechanism.** Today, a placement that finds no room goes on to a third table. Here there isn't one, so:
  - the reprobe limit can only start a growth, and a probe may have to go through the whole table;
  - an add into a table that is still being copied into must first reserve a slot that no entry will need. If none is left, it copies
    the whole of the rest first.

  Without reserving, a placement finds no room (`HashRoomTests`). With it, every placement did, with every key modelled:

  | Table sizes | Keys | Writers | States | |
  | --- | ---: | ---: | ---: | --- |
  | 2, 2 | 3 | 1 | 45,804 | |
  | 1, 2, 2 | 3 | 1 | 604,786 | |
  | 2, 2, 2 | 3 | 1 | 1,344,431 | |
  | 3, 3 | 4 | 1 | 4,355,161 | run once |
  | 2, 2 | 3 | 2 | 7,445,855 | run once |
  | 2, 4 | 4 | 1 | 16,778,362 | run once |

- **It would need the same care with the root:** its model avoids the fault only because any thread may move it.

| | Present | Simpler |
| --- | --- | --- |
| Proved at a reasonable size | yes | yes, with fewer states |
| Tables in use | usually 1 to 3; no fixed limit | at most 2 |
| Generations in each state | yes | yes |
| Longest probe | the reprobe limit | the whole table |
| Extra cost of adding a key during a copy | none | one interlocked operation; at worst, the rest of the copy |
| Work | none | most of `Write`, `Place`, `CopyChunk`, `Clear` and the growth rules, then new tests and benchmarks |

**Recommendation: keep the present migration.** The main reason to change was that the present design might be too hard to
prove. It wasn't. The simpler one would be worth another look if a strict limit of two tables ever matters more than
the time of a single write. Its speed is unknown, since there is no engine to measure.

## Keeping the model true to the code

| Code | Program in `HashPrograms` |
| --- | --- |
| `TryFind` | `Find` |
| `Write` | `Write` |
| `CopySlot`, `MoveOn`, `Place`, the end of `CopyChunk`, `HelpCopy`, `Promote` | `Copy` |
| `Clear`, `CopyAll` | `Clear` |
| `Grow`, `MaybeGrow` | `Grow`, or other keys |
| `Cursor` | `Walk` |
| `IsEmpty` | `IsEmpty`, with a counter that is one number |
| `StripedCounter`, and `IsEmpty` with it | [`CounterPrograms`](striped-counter.md#keeping-the-model-true-to-the-code) |

**What the model leaves out.** Which chunk a write copies, when a table grows and to what size, and how long a chunk is left to its copier are hints: every choice is tried,
except that tables have one size. `Clear` waits for the copying where the code does it itself.

**A change to any shared access needs the same change to its program first.** Nothing enforces that yet.

## Still open

1. **`Count`, `IsEmpty` and enumeration** are checked for every reachable state of the small sizes, but aren't in this induction. The counter has [one of its own](striped-counter.md#what-was-checked). That `Count`
   is never more than the slots in use is by argument.
2. **The simpler design's room** is checked with real keys only for the sizes above. In the induction it is assumed that other keys leave room.
3. **Memory ordering is checked only for a few calls,** with one slot or two. "Absent" and "the right value" are checked there only where one answer is certain, and
   only one thread in each case installs tables.
4. **Generations wrap at 2³⁰.** A copier held up for exactly that many migrations would take an old generation for a new one. The model doesn't wrap.
5. **The comparer must be consistent,** as for any hash table.
6. **The link from code to model is by reading.**
7. **ARM64** hasn't been run.
