using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Test-only race widening. The lock-free algorithms call <see cref="Point"/> between their steps; on a thread
/// that a test has enabled, it does nothing, spins, or yields, at random. Rare interleavings, such as a thread
/// stalling between claiming a slot and writing it, then happen often.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Point"/> is <see cref="ConditionalAttribute">conditional</see> on <c>DEBUG</c>, so the compiler
/// removes the calls from a Release build of the library: shipped code never pays for it. In a Debug build it
/// costs one thread-static read on threads that haven't enabled it.
/// </para>
/// <para>
/// Enabling is per thread, so a stress test widens races on its own worker threads only, and tests running
/// alongside it are unaffected.
/// </para>
/// <para>
/// A test's watchdog can also give a worker thread a stop token (<see cref="StopCurrentThreadOn"/>). Once it is
/// cancelled, the thread's next <see cref="Point"/>, or its next <see cref="Backoff"/> spin, throws
/// <see cref="OperationCanceledException"/>, so a worker caught in a livelock or a wait that never ends leaves the
/// library and the test can fail instead of hanging. Like the rest, this is Debug only.
/// </para>
/// <para>
/// Two hooks make one chosen thing happen instead of many random ones. <see cref="CallAtPointsOnCurrentThread"/> runs
/// a test's own code at each <see cref="Point"/>, which can hold an operation in flight for as long as the test needs.
/// <see cref="FailNextAllocationOnCurrentThread"/> makes the thread's next <see cref="AllocationPoint"/> throw
/// <see cref="OutOfMemoryException"/>, as the allocation after it could.
/// </para>
/// <para>
/// <see cref="PretendProcessorOnCurrentThread"/> makes a thread's writes count in a striped counter's cell of the test's
/// choice, so that a test can change one cell just after it was read and another just before.
/// </para>
/// </remarks>
internal static class ConcurrencyHooks
{
    /// <summary>The random state of this thread's perturbation; 0 when hooks are off on this thread.</summary>
    [ThreadStatic]
    private static uint t_state;

    /// <summary>When cancelled, the current thread's next <see cref="Point"/> or <see cref="CheckStop"/> throws.</summary>
    [ThreadStatic]
    private static CancellationToken t_stop;

    /// <summary>What a test runs at each of this thread's <see cref="Point"/> calls, or null.</summary>
    [ThreadStatic]
    private static Action? t_atPoint;

    /// <summary>Which of this thread's <see cref="AllocationPoint"/> calls throws: 1 for the next, 0 for none.</summary>
    [ThreadStatic]
    private static int t_failAllocation;

    /// <summary>One more than the processor this thread pretends to run on; 0 for the real one.</summary>
    [ThreadStatic]
    private static int t_processor;

    /// <summary>
    /// Whether hooks are on, a stop token is set or a test's code is to be called: the one thread-static
    /// <see cref="Point"/> reads.
    /// </summary>
    [ThreadStatic]
    private static bool t_active;

    /// <summary>
    /// Whether <see cref="Point"/> calls are compiled into this build of the library (Debug builds only).
    /// </summary>
    internal static bool IsCompiledIn
    {
        get
        {
#if DEBUG
            return true;
#else
            return false;
#endif
        }
    }

    /// <summary>Whether hooks are on for the current thread.</summary>
    internal static bool IsEnabledOnCurrentThread => t_state != 0;

    /// <summary>Turns hooks on for the current thread, with a seed for their random choices.</summary>
    internal static void EnableForCurrentThread(int seed)
    {
        t_state = (uint)seed * 0x9E3779B9u | 1;
        t_active = true;
    }

    /// <summary>Turns hooks off for the current thread. A stop token stays.</summary>
    internal static void DisableForCurrentThread()
    {
        t_state = 0;
        t_active = t_stop.CanBeCanceled || t_atPoint is not null;
    }

    /// <summary>
    /// Makes the current thread's hook points throw <see cref="OperationCanceledException"/> once
    /// <paramref name="token"/> is cancelled; <see langword="default"/> removes the token. Effective in Debug builds
    /// of the library only.
    /// </summary>
    internal static void StopCurrentThreadOn(CancellationToken token)
    {
        t_stop = token;
        t_active = t_state != 0 || token.CanBeCanceled || t_atPoint is not null;
    }

    /// <summary>
    /// Runs <paramref name="action"/> at each of the current thread's hook points, before any random step;
    /// <see langword="null"/> removes it. Effective in Debug builds of the library only.
    /// </summary>
    internal static void CallAtPointsOnCurrentThread(Action? action)
    {
        t_atPoint = action;
        t_active = t_state != 0 || t_stop.CanBeCanceled || action is not null;
    }

    /// <summary>
    /// Makes the current thread's next <see cref="AllocationPoint"/> throw <see cref="OutOfMemoryException"/>, once;
    /// <see langword="false"/> takes that back. Effective in Debug builds of the library only.
    /// </summary>
    /// <param name="fail">Whether one is to fail.</param>
    /// <param name="skip">How many to let through first.</param>
    internal static void FailNextAllocationOnCurrentThread(bool fail = true, int skip = 0) => t_failAllocation = fail ? skip + 1 : 0;

    /// <summary>Whether <see cref="FailNextAllocationOnCurrentThread"/> is still waiting for an allocation to fail.</summary>
    internal static bool IsAllocationFailurePendingOnCurrentThread => t_failAllocation != 0;

    /// <summary>
    /// Makes <see cref="CurrentProcessorId"/> return <paramref name="processor"/> on this thread; <see langword="null"/>
    /// takes that back. Effective in Debug builds of the library only.
    /// </summary>
    internal static void PretendProcessorOnCurrentThread(int? processor) => t_processor = processor + 1 ?? 0;

    /// <summary>
    /// <see cref="Thread.GetCurrentProcessorId"/>, unless a test has chosen another answer for this thread. In a Release
    /// build it is that call and nothing else.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int CurrentProcessorId()
    {
#if DEBUG
        if (t_processor != 0)
        {
            return t_processor - 1;
        }
#endif
        return Thread.GetCurrentProcessorId();
    }

    /// <summary>
    /// Throws if the current thread's stop token is cancelled. Called by <see cref="Backoff"/>, so that a loop which
    /// retries or waits without passing a <see cref="Point"/> can be stopped too. Removed from Release builds.
    /// </summary>
    [Conditional("DEBUG")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CheckStop()
    {
        if (t_active)
        {
            t_stop.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// A point between two steps of a lock-free algorithm where another thread could run. On an enabled thread,
    /// does nothing half the time, and otherwise spins for up to 64 iterations, yields, or sleeps for 0 ms.
    /// Removed from Release builds.
    /// </summary>
    [Conditional("DEBUG")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Point()
    {
        if (t_active)
        {
            Step();
        }
    }

    /// <summary>
    /// A point just before a collection allocates memory to grow (a hash table's next table, a queue's next segment, a
    /// counter's cells), where a test can make that allocation fail (see
    /// <see cref="FailNextAllocationOnCurrentThread"/>). Removed from Release builds.
    /// </summary>
    [Conditional("DEBUG")]
    internal static void AllocationPoint()
    {
        if (t_failAllocation != 0 && --t_failAllocation == 0)
        {
            throw new OutOfMemoryException("A test made this allocation fail.");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Step()
    {
        t_stop.ThrowIfCancellationRequested();
        t_atPoint?.Invoke();
        if (t_state != 0)
        {
            Perturb();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Perturb()
    {
        uint x = t_state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        t_state = x;

        switch (x & 15)
        {
            case < 8:
                return;
            case < 12:
                Thread.SpinWait(1 + (int)((x >> 8) & 63));
                return;
            case < 15:
                Thread.Yield();
                return;
            default:
                Thread.Sleep(0);
                return;
        }
    }
}
