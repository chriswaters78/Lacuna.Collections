namespace Lacuna.Collections;

public sealed partial class KeyedIntervalHeap<TElement, TPriority>
{
    /// <summary>
    /// Checks the underlying heap's invariants, then that the element index holds exactly the queued
    /// elements, and throws <see cref="InvalidOperationException"/> on the first violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        _queue.CheckInvariants();
        _index.CheckInvariants("Keyed interval heap");
    }
}
