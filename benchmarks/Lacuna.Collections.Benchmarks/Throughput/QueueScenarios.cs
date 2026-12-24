using System.Collections.Concurrent;
using System.Diagnostics;

namespace Lacuna.Collections.Benchmarks.Throughput;

// The unbounded queue against ConcurrentQueue (the baseline) and a Queue<T> under a lock. Every queue starts with
// 1,024 items, so that a dequeue usually finds one.
internal static class QueueScenarios
{
    private const int Prefill = 1024;

    public static IEnumerable<ThroughputScenario> All()
    {
        yield return new("Queue: many to many, each call Enqueue or TryDequeue at random", "operations", _ => true, Candidates(Mix.Even));
        yield return new("Queue: every thread enqueues then dequeues", "operations", _ => true, Candidates(Mix.Pairs));
        yield return new("Queue: half the threads Enqueue, half TryDequeue", "items transferred", n => n >= 2 && n % 2 == 0, Candidates(Mix.Split));
    }

    private enum Mix
    {
        Even,
        Pairs,
        Split,
    }

    private static ThroughputCandidate[] Candidates(Mix mix) =>
    [
        Candidate("ConcurrentQueue (baseline)", () => new ConcurrentQueueAdapter(new ConcurrentQueue<long>()), mix),
        Candidate("lock + Queue", () => new LockedQueueAdapter(new Queue<long>(), new Lock()), mix),
        Candidate("LockFreeQueue", () => new LockFreeAdapter(new LockFreeQueue<long>()), mix),
    ];

    private static ThroughputCandidate Candidate<TQueue>(string name, Func<TQueue> create, Mix mix)
        where TQueue : struct, IQueueAdapter => new(name, _ =>
    {
        TQueue queue = create();
        for (int i = 0; i < Prefill; i++)
        {
            queue.Enqueue(i);
        }

        var backlog = new Backlog();
        return (index, stop) => mix switch
        {
            Mix.Even => Even(queue, stop, index),
            Mix.Pairs => Pairs(queue, stop, index),
            _ => index % 2 == 0 ? Produce(queue, backlog, stop, index) : Consume(queue, backlog, stop, index),
        };
    });

    private static long Even<TQueue>(TQueue queue, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        uint random = (uint)(thread + 1) * 0x9E3779B9u | 1;
        long operations = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                queue.TryDequeue(out _);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                random ^= random << 13;
                random ^= random >> 17;
                random ^= random << 5;
                if ((random & 1) == 0)
                {
                    queue.Enqueue(i);
                }
                else
                {
                    queue.TryDequeue(out _);
                }
            }

            operations += ThroughputScenarios.Batch;
        }

        return operations;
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
                queue.Enqueue(0);
                long middle = Stopwatch.GetTimestamp();
                queue.TryDequeue(out _);
                long end = Stopwatch.GetTimestamp();
                stop.RecordLatency(thread, middle - start);
                stop.RecordLatency(thread, end - middle);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                queue.Enqueue(i);
                queue.TryDequeue(out _);
            }

            operations += 2 * ThroughputScenarios.Batch;
        }

        return operations;
    }

    // Producers enqueue as fast as they can; the queue can grow while consumers fall behind. Producers return 0, so
    // the figure is the items consumers took.
    private static long Produce<TQueue>(TQueue queue, Backlog backlog, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                queue.Enqueue(0);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                queue.Enqueue(i);
            }

            // Don't let a queue grow without bound if consumers can't keep up: wait for them to catch up a little.
            Interlocked.Add(ref backlog.Items, ThroughputScenarios.Batch);
            while (Volatile.Read(ref backlog.Items) > 1 << 20 && !stop.IsSet)
            {
                Thread.SpinWait(64);
            }
        }

        return 0;
    }

    private static long Consume<TQueue>(TQueue queue, Backlog backlog, StopFlag stop, int thread)
        where TQueue : struct, IQueueAdapter
    {
        long taken = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                bool got = queue.TryDequeue(out _);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                taken += got ? 1 : 0;
                first = 1;
            }

            int batch = 0;
            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                if (queue.TryDequeue(out _))
                {
                    batch++;
                }
            }

            taken += batch;
            Interlocked.Add(ref backlog.Items, -batch);
        }

        return taken;
    }

    /// <summary>Items produced less items consumed, updated once a batch.</summary>
    private sealed class Backlog
    {
        public long Items;
    }

    private interface IQueueAdapter
    {
        void Enqueue(long item);

        bool TryDequeue(out long item);
    }

    private readonly struct LockFreeAdapter(LockFreeQueue<long> queue) : IQueueAdapter
    {
        public void Enqueue(long item) => queue.Enqueue(item);

        public bool TryDequeue(out long item) => queue.TryDequeue(out item);
    }

    private readonly struct ConcurrentQueueAdapter(ConcurrentQueue<long> queue) : IQueueAdapter
    {
        public void Enqueue(long item) => queue.Enqueue(item);

        public bool TryDequeue(out long item) => queue.TryDequeue(out item);
    }

    private readonly struct LockedQueueAdapter(Queue<long> queue, Lock gate) : IQueueAdapter
    {
        public void Enqueue(long item)
        {
            lock (gate)
            {
                queue.Enqueue(item);
            }
        }

        public bool TryDequeue(out long item)
        {
            lock (gate)
            {
                return queue.TryDequeue(out item);
            }
        }
    }
}
