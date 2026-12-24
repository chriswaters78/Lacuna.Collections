using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Stress tests (no item lost or duplicated, each producer's items in order, never over capacity, an exact count
/// once quiet) and linearizability runs with the concurrency hooks on.
/// </summary>
public class LockFreeBoundedQueueConcurrencyTests(ITestOutputHelper output)
{
    // ---- Stress ----

    public static TheoryData<int, int, int, bool> StressCases() => new()
    {
        // producers, consumers, capacity, hooks
        { 1, 1, 1, false },
        { 1, 1, 64, false },
        { 4, 1, 8, false },
        { 1, 4, 8, false },
        { 4, 4, 2, false },
        { 4, 4, 64, false },
        { 8, 8, 16, false },
        { 3, 3, 3, true },
        { 4, 4, 32, true },
    };

    [Theory]
    [MemberData(nameof(StressCases))]
    public void ProducersAndConsumers_LoseNothing_DuplicateNothing_KeepEachProducersOrder(int producers, int consumers, int capacity, bool hooks)
    {
        var queue = new LockFreeBoundedQueue<long>(capacity);
        long[] produced = new long[producers];
        var consumed = new List<long>[consumers];
        long overCapacity = 0;
        long badPeeks = 0;

        StressRunner.Run(
            output,
            $"Bounded queue {producers}P/{consumers}C capacity {capacity}",
            producers + consumers + 1,
            worker =>
            {
                int index = worker.Index;
                if (index < producers)
                {
                    // Items are (producer << 32) | sequence, with sequences from 1, so 0 is never an item.
                    long sequence = 1;
                    while (worker.KeepRunning)
                    {
                        if (queue.TryEnqueue(((long)index << 32) | sequence))
                        {
                            sequence++;
                        }
                    }

                    produced[index] = sequence - 1;
                }
                else if (index < producers + consumers)
                {
                    var mine = new List<long>();
                    consumed[index - producers] = mine;
                    var batch = new long[8];
                    while (worker.KeepRunning)
                    {
                        switch (worker.Random.Next(8))
                        {
                            case 0:
                            {
                                int taken = queue.TryDequeueRange(batch.AsSpan(0, worker.Random.Next(1, batch.Length + 1)));
                                mine.AddRange(batch.AsSpan(0, taken));
                                break;
                            }

                            case 1:
                                if (queue.TryPeek(out long peeked) && peeked == 0)
                                {
                                    Interlocked.Increment(ref badPeeks);
                                }

                                break;
                            default:
                                if (queue.TryDequeue(out long item))
                                {
                                    mine.Add(item);
                                }

                                break;
                        }
                    }
                }
                else
                {
                    // A monitor: the tail never runs more than Capacity positions ahead of the head.
                    while (worker.KeepRunning)
                    {
                        if (queue.PositionsInUse() > capacity || queue.Count is < 0 || queue.Count > capacity)
                        {
                            Interlocked.Increment(ref overCapacity);
                        }
                    }
                }
            },
            () =>
            {
                Assert.Equal(0, overCapacity);
                Assert.Equal(0, badPeeks);
                queue.CheckInvariants();

                var rest = new List<long>();
                int count = queue.Count;
                while (queue.TryDequeue(out long item))
                {
                    rest.Add(item);
                }

                Assert.Equal(rest.Count, count);
                Assert.True(queue.IsEmpty);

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
                output.WriteLine($"Transferred {produced.Sum():N0} items; {rest.Count} left at the end.");
            },
            hooks: hooks);
    }

    // ---- Linearizability ----

    public static TheoryData<int, int, int> LinearizabilityCases() => new()
    {
        // threads, operations per thread, capacity
        { 3, 8, 2 },
        { 4, 8, 3 },
        { 4, 6, 1 },
        { 3, 10, 5 },
    };

    [Theory]
    [MemberData(nameof(LinearizabilityCases))]
    public void EveryOperation_IsLinearizable(int threads, int opsPerThread, int capacity)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityReport report = LinearizabilityRunner.Run(
            output,
            $"Bounded queue, {threads} threads, capacity {capacity}",
            threads,
            opsPerThread,
            runs: 2000,
            random =>
            {
                // Start some runs part-full, so full and wrap-around histories are common.
                var queue = new LockFreeBoundedQueue<int>(capacity);
                int prefill = random.Next(capacity + 1);
                for (int i = 0; i < prefill; i++)
                {
                    queue.TryEnqueue(-(i + 1));
                }

                return (Queue: queue, Prefill: Enumerable.Range(1, prefill).Select(i => -i).ToArray(), Next: new int[threads]);
            },
            (state, random, thread) =>
            {
                LockFreeBoundedQueue<int> queue = state.Queue;
                switch (random.Next(10))
                {
                    case < 4:
                    {
                        int value = (thread * 1000) + ++state.Next[thread];
                        return QueueOp.Enqueue(value, queue.TryEnqueue(value));
                    }

                    case < 7:
                    {
                        bool success = queue.TryDequeue(out int item);
                        return QueueOp.Dequeue(success, item);
                    }

                    case 7:
                    {
                        bool success = queue.TryPeek(out int item);
                        return QueueOp.Peek(success, item);
                    }

                    case 8:
                    {
                        var destination = new int[random.Next(1, 4)];
                        int taken = queue.TryDequeueRange(destination);
                        return QueueOp.DequeueRange(destination.Length, destination[..taken]);
                    }

                    default:
                        return QueueOp.IsEmpty(queue.IsEmpty);
                }
            },
            (state, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(capacity, state.Prefill)));

        report.AssertLinearizable("Bounded queue");
    }

    /// <summary>
    /// A capacity-1 queue that is full most of the time, with enqueues and dequeues only, so most "full" answers race
    /// an operation in flight on the one slot. Each must still find the queue really full. This is the wait the type's
    /// remarks describe: a queue that answered without it (as SCQ's indirection does, measured in phase 1b) fails
    /// most of these histories.
    /// </summary>
    [Fact]
    public void FullAnswers_AreLinearizable_WhileAnotherOperationIsInFlight()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityRunner.Run(
            output,
            "Bounded queue, full, 4 threads, capacity 1",
            threads: 4,
            opsPerThread: 8,
            runs: 2000,
            random =>
            {
                var queue = new LockFreeBoundedQueue<int>(1);
                bool prefill = random.Next(2) == 0;
                if (prefill)
                {
                    queue.TryEnqueue(-1);
                }

                return (Queue: queue, Prefill: prefill ? new[] { -1 } : [], Next: new int[4]);
            },
            (state, random, thread) =>
            {
                if (random.Next(10) < 6)
                {
                    int value = (thread * 1000) + ++state.Next[thread];
                    return QueueOp.Enqueue(value, state.Queue.TryEnqueue(value));
                }

                bool success = state.Queue.TryDequeue(out int item);
                return QueueOp.Dequeue(success, item);
            },
            (state, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(1, state.Prefill)))
            .AssertLinearizable("Bounded queue, full");
    }
}
