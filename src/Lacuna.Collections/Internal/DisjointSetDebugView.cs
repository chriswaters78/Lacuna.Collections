using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>
/// A disjoint set that can list its sets without changing any links. <see cref="DisjointSet{T}"/> and
/// <see cref="BacktrackingDisjointSet{T}"/> implement it, so one debugger proxy serves both.
/// </summary>
internal interface ISetsSnapshot<T>
{
    /// <summary>Returns the elements grouped by set, without compressing any paths.</summary>
    T[][] GetSetsSnapshot();
}

/// <summary>
/// Debugger proxy that shows a <see cref="DisjointSet{T}"/> or <see cref="BacktrackingDisjointSet{T}"/> as its sets.
/// </summary>
internal sealed class DisjointSetDebugView<T>
{
    private readonly ISetsSnapshot<T> _set;

    public DisjointSetDebugView(ISetsSnapshot<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        _set = set;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public T[][] Sets => _set.GetSetsSnapshot();
}
