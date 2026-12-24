using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// The single-producer, single-consumer mode under concurrency: stress and linearizability runs that keep the
/// promise (with other threads peeking, testing for emptiness and counting meanwhile), and runs that break it, to
/// check that what happens is what the documentation says.
/// </summary>
public class LockFreeBoundedQueueModeTests(ITestOutputHelper output)
{
    // ---- Stress, promises kept ----

    public static TheoryData<int, bool> StressCases() => new()
    {
        // capacity, hooks
        { 1, false },
        { 2, false },
        { 3, false },
        { 64, false },
        { 1024, false },
        { 1, true },
        { 3, true },
    };

    [Theory]
    [MemberData(nameof(StressCases))]
    public void PromiseKept_LosesNothing_DuplicatesNothing_KeepsOrder(int capacity, bool hooks)
    {
        const int MaxBatch = 8;
        const int producers = 1;
        const int consumers = 1;
        var queue = new LockFreeBoundedQueue<long>(capacity, singleProducerSingleConsumer: true);
        long[] produced = new long[producers];
        var consumed = new List<long>[consumers];
        long overCapacity = 0;
        long badPeeks = 0;

        // The consumer frees a slot before it moves the head, so the producer can fill the slot first: the positions
        // in use can run past the capacity by the batch being taken. The items in the queue never do.
        long allowed = capacity + MaxBatch;

        StressRunner.Run(
            output,
            $"Bounded queue, single producer and consumer, capacity {capacity}",
            producers + consumers + 1,
            worker =>
            {
                int index = worker.Index;
                if (index < producers)
                {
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
                    var batch = new long[MaxBatch];
                    while (worker.KeepRunning)
                    {
                        if (worker.Random.Next(4) == 0)
                        {
                            int taken = queue.TryDequeueRange(batch.AsSpan(0, worker.Random.Next(1, MaxBatch + 1)));
                            mine.AddRange(batch.AsSpan(0, taken));
                        }
                        else if (queue.TryDequeue(out long item))
                        {
                            mine.Add(item);
                        }
                    }
                }
                else
                {
                    // An observer on a third thread: peeks, emptiness and counts are allowed on any thread.
                    while (worker.KeepRunning)
                    {
                        if (queue.TryPeek(out long peeked) && (peeked >> 32 >= producers || (peeked & uint.MaxValue) == 0))
                        {
                            Interlocked.Increment(ref badPeeks);
                        }

                        _ = queue.IsEmpty;
                        if (queue.PositionsInUse() > allowed || queue.Count is < 0 || queue.Count > capacity)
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
                while (queue.TryDequeue(out long item))
                {
                    rest.Add(item);
                }

                Assert.True(queue.IsEmpty);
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

                Assert.Equal(produced, seen);
                output.WriteLine($"Transferred {produced.Sum():N0} items; {rest.Count} left at the end.");
            },
            hooks: hooks);
    }

    // ---- Linearizability, promises kept ----

    public static TheoryData<int, int> LinearizabilityCases() => new()
    {
        // threads, capacity
        { 2, 1 },
        { 3, 1 },
        { 3, 2 },
        { 4, 2 },
        { 4, 3 },
        { 4, 5 },
    };

    /// <summary>
    /// Thread 0 is the only one that enqueues and thread 1 the only one that dequeues; every thread peeks and tests
    /// for emptiness.
    /// </summary>
    [Theory]
    [MemberData(nameof(LinearizabilityCases))]
    public void PromiseKept_EveryOperation_IsLinearizable(int threads, int capacity)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityRunner.Run(
            output,
            $"Bounded queue, single producer and consumer, {threads} threads, capacity {capacity}",
            threads,
            opsPerThread: 8,
            runs: 2000,
            random =>
            {
                var queue = new LockFreeBoundedQueue<int>(capacity, singleProducerSingleConsumer: true);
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
                bool enqueues = thread == 0;
                bool dequeues = thread == 1;
                int pick = random.Next(10);
                if (enqueues && (pick < 4 || (!dequeues && pick < 7)))
                {
                    int value = (thread * 1000) + ++state.Next[thread];
                    return QueueOp.Enqueue(value, queue.TryEnqueue(value));
                }

                if (dequeues && pick < 7)
                {
                    if (pick == 6)
                    {
                        var destination = new int[random.Next(1, 4)];
                        int taken = queue.TryDequeueRange(destination);
                        return QueueOp.DequeueRange(destination.Length, destination[..taken]);
                    }

                    bool success = queue.TryDequeue(out int item);
                    return QueueOp.Dequeue(success, item);
                }

                if (pick % 2 == 0)
                {
                    bool success = queue.TryPeek(out int item);
                    return QueueOp.Peek(success, item);
                }

                return QueueOp.IsEmpty(queue.IsEmpty);
            },
            (state, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(capacity, state.Prefill)))
            .AssertLinearizable("Bounded queue, single producer and consumer");
    }

    // ---- Promise broken ----

    /// <summary>
    /// Two threads use a side that was promised to one. The documentation says this can lose items or return one
    /// twice, that a call may throw <see cref="InvalidOperationException"/>, and that no call waits, so none hangs.
    /// This checks that those are the only things that happen, and that they do happen.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PromiseBroken_LosesOrRepeatsItems_OrThrows_ButNeverHangs(bool twoProducers)
    {
        BrokenRun result = RunBroken(twoProducers, attempts: 20);
        Assert.Equal(0, result.Stalled);
        Assert.Equal(0, result.OtherExceptions);
        Assert.True(result.Lost + result.Repeated + result.Thrown > 0, "Breaking the promise changed nothing in 20 runs: the documented danger didn't show.");
    }

    private sealed record BrokenRun(long Lost, long Repeated, long Thrown, long OtherExceptions, long Stalled);

    /// <summary>
    /// Runs two producers and one consumer, or one producer and two consumers, for 100 ms at a time on a queue of 4,
    /// and counts what went wrong: items lost, items returned twice, calls that threw
    /// <see cref="InvalidOperationException"/> or anything else, and threads that never stopped after being told to.
    /// </summary>
    private BrokenRun RunBroken(bool twoProducers, int attempts)
    {
        // On a busy machine a thread can go seconds without a processor, which isn't a call that hangs.
        TimeSpan patience = Watchdog.DefaultLimit / 4;
        long lost = 0, repeated = 0, thrown = 0, other = 0, stalled = 0;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            var queue = new LockFreeBoundedQueue<long>(4, singleProducerSingleConsumer: true);
            int producers = twoProducers ? 2 : 1;
            int consumers = twoProducers ? 1 : 2;
            var stop = new ManualResetEventSlim();
            long[] produced = new long[producers];
            var consumed = new List<long>[consumers];
            long runThrown = 0, runOther = 0;

            void Guard(Action body)
            {
                try
                {
                    body();
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Increment(ref runThrown);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref runOther);
                }
            }

            using Watchdog watchdog = Watchdog.Start($"Broken promise, attempt {attempt}", seed: attempt);
            var threads = new List<Thread>();
            for (int p = 0; p < producers; p++)
            {
                int index = p;
                threads.Add(watchdog.Worker($"producer {p}", () => Guard(() =>
                {
                    long sequence = 1;
                    while (!stop.IsSet)
                    {
                        if (queue.TryEnqueue(((long)index << 32) | sequence))
                        {
                            Volatile.Write(ref produced[index], sequence++);
                        }
                    }
                })));
            }

            for (int c = 0; c < consumers; c++)
            {
                var mine = new List<long>();
                consumed[c] = mine;
                threads.Add(watchdog.Worker($"consumer {c}", () => Guard(() =>
                {
                    while (!stop.IsSet)
                    {
                        if (queue.TryDequeue(out long item))
                        {
                            mine.Add(item);
                        }
                    }
                })));
            }

            foreach (Thread thread in threads)
            {
                thread.Start();
            }

            watchdog.Sleep(TimeSpan.FromMilliseconds(100));
            stop.Set();
            int stuck = threads.Count(thread => !thread.Join(patience));
            stalled += stuck;
            thrown += runThrown;
            other += runOther;
            if (stuck > 0)
            {
                continue;   // the watchdog stops them as it is disposed; their counts are incomplete
            }

            // Every item enqueued should come out once; the queue keeps at most its capacity, so up to 4 of the last
            // items may still be in it, and an item may be counted as produced by a call that then threw.
            var counts = new Dictionary<long, int>();
            foreach (List<long> list in consumed)
            {
                foreach (long item in list)
                {
                    counts[item] = counts.GetValueOrDefault(item) + 1;
                }
            }

            repeated += counts.Values.Count(n => n > 1);
            for (int p = 0; p < producers; p++)
            {
                long missing = 0;
                for (long sequence = 1; sequence <= produced[p]; sequence++)
                {
                    missing += counts.ContainsKey(((long)p << 32) | sequence) ? 0 : 1;
                }

                lost += Math.Max(0, missing - 4);
            }
        }

        output.WriteLine($"{(twoProducers ? "two producers" : "two consumers")}, {attempts} runs: {lost} items lost, {repeated} returned more than once, {thrown} InvalidOperationExceptions, {other} other exceptions, {stalled} threads stranded.");
        return new BrokenRun(lost, repeated, thrown, other, stalled);
    }
}
