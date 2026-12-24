namespace Lacuna.Collections.Internal;

/// <summary>
/// Whether the current thread's last call on a <see cref="LockFreeStack{T}"/> lost a race for the top. If it did, the
/// next call goes to the elimination array first instead of to the top, so under heavy contention most calls pair up
/// there without touching the hot word. A push that waits in the array in vain, or a pop that then wins the top or
/// finds the stack empty, clears it.
/// </summary>
/// <remarks>
/// Per thread rather than per stack, so it costs one thread-static read and no shared write. A thread using several
/// stacks carries the hint from one to the next, which at worst sends one call to the array needlessly. Measured on
/// the even push-and-pop mix: without the hint, throughput at 12 to 32 threads was about 40% lower; remembering
/// contention for several calls instead of one cost up to half the throughput at 2 to 8 threads.
/// </remarks>
internal static class ContentionHint
{
    [ThreadStatic]
    internal static bool t_contended;
}
