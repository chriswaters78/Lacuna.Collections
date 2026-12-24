namespace Lacuna.Collections.Internal;

/// <summary>
/// What a thread does between retries: a short spin of random length after losing a compare-and-swap, and a
/// spin that ends in yielding the processor while it waits for another thread to finish.
/// </summary>
/// <remarks>
/// A fresh <see langword="default"/> instance per operation. Neither method takes a lock or allocates.
/// </remarks>
internal struct Backoff
{
    /// <summary>
    /// The longest spin after a lost race is 2^<see cref="MaxSpinShift"/> iterations of
    /// <see cref="Thread.SpinWait(int)"/>. Chosen by measurement on <see cref="LockFreeBoundedQueue{T}"/> with 8 and
    /// 16 threads: a cap of 64 gave about half the throughput of 256, no backoff a tenth. Longer caps raise
    /// saturated throughput further but lengthen the wait of a thread that loses.
    /// </summary>
    private const int MaxSpinShift = 8;

    private int _shift;
    private uint _random;
    private SpinWait _wait;

    /// <summary>
    /// After losing a race (a failed compare-and-swap): spins for a random number of iterations between 1 and a
    /// limit that doubles on each call, up to 256. The random length stops threads that collided from retrying
    /// in step and colliding again. Never yields: the winner has already made progress.
    /// </summary>
    public void Spin()
    {
        ConcurrencyHooks.CheckStop();
        if (_random == 0)
        {
            // Any odd seed works for xorshift; the thread id keeps threads that start together apart.
            _random = (uint)Environment.CurrentManagedThreadId * 0x9E3779B9u | 1;
        }

        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        int limit = 1 << _shift;
        Thread.SpinWait(1 + (int)(_random & (uint)(limit - 1)));
        if (_shift < MaxSpinShift)
        {
            _shift++;
        }
    }

    /// <summary>
    /// While waiting for another thread to finish something it has started: spins a little, then yields the
    /// processor (<see cref="SpinWait.SpinOnce(int)"/> without ever sleeping for 1 ms), so a waiter doesn't hold
    /// the core the other thread needs. Throws if the thread is interrupted, so only for a call that has claimed nothing.
    /// </summary>
    public void Snooze()
    {
        ConcurrencyHooks.CheckStop();
        _wait.SpinOnce(sleep1Threshold: -1);
    }

    /// <summary>
    /// <see cref="Snooze"/> for a call that has already claimed what it waits for, so that an exception would lose it.
    /// <see cref="Snooze"/> can throw <see cref="ThreadInterruptedException"/>, because <see cref="SpinWait"/> sometimes
    /// calls <see cref="Thread.Sleep(int)"/>. This yields only by <see cref="Thread.Yield"/>, which leaves an interrupt
    /// pending for the thread's next blocking call.
    /// </summary>
    public void SnoozeThroughInterrupts()
    {
        ConcurrencyHooks.CheckStop();
        if (!_wait.NextSpinWillYield)
        {
            _wait.SpinOnce(sleep1Threshold: -1);    // only spins
        }
        else if (!Thread.Yield())
        {
            Thread.SpinWait(8);     // nothing else is ready to run here
        }
    }
}
