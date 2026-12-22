namespace Lacuna.Collections.Internal;

internal sealed partial class KeyedIndex<TElement, TPriority>
{
    /// <summary>
    /// Checks that the index matches its queue and throws <see cref="InvalidOperationException"/> on the
    /// first mismatch. Check the queue's own invariants first. O(n). For tests only.
    /// </summary>
    /// <param name="collection">The keyed queue's name as it reads in a sentence, such as "Keyed radix heap".</param>
    /// <remarks>
    /// Every indexed handle must be live and point at an entry holding its element. The dictionary's
    /// keys are distinct, so those entries are too; with equal counts they are then every entry in the
    /// queue, and the index holds exactly the queued elements.
    /// </remarks>
    internal void CheckInvariants(string collection)
    {
        Invariant.Require(
            _handles.Count == _queue.Count,
            collection,
            $"The index holds {_handles.Count} elements but the queue holds {_queue.Count} entries.");

        foreach ((TElement element, PriorityQueueHandle handle) in _handles)
        {
            Invariant.Require(_queue.Contains(handle), collection, $"Element {element} is indexed with handle {handle}, which is not in the queue.");

            TElement queued = _queue.GetElement(handle);
            Invariant.Require(_handles.Comparer.Equals(queued, element), collection, $"Element {element} is indexed with handle {handle}, whose entry holds {queued}.");
        }
    }
}
