namespace Lacuna.Collections;

public sealed partial class KeyedPriorityQueue<TElement, TPriority>
{
    /// <summary>
    /// Checks the underlying queue's invariants, then that the element index holds exactly the queued
    /// elements, and throws <see cref="InvalidOperationException"/> on the first violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        _queue.CheckInvariants();
        _index.CheckInvariants("Keyed priority queue");
    }
}
