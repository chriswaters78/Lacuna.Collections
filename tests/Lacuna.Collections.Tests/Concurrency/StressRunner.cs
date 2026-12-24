using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>One worker thread of a stress run: its index, its own seeded random source, and when to stop.</summary>
internal sealed class StressWorker
{
    private readonly StressRunner.StopSignal _stop;
    private readonly CancellationToken _timeout;

    internal StressWorker(int index, Random random, StressRunner.StopSignal stop, CancellationToken timeout)
    {
        Index = index;
        Random = random;
        _stop = stop;
        _timeout = timeout;
    }

    /// <summary>The worker's number, 0 to the thread count less one.</summary>
    public int Index { get; }

    /// <summary>A random source seeded from the run's seed and <see cref="Index"/>.</summary>
    public Random Random { get; }

    /// <summary>Whether the run is still going (its time isn't up, and it hasn't timed out); check it between operations.</summary>
    public bool KeepRunning => !_stop.IsSet && !_timeout.IsCancellationRequested;
}

/// <summary>
/// Runs a stress test: worker threads that start together, run for a fixed time, then stop, after which the
/// test checks what they did. The seed is written to the test output, and any failure (a worker's exception, a
/// failed check, or a run that doesn't finish) is reported with it. Every run has a <see cref="Watchdog"/>: its
/// duration plus <see cref="Watchdog.DefaultLimit"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each worker gets <c>new Random(Hash(seed, index))</c>, so replaying a seed repeats every worker's choices. The
/// interleaving still depends on the scheduler, so a replay makes a rare failure likely rather than certain.
/// </para>
/// <para>
/// Environment variables: <c>LACUNA_STRESS_SEED</c> replays a seed; <c>LACUNA_STRESS_MS</c> sets the
/// duration of every run in milliseconds (for long soak runs).
/// </para>
/// </remarks>
internal static class StressRunner
{
    /// <summary>The default duration of a run.</summary>
    internal static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(300);

    internal sealed class StopSignal
    {
        private volatile bool _set;

        public bool IsSet => _set;

        public void Set() => _set = true;
    }

    /// <summary>
    /// A seed for a run: <c>LACUNA_STRESS_SEED</c> if set, otherwise a new random one.
    /// </summary>
    internal static int NewSeed() =>
        int.TryParse(Environment.GetEnvironmentVariable("LACUNA_STRESS_SEED"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed)
            ? seed
            : Random.Shared.Next();

    /// <summary>The duration to use: <c>LACUNA_STRESS_MS</c> if set, otherwise <paramref name="duration"/>.</summary>
    internal static TimeSpan Duration(TimeSpan duration) =>
        int.TryParse(Environment.GetEnvironmentVariable("LACUNA_STRESS_MS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms)
            ? TimeSpan.FromMilliseconds(ms)
            : duration;

    /// <summary>Mixes a seed and a number into a new seed, so workers and runs get unrelated random streams.</summary>
    internal static int Mix(int seed, int value)
    {
        ulong x = (uint)seed | ((ulong)(uint)value << 32);
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return (int)(x ^ (x >> 31));
    }

    /// <summary>
    /// Runs <paramref name="work"/> on <paramref name="threads"/> dedicated threads for the duration, then
    /// <paramref name="verify"/> on the calling thread. Each worker loops while <see cref="StressWorker.KeepRunning"/>.
    /// </summary>
    /// <param name="output">Where the seed and timings are written.</param>
    /// <param name="name">The scenario, for the output and failure messages.</param>
    /// <param name="threads">The number of workers.</param>
    /// <param name="work">One worker's body. Its exceptions fail the run.</param>
    /// <param name="verify">Checks the result after every worker has stopped. Its exceptions fail the run.</param>
    /// <param name="duration">How long the workers run; <see cref="DefaultDuration"/> if omitted.</param>
    /// <param name="hooks">Whether to turn on <see cref="ConcurrencyHooks"/> on the workers.</param>
    /// <param name="until">
    /// What the run must have seen before it can end, if anything: past its duration it goes on until this holds. On a
    /// busy machine a worker can wait longer than a whole run for a processor, so a check that something happened at
    /// all belongs here, not in <paramref name="verify"/>. If it never holds, the run times out.
    /// </param>
    internal static void Run(
        ITestOutputHelper output,
        string name,
        int threads,
        Action<StressWorker> work,
        Action verify,
        TimeSpan? duration = null,
        bool hooks = false,
        Func<bool>? until = null,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "")
    {
        int seed = NewSeed();
        TimeSpan length = Duration(duration ?? DefaultDuration);
        output.WriteLine($"{name}: seed {seed}, {threads} threads, {length.TotalMilliseconds:0} ms, hooks {(hooks ? "on" : "off")}. Replay with LACUNA_STRESS_SEED={seed}.");

        using Watchdog watchdog = Watchdog.Start(name, seed, length, member: member, file: file);
        var stop = new StopSignal();
        var errors = new Exception?[threads];
        int ready = 0;
        var go = new ManualResetEventSlim();
        var workers = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            int index = i;
            var worker = new StressWorker(index, new Random(Mix(seed, index)), stop, watchdog.Token);
            workers[i] = watchdog.Worker($"{name} worker {index}", () =>
            {
                try
                {
                    if (hooks)
                    {
                        ConcurrencyHooks.EnableForCurrentThread(Mix(seed, ~index));
                    }

                    Interlocked.Increment(ref ready);
                    go.Wait(watchdog.Token);
                    work(worker);
                }
                catch (Exception e) when (!watchdog.Expired)
                {
                    errors[index] = e;
                    stop.Set();
                }
                finally
                {
                    ConcurrencyHooks.DisableForCurrentThread();
                }
            });
            workers[i].Start();
        }

        watchdog.SpinUntil(() => Volatile.Read(ref ready) == threads, "its workers were starting");
        var clock = Stopwatch.StartNew();
        go.Set();
        watchdog.Sleep(length);
        if (until is not null)
        {
            // A worker that throws sets the stop signal, and its exception is the failure to report.
            watchdog.SpinUntil(() => stop.IsSet || until(), "it hadn't yet seen what it must see to end");
        }

        stop.Set();
        watchdog.Join(workers);

        output.WriteLine($"{name}: stopped after {clock.ElapsedMilliseconds} ms.");
        Exception? failed = errors.FirstOrDefault(e => e is not null);
        if (failed is not null)
        {
            int index = Array.IndexOf(errors, failed);
            throw new StressFailureException(name, seed, $"worker {index} threw {failed.GetType().Name}: {failed.Message}", failed);
        }

        try
        {
            verify();
        }
        catch (Exception e)
        {
            throw new StressFailureException(name, seed, $"the check after the run failed: {e.Message}", e);
        }
    }
}

/// <summary>A stress run failed. The message carries the seed to replay it with.</summary>
internal sealed class StressFailureException(string name, int seed, string what, Exception? inner)
    : Exception($"{name} failed with seed {seed} (replay with LACUNA_STRESS_SEED={seed}): {what}", inner);
