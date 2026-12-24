using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>The outcome of many short linearizability runs.</summary>
/// <param name="Runs">The number of histories recorded and checked.</param>
/// <param name="Violations">How many of them weren't linearizable.</param>
/// <param name="FirstViolation">The first history that wasn't, formatted, or <see langword="null"/>.</param>
/// <param name="Seed">The seed of the whole set of runs.</param>
internal sealed record LinearizabilityReport(int Runs, int Violations, string? FirstViolation, int Seed);

/// <summary>
/// Records many short concurrent histories of a fresh object each, and checks each one with
/// <see cref="LinearizabilityChecker"/>.
/// </summary>
/// <remarks>
/// The same worker threads are used for every run. Before each run they wait at a barrier, then spin on a shared
/// flag, so they start their operations within a few hundred nanoseconds of each other. With hooks on, the
/// workers' <see cref="ConcurrencyHooks.Point"/> calls yield and spin at random, which spreads each operation's
/// steps out and makes overlaps, and so rare interleavings, common. The seed is logged as by
/// <see cref="StressRunner"/>, and <c>LACUNA_STRESS_SEED</c> replays it. The whole set of runs has one
/// <see cref="Watchdog"/>.
/// </remarks>
internal static class LinearizabilityRunner
{
    /// <summary>
    /// Runs <paramref name="runs"/> histories of <paramref name="threads"/> threads doing
    /// <paramref name="opsPerThread"/> operations each on an object from <paramref name="create"/>.
    /// </summary>
    /// <param name="output">Where the seed and summary are written.</param>
    /// <param name="name">The scenario.</param>
    /// <param name="threads">Threads per history.</param>
    /// <param name="opsPerThread">Operations per thread per history.</param>
    /// <param name="runs">The number of histories.</param>
    /// <param name="create">Makes the object under test, and its state before the run, for one run.</param>
    /// <param name="operate">Performs one random operation on the object and returns it with its result.</param>
    /// <param name="check">Returns whether one history of the given object is linearizable.</param>
    /// <param name="hooks">Whether to turn on <see cref="ConcurrencyHooks"/> on the workers.</param>
    public static LinearizabilityReport Run<TSut, TOp>(
        ITestOutputHelper output,
        string name,
        int threads,
        int opsPerThread,
        int runs,
        Func<Random, TSut> create,
        Func<TSut, Random, int, TOp> operate,
        Func<TSut, Operation<TOp>[], bool> check,
        bool hooks = true,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "")
    {
        int seed = StressRunner.NewSeed();
        output.WriteLine($"{name}: seed {seed}, {runs} runs of {threads} threads x {opsPerThread} operations, hooks {(hooks ? "on" : "off")}. Replay with LACUNA_STRESS_SEED={seed}.");

        using Watchdog watchdog = Watchdog.Start(name, seed, member: member, file: file);
        var recorder = new HistoryRecorder<TOp>(threads);
        var barrier = new Barrier(threads + 1);
        int go = -1;
        TSut sut = default!;
        int currentRun = 0;
        var errors = new Exception?[threads];

        var workers = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            int index = i;
            workers[i] = watchdog.Worker($"{name} worker {index}", () =>
            {
                if (hooks)
                {
                    ConcurrencyHooks.EnableForCurrentThread(StressRunner.Mix(seed, ~index));
                }

                try
                {
                    while (true)
                    {
                        barrier.SignalAndWait(watchdog.Token);
                        int run = Volatile.Read(ref currentRun);
                        if (run < 0)
                        {
                            return;
                        }

                        var random = new Random(StressRunner.Mix(StressRunner.Mix(seed, run), index));
                        SpinWait.SpinUntil(() => Volatile.Read(ref go) == run || watchdog.Expired);
                        watchdog.Token.ThrowIfCancellationRequested();
                        for (int op = 0; op < opsPerThread; op++)
                        {
                            long invoke = recorder.Invoke();
                            TOp result = operate(sut, random, index);
                            recorder.Respond(index, invoke, result);
                        }

                        barrier.SignalAndWait(watchdog.Token);
                    }
                }
                catch (Exception e) when (!watchdog.Expired)
                {
                    errors[index] = e;
                    barrier.RemoveParticipant();
                }
                finally
                {
                    ConcurrencyHooks.DisableForCurrentThread();
                }
            });
            workers[i].Start();
        }

        int violations = 0;
        string? first = null;
        for (int run = 0; run < runs; run++)
        {
            recorder.Reset();
            sut = create(new Random(StressRunner.Mix(seed, ~run)));
            Volatile.Write(ref currentRun, run);
            watchdog.Wait(barrier);      // workers read the run number
            Volatile.Write(ref go, run); // and start together
            watchdog.Wait(barrier);      // workers have finished the run
            ThrowIfFailed(name, seed, errors);

            Operation<TOp>[] history = recorder.ToHistory();
            if (!check(sut, history))
            {
                violations++;
                first ??= $"run {run}:{Environment.NewLine}{HistoryRecorder<TOp>.Format(history)}";
            }
        }

        // The workers are waiting at the barrier for the next run: let them see -1 and leave. On any failure above,
        // disposing the watchdog stops them instead.
        Volatile.Write(ref currentRun, -1);
        watchdog.Wait(barrier);
        watchdog.Join(workers);
        barrier.Dispose();

        output.WriteLine($"{name}: {violations} of {runs} histories not linearizable.");
        if (first is not null)
        {
            output.WriteLine($"First: {first}");
        }

        return new LinearizabilityReport(runs, violations, first, seed);
    }

    /// <summary>Fails with the seed and the first history that wasn't linearizable, if there was one.</summary>
    public static void AssertLinearizable(this LinearizabilityReport report, string name)
    {
        if (report.Violations != 0)
        {
            throw new StressFailureException(
                name,
                report.Seed,
                $"{report.Violations} of {report.Runs} histories were not linearizable. First, {report.FirstViolation}",
                null);
        }
    }

    private static void ThrowIfFailed(string name, int seed, Exception?[] errors)
    {
        Exception? failed = errors.FirstOrDefault(e => e is not null);
        if (failed is not null)
        {
            throw new StressFailureException(name, seed, $"a worker threw {failed.GetType().Name}: {failed.Message}", failed);
        }
    }
}
