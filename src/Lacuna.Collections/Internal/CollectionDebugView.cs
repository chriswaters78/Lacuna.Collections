using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Debugger proxy that shows a collection's items, in enumeration order, as a flat array. For any collection
/// with one type parameter whose items are of that type: <see cref="DoublyLinkedList{T}"/>, <see cref="Deque{T}"/>, <see cref="CircularBuffer{T}"/>,
/// <see cref="IndexableSkipList{T}"/>, <see cref="FenwickTree{T}"/>, <see cref="RangeFenwickTree{T}"/> and
/// <see cref="RadixTree{TValue}.ValueCollection"/>.
/// </summary>
/// <remarks>
/// A debugger proxy is closed over its target's type arguments, so a type with a different number of them,
/// or whose items are not of its first type argument, needs its own proxy (see the other files here).
/// </remarks>
internal sealed class CollectionDebugView<T>
{
    private readonly IEnumerable<T> _collection;

    public CollectionDebugView(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public T[] Items => [.. _collection];
}
