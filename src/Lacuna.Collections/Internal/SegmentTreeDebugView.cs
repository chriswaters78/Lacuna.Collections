using System.Diagnostics;

namespace Lacuna.Collections.Internal;

// A debugger proxy must have the same type parameters as the type it displays, so each tree has its own.

/// <summary>Debugger proxy that shows a <see cref="SegmentTree{T, TOp}"/>'s elements as a flat array.</summary>
internal sealed class SegmentTreeDebugView<T, TOp>
    where TOp : struct, IMonoid<T>
{
    private readonly SegmentTree<T, TOp> _tree;

    public SegmentTreeDebugView(SegmentTree<T, TOp> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _tree = tree;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public T[] Items => _tree.ToArray();
}

/// <summary>Debugger proxy that shows a <see cref="LazySegmentTree{T, TAction, TPolicy}"/>'s elements as a flat array.</summary>
internal sealed class LazySegmentTreeDebugView<T, TAction, TPolicy>
    where TPolicy : struct, IMonoidAction<T, TAction>
{
    private readonly LazySegmentTree<T, TAction, TPolicy> _tree;

    public LazySegmentTreeDebugView(LazySegmentTree<T, TAction, TPolicy> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _tree = tree;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public T[] Items => _tree.ToArray();
}
