# Sharing a collection between threads

Most collections, in .NET and in this library, break if one thread changes them while another is using them. The five
here don't. Any number of threads can use them at once, and none of them ever takes a lock.

## Which one?

| You need | Use | Instead of |
| --- | --- | --- |
| A queue with a size limit | [`LockFreeBoundedQueue`](lock-free-bounded-queue.md) | `Channel.CreateBounded`, `BlockingCollection` |
| A queue with no limit | [`LockFreeQueue`](lock-free-queue.md) | `ConcurrentQueue` |
| A stack, such as a pool of buffers | [`LockFreeStack`](lock-free-stack.md) | `ConcurrentStack` |
| A set | [`LockFreeHashSet`](lock-free-hash-set.md) | `ConcurrentDictionary<T, byte>` |
| A dictionary of small values that change a lot | [`LockFreeDictionary`](lock-free-dictionary.md) | `ConcurrentDictionary` |

**Use them when several threads are busy in the same collection at once.** That's where they pull ahead. With only one
or two threads, or if most calls are lookups, .NET's own concurrent collections are usually as fast or
faster.

If only one thread uses the collection, use a plain `Queue`, `Stack`, `HashSet` or `Dictionary`. Changes usually
cost [2 to 19 times as much](benchmarks.md#what-making-it-safe-to-share-costs) in a collection made for sharing, .NET's
or ours.

## What "lock-free" means here

- **No locks.** If the system pauses a thread halfway through a call, it isn't holding a lock that everyone else needs.
- **Exact answers.** When `TryDequeue` says the queue was empty, or `Add` says the item was new, that was true at a
  moment during the call. Two threads adding the same item to a set can't both be told it was new.
- **The queues can wait briefly.** If another thread is halfway through adding or taking the very item a call needs, the
  call waits for it to finish. `ConcurrentQueue` does the same. The stack, set and dictionary never wait for another
  thread to finish.

## `Count` is a snapshot of something moving

While other threads are adding and removing, any count is out of date by the time you read it. The queues, the set and
the dictionary go further: their `Count` can be slightly off while others write, and is exact once they stop.
`LockFreeStack` counts exactly, but has to visit every item to do it.

Use `Count` for monitoring. To decide what to do next, use the answer from `TryDequeue`, `Add` and the rest:

```csharp
if (queue.Count > 0) { queue.TryDequeue(out var a); }   // another thread may have taken it in between
if (queue.TryDequeue(out var b)) { }                    // one step, always right
```

## Copying one while others change it

`ToArray()` and `foreach` are always safe. Some other ways of copying read `Count` first and the items second. If
another thread makes a change in between, they can throw or leave empty places at the end.

| Safe | Not safe while others write |
| --- | --- |
| `foreach`, `items.ToArray()` | `[.. items]`: write `[.. items.ToArray()]` |
| `dictionary.ToList()`, `dictionary.Keys`, `dictionary.Values` | `new List<...>(dictionary)`, `dictionary.OrderBy(...)`: call `ToArray()` first |

.NET's `ConcurrentDictionary` has the same problem. `LockFreeBoundedQueue` can't be looped over or copied at all.

## How sure can you be?

Bugs in this kind of code are rare and hard to reproduce, so each structure has a written argument for why it's right, a
model that checks small cases exhaustively, and stress tests that run many threads against it. The
[proofs](design/README.md#proofs) say what they cover and what they don't.

**They have only been run on x64 processors so far.** ARM64 processors, as in Apple silicon and some servers, let
threads see each other's changes in more varied orders. The code is written for that, but it hasn't been tested there.

---

[Design notes](design/lock-free-collections.md) · [All structures](../README.md#whats-included)
