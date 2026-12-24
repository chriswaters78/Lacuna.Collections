# `LockFreeQueue<T>`

A first-in, first-out queue that any number of threads can share, with no size limit. It has the same methods as .NET's
`ConcurrentQueue<T>`, but keeps its speed when many threads use it at once.

**Good for**

- work queues that several threads add to and take from
- passing items between the stages of a pipeline
- replacing a `ConcurrentQueue` that several threads are fighting over

**Choose something else when**

- one thread does most of the work: `ConcurrentQueue<T>` is up to 30% faster, and `Queue<T>` faster still
- you want to avoid allocating memory: this uses about 16 bytes for each `long` added, and `ConcurrentQueue<T>` almost
  none
- the backlog needs a limit: use [`LockFreeBoundedQueue<T>`](lock-free-bounded-queue.md)
- you have many more busy threads than processors and can't accept an occasional call of a few milliseconds

## Example

Four threads add jobs while four others run them.

```csharp
using Lacuna.Collections;

var jobs = new LockFreeQueue<int>();
int adding = 4;
long total = 0;

Thread[] adders = [.. Enumerable.Range(0, 4).Select(_ => new Thread(() =>
{
    for (int job = 1; job <= 1_000; job++)
    {
        jobs.Enqueue(job);
    }

    Interlocked.Decrement(ref adding);
}))];

Thread[] workers = [.. Enumerable.Range(0, 4).Select(_ => new Thread(() =>
{
    while (true)
    {
        bool last = Volatile.Read(ref adding) == 0;   // read this first, so no job is missed
        if (jobs.TryDequeue(out int job))
        {
            Interlocked.Add(ref total, job);          // "run" the job
        }
        else if (last)
        {
            return;
        }
        else
        {
            Thread.Yield();
        }
    }
}))];

foreach (Thread thread in adders.Concat(workers)) thread.Start();
foreach (Thread thread in adders.Concat(workers)) thread.Join();
Console.WriteLine(total);   // 2002000: every job ran exactly once
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LockFreeQueueExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LockFreeQueue
```

## Quick tour

```csharp
var queue = new LockFreeQueue<int>([1, 2]);   // 1 is at the front
queue.Enqueue(3);
queue.TryPeek(out int front);    // true, 1
queue.TryDequeue(out int item);  // true, 1
bool empty = queue.IsEmpty;      // false
int count = queue.Count;         // 2
foreach (int x in queue) { }     // 2, 3
queue.Clear();
```

## Members

n is the number of items.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<T>)` | O(1), O(n) | |
| `Enqueue(T)` | O(1) | Never waits. Allocates a new block every 1,024 items |
| `TryDequeue(out T)` | O(1) | `false` if the queue was empty |
| `TryPeek(out T)` | O(1) | `false` if the queue was empty. After a peek, up to 1,024 items already taken can stay in memory a little longer |
| `IsEmpty` | O(1) | Exact, like `TryDequeue` |
| `Count` | O(n / 1,024) | Can be slightly off while other threads are adding and taking. 0 always means it was empty |
| `ToArray()`, `CopyTo(T[], int)`, `foreach` | O(n) | Safe while others change the queue, but not a picture of one exact moment |
| `Clear()` | O(n) | Takes items out until the queue is empty, not in one step |

A call to `TryDequeue`, `TryPeek` or `IsEmpty` can wait briefly for another thread that's halfway through adding or
taking the same item. [Sharing a collection between threads](lock-free.md) explains that, and how to use `Count` and
copy the queue safely.

## Performance

Millions of operations a second, for all the threads together. Higher is better.

| Work | Threads | `LockFreeQueue` | `ConcurrentQueue` | Result |
| --- | ---: | ---: | ---: | --- |
| Add or take at random | 1 | 143 | 138 | About the same |
| Add or take at random | 8 | 41.9 | 11.5 | **3.6× faster** |
| Half the threads add, half take (items added) | 8 | 19.0 | 8.71 | **2.2× faster** |

Both slow down when threads share them. This one slows down much less.

[How these were measured](benchmarks.md) · [More results](design/lock-free-queue.md#benchmark-notes)

---

[Design notes](design/lock-free-queue.md) · [Why it's right](design/proofs/queue.md) · [Source](../src/Lacuna.Collections/LockFreeQueue.cs) · [All structures](../README.md#whats-included)
