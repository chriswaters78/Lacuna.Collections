using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Multi-threaded scenarios for <see cref="LockFreeBoundedQueue{T}"/> against the bounded queues .NET already has:
/// <c>Channel.CreateBounded</c> with <c>TryWrite</c>/<c>TryRead</c>, a <see cref="BlockingCollection{T}"/> with a
/// bound, using <c>TryAdd</c>/<c>TryTake</c>, and a <see cref="ConcurrentQueue{T}"/> bounded by an interlocked
/// count. All have capacity 1,024 and hold <see cref="long"/>s. Producers and consumers that find the queue full or
/// empty retry at once, as a caller of a <c>Try</c> method that has other work would. With <c>--latency</c>, each
/// thread times the first call of every batch.
/// </summary>
internal static class BoundedQueueScenarios
{
    private const int Capacity = 1024;

    public static IEnumerable<ThroughputScenario> All()
    {
        yield return new("Bounded queue: 1 producer to 1 consumer", "items transferred", n => n == 2, Candidates(Roles.OneToOne));
        yield return new("Bounded queue: many producers to 1 consumer", "items transferred", n => n >= 2, Candidates(Roles.ManyToOne));
        yield return new("Bounded queue: 1 producer to many consumers", "items transferred", n => n >= 2, Candidates(Roles.OneToMany));
        yield return new("Bounded queue: many producers to many consumers (half each)", "items transferred", n => n >= 2 && n % 2 == 0, Candidates(Roles.ManyToMany));
        yield return new(
            "Bounded queue: every thread enqueues then dequeues, half full",
            "operations",
            _ => true,
            [.. Candidates(Roles.Pairs), Candidate("ConcurrentQueue (unbounded, for reference)", () => new ConcurrentQueueAdapter(new ConcurrentQueue<long>()), Roles.Pairs)]);
    }

    private enum Roles
    {
        OneToOne,
        ManyToOne,
        OneToMany,
        ManyToMany,
        Pairs,
    }

    private static ThroughputCandidate[] Candidates(Roles roles) =>
    [
        Candidate("Channel.CreateBounded (baseline)", () => new ChannelAdapter(Channel.CreateBounded<long>(new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait })), roles),
        Candidate("BlockingCollection, bounded", () => new BlockingCollectionAdapter(new BlockingCollection<long>(new ConcurrentQueue<long>(), Capacity)), roles),
        Candidate("ConcurrentQueue + interlocked count", () => new CountedConcurrentQueueAdapter(new ConcurrentQueue<long>(), new BoundedCount()), roles),
        Candidate("LockFreeBoundedQueue", () => new LockFreeAdapter(new LockFreeBoundedQueue<long>(Capacity)), roles),
        .. (roles == Roles.OneToOne
            ? [Candidate("LockFreeBoundedQueue, single producer and consumer", () => new LockFreeAdapter(new LockFreeBoundedQueue<long>(Capacity, singleProducerSingleConsumer: true)), roles),
               Candidate("LockFreeBoundedQueue, reference items", () => new LockFreeReferenceAdapter(new LockFreeBoundedQueue<object>(Capacity)), roles),
               Candidate("LockFreeBoundedQueue, single producer and consumer, reference items", () => new LockFreeReferenceAdapter(new LockFreeBoundedQueue<object>(Capacity, singleProducerSingleConsumer: true)), roles)]
            : Array.Empty<ThroughputCandidate>()),
    ];

    /// <summary>
    /// A candidate for one role layout. <typeparamref name="TQueue"/> is a struct, so the JIT compiles each loop for
    /// each queue type with direct, inlinable calls.
    /// </summary>
    private static ThroughputCandidate Candidate<TQueue>(string name, Func<TQueue> create, Roles roles)
        where TQueue : struct, IQueueAdapter => new(name, threads =>
    {
        TQueue queue = create();
        if (roles == Roles.Pairs)
        {
            for (int i = 0; i < Capacity / 2; i++)
            {
                queue.TryEnqueue(i);
            }
        }

        int producers = roles switch
        {
            Roles.OneToOne or Roles.OneToMany => 1,
            Roles.ManyToOne => threads - 1,
            Roles.ManyToMany => threads / 2,
            _ => 0,
        };

        return (index, stop) => roles == Roles.Pairs ? Pairs(queue, stop, index)
            : index < producers ? Produce(queue, stop, index)
            : Consume(queue, stop, index);
    });

    private static long Produce<TQueue>(TQueue queue, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        long item = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                bool added = queue.TryEnqueue(item);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                item += added ? 1 : 0;
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                if (queue.TryEnqueue(item))
                {
                    item++;
                }
            }
        }

        return 0;   // only items that arrive count
    }

    private static long Consume<TQueue>(TQueue queue, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        long received = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                bool taken = queue.TryDequeue(out _);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                received += taken ? 1 : 0;
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                if (queue.TryDequeue(out _))
                {
                    received++;
                }
            }
        }

        return received;
    }

    private static long Pairs<TQueue>(TQueue queue, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        long operations = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                operations += queue.TryEnqueue(0) ? 1 : 0;
                long middle = Stopwatch.GetTimestamp();
                operations += queue.TryDequeue(out _) ? 1 : 0;
                long end = Stopwatch.GetTimestamp();
                stop.RecordLatency(thread, middle - start);
                stop.RecordLatency(thread, end - middle);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                if (queue.TryEnqueue(i))
                {
                    operations++;
                }

                if (queue.TryDequeue(out _))
                {
                    operations++;
                }
            }
        }

        return operations;
    }

    private interface IQueueAdapter
    {
        bool TryEnqueue(long item);

        bool TryDequeue(out long item);
    }

    private readonly struct LockFreeAdapter(LockFreeBoundedQueue<long> queue) : IQueueAdapter
    {
        public bool TryEnqueue(long item) => queue.TryEnqueue(item);

        public bool TryDequeue(out long item) => queue.TryDequeue(out item);
    }

    /// <summary>
    /// The same queue holding references, which a dequeue has to clear from their slots. Every item is one shared
    /// object, so nothing is allocated.
    /// </summary>
    private readonly struct LockFreeReferenceAdapter(LockFreeBoundedQueue<object> queue) : IQueueAdapter
    {
        private static readonly object s_item = new();

        public bool TryEnqueue(long item) => queue.TryEnqueue(s_item);

        public bool TryDequeue(out long item)
        {
            item = 0;
            return queue.TryDequeue(out _);
        }
    }

    /// <summary>
    /// The obvious way to bound a <see cref="ConcurrentQueue{T}"/>: reserve a place with an interlocked increment
    /// (and give it back if that went over), enqueue, and decrement after a dequeue. The count can briefly run ahead
    /// of the queue, so it's a soft bound for a moment, but never above the capacity.
    /// </summary>
    private readonly struct CountedConcurrentQueueAdapter(ConcurrentQueue<long> queue, BoundedCount count) : IQueueAdapter
    {
        public bool TryEnqueue(long item)
        {
            if (Interlocked.Increment(ref count.Value) > Capacity)
            {
                Interlocked.Decrement(ref count.Value);
                return false;
            }

            queue.Enqueue(item);
            return true;
        }

        public bool TryDequeue(out long item)
        {
            if (queue.TryDequeue(out item))
            {
                Interlocked.Decrement(ref count.Value);
                return true;
            }

            return false;
        }
    }

    /// <summary>The count for <see cref="CountedConcurrentQueueAdapter"/>, on a cache line of its own.</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 256)]
    private sealed class BoundedCount
    {
        [System.Runtime.InteropServices.FieldOffset(128)]
        public long Value;
    }

    private readonly struct ChannelAdapter(Channel<long> channel) : IQueueAdapter
    {
        private readonly ChannelWriter<long> _writer = channel.Writer;
        private readonly ChannelReader<long> _reader = channel.Reader;

        public bool TryEnqueue(long item) => _writer.TryWrite(item);

        public bool TryDequeue(out long item) => _reader.TryRead(out item);
    }

    private readonly struct BlockingCollectionAdapter(BlockingCollection<long> collection) : IQueueAdapter
    {
        public bool TryEnqueue(long item) => collection.TryAdd(item);

        public bool TryDequeue(out long item) => collection.TryTake(out item);
    }

    private readonly struct ConcurrentQueueAdapter(ConcurrentQueue<long> queue) : IQueueAdapter
    {
        public bool TryEnqueue(long item)
        {
            queue.Enqueue(item);
            return true;
        }

        public bool TryDequeue(out long item) => queue.TryDequeue(out item);
    }
}
