using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>Debugger proxy that shows an interval tree's entries, in order, as a flat array.</summary>
internal sealed class IntervalTreeDebugView<TKey, TValue>
{
    private readonly IntervalTree<TKey, TValue> _tree;

    public IntervalTreeDebugView(IntervalTree<TKey, TValue> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _tree = tree;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public KeyValuePair<Interval<TKey>, TValue>[] Items => _tree.ToArray();
}
