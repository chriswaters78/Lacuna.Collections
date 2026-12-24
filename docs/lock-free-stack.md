# `LockFreeStack<T>`

A last-in, first-out stack that any number of threads can share. It has the same methods as .NET's `ConcurrentStack<T>`,
but when one thread adds just as another takes, they can hand the item straight over instead of queuing for the top of
the stack.

**Good for**

- pools of buffers, connections or other objects, where the one returned last is the best to reuse
- work that can be done in any order
- replacing a `ConcurrentStack` that several threads are fighting over

**Choose something else when**

- only one thread uses it: `Stack<T>` is about 17 times faster
- many more threads than processors mostly add: `ConcurrentStack<T>` can be up to twice as fast
- 2 to 4 threads share it and the slowest calls matter most: they take about 11 µs, three times as long as
  `ConcurrentStack<T>`'s

## Example

A pool of buffers. Each request takes one and gives it back, so at most eight are ever made.

```csharp
using Lacuna.Collections;

var pool = new LockFreeStack<byte[]>();
int made = 0;

Parallel.For(0, 8, _ =>
{
    for (int request = 0; request < 10_000; request++)
    {
        if (!pool.TryPop(out byte[]? buffer))
        {
            buffer = new byte[4096];            // only when they're all in use
            Interlocked.Increment(ref made);
        }

        buffer[0] = (byte)request;              // use it
        pool.Push(buffer);                      // give it back
    }
});

Console.WriteLine(made <= 8);            // True
Console.WriteLine(pool.Count == made);   // True: they're all back
```

The samples project has a [longer example](../samples/Lacuna.Collections.Samples/Examples/LockFreeStackExample.cs). To run it:

```powershell
dotnet run --project samples/Lacuna.Collections.Samples -- LockFreeStack
```

## Quick tour

```csharp
var stack = new LockFreeStack<int>([1, 2]);   // 2 is on top
stack.Push(3);
stack.PushRange([4, 5]);                      // in one step: 5 is on top
stack.TryPeek(out int top);                   // true, 5
stack.TryPop(out int item);                   // true, 5
int taken = stack.TryPopRange(new int[2]);    // 2: takes 4 and 3, in one step
int count = stack.Count;                      // 2
foreach (int x in stack) { }                  // 2, 1
stack.Clear();
```

## Members

n is the number of items and m the number added or removed.

| Member | Time | Notes |
| --- | --- | --- |
| `new()`, `new(IEnumerable<T>)` | O(1), O(n) | |
| `Push(T)` | O(1) | Allocates 32 bytes for a small item. When threads collide, can pause for up to about 6 µs |
| `TryPop(out T)`, `TryPeek(out T)` | O(1) | `false` if the stack was empty |
| `PushRange`, `TryPopRange` | O(m) | From an array, part of one, or a span. The items go on or come off in one step |
| `IsEmpty` | O(1) | Exact |
| `Count` | O(n) | Exact, but visits every item |
| `ToArray()`, `CopyTo(T[], int)`, `foreach` | O(n) | The stack exactly as it was at one moment, even while others change it |
| `Clear()` | O(1) | Removes everything in one step |

[Sharing a collection between threads](lock-free.md) explains how to use `Count` and copy the stack safely.

## Performance

Millions of operations a second, for all the threads together. Higher is better.

| Work | Threads | `LockFreeStack` | `ConcurrentStack` | Result |
| --- | ---: | ---: | ---: | --- |
| Add or take at random | 1 | 104 | 103 | About the same |
| Add or take at random | 8 | 49.8 | 11.0 | **4.5× faster** |

Both slow down when threads share them. This one slows down much less.

[How these were measured](benchmarks.md) · [More results](design/lock-free-stack.md#benchmark-notes)

---

[Design notes](design/lock-free-stack.md) · [Why it's right](design/proofs/stack.md) · [Source](../src/Lacuna.Collections/LockFreeStack.cs) · [All structures](../README.md#whats-included)
