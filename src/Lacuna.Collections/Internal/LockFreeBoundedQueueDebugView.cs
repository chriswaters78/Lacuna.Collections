using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Debugger proxy for <see cref="LockFreeBoundedQueue{T}"/>: its items, front first. The queue doesn't implement
/// <see cref="IEnumerable{T}"/>, so <see cref="CollectionDebugView{T}"/> doesn't fit.
/// </summary>
internal sealed class LockFreeBoundedQueueDebugView<T>
{
    private readonly LockFreeBoundedQueue<T> _queue;

    public LockFreeBoundedQueueDebugView(LockFreeBoundedQueue<T> queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _queue = queue;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public T[] Items => _queue.ToArrayForDebugger();
}
