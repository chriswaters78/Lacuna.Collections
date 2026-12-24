using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// LockFreeStack<long> on one thread, the cost of an uncontended operation, against ConcurrentStack (the baseline) and
// Stack<T> (not thread safe, for reference). Uncontended, the elimination array is never used. Multi-threaded
// throughput is measured by the throughput runner (`-- throughput --filter Stack`), not here. Times are per item: one
// push and one pop.

/// <summary>
/// Push <see cref="Burst"/> items, then pop them all: 1 is a push immediately followed by a pop, 1,024 a stack that
/// fills and empties.
/// </summary>
[MemoryDiagnoser]
public class LockFreeStackSingleThreadBenchmarks
{
    private const int Items = 1024;

    /// <summary>Items pushed before they're popped.</summary>
    [Params(1, 1024)]
    public int Burst { get; set; }

    private LockFreeStack<long> _lockFree = null!;
    private ConcurrentStack<long> _concurrent = null!;
    private Stack<long> _stack = null!;
    private readonly long[] _batch = new long[64];

    [GlobalSetup]
    public void Setup()
    {
        _lockFree = new LockFreeStack<long>();
        _concurrent = new ConcurrentStack<long>();
        _stack = new Stack<long>(Items);
    }

    [Benchmark(Description = "LockFreeStack Push / TryPop", OperationsPerInvoke = Items)]
    public long LockFree()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _lockFree.Push(i);
            for (int i = 0; i < Burst; i++)
            {
                _lockFree.TryPop(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Baseline = true, Description = "ConcurrentStack Push / TryPop", OperationsPerInvoke = Items)]
    public long Concurrent()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _concurrent.Push(i);
            for (int i = 0; i < Burst; i++)
            {
                _concurrent.TryPop(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "Stack Push / TryPop (not thread safe)", OperationsPerInvoke = Items)]
    public long Plain()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _stack.Push(i);
            for (int i = 0; i < Burst; i++)
            {
                _stack.TryPop(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "LockFreeStack PushRange(64) / TryPopRange(64)", OperationsPerInvoke = Items)]
    public long LockFreeRange()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += _batch.Length)
        {
            _lockFree.PushRange(_batch);
            int taken = _lockFree.TryPopRange(_batch);
            for (int i = 0; i < taken; i++) sum += _batch[i];
        }

        return sum;
    }

    [Benchmark(Description = "ConcurrentStack PushRange(64) / TryPopRange(64)", OperationsPerInvoke = Items)]
    public long ConcurrentRange()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += _batch.Length)
        {
            _concurrent.PushRange(_batch);
            int taken = _concurrent.TryPopRange(_batch);
            for (int i = 0; i < taken; i++) sum += _batch[i];
        }

        return sum;
    }
}

/// <summary>Reading the whole stack: <c>Count</c> and <c>ToArray</c> both walk a snapshot, in both stacks.</summary>
[MemoryDiagnoser]
public class LockFreeStackSnapshotBenchmarks
{
    [Params(1_000, 100_000)]
    public int Size { get; set; }

    private LockFreeStack<long> _lockFree = null!;
    private ConcurrentStack<long> _concurrent = null!;

    [GlobalSetup]
    public void Setup()
    {
        _lockFree = new LockFreeStack<long>();
        _concurrent = new ConcurrentStack<long>();
        for (long i = 0; i < Size; i++)
        {
            _lockFree.Push(i);
            _concurrent.Push(i);
        }
    }

    [Benchmark(Description = "LockFreeStack Count")]
    public int LockFreeCount() => _lockFree.Count;

    [Benchmark(Baseline = true, Description = "ConcurrentStack Count")]
    public int ConcurrentCount() => _concurrent.Count;

    [Benchmark(Description = "LockFreeStack ToArray")]
    public long[] LockFreeToArray() => _lockFree.ToArray();

    [Benchmark(Description = "ConcurrentStack ToArray")]
    public long[] ConcurrentToArray() => _concurrent.ToArray();
}
