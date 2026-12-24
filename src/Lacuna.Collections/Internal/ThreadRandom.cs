namespace Lacuna.Collections.Internal;

/// <summary>
/// A cheap per-thread random number for spreading threads over slots: xorshift32 in a thread-static, seeded from
/// the managed thread id. Not for anything that needs good statistics.
/// </summary>
internal static class ThreadRandom
{
    [ThreadStatic]
    private static uint t_state;

    /// <summary>The next number from this thread's sequence; never 0.</summary>
    internal static uint Next()
    {
        uint x = t_state;
        if (x == 0)
        {
            // Any odd seed works for xorshift; the thread id keeps threads that start together apart.
            x = (uint)Environment.CurrentManagedThreadId * 0x9E3779B9u | 1;
        }

        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        t_state = x;
        return x;
    }
}
