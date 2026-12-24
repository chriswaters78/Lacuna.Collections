# `LockFreeBoundedQueue<T>`

A queue with a size limit that any number of threads can share. When it's full, `TryEnqueue` says so straight away
instead of waiting or growing. .NET's bounded queues, `Channel.CreateBounded` and `BlockingCollection`, take a lock for
every item.

**Good for**

- logging and metrics, where a request must never wait for the writer
- handing work between threads, and turning some away when the reader falls behind
- passing messages between a game loop and a background thread

**Choose something else when**

- a thread should wait for an item or for space: use `Channel.CreateBounded`. This queue never waits for either
- you don't want a limit: use [`LockFreeQueue<T>`](lock-free-queue.md) or `ConcurrentQueue<T>`
- only one thread uses it: `Queue<T>` is 4 to 8 times faster
- you need to loop over the contents: it can't

## Example

Four request threads hand log messages to one writer. If the writer falls behind, a message is counted as dropped, and
the request carries on.

```csharp
using Lacuna.Collections;

var queue = new LockFreeBoundedQueue<string>(capacity: 256);
int written = 0, dropped = 0;
bool finished = false;

var writer = new Thread(() =>
{
    var batch = new string[64];
    while (true)
    {
        bool last = Volatile.Read(ref finished);    // read this first, so nothing is missed
        int count = queue.TryDequeueRange(batch);   // up to 64 at once
        written += count;                           // a real logger would write them to disk here
        if (count == 0)
        {
            if (last) return;
            Thread.Sleep(1);
        }
    }
});
writer.Start();

Parallel.For(0, 4, thread =>
{
    for (int i = 0; i < 1_000; i++)
    {
        if (!queue.TryEnqueue($"request {i} on thread {thread}"))
        {
            Interlocked.Increment(ref dropped);     // full: don't make the request wait
        }
    }
});

Volatile.Write(ref finished, true);
writer.Join();
Console.WriteLine(written + dropped);   // 4000: every message was written or counted
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LockFreeBoundedQueueExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LockFreeBoundedQueue
```

## Quick tour

```csharp
var queue = new LockFreeBoundedQueue<int>(capacity: 3);   // exactly 3
queue.TryEnqueue(1);                       // true
queue.TryEnqueue(2);                       // true
queue.TryEnqueue(3);                       // true
queue.TryEnqueue(4);                       // false: it's full
queue.TryPeek(out int front);              // true, 1
queue.TryDequeue(out int item);            // true, 1
Span<int> batch = stackalloc int[8];
int taken = queue.TryDequeueRange(batch);  // 2: items 2 and 3, taken together
```

## One producer and one consumer

If only one thread adds and only one takes, say so when you create it. It's then two to three times as fast, and neither
thread ever waits for the other.

```csharp
var frames = new LockFreeBoundedQueue<Frame>(capacity: 8, singleProducerSingleConsumer: true);
```

**This is a promise you have to keep.** If two threads add at once, or two take at once, items can be lost or come out
twice. The queue often notices and throws `InvalidOperationException`, but not always. Any thread can still call
`TryPeek`, `IsEmpty` and `Count`.

## Members

| Member | Time | Notes |
| --- | --- | --- |
| `new(int capacity)`, `new(int capacity, bool singleProducerSingleConsumer)` | O(capacity) | All the memory is allocated here, and none later |
| `TryEnqueue(T)` | O(1) | `false` if the queue was full |
| `TryDequeue(out T)`, `TryPeek(out T)` | O(1) | `false` if the queue was empty |
| `TryDequeueRange(Span<T>)` | O(k) for the k items taken | Takes the items at the front in one step, up to the span's length. Returns how many |
| `IsEmpty` | O(1) | Exact, like `TryDequeue` |
| `Count` | O(1) | Can be too high while other threads are adding and taking, but never too low |
| `Capacity`, `IsSingleProducerSingleConsumer` | O(1) | Fixed when the queue is created |

A call can wait briefly if another thread is halfway through adding or taking the same item.
[Sharing a collection between threads](lock-free.md) explains that, and how to use `Count` safely.

## Performance

Millions of items passed on a second, for all the threads together. Higher is better.

| Work | Threads | `LockFreeBoundedQueue` | `Channel.CreateBounded` | Result |
| --- | ---: | ---: | ---: | --- |
| Pass items from one thread to another | 2 | 114 | 11.8 | **10× faster** |
| The same, with `singleProducerSingleConsumer` | 2 | 354 | 11.8 | **30× faster** |
| Half the threads add, half take | 8 | 87.2 | 5.35 | **16× faster** |

`Channel` can do something this can't: let a thread wait for an item without using the processor. If your threads are
often idle, that matters more than speed.

[How these were measured](benchmarks.md) · [More results](design/lock-free-bounded-queue.md#benchmark-notes)

---

[Design notes](design/lock-free-bounded-queue.md) · [Why it's right](design/proofs/bounded-queue.md) · [Source](../src/Lacuna.Collections/LockFreeBoundedQueue.cs) · [All structures](../README.md#whats-included)
