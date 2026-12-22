namespace Lacuna.Collections;

/// <summary>
/// Specifies how a <see cref="BacktrackingDisjointSet{T}"/> shortens the paths that
/// <see cref="BacktrackingDisjointSet{T}.Find(T)"/> walks.
/// </summary>
public enum DisjointSetPathMode
{
    /// <summary>
    /// No shortcuts: union by rank only, so a find is O(log n) in the worst case. This is the
    /// default. In benchmarks it was the fastest mode, because union by rank already keeps paths
    /// short and shortcuts cost more to maintain than they save.
    /// </summary>
    None,

    /// <summary>
    /// Path compression: after a find, every node on the path gets a shortcut to the root.
    /// Two passes over the path.
    /// </summary>
    Compression,

    /// <summary>
    /// Path splitting: every node on the path gets a shortcut to its grandparent. One pass.
    /// </summary>
    Splitting,

    /// <summary>
    /// Path halving: every other node on the path gets a shortcut to its grandparent. One pass.
    /// </summary>
    Halving,
}
