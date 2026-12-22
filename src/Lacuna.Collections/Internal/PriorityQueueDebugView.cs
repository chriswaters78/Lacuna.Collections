using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>
/// A priority queue that can list its entries in dequeue order without changing. All six queues
/// implement it through their public <c>ToOrderedArray</c> method, so one debugger proxy serves them all.
/// </summary>
internal interface IOrderedSnapshot<TElement, TPriority>
{
    /// <summary>Returns the entries, lowest priority first, in the order the queue would dequeue them.</summary>
    (TElement Element, TPriority Priority)[] ToOrderedArray();
}

/// <summary>
/// Debugger proxy that shows a priority queue's entries in dequeue order: <see cref="IndexedPriorityQueue{TElement, TPriority}"/>,
/// <see cref="KeyedPriorityQueue{TElement, TPriority}"/>, <see cref="IntervalHeap{TElement, TPriority}"/>,
/// <see cref="KeyedIntervalHeap{TElement, TPriority}"/>, <see cref="RadixHeap{TElement, TPriority}"/> and
/// <see cref="KeyedRadixHeap{TElement, TPriority}"/>.
/// </summary>
/// <remarks>
/// The proxy has no constraints, so the debugger can close it over the type arguments of any of them,
/// including the keyed queues' <c>notnull</c> elements and the radix heaps' integer priorities.
/// </remarks>
internal sealed class PriorityQueueDebugView<TElement, TPriority>
{
    private readonly IOrderedSnapshot<TElement, TPriority> _queue;

    public PriorityQueueDebugView(IOrderedSnapshot<TElement, TPriority> queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _queue = queue;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public (TElement Element, TPriority Priority)[] Items => _queue.ToOrderedArray();
}
