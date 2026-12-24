using System.Reflection;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// The <c>LockFree</c> prefix is a promise: no type that carries it, and no internal helper one calls, takes a
/// lock. These tests read the IL to check it, and check that the reader itself finds locks where there are some.
/// </summary>
public class LockFreeConventionTests
{
    /// <summary>Every public or internal type in the library whose name starts with <c>LockFree</c>.</summary>
    private static Type[] LockFreeTypes() =>
        [.. typeof(DisjointSet<>).Assembly.GetTypes().Where(t => t.DeclaringType is null && t.Name.StartsWith("LockFree", StringComparison.Ordinal))];

    [Fact]
    public void LockFreeTypes_AndTheSharedPieces_TakeNoLocks()
    {
        Type[] roots = [.. LockFreeTypes(), typeof(StripedCounter), typeof(Backoff), typeof(ConcurrencyHooks), typeof(HashMixer), typeof(ThreadRandom), typeof(ContentionHint)];
        Assert.Empty(LockCallScanner.FindLockCalls(roots));
    }

    [Fact]
    public void TheScan_CoversEveryLockFreeType()
    {
        Type[] scanned = LockFreeTypes();
        Assert.Contains(typeof(LockFreeBoundedQueue<>), scanned);
        Assert.Contains(typeof(LockFreeHashSet<>), scanned);
        Assert.Contains(typeof(LockFreeDictionary<,>), scanned);
        Assert.Contains(typeof(LockFreeStack<>), scanned);
        Assert.Contains(typeof(LockFreeQueue<>), scanned);
    }

    /// <summary>
    /// Every thread a test makes comes from <see cref="Watchdog.Worker"/>, so every multi-threaded test has a time
    /// limit and leaves no threads behind. The stress and linearizability runners make theirs that way; a test that
    /// makes its own must too.
    /// </summary>
    [Fact]
    public void OnlyTheWatchdog_StartsThreads_InTheTests()
    {
        static bool StartsThreads(MethodBase callee) => callee.DeclaringType is { } type && (
            (type == typeof(Thread) && callee.IsConstructor)
            || type == typeof(ThreadPool)
            || type == typeof(Parallel)
            || type == typeof(TaskFactory)
            || (type == typeof(Task) && callee.Name is "Run" or "Factory"));

        string[] found =
        [
            .. typeof(LockFreeConventionTests).Assembly.GetTypes()
                .Where(t => t.DeclaringType is null && t != typeof(Watchdog))
                .SelectMany(t => LockCallScanner.FindDirectCalls(t, StartsThreads)),
        ];
        Assert.True(found.Length == 0, "Make threads with Watchdog.Worker: " + string.Join("; ", found));
        Assert.NotEmpty(LockCallScanner.FindDirectCalls(typeof(Watchdog), StartsThreads));
    }

    [Fact]
    public void Scanner_FindsLockStatements()
    {
        IReadOnlyList<string> found = LockCallScanner.FindLockCalls([typeof(LocksAnObject), typeof(LocksALock)]);
        Assert.Contains(found, line => line.Contains("Monitor.Enter", StringComparison.Ordinal));
        Assert.Contains(found, line => line.Contains("Scope.Dispose", StringComparison.Ordinal) || line.Contains("Lock.EnterScope", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_FindsSpinLocksMutexesAndSemaphores()
    {
        IReadOnlyList<string> found = LockCallScanner.FindLockCalls([typeof(UsesOtherLocks)]);
        Assert.Contains(found, line => line.Contains("SpinLock.Enter", StringComparison.Ordinal));
        Assert.Contains(found, line => line.Contains("SemaphoreSlim.Wait", StringComparison.Ordinal));
        Assert.Contains(found, line => line.Contains("Mutex..ctor", StringComparison.Ordinal));
        Assert.Contains(found, line => line.Contains("WaitHandle.WaitOne", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_FollowsCallsIntoTheSameAssembly_AndIntoLambdas()
    {
        Assert.Contains(LockCallScanner.FindLockCalls([typeof(CallsAHelperThatLocks)]), line => line.Contains("Monitor.Enter", StringComparison.Ordinal));
        Assert.Contains(LockCallScanner.FindLockCalls([typeof(LocksInALambda)]), line => line.Contains("Monitor.Enter", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_PassesLockFreeCode() =>
        Assert.Empty(LockCallScanner.FindLockCalls([typeof(LockFreeCounterForScanner)]));

    private sealed class LocksAnObject
    {
        private readonly object _gate = new();
        private int _value;

        public void Increment()
        {
            lock (_gate)
            {
                _value++;
            }
        }
    }

    private sealed class LocksALock
    {
        private readonly Lock _gate = new();
        private int _value;

        public void Increment()
        {
            lock (_gate)
            {
                _value++;
            }
        }
    }

    private sealed class UsesOtherLocks
    {
        private SpinLock _spin = new(enableThreadOwnerTracking: false);
        private readonly SemaphoreSlim _semaphore = new(1);

        public void Spin()
        {
            bool taken = false;
            _spin.Enter(ref taken);
            _spin.Exit();
        }

        public void Semaphore()
        {
            _semaphore.Wait();
            _semaphore.Release();
        }

        public static void Mutex()
        {
            using var mutex = new Mutex();
            mutex.WaitOne();
        }
    }

    private static class Helper
    {
        private static readonly object s_gate = new();

        public static void Locked()
        {
            lock (s_gate)
            {
            }
        }
    }

    private sealed class CallsAHelperThatLocks
    {
        public static void Run() => Helper.Locked();
    }

    private sealed class LocksInALambda
    {
        public static Action Make()
        {
            object gate = new();
            return () =>
            {
                lock (gate)
                {
                }
            };
        }
    }

    private sealed class LockFreeCounterForScanner
    {
        private long _value;

        public long Increment()
        {
            var backoff = default(Backoff);
            while (true)
            {
                long current = Volatile.Read(ref _value);
                if (Interlocked.CompareExchange(ref _value, current + 1, current) == current)
                {
                    return current + 1;
                }

                backoff.Spin();
            }
        }
    }
}
