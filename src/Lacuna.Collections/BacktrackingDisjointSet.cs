using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of elements partitioned into disjoint sets (a union-find structure)
/// whose unions can be undone, most recent first.
/// </summary>
/// <typeparam name="T">The type of elements in the collection.</typeparam>
/// <remarks>
/// <para>
/// Each element starts in a set of its own. <see cref="Union(T, T)"/> merges two sets,
/// <see cref="Find(T)"/> returns a set's representative, and <see cref="Deunion"/> undoes the
/// most recent union not yet undone. <see cref="Checkpoint"/> and <see cref="RollbackTo(int)"/>
/// undo back to a saved point, which suits backtracking searches. This is the set union with
/// backtracking problem of Mannila and Ukkonen, as analysed by Westbrook and Tarjan in
/// "Amortized Analysis of Algorithms for Set Union with Backtracking" (SIAM J. Comput., 1989).
/// </para>
/// <para>
/// Sets are merged by rank, so with the default <see cref="DisjointSetPathMode.None"/> a find is
/// O(log n) in the worst case and a union or undo is O(1) after its finds. The other path modes
/// add shortcuts, each tagged with the newest union on the stretch of path it skips. Because
/// unions are undone most recent first, a shortcut is valid exactly as long as that union is
/// still in place, which is an O(1) check; stale shortcuts are dropped when a find reaches them.
/// </para>
/// <para>
/// Elements are compared with <see cref="Comparer"/>. Adding an element cannot be undone, and
/// elements cannot be removed except by <see cref="Clear"/>. Enumeration returns the elements,
/// not the sets; unions and undos do not invalidate an enumerator, but adding an element does.
/// </para>
/// <para>Instance members are not thread safe.</para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, SetCount = {SetCount}, UnionDepth = {UnionDepth}")]
[DebuggerTypeProxy(typeof(DisjointSetDebugView<>))]
public sealed partial class BacktrackingDisjointSet<T> : IReadOnlyCollection<T>, ISetsSnapshot<T>
    where T : notnull
{
    // Node layout
    // -----------
    // Parent links form the real forest; only Union and Deunion change them, so they are always
    // correct. A root's Parent is the node itself. ParentStamp and ParentDepth identify the union
    // that made the link (its unique stamp and its index in _unions).
    // Shortcut is an optional link further up the tree, valid while union (ShortcutStamp,
    // ShortcutDepth) is still on the union stack. It is never set in DisjointSetPathMode.None.
    private sealed class Node(T value)
    {
        public readonly T Value = value;

        public Node Parent = null!;
        public long ParentStamp;
        public int ParentDepth;

        public Node? Shortcut;
        public long ShortcutStamp;
        public int ShortcutDepth;

        public int Rank;
        public int Size = 1;
    }

    /// <summary>One <see cref="Union(T, T)"/> call. <c>Child</c> is null when the elements were already in one set.</summary>
    private readonly record struct UnionRecord(Node? Child, Node? Root, long Stamp, bool RankIncreased);

    private readonly record struct PathStep(Node Node, long Stamp, int Depth);

    private readonly Dictionary<T, Node> _nodes;
    private readonly List<UnionRecord> _unions;

    /// <summary>Scratch list for path compression, reused to avoid allocating on every find.</summary>
    private List<PathStep>? _path;

    /// <summary>Stamp of the most recent union. Stamps are never reused, so a stale shortcut cannot match a later union.</summary>
    private long _lastStamp;

    #region Constructors

    /// <summary>
    /// Initializes a new, empty instance that uses the default equality comparer and
    /// <see cref="DisjointSetPathMode.None"/>.
    /// </summary>
    public BacktrackingDisjointSet()
        : this(0, null)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance that uses the default equality comparer and
    /// <see cref="DisjointSetPathMode.None"/>, and has room for <paramref name="capacity"/> elements.
    /// </summary>
    /// <param name="capacity">The number of elements the instance can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public BacktrackingDisjointSet(int capacity)
        : this(capacity, null)
    {
    }

    /// <summary>Initializes a new, empty instance that uses the specified equality comparer and path mode.</summary>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="pathMode">How finds shorten the paths they walk.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pathMode"/> is not a defined <see cref="DisjointSetPathMode"/> value.</exception>
    public BacktrackingDisjointSet(IEqualityComparer<T>? comparer = null, DisjointSetPathMode pathMode = DisjointSetPathMode.None)
        : this(0, comparer, pathMode)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance that uses the specified equality comparer and path mode
    /// and has room for <paramref name="capacity"/> elements.
    /// </summary>
    /// <param name="capacity">The number of elements the instance can hold before it grows.</param>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="pathMode">How finds shorten the paths they walk.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="capacity"/> is negative, or <paramref name="pathMode"/> is not a defined <see cref="DisjointSetPathMode"/> value.
    /// </exception>
    public BacktrackingDisjointSet(int capacity, IEqualityComparer<T>? comparer = null, DisjointSetPathMode pathMode = DisjointSetPathMode.None)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (!Enum.IsDefined(pathMode))
        {
            ThrowHelper.ThrowUndefinedEnumValue(pathMode, nameof(pathMode));
        }

        _nodes = new Dictionary<T, Node>(capacity, comparer);
        _unions = [];
        PathMode = pathMode;
    }

    /// <summary>
    /// Initializes a new instance that contains the distinct elements of the specified
    /// collection, each in a set of its own, and uses the specified equality comparer and path mode.
    /// </summary>
    /// <param name="collection">The elements to add.</param>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="pathMode">How finds shorten the paths they walk.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>, or contains <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pathMode"/> is not a defined <see cref="DisjointSetPathMode"/> value.</exception>
    public BacktrackingDisjointSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer = null, DisjointSetPathMode pathMode = DisjointSetPathMode.None)
        : this(CollectionHelpers.GetCountIfKnown(collection), comparer, pathMode)
    {
        foreach (T item in collection)
        {
            Add(item);
        }
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements.</summary>
    public int Count => _nodes.Count;

    /// <summary>Gets the number of disjoint sets the elements are divided into.</summary>
    public int SetCount { get; private set; }

    /// <summary>
    /// Gets the number of <see cref="Union(T, T)"/> calls that can still be undone. This is also
    /// the value <see cref="Checkpoint"/> returns.
    /// </summary>
    public int UnionDepth => _unions.Count;

    /// <summary>Gets how finds shorten the paths they walk.</summary>
    public DisjointSetPathMode PathMode { get; }

    /// <summary>Gets the equality comparer used to compare elements.</summary>
    public IEqualityComparer<T> Comparer => _nodes.Comparer;

    #endregion

    #region Elements

    /// <summary>Adds an element in a set of its own. This cannot be undone.</summary>
    /// <param name="item">The element to add.</param>
    /// <returns><see langword="true"/> if the element was added; <see langword="false"/> if it was already present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public bool Add(T item)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        var node = new Node(item);
        if (!_nodes.TryAdd(item, node))
        {
            return false;
        }

        node.Parent = node;
        SetCount++;
        return true;
    }

    /// <summary>Determines whether the collection contains an element.</summary>
    /// <param name="item">The element to look for.</param>
    /// <returns><see langword="true"/> if the element has been added; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public bool Contains(T item)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        return _nodes.ContainsKey(item);
    }

    /// <summary>Removes every element and forgets every union, so nothing is left to undo.</summary>
    public void Clear()
    {
        _nodes.Clear();
        _unions.Clear();
        SetCount = 0;
    }

    #endregion

    #region Queries

    /// <summary>Returns the representative of the set that contains an element.</summary>
    /// <param name="item">The element.</param>
    /// <returns>
    /// The element that represents the set. Two elements are in the same set exactly when they
    /// have the same representative. The representative can change after a union or an undo.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="item"/> has not been added.</exception>
    public T Find(T item) => FindRoot(GetNode(item)).Value;

    /// <summary>Gets the representative of the set that contains an element, if the element has been added.</summary>
    /// <param name="item">The element.</param>
    /// <param name="representative">The representative of the element's set, or <see langword="default"/> if the element has not been added.</param>
    /// <returns><see langword="true"/> if the element has been added; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public bool TryFind(T item, [MaybeNullWhen(false)] out T representative)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        if (_nodes.TryGetValue(item, out Node? node))
        {
            representative = FindRoot(node).Value;
            return true;
        }

        representative = default;
        return false;
    }

    /// <summary>Determines whether two elements are in the same set.</summary>
    /// <param name="x">The first element.</param>
    /// <param name="y">The second element.</param>
    /// <returns><see langword="true"/> if the elements are in the same set; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="x"/> or <paramref name="y"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="x"/> or <paramref name="y"/> has not been added.</exception>
    public bool AreConnected(T x, T y)
    {
        Node nx = GetNode(x);
        Node ny = GetNode(y);
        return FindRoot(nx) == FindRoot(ny);
    }

    /// <summary>Returns the number of elements in the set that contains an element.</summary>
    /// <param name="item">The element.</param>
    /// <returns>The size of the element's set, including the element itself.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="item"/> has not been added.</exception>
    public int SizeOf(T item) => FindRoot(GetNode(item)).Size;

    #endregion

    #region Union and backtracking

    /// <summary>
    /// Merges the sets that contain two elements. Every call is recorded, even when the elements
    /// are already in the same set, so that each call is matched by exactly one <see cref="Deunion"/>.
    /// </summary>
    /// <param name="x">The first element.</param>
    /// <param name="y">The second element.</param>
    /// <returns><see langword="true"/> if two sets were merged; <see langword="false"/> if the elements were already in the same set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="x"/> or <paramref name="y"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="x"/> or <paramref name="y"/> has not been added.</exception>
    public bool Union(T x, T y)
    {
        Node nx = GetNode(x);
        Node ny = GetNode(y);
        Node root = FindRoot(nx);
        Node child = FindRoot(ny);
        long stamp = ++_lastStamp;

        if (root == child)
        {
            _unions.Add(new UnionRecord(null, null, stamp, false));
            return false;
        }

        // Union by rank: the root with the lower rank goes under the other.
        if (root.Rank < child.Rank)
        {
            (root, child) = (child, root);
        }

        bool rankIncreased = root.Rank == child.Rank;

        child.Parent = root;
        child.ParentStamp = stamp;
        child.ParentDepth = _unions.Count;
        child.Shortcut = null; // a former root's shortcut is stale anyway
        root.Size += child.Size;
        if (rankIncreased)
        {
            root.Rank++;
        }

        _unions.Add(new UnionRecord(child, root, stamp, rankIncreased));
        SetCount--;
        return true;
    }

    /// <summary>Undoes the most recent <see cref="Union(T, T)"/> call that has not been undone.</summary>
    /// <exception cref="InvalidOperationException">There is no union to undo.</exception>
    public void Deunion()
    {
        if (!TryDeunion())
        {
            throw new InvalidOperationException(SR.NoUnionToUndo);
        }
    }

    /// <summary>Undoes the most recent <see cref="Union(T, T)"/> call that has not been undone, if there is one.</summary>
    /// <returns><see langword="true"/> if a union was undone; <see langword="false"/> if there was none to undo.</returns>
    public bool TryDeunion()
    {
        int last = _unions.Count - 1;
        if (last < 0)
        {
            return false;
        }

        UnionRecord record = _unions[last];
        _unions.RemoveAt(last);

        if (record.Child is { } child)
        {
            Node root = record.Root!;
            child.Parent = child;
            child.Shortcut = null;
            root.Size -= child.Size;
            if (record.RankIncreased)
            {
                root.Rank--;
            }

            SetCount++;
        }

        return true;
    }

    /// <summary>Returns a checkpoint to pass to <see cref="RollbackTo(int)"/> later.</summary>
    /// <returns>The current <see cref="UnionDepth"/>.</returns>
    public int Checkpoint() => _unions.Count;

    /// <summary>Undoes unions, most recent first, until <see cref="UnionDepth"/> equals <paramref name="checkpoint"/>.</summary>
    /// <param name="checkpoint">A value returned by <see cref="Checkpoint"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="checkpoint"/> is negative or greater than <see cref="UnionDepth"/>.
    /// </exception>
    public void RollbackTo(int checkpoint)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(checkpoint);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(checkpoint, _unions.Count);

        while (_unions.Count > checkpoint)
        {
            TryDeunion();
        }
    }

    #endregion

    #region Find

    private Node GetNode(T item, [CallerArgumentExpression(nameof(item))] string? paramName = null)
    {
        ThrowHelper.ThrowIfNull(item, paramName!);
        if (!_nodes.TryGetValue(item, out Node? node))
        {
            ThrowHelper.ThrowElementNotInDisjointSet();
        }

        return node;
    }

    private bool IsLive(long stamp, int depth) =>
        (uint)depth < (uint)_unions.Count && _unions[depth].Stamp == stamp;

    /// <summary>
    /// One step towards the root: the node's shortcut if it is still valid, else its parent.
    /// Returns the node itself for a root. Clears a stale shortcut.
    /// </summary>
    private Node Step(Node x, out long stamp, out int depth)
    {
        if (x.Shortcut is { } shortcut)
        {
            if (IsLive(x.ShortcutStamp, x.ShortcutDepth))
            {
                stamp = x.ShortcutStamp;
                depth = x.ShortcutDepth;
                return shortcut;
            }

            x.Shortcut = null;
        }

        stamp = x.ParentStamp;
        depth = x.ParentDepth;
        return x.Parent;
    }

    private Node FindRoot(Node x) => PathMode switch
    {
        DisjointSetPathMode.None => FindPlain(x),
        DisjointSetPathMode.Compression => FindCompress(x),
        DisjointSetPathMode.Splitting => FindSplitOrHalve(x, halve: false),
        _ => FindSplitOrHalve(x, halve: true),
    };

    private static Node FindPlain(Node x)
    {
        while (x.Parent != x)
        {
            x = x.Parent;
        }

        return x;
    }

    private Node FindCompress(Node x)
    {
        List<PathStep> path = _path ??= [];

        Node current = x;
        while (true)
        {
            Node next = Step(current, out long stamp, out int depth);
            if (next == current)
            {
                break;
            }

            path.Add(new PathStep(current, stamp, depth));
            current = next;
        }

        Node root = current;

        // Walk back from the root, keeping the newest union on the path from each node to the root.
        // The last node on the path already steps straight to the root, so it needs no shortcut.
        long newestStamp = 0;
        int newestDepth = 0;
        for (int i = path.Count - 1; i >= 0; i--)
        {
            PathStep step = path[i];
            if (step.Stamp > newestStamp)
            {
                newestStamp = step.Stamp;
                newestDepth = step.Depth;
            }

            if (i < path.Count - 1)
            {
                step.Node.Shortcut = root;
                step.Node.ShortcutStamp = newestStamp;
                step.Node.ShortcutDepth = newestDepth;
            }
        }

        path.Clear();
        return root;
    }

    private Node FindSplitOrHalve(Node x, bool halve)
    {
        while (true)
        {
            Node y = Step(x, out long s1, out int d1);
            if (y == x)
            {
                return x;
            }

            Node z = Step(y, out long s2, out int d2);
            if (z == y)
            {
                return y;
            }

            // The shortcut x -> z is valid while the newer of the two links it skips is in place.
            x.Shortcut = z;
            (x.ShortcutStamp, x.ShortcutDepth) = s1 >= s2 ? (s1, d1) : (s2, d2);
            x = halve ? z : y;
        }
    }

    #endregion

    /// <summary>
    /// Groups the elements by set, following only parent links so the debugger does not
    /// change any shortcuts. O(n log n).
    /// </summary>
    T[][] ISetsSnapshot<T>.GetSetsSnapshot()
    {
        var groups = new Dictionary<Node, List<T>>(ReferenceEqualityComparer.Instance);
        foreach (Node node in _nodes.Values)
        {
            Node root = FindPlain(node);
            if (!groups.TryGetValue(root, out List<T>? members))
            {
                members = [];
                groups.Add(root, members);
            }

            members.Add(node.Value);
        }

        return [.. groups.Values.Select(members => members.ToArray())];
    }
}
