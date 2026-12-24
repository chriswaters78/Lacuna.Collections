using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// LockFreeQueue<long> on one thread, the cost of an uncontended operation, against ConcurrentQueue (the baseline) and
// Queue<T> (not thread safe, for reference). Multi-threaded throughput is measured by the throughput runner
// (`-- throughput --filter "Queue: many to many"`), not here. Times are per item: one enqueue and one dequeue.

/// <summary>
/// Enqueue <see cref="Burst"/> items, then dequeue them all: 1 is an enqueue immediately followed by a dequeue, 1,024
/// a queue that fills and empties.
/// </summary>
[MemoryDiagnoser]
public class LockFreeQueueSingleThreadBenchmarks
{
    private const int Items = 1024;

    /// <summary>Items enqueued before they're dequeued.</summary>
    [Params(1, 1024)]
    public int Burst { get; set; }

    private LockFreeQueue<long> _lockFree = null!;
    private ConcurrentQueue<long> _concurrent = null!;
    private Queue<long> _queue = null!;

    [GlobalSetup]
    public void Setup()
    {
        _lockFree = new LockFreeQueue<long>();
        _concurrent = new ConcurrentQueue<long>();
        _queue = new Queue<long>(Items);
    }

    [Benchmark(Description = "LockFreeQueue Enqueue / TryDequeue", OperationsPerInvoke = Items)]
    public long LockFree()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _lockFree.Enqueue(i);
            for (int i = 0; i < Burst; i++)
            {
                _lockFree.TryDequeue(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Baseline = true, Description = "ConcurrentQueue Enqueue / TryDequeue", OperationsPerInvoke = Items)]
    public long Concurrent()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _concurrent.Enqueue(i);
            for (int i = 0; i < Burst; i++)
            {
                _concurrent.TryDequeue(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "Queue Enqueue / TryDequeue (not thread safe)", OperationsPerInvoke = Items)]
    public long Plain()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _queue.Enqueue(i);
            for (int i = 0; i < Burst; i++)
            {
                _queue.TryDequeue(out long item);
                sum += item;
            }
        }

        return sum;
    }
}

/// <summary>Reading the whole queue: <c>Count</c> and <c>ToArray</c>.</summary>
/// <remarks><see cref="LockFreeQueue{T}.Count"/> walks the cells, where <see cref="ConcurrentQueue{T}.Count"/> reads two positions per segment.</remarks>
[MemoryDiagnoser]
public class LockFreeQueueSnapshotBenchmarks
{
    [Params(1_000, 100_000)]
    public int Size { get; set; }

    private LockFreeQueue<long> _lockFree = null!;
    private ConcurrentQueue<long> _concurrent = null!;

    [GlobalSetup]
    public void Setup()
    {
        _lockFree = new LockFreeQueue<long>();
        _concurrent = new ConcurrentQueue<long>();
        for (long i = 0; i < Size; i++)
        {
            _lockFree.Enqueue(i);
            _concurrent.Enqueue(i);
        }
    }

    [Benchmark(Description = "LockFreeQueue Count")]
    public int LockFreeCount() => _lockFree.Count;

    [Benchmark(Baseline = true, Description = "ConcurrentQueue Count")]
    public int ConcurrentCount() => _concurrent.Count;

    [Benchmark(Description = "LockFreeQueue ToArray")]
    public long[] LockFreeToArray() => _lockFree.ToArray();

    [Benchmark(Description = "ConcurrentQueue ToArray")]
    public long[] ConcurrentToArray() => _concurrent.ToArray();
}
