using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>Tests of the internal pieces the lock-free types share, and of the stress runner itself.</summary>
public class SharedPiecesTests(ITestOutputHelper output)
{
    [Fact]
    public void PaddedHeadAndTail_PutsEachIndexOnItsOwnLine()
    {
        var padded = default(PaddedHeadAndTail);
        long head = Unsafe.ByteOffset(ref Unsafe.As<PaddedHeadAndTail, byte>(ref padded), ref Unsafe.As<long, byte>(ref padded.Head));
        long tail = Unsafe.ByteOffset(ref Unsafe.As<PaddedHeadAndTail, byte>(ref padded), ref Unsafe.As<long, byte>(ref padded.Tail));

        Assert.Equal(CacheLine.Size, head);
        Assert.Equal(2 * CacheLine.Size, tail);
        Assert.Equal(3 * CacheLine.Size, Unsafe.SizeOf<PaddedHeadAndTail>());
        Assert.Equal(CacheLine.Size, Unsafe.SizeOf<PaddedTotals>());
    }

    [Fact]
    public void StripedCounter_SingleThread_IsExact_AndUsesNoCells()
    {
        var counter = new StripedCounter();
        for (int i = 0; i < 1000; i++)
        {
            counter.Increment();
        }

        counter.Decrement();
        counter.Add(-500);
        counter.Add(10);
        Assert.Equal(509, counter.Sum());
        Assert.Equal(0, counter.CellsInUse);
    }

    [Fact]
    public void StripedCounter_ManyThreads_IsExactOnceTheyStop_AndSpreadsOverCells()
    {
        var counter = new StripedCounter();
        long[] perThread = new long[8];
        StressRunner.Run(
            output,
            "Striped counter",
            threads: perThread.Length,
            worker =>
            {
                long mine = 0;
                while (worker.KeepRunning)
                {
                    int delta = worker.Random.Next(-3, 10);
                    counter.Add(delta);
                    mine += delta;
                }

                perThread[worker.Index] = mine;
            },
            () =>
            {
                Assert.Equal(perThread.Sum(), counter.Sum());
                output.WriteLine($"Cells in use: {counter.CellsInUse} of {StripedCounter.MaxCells}.");
                if (Environment.ProcessorCount > 1)
                {
                    Assert.InRange(counter.CellsInUse, 2, StripedCounter.MaxCells);
                }
            });
    }

    [Fact]
    public void StripedCounter_OfIncrementsAndMatchingDecrements_IsNeverNegativeOnceSettled()
    {
        // Each thread increments, then decrements what it added, so the true value never goes below zero.
        // Sum() reads cells one by one, so a reading taken while threads run can be off (D3); the test only
        // asks that it ends exact. The sum's sign while running is reported, not asserted.
        var counter = new StripedCounter();
        long negativeReadings = 0;
        StressRunner.Run(
            output,
            "Striped counter, balanced",
            threads: 6,
            worker =>
            {
                while (worker.KeepRunning)
                {
                    if (worker.Index == 0)
                    {
                        if (counter.Sum() < 0)
                        {
                            negativeReadings++;
                        }

                        continue;
                    }

                    counter.Increment();
                    counter.Decrement();
                }
            },
            () =>
            {
                Assert.Equal(0, counter.Sum());
                output.WriteLine($"Readings below zero while running: {negativeReadings}.");
            });
    }

    [Fact]
    public void Backoff_SpinsAndSnoozesWithoutHanging()
    {
        var backoff = default(Backoff);
        for (int i = 0; i < 50; i++)
        {
            backoff.Spin();
            backoff.Snooze();
        }
    }

    [Fact]
    public void ConcurrencyHooks_AreCompiledIntoDebugBuildsOnly_AndArePerThread()
    {
#if DEBUG
        Assert.True(ConcurrencyHooks.IsCompiledIn);
#endif
        Assert.False(ConcurrencyHooks.IsEnabledOnCurrentThread);
        ConcurrencyHooks.EnableForCurrentThread(42);
        try
        {
            Assert.True(ConcurrencyHooks.IsEnabledOnCurrentThread);
            bool elsewhere = true;
            using var watchdog = Watchdog.Start("another thread", 0);
            var other = watchdog.Worker("other", () => elsewhere = ConcurrencyHooks.IsEnabledOnCurrentThread);
            other.Start();
            watchdog.Join([other]);
            Assert.False(elsewhere);

            for (int i = 0; i < 1000; i++)
            {
                ConcurrencyHooks.Point();
            }
        }
        finally
        {
            ConcurrencyHooks.DisableForCurrentThread();
        }

        Assert.False(ConcurrencyHooks.IsEnabledOnCurrentThread);
    }

    [Fact]
    public void StressRunner_ReportsTheSeed_WhenAWorkerThrows()
    {
        var failure = Assert.Throws<StressFailureException>(() => StressRunner.Run(
            output,
            "Failing run",
            threads: 2,
            worker =>
            {
                if (worker.Index == 1)
                {
                    throw new InvalidOperationException("boom");
                }

                while (worker.KeepRunning)
                {
                    Thread.Yield();
                }
            },
            () => { },
            TimeSpan.FromMilliseconds(50)));

        Assert.Contains("LACUNA_STRESS_SEED=", failure.Message, StringComparison.Ordinal);
        Assert.Contains("worker 1 threw InvalidOperationException: boom", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StressRunner_ReportsTheSeed_WhenTheCheckFails()
    {
        var failure = Assert.Throws<StressFailureException>(() => StressRunner.Run(
            output,
            "Failing check",
            threads: 1,
            _ => { },
            () => Assert.Fail("nope"),
            TimeSpan.FromMilliseconds(10)));

        Assert.Contains("the check after the run failed", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StressRunner_GoesOnPastItsDuration_UntilItHasSeenWhatItMust()
    {
        // The worker is as late as one that waited for a processor for longer than the whole run.
        bool seen = false;
        StressRunner.Run(
            output,
            "Late worker",
            threads: 1,
            worker =>
            {
                Thread.Sleep(StressRunner.Duration(TimeSpan.FromMilliseconds(10)) + TimeSpan.FromMilliseconds(200));
                if (worker.KeepRunning)
                {
                    Volatile.Write(ref seen, true);
                }
            },
            () => Assert.True(seen, "The run ended before its worker had started."),
            TimeSpan.FromMilliseconds(10),
            until: () => Volatile.Read(ref seen));
    }

    [Fact]
    public void StressRunner_ReportsAWorkersException_WhileItWaitsForWhatItMustSee()
    {
        var failure = Assert.Throws<StressFailureException>(() => StressRunner.Run(
            output,
            "Failing run that never sees it",
            threads: 1,
            _ => throw new InvalidOperationException("boom"),
            () => { },
            TimeSpan.FromMilliseconds(10),
            until: () => false));

        Assert.Contains("worker 0 threw InvalidOperationException: boom", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StressRunner_GivesEachWorkerAReplayableRandomStream()
    {
        Assert.Equal(StressRunner.Mix(123, 4), StressRunner.Mix(123, 4));
        Assert.NotEqual(StressRunner.Mix(123, 4), StressRunner.Mix(123, 5));
        Assert.NotEqual(StressRunner.Mix(123, 4), StressRunner.Mix(124, 4));
    }

    [Fact]
    public void Watchdog_FailsAWaitThatNeverEnds_NamingTheTest_AndStopsItsWorkers()
    {
        // The worker never reaches the barrier: the test's wait must fail at the limit, and the worker, which waits on
        // the watchdog's token, must be gone afterwards.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var barrier = new Barrier(2);
        using var watchdog = Watchdog.Start("a barrier nobody reaches", 7, limit: TimeSpan.FromSeconds(1));
        Thread worker = watchdog.Worker("sleeper", () => watchdog.Token.WaitHandle.WaitOne());
        worker.Start();

        StressFailureException failure = Assert.Throws<StressFailureException>(() => watchdog.Wait(barrier));

        output.WriteLine(failure.Message);
        Assert.StartsWith("SharedPiecesTests.Watchdog_FailsAWaitThatNeverEnds_NamingTheTest_AndStopsItsWorkers (a barrier nobody reaches) failed with seed 7", failure.Message, StringComparison.Ordinal);
        Assert.Contains("timed out after 1 s while its threads were waiting at a barrier", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Its workers have stopped.", failure.Message, StringComparison.Ordinal);
        Assert.False(worker.IsAlive);
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void Watchdog_StopsAWorkerLivelockedInTheLibrary_InDebugBuilds()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            // In Release nothing can stop it, so the test would strand a thread: see Watchdog.
            output.WriteLine("Release build of the library: no hook points to stop a worker at.");
            return;
        }

        // A worker retrying forever, as a livelocked compare-and-swap loop does: only the library's backoff and hook
        // points are left to stop it.
        using var watchdog = Watchdog.Start("a retry loop that never succeeds", 0, limit: TimeSpan.FromSeconds(1));
        Thread worker = watchdog.Worker("retrier", () =>
        {
            var backoff = default(Backoff);
            while (true)
            {
                ConcurrencyHooks.Point();
                backoff.Spin();
            }
        });
        worker.Start();

        StressFailureException failure = Assert.Throws<StressFailureException>(() => watchdog.Join([worker]));

        output.WriteLine(failure.Message);
        Assert.Contains("timed out after 1 s while 'retrier' was still running", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Its workers have stopped.", failure.Message, StringComparison.Ordinal);
        Assert.False(worker.IsAlive);
    }

    [Fact]
    public void Watchdog_ReportsAWorkersException_OnJoin()
    {
        using var watchdog = Watchdog.Start("a worker that throws", 0);
        Thread worker = watchdog.Worker("thrower", () => throw new InvalidOperationException("boom"));
        worker.Start();

        StressFailureException failure = Assert.Throws<StressFailureException>(() => watchdog.Join([worker]));

        Assert.Contains("'thrower' threw InvalidOperationException: boom", failure.Message, StringComparison.Ordinal);
    }
}
