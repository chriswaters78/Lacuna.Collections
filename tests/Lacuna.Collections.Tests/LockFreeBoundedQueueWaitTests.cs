using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// A call on <see cref="LockFreeBoundedQueue{T}"/> that meets another thread's unfinished operation waits for it: "it
/// spins briefly, then yields the processor", the type's remarks say. That matters when the other thread was
/// preempted, because a waiter that never yields can keep it from running for whole time slices.
/// </summary>
/// <remarks>
/// <para>
/// A hook holds an operation in flight between its two steps. A second thread then makes the call that has to wait, on
/// the same processor as a third thread with plain work to do. If the waiter yields, the third thread gets nearly all of the
/// processor; if it only spins, the two share it evenly. So the waiter's share of their processor cycles tells the two
/// apart whatever else the machine is doing, and however the queue comes to yield.
/// </para>
/// <para>
/// A queue of capacity 1 is enough: the next position is always in the slot being held.
/// </para>
/// <para>
/// The class runs by itself, not beside other tests. Measured, a waiter that yields used up to 0.3% of the processor that
/// way, but up to 13% while the stress tests kept every processor busy in the same process, and once more than the 15%
/// allowed.
/// </para>
/// </remarks>
[Collection(RunsAlone)]
public class LockFreeBoundedQueueWaitTests(ITestOutputHelper output)
{
    private const string RunsAlone = "Shares of a processor";

    /// <summary>How long the operation is held: long enough for many Windows time slices, so that luck evens out.</summary>
    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// The most a yielding waiter may use of a processor it shares. Measured over 30 runs: a waiter that yields used
    /// up to 0.2%, and one that only spins 32% to 57%.
    /// </summary>
    private const double MaxShare = 0.15;

    /// <summary>The operation held in flight.</summary>
    public enum Held
    {
        /// <summary>An enqueue that has claimed the slot and not yet written it.</summary>
        Enqueue,

        /// <summary>A dequeue that has claimed the item and not yet freed the slot.</summary>
        Dequeue,

        /// <summary>A single consumer's dequeue that has freed the slot and not yet moved the head.</summary>
        SingleConsumerDequeue,

        /// <summary>A single consumer's dequeue that has read the item and is clearing the slot.</summary>
        SingleConsumerClear,
    }

    /// <summary>The call that has to wait.</summary>
    public enum Waiting
    {
        TryEnqueue,
        TryDequeue,
        TryDequeueRange,
        TryPeek,
        IsEmpty,
    }

    [Theory]
    [InlineData(Held.Enqueue, Waiting.TryEnqueue)]
    [InlineData(Held.Enqueue, Waiting.TryDequeue)]
    [InlineData(Held.Enqueue, Waiting.TryDequeueRange)]
    [InlineData(Held.Enqueue, Waiting.TryPeek)]
    [InlineData(Held.Enqueue, Waiting.IsEmpty)]
    [InlineData(Held.Dequeue, Waiting.TryEnqueue)]
    [InlineData(Held.Dequeue, Waiting.TryDequeue)]
    [InlineData(Held.Dequeue, Waiting.TryDequeueRange)]
    [InlineData(Held.Dequeue, Waiting.TryPeek)]
    [InlineData(Held.Dequeue, Waiting.IsEmpty)]
    [InlineData(Held.SingleConsumerDequeue, Waiting.TryPeek)]
    [InlineData(Held.SingleConsumerDequeue, Waiting.IsEmpty)]
    [InlineData(Held.SingleConsumerClear, Waiting.TryPeek)]
    [InlineData(Held.SingleConsumerClear, Waiting.IsEmpty)]
    public void ACallThatWaitsForAnotherThreadsOperation_YieldsTheProcessor(Held held, Waiting waiting)
    {
        if (!ConcurrencyHooks.IsCompiledIn || !OperatingSystem.IsWindows())
        {
            output.WriteLine("This test holds an operation in flight with a hook that only Debug builds have, and pins threads with Windows calls. Here it checks nothing.");
            return;
        }

        var queue = new LockFreeBoundedQueue<object>(1, held is Held.SingleConsumerDequeue or Held.SingleConsumerClear);
        if (held != Held.Enqueue)
        {
            Assert.True(queue.TryEnqueue("first"));
        }

        using Watchdog watchdog = Watchdog.Start($"{waiting} waits for {held}", 0);
        using var inFlight = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var pinned = new Barrier(3);
        bool returnedEarly = false;
        ulong waiterCycles = 0;
        ulong neighbourCycles = 0;

        Thread holder = watchdog.Worker("holder", () =>
        {
            // An operation passes one point before its first step and one between its steps. A single consumer's dequeue
            // has two of those: while it clears the slot, and once the slot is free.
            int points = 0;
            int holdAt = held == Held.SingleConsumerDequeue ? 3 : 2;
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                if (++points == holdAt)
                {
                    inFlight.Set();
                    release.Wait(watchdog.Token);
                }
            });
            try
            {
                Assert.True(held == Held.Enqueue ? queue.TryEnqueue("held") : queue.TryDequeue(out _));
            }
            finally
            {
                ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            }
        });

        Thread waiter = watchdog.Worker("waiter", () =>
        {
            PinToOneProcessor();
            watchdog.Wait(pinned);
            ulong start = CyclesOfThisThread();
            Call(queue, waiting);
            waiterCycles = CyclesOfThisThread() - start;
            returnedEarly = !release.IsSet;
        });

        Thread neighbour = watchdog.Worker("neighbour", () =>
        {
            PinToOneProcessor();
            watchdog.Wait(pinned);
            ulong start = CyclesOfThisThread();
            while (!release.IsSet)
            {
                Thread.SpinWait(20);
            }

            neighbourCycles = CyclesOfThisThread() - start;
        });

        holder.Start();
        watchdog.SpinUntil(() => inFlight.IsSet, "the operation to hold was starting");
        waiter.Start();
        neighbour.Start();
        watchdog.Wait(pinned);
        watchdog.Sleep(HoldTime);
        release.Set();
        watchdog.Join([holder, waiter, neighbour]);

        double share = (double)waiterCycles / (waiterCycles + neighbourCycles);
        output.WriteLine($"The waiter used {share:P1} of the processor it shared.");
        Assert.False(returnedEarly, "The call returned while the operation it should wait for was still held.");
        Assert.True(share < MaxShare, $"{waiting} used {share:P0} of the processor it shared while it waited for {held}: it spins without yielding.");
    }

    /// <summary>
    /// A single producer that meets the slot a single consumer is clearing doesn't wait, as that mode promises: the slot
    /// isn't free yet, so the queue is full. Nor may it take the slot's state for a second producer's work and throw.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void ASingleProducer_FindsTheQueueFull_WhileTheConsumerClearsTheSlotItNeeds(int capacity, bool range)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("This test holds an operation in flight with a hook that only Debug builds have. Here it checks nothing.");
            return;
        }

        var queue = new LockFreeBoundedQueue<object>(capacity, singleProducerSingleConsumer: true);
        for (int lap = 0; lap < 3; lap++)
        {
            for (int i = 0; i < capacity; i++)
            {
                Assert.True(queue.TryEnqueue(i));
            }

            // The consumer's hook makes the producer's call at each step of one dequeue, until it succeeds.
            var answers = new List<bool>();
            bool producing = false;
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                if (!producing && !answers.Contains(true))
                {
                    producing = true;
                    answers.Add(queue.TryEnqueue("late"));
                    producing = false;
                }
            });
            var taken = new object[1];
            try
            {
                Assert.True(range ? queue.TryDequeueRange(taken) == 1 : queue.TryDequeue(out taken[0]!));
            }
            finally
            {
                ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            }

            // Full before the first step (a range has two before it touches the head's slot) and while the slot is being
            // cleared; accepted once it is free.
            Assert.Equal(0, taken[0]);
            Assert.Equal(range ? [false, false, false, true] : [false, false, true], answers);
            for (int i = 1; i < capacity; i++)
            {
                Assert.True(queue.TryDequeue(out object? item));
                Assert.Equal(i, item);
            }

            Assert.True(queue.TryDequeue(out object? late));
            Assert.Equal("late", late);
            queue.CheckInvariants();
        }
    }

    /// <summary>
    /// An item that a peek can see is in <c>Count</c>, at every step of a single producer's enqueue: the producer moves the
    /// tail before it publishes the item. So <c>Count</c> can be one too high while an enqueue is in flight, but not too low.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ASingleProducersItem_IsCounted_AsSoonAsItCanBeSeen(int capacity)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("This test looks at an operation in flight with a hook that only Debug builds have. Here it checks nothing.");
            return;
        }

        var queue = new LockFreeBoundedQueue<object>(capacity, singleProducerSingleConsumer: true);
        for (int lap = 0; lap < 3 * capacity; lap++)
        {
            var seen = new List<(bool Item, int Count)>();
            bool looking = false;
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                if (!looking)
                {
                    looking = true;     // a peek has hook points too
                    seen.Add((queue.TryPeek(out _), queue.Count));
                    looking = false;
                }
            });
            try
            {
                Assert.True(queue.TryEnqueue(lap));
            }
            finally
            {
                ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            }

            Assert.NotEmpty(seen);
            Assert.All(seen, look => Assert.InRange(look.Count, look.Item ? 1 : 0, 1));
            Assert.Equal(1, queue.Count);
            Assert.True(queue.TryDequeue(out _));
            Assert.Equal(0, queue.Count);
        }
    }

    private static void Call(LockFreeBoundedQueue<object> queue, Waiting waiting)
    {
        switch (waiting)
        {
            case Waiting.TryEnqueue:
                queue.TryEnqueue("late");
                break;
            case Waiting.TryDequeue:
                queue.TryDequeue(out _);
                break;
            case Waiting.TryDequeueRange:
                queue.TryDequeueRange(new object[1]);
                break;
            case Waiting.TryPeek:
                queue.TryPeek(out _);
                break;
            default:
                _ = queue.IsEmpty;
                break;
        }
    }

    /// <summary>
    /// Restricts this thread to the last processor the process may use, and turns off the priority Windows adds to a
    /// thread that has just woken, which would give one of the two more than its share. The thread ends with the test.
    /// </summary>
    private static void PinToOneProcessor()
    {
        nuint allowed;
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
#pragma warning disable CA1416 // the test has checked that this is Windows
            allowed = (nuint)process.ProcessorAffinity;
#pragma warning restore CA1416
        }

        nuint last = (nuint)1 << System.Numerics.BitOperations.Log2(allowed);
        Assert.NotEqual(0u, SetThreadAffinityMask(GetCurrentThread(), last));
        Assert.True(SetThreadPriorityBoost(GetCurrentThread(), disableBoost: true));
    }

    /// <summary>The collection this class is in, which xUnit runs when no other test is running.</summary>
    [CollectionDefinition(RunsAlone, DisableParallelization = true)]
    public class RunsAloneCollection;

    private static ulong CyclesOfThisThread()
    {
        Assert.True(QueryThreadCycleTime(GetCurrentThread(), out ulong cycles));
        return cycles;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriorityBoost(nint thread, [MarshalAs(UnmanagedType.Bool)] bool disableBoost);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
}
