using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of elements partitioned into disjoint sets (a union-find structure),
/// with near-constant amortized time per operation.
/// </summary>
/// <typeparam name="T">The type of elements in the collection.</typeparam>
/// <remarks>
/// <para>
/// Each element starts in a set of its own. <see cref="Union(T, T)"/> merges two sets and
/// <see cref="Find(T)"/> returns a set's representative. Sets are merged by size and every find
/// compresses the path it walks, pointing each node on it straight at the root. Together these give
/// O(α(n)) amortized time per operation, where α is the inverse Ackermann function, which is at most
/// 4 for any n that fits in memory (Tarjan, 1975). A single find is O(log n) in the worst case.
/// </para>
/// <para>
/// Unions cannot be undone, because path compression discards the links an undo would need. Use
/// <see cref="BacktrackingDisjointSet{T}"/> when you need to undo unions.
/// </para>
/// <para>
/// Elements are compared with <see cref="Comparer"/>. Elements cannot be removed except by
/// <see cref="Clear"/>. Enumeration returns the elements, not the sets; unions do not invalidate an
/// enumerator, but adding an element does.
/// </para>
/// <para>Instance members are not thread safe, including <see cref="Find(T)"/>, which changes links.</para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, SetCount = {SetCount}")]
[DebuggerTypeProxy(typeof(DisjointSetDebugView<>))]
public sealed partial class DisjointSet<T> : IReadOnlyCollection<T>, ISetsSnapshot<T>
    where T : notnull
{
    // A root's Parent is the node itself. Size is the number of elements under the node; it is
    // kept up to date only for roots, and is frozen when a node stops being one.
    private sealed class Node(T value)
    {
        public readonly T Value = value;
        public Node Parent = null!;
        public int Size = 1;
    }

    private readonly Dictionary<T, Node> _nodes;

    #region Constructors

    /// <summary>Initializes a new, empty instance that uses the default equality comparer.</summary>
    public DisjointSet()
        : this(0, null)
    {
    }

    /// <summary>Initializes a new, empty instance that uses the specified equality comparer.</summary>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public DisjointSet(IEqualityComparer<T>? comparer)
        : this(0, comparer)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance that uses the default equality comparer and has room
    /// for <paramref name="capacity"/> elements.
    /// </summary>
    /// <param name="capacity">The number of elements the instance can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public DisjointSet(int capacity)
        : this(capacity, null)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance that uses the specified equality comparer and has room
    /// for <paramref name="capacity"/> elements.
    /// </summary>
    /// <param name="capacity">The number of elements the instance can hold before it grows.</param>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public DisjointSet(int capacity, IEqualityComparer<T>? comparer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _nodes = new Dictionary<T, Node>(capacity, comparer);
    }

    /// <summary>
    /// Initializes a new instance that contains the distinct elements of the specified
    /// collection, each in a set of its own, and uses the default equality comparer.
    /// </summary>
    /// <param name="collection">The elements to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>, or contains <see langword="null"/>.</exception>
    public DisjointSet(IEnumerable<T> collection)
        : this(collection, null)
    {
    }

    /// <summary>
    /// Initializes a new instance that contains the distinct elements of the specified
    /// collection, each in a set of its own, and uses the specified equality comparer.
    /// </summary>
    /// <param name="collection">The elements to add.</param>
    /// <param name="comparer">The comparer to match elements with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>, or contains <see langword="null"/>.</exception>
    public DisjointSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer)
        : this(CollectionHelpers.GetCountIfKnown(collection), comparer)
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

    /// <summary>Gets the equality comparer used to compare elements.</summary>
    public IEqualityComparer<T> Comparer => _nodes.Comparer;

    #endregion

    #region Elements

    /// <summary>Adds an element in a set of its own.</summary>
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

    /// <summary>Removes every element.</summary>
    public void Clear()
    {
        _nodes.Clear();
        SetCount = 0;
    }

    #endregion

    #region Queries and union

    /// <summary>Returns the representative of the set that contains an element.</summary>
    /// <param name="item">The element.</param>
    /// <returns>
    /// The element that represents the set. Two elements are in the same set exactly when they
    /// have the same representative. The representative can change after a union.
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

    /// <summary>Merges the sets that contain two elements.</summary>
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
        if (root == child)
        {
            return false;
        }

        // Union by size: the smaller set goes under the larger.
        if (root.Size < child.Size)
        {
            (root, child) = (child, root);
        }

        child.Parent = root;
        root.Size += child.Size;
        SetCount--;
        return true;
    }

    #endregion

    private Node GetNode(T item, [CallerArgumentExpression(nameof(item))] string? paramName = null)
    {
        ThrowHelper.ThrowIfNull(item, paramName!);
        if (!_nodes.TryGetValue(item, out Node? node))
        {
            ThrowHelper.ThrowElementNotInDisjointSet();
        }

        return node;
    }

    /// <summary>Finds the root, then points every node on the path straight at it (full path compression).</summary>
    private static Node FindRoot(Node x)
    {
        Node root = x;
        while (root.Parent != root)
        {
            root = root.Parent;
        }

        while (x != root)
        {
            Node next = x.Parent;
            x.Parent = root;
            x = next;
        }

        return root;
    }

    /// <summary>Finds the root without changing any links, for the debugger and diagnostics.</summary>
    private static Node FindPlain(Node x)
    {
        while (x.Parent != x)
        {
            x = x.Parent;
        }

        return x;
    }

    /// <summary>Groups the elements by set without changing any links. O(n log n).</summary>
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
