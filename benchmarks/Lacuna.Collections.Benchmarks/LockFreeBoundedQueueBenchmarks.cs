using System.Collections.Concurrent;
using System.Threading.Channels;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// LockFreeBoundedQueue<long> on one thread, the cost of an uncontended operation, against the bounded queues a .NET
// developer would otherwise use: Channel.CreateBounded (TryWrite/TryRead, the baseline) and a BlockingCollection
// over a ConcurrentQueue with a bound (TryAdd/TryTake). ConcurrentQueue (unbounded) and Queue<T> (not thread safe)
// are shown for reference. Multi-threaded throughput is measured by the throughput runner (`-- throughput`), not
// here. Times are per item: one enqueue and one dequeue.

/// <summary>
/// Fill the queue to <see cref="Burst"/> items, then empty it: what a consumer that wakes up to a backlog sees.
/// </summary>
public class LockFreeBoundedQueueSingleThreadBenchmarks
{
    private const int Capacity = 1024;

    /// <summary>Items enqueued before they're dequeued.</summary>
    [Params(1, 1024)]
    public int Burst { get; set; }

    private const int Items = 1024;

    private LockFreeBoundedQueue<long> _lockFree = null!;
    private LockFreeBoundedQueue<long> _single = null!;
    private Channel<long> _channel = null!;
    private BlockingCollection<long> _blocking = null!;
    private ConcurrentQueue<long> _concurrent = null!;
    private Queue<long> _queue = null!;
    private readonly long[] _batch = new long[64];

    [GlobalSetup]
    public void Setup()
    {
        _lockFree = new LockFreeBoundedQueue<long>(Capacity);
        _single = new LockFreeBoundedQueue<long>(Capacity, singleProducerSingleConsumer: true);
        _channel = Channel.CreateBounded<long>(new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait });
        _blocking = new BlockingCollection<long>(new ConcurrentQueue<long>(), Capacity);
        _concurrent = new ConcurrentQueue<long>();
        _queue = new Queue<long>(Capacity);
    }

    [GlobalCleanup]
    public void Cleanup() => _blocking.Dispose();

    [Benchmark(Description = "LockFreeBoundedQueue, single producer and consumer, TryEnqueue / TryDequeue", OperationsPerInvoke = Items)]
    public long Single()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _single.TryEnqueue(i);
            for (int i = 0; i < Burst; i++)
            {
                _single.TryDequeue(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "LockFreeBoundedQueue TryEnqueue / TryDequeue", OperationsPerInvoke = Items)]
    public long LockFree()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _lockFree.TryEnqueue(i);
            for (int i = 0; i < Burst; i++)
            {
                _lockFree.TryDequeue(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "LockFreeBoundedQueue TryEnqueue / TryDequeueRange(64)", OperationsPerInvoke = Items)]
    public long LockFreeRange()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _lockFree.TryEnqueue(i);
            int taken;
            while ((taken = _lockFree.TryDequeueRange(_batch)) > 0)
            {
                for (int i = 0; i < taken; i++) sum += _batch[i];
            }
        }

        return sum;
    }

    [Benchmark(Baseline = true, Description = "Channel.CreateBounded TryWrite / TryRead", OperationsPerInvoke = Items)]
    public long BoundedChannel()
    {
        long sum = 0;
        ChannelWriter<long> writer = _channel.Writer;
        ChannelReader<long> reader = _channel.Reader;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) writer.TryWrite(i);
            for (int i = 0; i < Burst; i++)
            {
                reader.TryRead(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "Bounded BlockingCollection TryAdd / TryTake", OperationsPerInvoke = Items)]
    public long Blocking()
    {
        long sum = 0;
        for (int done = 0; done < Items; done += Burst)
        {
            for (int i = 0; i < Burst; i++) _blocking.TryAdd(i);
            for (int i = 0; i < Burst; i++)
            {
                _blocking.TryTake(out long item);
                sum += item;
            }
        }

        return sum;
    }

    [Benchmark(Description = "ConcurrentQueue (unbounded) Enqueue / TryDequeue", OperationsPerInvoke = Items)]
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

    [Benchmark(Description = "Queue<T> (not thread safe) Enqueue / TryDequeue", OperationsPerInvoke = Items)]
    public long PlainQueue()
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
