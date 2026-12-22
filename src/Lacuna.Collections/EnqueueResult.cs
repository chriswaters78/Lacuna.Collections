namespace Lacuna.Collections;

/// <summary>
/// What an enqueue that may be turned away, evict an entry or leave an existing entry alone did:
/// the result of <c>EnqueueAndEvict</c> and <c>EnqueueOrDecrease</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>EnqueueAndEvict</c> (on <see cref="IntervalHeap{TElement, TPriority}"/> and
/// <see cref="KeyedIntervalHeap{TElement, TPriority}"/>) returns <see cref="Added"/>, <see cref="Replaced"/>
/// or <see cref="Rejected"/>. <see cref="IKeyedPriorityQueue{TElement, TPriority}.EnqueueOrDecrease"/> can
/// return any of the five; only a bounded queue (one created with a <c>maxCount</c>) returns
/// <see cref="Replaced"/> or <see cref="Rejected"/>.
/// </para>
/// <para>
/// After <see cref="Added"/>, <see cref="Replaced"/> or <see cref="Decreased"/> the element is queued with
/// the new priority. After <see cref="Unchanged"/> it is queued with its old priority, and after
/// <see cref="Rejected"/> it is not queued.
/// </para>
/// </remarks>
public enum EnqueueResult
{
    /// <summary>The element was added as a new entry, and no entry left the queue.</summary>
    Added,

    /// <summary>
    /// The element was added as a new entry, and the queue, which was full, evicted its highest entry
    /// to make room.
    /// </summary>
    Replaced,

    /// <summary>
    /// The queue was full and the element's priority was not lower than the highest entry's, so the
    /// element was not added. The queue is unchanged.
    /// </summary>
    Rejected,

    /// <summary>The element was already queued, and its priority was lowered to the new one.</summary>
    Decreased,

    /// <summary>
    /// The element was already queued with a priority lower than or equal to the new one, so it was left
    /// as it was. The queue is unchanged.
    /// </summary>
    Unchanged,
}
