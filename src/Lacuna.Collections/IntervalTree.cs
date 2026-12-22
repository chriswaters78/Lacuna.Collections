using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of intervals, each with a value, that can find every interval overlapping
/// a range or containing a point.
/// </summary>
/// <typeparam name="TKey">The type of the interval endpoints, such as <see cref="int"/> or <see cref="DateTime"/>.</typeparam>
/// <typeparam name="TValue">The type of the value stored with each interval.</typeparam>
/// <remarks>
/// <para>
/// <see cref="IntervalTree{TKey, TValue}"/> is an AVL tree ordered by (start, end) in which every node
/// also records the largest end point in its subtree. Adding and removing take O(log n). A query skips
/// every subtree whose largest end point lies before the query, and stops at the first interval that
/// starts after it, so finding whether anything overlaps takes O(log n) and listing the k matches takes
/// O(log n) for the first and at most O(log n) for each further one; when the matches lie close
/// together in start order the cost is close to O(log n + k).
/// </para>
/// <para>
/// Whether an interval includes its end point is fixed per tree by <see cref="Bounds"/>: half-open
/// <c>[start, end)</c> (the default) or closed <c>[start, end]</c>. A half-open interval must have
/// <c>start &lt; end</c>, because one with <c>start == end</c> holds no points and so no query could
/// ever find it; a closed interval must have <c>start ≤ end</c>.
/// </para>
/// <para>
/// The same interval may be added more than once, with the same or different values. Entries are
/// enumerated in order of start, then end, and entries with equal intervals in the order they were
/// added.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the tree,
/// as with the other generic collections.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(IntervalTreeDebugView<,>))]
public sealed partial class IntervalTree<TKey, TValue> :
    ICollection<KeyValuePair<Interval<TKey>, TValue>>,
    IReadOnlyCollection<KeyValuePair<Interval<TKey>, TValue>>,
    ICollection
{
    private readonly OrderComparer<TKey> _comparer;
    private readonly IEqualityComparer<TValue> _valueComparer;
    private readonly IntervalBounds _bounds;
    private Node? _root;
    private int _count;
    private int _version;

    #region Constructors

    /// <summary>
    /// Initializes a new, empty tree of half-open <c>[start, end)</c> intervals that uses the default comparers.
    /// </summary>
    public IntervalTree()
        : this(IntervalBounds.HalfOpen)
    {
    }

    /// <summary>Initializes a new, empty tree that uses the specified bounds, key comparer and value comparer.</summary>
    /// <param name="bounds">Whether intervals include their end point.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="valueComparer">
    /// The comparer that <see cref="Remove(TKey, TKey, TValue)"/> and <see cref="Contains(TKey, TKey, TValue)"/>
    /// use to match values, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> is not a defined <see cref="IntervalBounds"/> value.</exception>
    /// <remarks>The comparers are optional, so name the one you need: <c>new IntervalTree&lt;int, string&gt;(IntervalBounds.Closed, valueComparer: StringComparer.Ordinal)</c>.</remarks>
    public IntervalTree(IntervalBounds bounds, IComparer<TKey>? comparer = null, IEqualityComparer<TValue>? valueComparer = null)
    {
        if (bounds is not (IntervalBounds.HalfOpen or IntervalBounds.Closed))
        {
            ThrowHelper.ThrowUndefinedEnumValue(bounds, nameof(bounds));
        }

        _bounds = bounds;
        _comparer = new OrderComparer<TKey>(comparer);
        _valueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
    }

    /// <summary>
    /// Initializes a new tree that contains the specified entries and uses the specified bounds, key comparer
    /// and value comparer.
    /// </summary>
    /// <param name="collection">The entries to copy into the new tree.</param>
    /// <param name="bounds">Whether intervals include their end point.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="valueComparer">The comparer to match values with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An interval in <paramref name="collection"/> is not valid for <paramref name="bounds"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> is not a defined <see cref="IntervalBounds"/> value.</exception>
    /// <remarks>
    /// Runs in O(n) when <paramref name="collection"/> is already in (start, end) order, otherwise O(n log n).
    /// Entries with equal intervals keep the order in which they were supplied.
    /// </remarks>
    public IntervalTree(
        IEnumerable<KeyValuePair<Interval<TKey>, TValue>> collection,
        IntervalBounds bounds,
        IComparer<TKey>? comparer = null,
        IEqualityComparer<TValue>? valueComparer = null)
        : this(bounds, comparer, valueComparer)
    {
        ArgumentNullException.ThrowIfNull(collection);

        KeyValuePair<Interval<TKey>, TValue>[] items = collection.ToArray();
        if (items.Length == 0)
        {
            return;
        }

        bool sorted = true;
        for (int k = 0; k < items.Length; k++)
        {
            Interval<TKey> interval = items[k].Key;
            ValidateInterval(interval.Start, interval.End);
            if (k > 0 && CompareIntervals(items[k - 1].Key.Start, items[k - 1].Key.End, interval.Start, interval.End) > 0)
            {
                sorted = false;
            }
        }

        if (!sorted)
        {
            // Stable, so that entries with equal intervals keep the order in which they were supplied.
            items = [.. items.Order(Comparer<KeyValuePair<Interval<TKey>, TValue>>.Create(
                (x, y) => CompareIntervals(x.Key.Start, x.Key.End, y.Key.Start, y.Key.End)))];
        }

        _root = BuildBalanced(items, 0, items.Length - 1, null);
        _count = items.Length;
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the tree.</summary>
    public int Count => _count;

    /// <summary>Gets whether intervals include their end point.</summary>
    public IntervalBounds Bounds => _bounds;

    /// <summary>Gets the comparer that orders keys.</summary>
    public IComparer<TKey> Comparer => _comparer.Comparer;

    /// <summary>Gets the comparer that matches values for <see cref="Remove(TKey, TKey, TValue)"/> and <see cref="Contains(TKey, TKey, TValue)"/>.</summary>
    public IEqualityComparer<TValue> ValueComparer => _valueComparer;

    /// <summary>
    /// Gets the first entry in (start, end) order, or the default value if the tree is empty. O(log n).
    /// </summary>
    /// <remarks>Matches <see cref="SortedSet{T}.Min"/>. Check <see cref="Count"/> first if the default value could be mistaken for an entry.</remarks>
    public KeyValuePair<Interval<TKey>, TValue> Min => _root is null ? default : ToPair(Leftmost(_root));

    /// <summary>
    /// Gets the last entry in (start, end) order, or the default value if the tree is empty. O(log n).
    /// </summary>
    /// <remarks>
    /// This is the entry with the latest start, which need not have the latest end; see <see cref="Extent"/>.
    /// Check <see cref="Count"/> first if the default value could be mistaken for an entry.
    /// </remarks>
    public KeyValuePair<Interval<TKey>, TValue> Max => _root is null ? default : ToPair(Rightmost(_root));

    /// <summary>
    /// Gets the smallest interval that covers every entry: from the earliest start to the latest end.
    /// Returns the default value if the tree is empty. O(log n).
    /// </summary>
    public Interval<TKey> Extent => _root is null ? default : new Interval<TKey>(Leftmost(_root).Start, _root.MaxEnd);

    bool ICollection<KeyValuePair<Interval<TKey>, TValue>>.IsReadOnly => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    #endregion

    #region Adding and removing

    /// <summary>Adds an interval with a value. O(log n).</summary>
    /// <param name="start">The start point, which is always included.</param>
    /// <param name="end">The end point, which is included only when <see cref="Bounds"/> is <see cref="IntervalBounds.Closed"/>.</param>
    /// <param name="value">The value to store with the interval.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="start"/> is greater than <paramref name="end"/>, or <see cref="Bounds"/> is
    /// <see cref="IntervalBounds.HalfOpen"/> and <paramref name="start"/> equals <paramref name="end"/>.
    /// </exception>
    /// <remarks>
    /// An entry whose interval equals one already present is placed after it, so equal intervals are
    /// enumerated in the order they were added. The same interval and value may be added more than once.
    /// </remarks>
    public void Add(TKey start, TKey end, TValue value)
    {
        ValidateInterval(start, end);

        var node = new Node(start, end, value);
        Node? parent = _root;
        if (parent is null)
        {
            _root = node;
        }
        else
        {
            while (true)
            {
                // Ties go right, so equal intervals keep insertion order.
                if (CompareIntervals(start, end, parent.Start, parent.End) < 0)
                {
                    if (parent.Left is null)
                    {
                        parent.Left = node;
                        break;
                    }

                    parent = parent.Left;
                }
                else
                {
                    if (parent.Right is null)
                    {
                        parent.Right = node;
                        break;
                    }

                    parent = parent.Right;
                }
            }

            node.Parent = parent;
            Retrace(parent, null);
        }

        _count++;
        _version++;
    }

    void ICollection<KeyValuePair<Interval<TKey>, TValue>>.Add(KeyValuePair<Interval<TKey>, TValue> item) =>
        Add(item.Key.Start, item.Key.End, item.Value);

    /// <summary>
    /// Removes the first entry, in the order they were added, that has the specified interval and a value
    /// equal to <paramref name="value"/> according to <see cref="ValueComparer"/>. O(log n + d), where d is
    /// the number of entries with this interval.
    /// </summary>
    /// <param name="start">The start point of the interval.</param>
    /// <param name="end">The end point of the interval.</param>
    /// <param name="value">The value to match.</param>
    /// <returns><see langword="true"/> if an entry was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(TKey start, TKey end, TValue value)
    {
        Node? node = Find(start, end, value);
        if (node is null)
        {
            return false;
        }

        Delete(node);
        return true;
    }

    bool ICollection<KeyValuePair<Interval<TKey>, TValue>>.Remove(KeyValuePair<Interval<TKey>, TValue> item) =>
        Remove(item.Key.Start, item.Key.End, item.Value);

    /// <summary>Removes all entries. O(1).</summary>
    public void Clear()
    {
        _root = null;
        _count = 0;
        _version++;
    }

    #endregion

    #region Searching

    /// <summary>
    /// Determines whether the tree holds an entry with the specified interval and a value equal to
    /// <paramref name="value"/> according to <see cref="ValueComparer"/>. O(log n + d), where d is the
    /// number of entries with this interval.
    /// </summary>
    /// <param name="start">The start point of the interval.</param>
    /// <param name="end">The end point of the interval.</param>
    /// <param name="value">The value to match.</param>
    /// <returns><see langword="true"/> if such an entry exists; otherwise <see langword="false"/>.</returns>
    public bool Contains(TKey start, TKey end, TValue value) => Find(start, end, value) is not null;

    bool ICollection<KeyValuePair<Interval<TKey>, TValue>>.Contains(KeyValuePair<Interval<TKey>, TValue> item) =>
        Contains(item.Key.Start, item.Key.End, item.Value);

    /// <summary>Determines whether any interval contains a point. O(log n).</summary>
    /// <param name="point">The point to test.</param>
    /// <returns><see langword="true"/> if at least one interval contains <paramref name="point"/>; otherwise <see langword="false"/>.</returns>
    public bool AnyContaining(TKey point) => FirstMatch(_root, PointQuery(point), out _) is not null;

    /// <summary>
    /// Determines whether any interval overlaps a range, which answers "does this booking clash with
    /// an existing one?". O(log n).
    /// </summary>
    /// <param name="start">The start of the range.</param>
    /// <param name="end">The end of the range, interpreted with the tree's <see cref="Bounds"/>.</param>
    /// <returns><see langword="true"/> if at least one interval overlaps the range; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="start"/> is greater than <paramref name="end"/>.</exception>
    /// <remarks>For a half-open tree, an empty range (<paramref name="start"/> equal to <paramref name="end"/>) overlaps nothing.</remarks>
    public bool AnyOverlapping(TKey start, TKey end) => FirstMatch(_root, RangeQuery(start, end), out _) is not null;

    /// <summary>Gets the first entry, in (start, end) order, whose interval contains a point. O(log n).</summary>
    /// <param name="point">The point to test.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if an interval contains <paramref name="point"/>; otherwise <see langword="false"/>.</returns>
    public bool TryGetFirstContaining(TKey point, out KeyValuePair<Interval<TKey>, TValue> entry) =>
        TryGetEntry(FirstMatch(_root, PointQuery(point), out _), out entry);

    /// <summary>Gets the first entry, in (start, end) order, whose interval overlaps a range. O(log n).</summary>
    /// <param name="start">The start of the range.</param>
    /// <param name="end">The end of the range, interpreted with the tree's <see cref="Bounds"/>.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if an interval overlaps the range; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="start"/> is greater than <paramref name="end"/>.</exception>
    public bool TryGetFirstOverlapping(TKey start, TKey end, out KeyValuePair<Interval<TKey>, TValue> entry) =>
        TryGetEntry(FirstMatch(_root, RangeQuery(start, end), out _), out entry);

    #endregion

    #region Copying

    /// <summary>Copies all entries, in (start, end) order, to an array starting at the specified index. O(n).</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(KeyValuePair<Interval<TKey>, TValue>[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);

        for (Node? node = _root is null ? null : Leftmost(_root); node is not null; node = Successor(node))
        {
            array[arrayIndex++] = ToPair(node);
        }
    }

    void ICollection.CopyTo(Array array, int index)
    {
        CollectionHelpers.CopyTo(this, Count, array, index);
    }

    /// <summary>Copies the entries, in (start, end) order, to a new array. O(n).</summary>
    /// <returns>An array containing the entries of the tree.</returns>
    public KeyValuePair<Interval<TKey>, TValue>[] ToArray()
    {
        if (_count == 0)
        {
            return [];
        }

        var array = new KeyValuePair<Interval<TKey>, TValue>[_count];
        CopyTo(array, 0);
        return array;
    }

    #endregion

    #region Queries

    /// <summary>
    /// The test a query applies to each node: <c>Start &lt; High</c> (or ≤ when <see cref="StartLimit"/> is 1)
    /// and <c>End &gt; Low</c> (or ≥ when <see cref="EndLimit"/> is 0).
    /// </summary>
    /// <remarks>
    /// Overlapping a half-open range [lo, hi) is <c>start &lt; hi ∧ end &gt; lo</c>; a closed range [lo, hi] is
    /// <c>start ≤ hi ∧ end ≥ lo</c>. Containing a point p is <c>start ≤ p ∧ end &gt; p</c> (half-open) or
    /// <c>start ≤ p ∧ end ≥ p</c> (closed). Both are the same two comparisons with different strictness.
    /// </remarks>
    internal readonly struct Query
    {
        internal readonly TKey Low;
        internal readonly TKey High;

        /// <summary>A node can match only if <c>Compare(Start, High) &lt; StartLimit</c>.</summary>
        internal readonly int StartLimit;

        /// <summary>A node can match only if <c>Compare(End, Low) ≥ EndLimit</c>.</summary>
        internal readonly int EndLimit;

        /// <summary><see langword="true"/> for a query that can match nothing, such as an empty half-open range.</summary>
        internal readonly bool IsEmpty;

        internal Query(TKey low, TKey high, bool startInclusive, bool endInclusive, bool isEmpty)
        {
            Low = low;
            High = high;
            StartLimit = startInclusive ? 1 : 0;
            EndLimit = endInclusive ? 0 : 1;
            IsEmpty = isEmpty;
        }
    }

    private Query PointQuery(TKey point) =>
        new(point, point, startInclusive: true, endInclusive: _bounds == IntervalBounds.Closed, isEmpty: false);

    private Query RangeQuery(TKey start, TKey end)
    {
        int c = Compare(start, end);
        if (c > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(start), nameof(end));
        }

        bool closed = _bounds == IntervalBounds.Closed;
        return new Query(start, end, startInclusive: closed, endInclusive: closed, isEmpty: !closed && c == 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool StartsInTime(Node node, in Query query) => Compare(node.Start, query.High) < query.StartLimit;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EndsInTime(TKey end, in Query query) => Compare(end, query.Low) >= query.EndLimit;

    /// <summary>
    /// Finds the first node, in order, of the subtree rooted at <paramref name="subtree"/> that matches the
    /// query. Follows one path, so O(height).
    /// </summary>
    /// <param name="subtree">The root of the subtree to search.</param>
    /// <param name="query">The query.</param>
    /// <param name="stop">
    /// Set when no match was found and the subtree holds a node that starts too late. Every node after the
    /// subtree in order starts later still, so the whole search can end.
    /// </param>
    internal Node? FirstMatch(Node? subtree, in Query query, out bool stop)
    {
        stop = false;
        Node? x = subtree;
        if (query.IsEmpty || x is null || !EndsInTime(x.MaxEnd, query))
        {
            return null;
        }

        // Invariant: x's subtree holds a node that ends in time (its MaxEnd does).
        while (true)
        {
            if (!StartsInTime(x, query))
            {
                // x and everything after it start too late; any match is in the left subtree.
                stop = true;
                x = x.Left;
                if (x is null || !EndsInTime(x.MaxEnd, query))
                {
                    return null;
                }

                continue;
            }

            if (x.Left is { } left && EndsInTime(left.MaxEnd, query))
            {
                // Some node on the left ends in time, and it starts no later than x, which starts in
                // time: it matches, and it comes before x.
                x = left;
                continue;
            }

            if (EndsInTime(x.End, query))
            {
                return x;
            }

            // Neither the left subtree nor x ends in time, so the right subtree must (unless the comparer
            // is inconsistent, in which case give up rather than fail).
            x = x.Right;
            if (x is null || !EndsInTime(x.MaxEnd, query))
            {
                return null;
            }
        }
    }

    /// <summary>Finds the next node after <paramref name="node"/>, in order, that matches the query. O(height).</summary>
    internal Node? NextMatch(Node node, in Query query)
    {
        Node? found = FirstMatch(node.Right, query, out bool stop);
        if (found is not null || stop)
        {
            return found;
        }

        Node x = node;
        while (x.Parent is { } parent)
        {
            if (ReferenceEquals(x, parent.Left))
            {
                // parent is the next node in order after x's subtree.
                if (!StartsInTime(parent, query))
                {
                    return null;
                }

                if (EndsInTime(parent.End, query))
                {
                    return parent;
                }

                // A right subtree that ends in time either holds a match or a node that starts too late.
                found = FirstMatch(parent.Right, query, out stop);
                if (found is not null || stop)
                {
                    return found;
                }
            }

            x = parent;
        }

        return null;
    }

    #endregion

    #region Tree maintenance

    /// <summary>Finds the first node, in insertion order, with the given interval and a matching value.</summary>
    private Node? Find(TKey start, TKey end, TValue value)
    {
        // Lower bound: the first node whose interval is not less than (start, end).
        Node? candidate = null;
        for (Node? x = _root; x is not null;)
        {
            if (CompareIntervals(x.Start, x.End, start, end) >= 0)
            {
                candidate = x;
                x = x.Left;
            }
            else
            {
                x = x.Right;
            }
        }

        for (Node? x = candidate; x is not null && CompareIntervals(x.Start, x.End, start, end) == 0; x = Successor(x))
        {
            if (_valueComparer.Equals(x.Value, value))
            {
                return x;
            }
        }

        return null;
    }

    private void Delete(Node node)
    {
        // A node with two children takes its successor's entry, and the successor (which has no left
        // child) is unlinked instead. In-order sequence is unchanged apart from the removed entry.
        Node? changed = null;
        if (node.Left is not null && node.Right is not null)
        {
            Node successor = Leftmost(node.Right);
            node.Start = successor.Start;
            node.End = successor.End;
            node.Value = successor.Value;
            changed = node; // its End changed, so its MaxEnd must be recomputed
            node = successor;
        }

        Node? child = node.Left ?? node.Right;
        Node? parent = node.Parent;
        if (child is not null)
        {
            child.Parent = parent;
        }

        ReplaceChild(parent, node, child);
        node.Left = node.Right = node.Parent = null;
        node.Value = default!;

        Retrace(parent, changed);
        _count--;
        _version++;
    }

    /// <summary>
    /// Walks from <paramref name="node"/> to the root, updating heights and max ends and rotating where a
    /// node is out of balance. Stops early once a node's height and max end are unchanged, but not before
    /// passing <paramref name="mustReach"/>.
    /// </summary>
    private void Retrace(Node? node, Node? mustReach)
    {
        while (node is not null)
        {
            int oldHeight = node.Height;
            TKey oldMaxEnd = node.MaxEnd;
            Update(node);
            if (ReferenceEquals(node, mustReach))
            {
                mustReach = null;
            }

            int balance = HeightOf(node.Left) - HeightOf(node.Right);
            bool rotated = false;
            if (balance > 1)
            {
                if (HeightOf(node.Left!.Left) < HeightOf(node.Left.Right))
                {
                    RotateLeft(node.Left);
                }

                node = RotateRight(node);
                rotated = true;
            }
            else if (balance < -1)
            {
                if (HeightOf(node.Right!.Right) < HeightOf(node.Right.Left))
                {
                    RotateRight(node.Right);
                }

                node = RotateLeft(node);
                rotated = true;
            }

            if (!rotated && mustReach is null && node.Height == oldHeight && Compare(node.MaxEnd, oldMaxEnd) == 0)
            {
                return;
            }

            node = node.Parent;
        }
    }

    private Node RotateLeft(Node x)
    {
        Node y = x.Right!;
        x.Right = y.Left;
        if (y.Left is not null)
        {
            y.Left.Parent = x;
        }

        y.Parent = x.Parent;
        ReplaceChild(x.Parent, x, y);
        y.Left = x;
        x.Parent = y;
        Update(x);
        Update(y);
        return y;
    }

    private Node RotateRight(Node x)
    {
        Node y = x.Left!;
        x.Left = y.Right;
        if (y.Right is not null)
        {
            y.Right.Parent = x;
        }

        y.Parent = x.Parent;
        ReplaceChild(x.Parent, x, y);
        y.Right = x;
        x.Parent = y;
        Update(x);
        Update(y);
        return y;
    }

    private void ReplaceChild(Node? parent, Node oldChild, Node? newChild)
    {
        if (parent is null)
        {
            _root = newChild;
        }
        else if (ReferenceEquals(parent.Left, oldChild))
        {
            parent.Left = newChild;
        }
        else
        {
            parent.Right = newChild;
        }
    }

    /// <summary>Recomputes a node's height and max end from its own end and its children.</summary>
    private void Update(Node node)
    {
        Node? left = node.Left;
        Node? right = node.Right;
        node.Height = 1 + Math.Max(HeightOf(left), HeightOf(right));

        TKey maxEnd = node.End;
        if (left is not null && Compare(left.MaxEnd, maxEnd) > 0)
        {
            maxEnd = left.MaxEnd;
        }

        if (right is not null && Compare(right.MaxEnd, maxEnd) > 0)
        {
            maxEnd = right.MaxEnd;
        }

        node.MaxEnd = maxEnd;
    }

    /// <summary>Builds a height-balanced subtree from entries already in order. O(count).</summary>
    private Node? BuildBalanced(KeyValuePair<Interval<TKey>, TValue>[] items, int low, int high, Node? parent)
    {
        if (low > high)
        {
            return null;
        }

        int middle = low + ((high - low) / 2);
        KeyValuePair<Interval<TKey>, TValue> item = items[middle];
        var node = new Node(item.Key.Start, item.Key.End, item.Value) { Parent = parent };
        node.Left = BuildBalanced(items, low, middle - 1, node);
        node.Right = BuildBalanced(items, middle + 1, high, node);
        Update(node);
        return node;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HeightOf(Node? node) => node?.Height ?? 0;

    internal static Node Leftmost(Node node)
    {
        while (node.Left is not null)
        {
            node = node.Left;
        }

        return node;
    }

    private static Node Rightmost(Node node)
    {
        while (node.Right is not null)
        {
            node = node.Right;
        }

        return node;
    }

    /// <summary>Returns the next node in order, or <see langword="null"/> after the last. O(1) amortized over a full walk.</summary>
    internal static Node? Successor(Node node)
    {
        if (node.Right is not null)
        {
            return Leftmost(node.Right);
        }

        Node x = node;
        Node? parent = x.Parent;
        while (parent is not null && ReferenceEquals(x, parent.Right))
        {
            x = parent;
            parent = x.Parent;
        }

        return parent;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static KeyValuePair<Interval<TKey>, TValue> ToPair(Node node) => new(new Interval<TKey>(node.Start, node.End), node.Value);

    private static bool TryGetEntry(Node? node, out KeyValuePair<Interval<TKey>, TValue> entry)
    {
        if (node is null)
        {
            entry = default;
            return false;
        }

        entry = ToPair(node);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Compare(TKey x, TKey y) =>
        _comparer.Compare(x, y);

    private int CompareIntervals(TKey start1, TKey end1, TKey start2, TKey end2)
    {
        int c = Compare(start1, start2);
        return c != 0 ? c : Compare(end1, end2);
    }

    #endregion

    #region Validation helpers

    private void ValidateInterval(TKey start, TKey end)
    {
        int c = Compare(start, end);
        if (c > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(start), nameof(end));
        }

        if (c == 0 && _bounds == IntervalBounds.HalfOpen)
        {
            throw new ArgumentException(SR.IntervalEmpty, nameof(start));
        }
    }

    #endregion

    /// <summary>A tree node: one entry, its links, and the subtree's height and largest end point.</summary>
    internal sealed class Node
    {
        internal TKey Start;
        internal TKey End;
        internal TValue Value;

        /// <summary>The largest <see cref="End"/> in this node's subtree.</summary>
        internal TKey MaxEnd;

        internal Node? Left;
        internal Node? Right;
        internal Node? Parent;

        /// <summary>The number of nodes on the longest path down from this node, counting itself; a leaf has height 1.</summary>
        internal int Height;

        internal Node(TKey start, TKey end, TValue value)
        {
            Start = start;
            End = end;
            Value = value;
            MaxEnd = end;
            Height = 1;
        }
    }
}
