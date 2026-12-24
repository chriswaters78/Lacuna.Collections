using System.Globalization;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// The time limit of one multi-threaded test: every wait the test makes, on its own thread or a worker's, ends when
/// the limit passes, and the test then fails with a message naming it, instead of hanging the run.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="StressRunner"/> and <see cref="LinearizabilityRunner"/> start one for every run, so every stress and
/// linearizability test has a limit without saying so. A test that makes its own threads starts one with
/// <see cref="Start"/>, makes its threads with <see cref="Worker"/>, and waits through <see cref="Wait(Barrier)"/>,
/// <see cref="Join"/> and <see cref="Sleep"/>.
/// </para>
/// <para>
/// When the limit passes, <see cref="Token"/> is cancelled. Workers waiting at a barrier or spinning on
/// <see cref="Expired"/> leave. A worker stuck inside the library (a livelock, or a wait for a wakeup that never
/// comes) is stopped at its next <see cref="ConcurrencyHooks.Point"/> or <see cref="Backoff"/> spin, which throw
/// once the token is cancelled. Those exist in a Debug build of the library only: in Release a worker stuck in the
/// library can't be stopped. It is then left at the lowest priority, the failure says so, and every later
/// watchdog in the process fails at once, naming the test that left it, rather than run beside it.
/// </para>
/// <para>
/// The limit is <see cref="DefaultLimit"/>, two minutes, on top of a stress run's own duration. The slowest of
/// these tests takes under 3 s in a Debug build on 16 processors, so the limit allows for a machine 40 times
/// slower. <c>LACUNA_TEST_TIMEOUT_S</c> sets it in seconds.
/// </para>
/// </remarks>
internal sealed class Watchdog : IDisposable
{
    /// <summary>The limit of a run, beyond any time it is meant to take: <c>LACUNA_TEST_TIMEOUT_S</c> or 120 s.</summary>
    internal static TimeSpan DefaultLimit =>
        int.TryParse(Environment.GetEnvironmentVariable("LACUNA_TEST_TIMEOUT_S"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) && s > 0
            ? TimeSpan.FromSeconds(s)
            : TimeSpan.FromSeconds(120);

    /// <summary>How long stopped workers get to leave before they count as stuck.</summary>
    private static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(10);

    private static readonly Lock s_strandedLock = new();
    private static (string Test, Thread[] Threads)? s_stranded;

    private readonly CancellationTokenSource _expiry;
    private readonly List<Thread> _workers = [];
    private readonly TimeSpan _limit;
    private readonly int _seed;
    private readonly DateTime _deadline;
    private int _stuck = -1;
    private (string Worker, Exception Error)? _failure;

    private Watchdog(string test, int seed, TimeSpan limit)
    {
        Test = test;
        _seed = seed;
        _limit = limit;
        _deadline = DateTime.UtcNow + limit;
        _expiry = new CancellationTokenSource(limit);
    }

    /// <summary>The test and scenario, as failure messages name them.</summary>
    public string Test { get; }

    /// <summary>Cancelled when the limit passes, or when the watchdog is disposed.</summary>
    public CancellationToken Token => _expiry.Token;

    /// <summary>Whether the limit has passed (or the test has ended).</summary>
    public bool Expired => _expiry.IsCancellationRequested;

    /// <summary>
    /// Starts the limit of one test. Fails at once if an earlier test left threads it couldn't stop.
    /// </summary>
    /// <param name="scenario">What is running, added to the test's name in messages.</param>
    /// <param name="seed">The run's seed, for the replay hint.</param>
    /// <param name="extra">Time the test is meant to take, added to the limit.</param>
    /// <param name="limit">The limit, if not <see cref="DefaultLimit"/>: for the watchdog's own tests.</param>
    /// <param name="member">Filled in by the compiler: the test method.</param>
    /// <param name="file">Filled in by the compiler: the test's file, named after its class.</param>
    public static Watchdog Start(
        string scenario,
        int seed,
        TimeSpan extra = default,
        TimeSpan? limit = null,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "")
    {
        string test = $"{Path.GetFileNameWithoutExtension(file)}.{member} ({scenario})";
        lock (s_strandedLock)
        {
            if (s_stranded is { } stranded)
            {
                int alive = stranded.Threads.Count(t => t.IsAlive);
                if (alive > 0)
                {
                    throw new InvalidOperationException(
                        $"{test} was not run: {stranded.Test} timed out and left {alive} worker thread(s) running that couldn't be stopped. Fix that test first.");
                }

                s_stranded = null;
            }
        }

        return new Watchdog(test, seed, extra + (limit ?? DefaultLimit));
    }

    /// <summary>
    /// Makes a background worker thread, not yet started, whose library calls stop once the limit passes. An
    /// <see cref="OperationCanceledException"/> from that is swallowed: the test's own thread reports the timeout.
    /// Any other exception is kept, and <see cref="Join"/> fails with it.
    /// </summary>
    public Thread Worker(string name, Action body)
    {
        CancellationToken token = Token;
        var thread = new Thread(() =>
        {
            ConcurrencyHooks.StopCurrentThreadOn(token);
            try
            {
                body();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                lock (_workers)
                {
                    _failure ??= (name, e);
                }
            }
            finally
            {
                ConcurrencyHooks.StopCurrentThreadOn(default);
            }
        })
        {
            IsBackground = true,
            Name = name,
        };

        lock (_workers)
        {
            _workers.Add(thread);
        }

        return thread;
    }

    /// <summary>Signals <paramref name="barrier"/> and waits for the other participants, up to the limit.</summary>
    public void Wait(Barrier barrier)
    {
        try
        {
            barrier.SignalAndWait(Token);
        }
        catch (OperationCanceledException)
        {
            throw Timeout("its threads were waiting at a barrier");
        }
    }

    /// <summary>
    /// Waits for every thread to finish, up to the limit, then fails if one of the watchdog's workers threw.
    /// </summary>
    public void Join(IEnumerable<Thread> threads)
    {
        foreach (Thread thread in threads)
        {
            if (!thread.Join(Remaining()))
            {
                throw Timeout($"'{thread.Name}' was still running");
            }
        }

        lock (_workers)
        {
            if (_failure is var (worker, error))
            {
                throw new StressFailureException(Test, _seed, $"'{worker}' threw {error.GetType().Name}: {error.Message}", error);
            }
        }
    }

    /// <summary>Waits for <paramref name="time"/>, failing if the limit passes first.</summary>
    public void Sleep(TimeSpan time)
    {
        if (Token.WaitHandle.WaitOne(time))
        {
            throw Timeout("it was running");
        }
    }

    /// <summary>Spins until <paramref name="condition"/> holds, failing if the limit passes first.</summary>
    public void SpinUntil(Func<bool> condition, string what)
    {
        var spin = default(SpinWait);
        while (!condition())
        {
            if (Expired)
            {
                throw Timeout(what);
            }

            spin.SpinOnce();
        }
    }

    /// <summary>
    /// Stops the workers and builds the failure: the test, the limit, the seed, what it was doing, and whether its
    /// workers stopped.
    /// </summary>
    public StressFailureException Timeout(string what)
    {
        string workers = StopWorkers() switch
        {
            0 => "Its workers have stopped.",
            int stuck when ConcurrencyHooks.IsCompiledIn =>
                $"{stuck} worker(s) didn't stop within {StopGrace.TotalSeconds:0} s: they are stuck somewhere with no hook point. They were left at the lowest priority, and later tests in this run will not start.",
            int stuck =>
                $"{stuck} worker(s) are stuck in the library and can't be stopped in a Release build, which has no hook points: they were left at the lowest priority, and later tests in this run will not start. A Debug build stops them.",
        };
        return new StressFailureException(Test, _seed, $"timed out after {_limit.TotalSeconds:0} s while {what} (a deadlock, livelock or lost wakeup?). {workers}", null);
    }

    /// <summary>Ends the test's limit: cancels <see cref="Token"/>, so any worker still waiting leaves.</summary>
    public void Dispose()
    {
        StopWorkers();
        _expiry.Dispose();
    }

    private TimeSpan Remaining() => Expired ? TimeSpan.Zero : Max(_deadline - DateTime.UtcNow, TimeSpan.Zero);

    /// <summary>Cancels the token and gives the workers <see cref="StopGrace"/> to leave; returns how many didn't.</summary>
    private int StopWorkers()
    {
        if (_stuck >= 0)
        {
            return _stuck;
        }

        _expiry.Cancel();
        Thread[] workers;
        lock (_workers)
        {
            workers = [.. _workers.Where(t => t.ThreadState != ThreadState.Unstarted)];
        }

        DateTime until = DateTime.UtcNow + StopGrace;
        Thread[] stuck = [.. workers.Where(t => !t.Join(Max(until - DateTime.UtcNow, TimeSpan.Zero)))];
        if (stuck.Length > 0)
        {
            foreach (Thread thread in stuck)
            {
                try
                {
                    thread.Priority = ThreadPriority.Lowest;
                }
                catch (ThreadStateException)
                {
                    // It ended after all.
                }
            }

            lock (s_strandedLock)
            {
                s_stranded ??= (Test, stuck);
            }
        }

        _stuck = stuck.Count(t => t.IsAlive);
        return _stuck;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
