using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>Debugger proxy that shows a radix tree's entries as a flat array, in key order.</summary>
internal sealed class RadixTreeDebugView<TValue>
{
    private readonly RadixTree<TValue> _tree;

    public RadixTreeDebugView(RadixTree<TValue> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _tree = tree;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public KeyValuePair<string, TValue>[] Items => [.. _tree];
}

/// <summary>
/// Debugger proxy for <see cref="RadixTree{TValue}.KeyCollection"/>. A proxy for a nested type is closed over
/// the outer type's arguments, so the generic <see cref="CollectionDebugView{T}"/> would expect a collection of
/// <typeparamref name="TValue"/> rather than of keys.
/// </summary>
internal sealed class RadixTreeKeyCollectionDebugView<TValue>
{
    private readonly ICollection<string> _collection;

    public RadixTreeKeyCollectionDebugView(ICollection<string> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public string[] Items
    {
        get
        {
            var items = new string[_collection.Count];
            _collection.CopyTo(items, 0);
            return items;
        }
    }
}
