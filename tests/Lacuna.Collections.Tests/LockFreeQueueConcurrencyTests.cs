using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Stress tests (no item lost or duplicated, each producer's items in order, an exact count once quiet, no peek of an
/// item that was never enqueued) and linearizability runs with the concurrency hooks on. Tiny segments make threads
/// cross segments, link them and skip positions all the time.
/// </summary>
public class LockFreeQueueConcurrencyTests(ITestOutputHelper output)
{
    // ---- Stress ----

    public static TheoryData<int, int, int, bool> StressCases() => new()
    {
        // producers, consumers, largest segment, hooks
        { 1, 1, 1, false },
        { 1, 1, 1024, false },
        { 4, 1, 2, false },
        { 1, 4, 2, false },
        { 4, 4, 3, false },
        { 4, 4, 1024, false },
        { 8, 8, 16, false },
        { 3, 3, 2, true },
        { 4, 4, 32, true },
    };

    [Theory]
    [MemberData(nameof(StressCases))]
    public void ProducersAndConsumers_LoseNothing_DuplicateNothing_KeepEachProducersOrder(int producers, int consumers, int maxSegmentSize, bool hooks)
    {
        var queue = new LockFreeQueue<object>(maxSegmentSize);
        long[] produced = new long[producers];
        var consumed = new List<long>[consumers];
        long badPeeks = 0;

        StressRunner.Run(
            output,
            $"Queue {producers}P/{consumers}C segments up to {maxSegmentSize}",
            producers + consumers,
            worker =>
            {
                int index = worker.Index;
                if (index < producers)
                {
                    // Items are boxed (producer << 32) | sequence, with sequences from 1. Reference items make dequeues
                    // clear their cells, which a peek mustn't see.
                    long sequence = 1;
                    while (worker.KeepRunning)
                    {
                        queue.Enqueue(((long)index << 32) | sequence++);
                        if (worker.Random.Next(64) == 0)
                        {
                            Thread.Yield();
                        }
                    }

                    produced[index] = sequence - 1;
                }
                else
                {
                    var mine = new List<long>();
                    consumed[index - producers] = mine;
                    while (worker.KeepRunning)
                    {
                        switch (worker.Random.Next(8))
                        {
                            case 0:
                                if (queue.TryPeek(out object? peeked) && peeked is not long)
                                {
                                    Interlocked.Increment(ref badPeeks);
                                }

                                break;
                            case 1:
                                if (queue.IsEmpty && worker.Random.Next(16) == 0)
                                {
                                    Thread.Yield();
                                }

                                break;
                            default:
                                if (queue.TryDequeue(out object? item))
                                {
                                    mine.Add((long)item);
                                }

                                break;
                        }
                    }
                }
            },
            () =>
            {
                Assert.Equal(0, badPeeks);
                queue.CheckInvariants();

                var rest = new List<long>();
                int count = queue.Count;
                while (queue.TryDequeue(out object? item))
                {
                    rest.Add((long)item);
                }

                Assert.Equal(rest.Count, count);
                Assert.True(queue.IsEmpty);
                queue.CheckInvariants();

                // Each producer's items come out exactly once, and every consumer sees them in order.
                var seen = new long[producers];
                foreach (List<long> list in consumed.Append(rest))
                {
                    var last = new long[producers];
                    foreach (long item in list)
                    {
                        int producer = (int)(item >> 32);
                        long sequence = item & uint.MaxValue;
                        Assert.InRange(producer, 0, producers - 1);
                        Assert.True(sequence > last[producer], $"Producer {producer}'s item {sequence} came after {last[producer]}.");
                        last[producer] = sequence;
                        seen[producer]++;
                    }
                }

                Assert.Equal(produced, seen);   // with in-order sequences 1..n, n items each means none lost or duplicated
                output.WriteLine($"Transferred {produced.Sum():N0} items through {queue.SegmentCount} live segments; {rest.Count} left at the end.");
            },
            hooks: hooks);
    }

    // ---- Linearizability ----

    public static TheoryData<int, int, int> LinearizabilityCases() => new()
    {
        // threads, operations per thread, largest segment
        { 3, 8, 1 },
        { 4, 8, 2 },
        { 4, 6, 3 },
        { 3, 10, 1024 },
    };

    [Theory]
    [MemberData(nameof(LinearizabilityCases))]
    public void EveryOperation_IsLinearizable(int threads, int opsPerThread, int maxSegmentSize)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityReport report = LinearizabilityRunner.Run(
            output,
            $"Queue, {threads} threads, segments up to {maxSegmentSize}",
            threads,
            opsPerThread,
            runs: 2000,
            random =>
            {
                // Start some runs with a few items, so dequeues race each other as well as enqueues.
                var queue = new LockFreeQueue<int>(maxSegmentSize);
                int prefill = random.Next(3);
                for (int i = 0; i < prefill; i++)
                {
                    queue.Enqueue(-(i + 1));
                }

                return (Queue: queue, Prefill: Enumerable.Range(1, prefill).Select(i => -i).ToArray(), Next: new int[threads]);
            },
            (state, random, thread) =>
            {
                LockFreeQueue<int> queue = state.Queue;
                switch (random.Next(10))
                {
                    case < 4:
                    {
                        int value = (thread * 1000) + ++state.Next[thread];
                        queue.Enqueue(value);
                        return QueueOp.Enqueue(value, true);
                    }

                    case < 8:
                    {
                        bool success = queue.TryDequeue(out int item);
                        return QueueOp.Dequeue(success, item);
                    }

                    case 8:
                    {
                        bool success = queue.TryPeek(out int item);
                        return QueueOp.Peek(success, item);
                    }

                    default:
                        return QueueOp.IsEmpty(queue.IsEmpty);
                }
            },
            (state, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(int.MaxValue, state.Prefill)));

        report.AssertLinearizable("Queue");
    }

    /// <summary>
    /// Mostly dequeues on an almost empty queue, so most dequeues land past the tail and skip positions, racing the
    /// enqueues that would take them. Every "empty" answer must be right at some instant.
    /// </summary>
    [Fact]
    public void EmptyAnswers_AreLinearizable_WhileDequeuesSkipPositions()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityRunner.Run(
            output,
            "Queue, nearly empty, 4 threads, segments up to 2",
            threads: 4,
            opsPerThread: 8,
            runs: 2000,
            random => (Queue: new LockFreeQueue<int>(2), Next: new int[4]),
            (state, random, thread) =>
            {
                if (random.Next(10) < 3)
                {
                    int value = (thread * 1000) + ++state.Next[thread];
                    state.Queue.Enqueue(value);
                    return QueueOp.Enqueue(value, true);
                }

                bool success = state.Queue.TryDequeue(out int item);
                return QueueOp.Dequeue(success, item);
            },
            (state, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(int.MaxValue)))
            .AssertLinearizable("Queue, nearly empty");
    }
}
