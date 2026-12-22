namespace Lacuna.Collections;

public sealed partial class KeyedRadixHeap<TElement, TPriority>
{
    /// <summary>
    /// Checks the underlying heap's invariants, then that the element index holds exactly the queued
    /// elements, and throws <see cref="InvalidOperationException"/> on the first violation.
    /// O(n + capacity). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        _queue.CheckInvariants();
        _index.CheckInvariants("Keyed radix heap");
    }
}
