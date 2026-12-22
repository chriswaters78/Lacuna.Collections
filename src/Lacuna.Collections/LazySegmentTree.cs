using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a fixed-length sequence of values that can apply an update to any range of them, and
/// aggregate any range of them, both in O(log n) time.
/// </summary>
/// <typeparam name="T">The type of elements in the tree.</typeparam>
/// <typeparam name="TAction">The type of an update, such as an amount to add or a value to assign.</typeparam>
/// <typeparam name="TPolicy">
/// How elements are aggregated and how updates affect aggregates: a <see langword="struct"/> that implements
/// <see cref="IMonoidAction{T, TAction}"/>, such as <see cref="RangeAddSum{T}"/> or <see cref="RangeAssignMin{T}"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// This is a <see cref="SegmentTree{T, TOp}"/> with <em>lazy propagation</em>. An update to a range is
/// applied to the at most 2 log n blocks that cover it, and kept on each as a pending tag; tags are passed
/// down to the blocks below only when an operation needs to look inside. Every operation therefore
/// touches O(log n) nodes, whatever the size of the range.
/// </para>
/// <para>
/// The policy must obey the laws listed on <see cref="IMonoidAction{T, TAction}"/>. Arithmetic is whatever
/// <typeparamref name="TPolicy"/> does; the ready-made policies are unchecked, so integer overflow wraps
/// around and does not throw.
/// </para>
/// <para>
/// The length is fixed when the tree is created. Instance members are not thread safe, and that includes
/// reads: the indexer getter, <see cref="Aggregate(int, int)"/>, <see cref="MaxRight"/> and
/// <see cref="MinLeft"/> push pending tags down and so write to the tree. Enumerators are invalidated by
/// setting an element or applying an update.
/// </para>
/// <para>If you never update a range, <see cref="SegmentTree{T, TOp}"/> is simpler, smaller and faster.</para>
/// </remarks>
/// <example>
/// <code>
/// var tree = new LazySegmentTree&lt;long, long, RangeAddSum&lt;long&gt;&gt;([1, 2, 3, 4, 5]);
/// tree.Apply(1, 3, 10);              // [1, 12, 13, 14, 5], O(log n)
/// long sum = tree.Aggregate(0, 3);   // 1 + 12 + 13 = 26
/// long all = tree.Aggregate();       // 45, O(1)
/// </code>
/// </example>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(LazySegmentTreeDebugView<,,>))]
public sealed partial class LazySegmentTree<T, TAction, TPolicy> : IReadOnlyList<T>
    where TPolicy : struct, IMonoidAction<T, TAction>
{
    /// <summary>The largest supported length: 2^29, the most for which the node array fits in an array.</summary>
    public const int MaxLength = 1 << 29;

    // Layout
    // ------
    // As SegmentTree: _nodes is a complete binary tree of 2 × _leafCount aggregates (root 1, children of k at
    // 2k and 2k + 1, element i at leaf _leafCount + i, identity padding past Count). _tags[k], for internal
    // nodes only, is an update that has already been applied to _nodes[k] but not yet to k's descendants.
    // So _nodes[k] is correct once every ancestor of k has been pushed, and an operation that reads inside
    // a block first pushes the tags on the path to it. Tags other than the identity are only ever placed on
    // blocks that lie wholly within [0, Count).

    private readonly T[] _nodes;
    private readonly TAction[] _tags;
    private readonly int _leafCount;
    private readonly int _height;
    private readonly int _count;
    private int _version;

    #region Constructors

    /// <summary>Initializes a new instance with <paramref name="length"/> elements, each equal to the identity. O(n).</summary>
    /// <param name="length">The number of elements.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="length"/> is less than zero or greater than <see cref="MaxLength"/>.
    /// </exception>
    public LazySegmentTree(int length)
        : this(length, nameof(length))
    {
        Array.Fill(_nodes, TPolicy.Identity);
    }

    /// <summary>Initializes a new instance that holds a copy of the specified values. O(n).</summary>
    /// <param name="values">The elements, in order.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="values"/> is longer than <see cref="MaxLength"/>.</exception>
    public LazySegmentTree(ReadOnlySpan<T> values)
        : this(values.Length, nameof(values))
    {
        T[] nodes = _nodes;
        values.CopyTo(nodes.AsSpan(_leafCount));
        nodes.AsSpan(_leafCount + _count).Fill(TPolicy.Identity);
        for (int k = _leafCount - 1; k > 0; k--)
        {
            nodes[k] = TPolicy.Combine(nodes[2 * k], nodes[(2 * k) + 1]);
        }
    }

    /// <summary>Initializes a new instance that holds the elements of the specified collection, in order. O(n).</summary>
    /// <param name="collection">The elements to copy into the tree.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="collection"/> has more than <see cref="MaxLength"/> elements.</exception>
    public LazySegmentTree(IEnumerable<T> collection)
        : this(ToSpan(collection))
    {
    }

    private LazySegmentTree(int length, string paramName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length, paramName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxLength, paramName);

        _count = length;
        _leafCount = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(length, 1));
        _height = BitOperations.Log2((uint)_leafCount);
        _nodes = new T[2 * _leafCount];
        _tags = new TAction[_leafCount];
        Array.Fill(_tags, TPolicy.IdentityAction);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements, which is fixed when the tree is created.</summary>
    public int Count => _count;

    /// <summary>Gets or sets the element at the specified index. O(log n).</summary>
    /// <param name="index">The zero-based index of the element.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            int k = _leafCount + index;
            PushPathTo(k);
            return _nodes[k];
        }

        set
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            int k = _leafCount + index;
            PushPathTo(k);
            _nodes[k] = value;
            for (k >>= 1; k > 0; k >>= 1)
            {
                Pull(k);
            }

            _version++;
        }
    }

    #endregion

    #region Updates

    /// <summary>Applies an update to every element in a range. O(log n).</summary>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <param name="action">The update, such as the amount to add or the value to assign.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>To update a single element, pass a <paramref name="count"/> of 1.</remarks>
    public void Apply(int index, int count, TAction action)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            return;
        }

        int left = _leafCount + index;
        int right = left + count;
        PushBoundaries(left, right);

        // Tag the blocks that make up [left, right), exactly those Aggregate would combine.
        int l = left;
        int r = right;
        for (int length = 1; l < r; length <<= 1)
        {
            if ((l & 1) != 0)
            {
                ApplyToNode(l++, action, length);
            }

            if ((r & 1) != 0)
            {
                ApplyToNode(--r, action, length);
            }

            l >>= 1;
            r >>= 1;
        }

        // Recompute the ancestors of the two boundary blocks, bottom up.
        for (int i = 1; i <= _height; i++)
        {
            if (((left >> i) << i) != left)
            {
                Pull(left >> i);
            }

            if (((right >> i) << i) != right)
            {
                Pull((right - 1) >> i);
            }
        }

        _version++;
    }

    /// <summary>Applies an update to every element in a range. O(log n).</summary>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <param name="action">The update, such as the amount to add or the value to assign.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not a valid range of elements.</exception>
    public void Apply(Range range, TAction action)
    {
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, _count);
        Apply(index, count, action);
    }

    #endregion

    #region Aggregates

    /// <summary>Returns the aggregate of every element. O(1).</summary>
    /// <returns>
    /// <c>Combine(this[0], this[1], …, this[Count - 1])</c>, or <see cref="IMonoid{T}.Identity"/> if the tree is empty.
    /// </returns>
    public T Aggregate() => _nodes[1];

    /// <summary>Returns the aggregate of a range of elements. O(log n).</summary>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <returns>
    /// <c>Combine(this[index], …, this[index + count - 1])</c>, or <see cref="IMonoid{T}.Identity"/> if
    /// <paramref name="count"/> is zero.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    public T Aggregate(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == _count)
        {
            return _nodes[1];
        }

        if (count == 0)
        {
            return TPolicy.Identity;
        }

        int left = _leafCount + index;
        int right = left + count;
        PushBoundaries(left, right);

        T[] nodes = _nodes;
        T leftSum = TPolicy.Identity;
        T rightSum = TPolicy.Identity;
        while (left < right)
        {
            if ((left & 1) != 0)
            {
                leftSum = TPolicy.Combine(leftSum, nodes[left++]);
            }

            if ((right & 1) != 0)
            {
                rightSum = TPolicy.Combine(nodes[--right], rightSum);
            }

            left >>= 1;
            right >>= 1;
        }

        return TPolicy.Combine(leftSum, rightSum);
    }

    /// <summary>Returns the aggregate of a range of elements. O(log n).</summary>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>The aggregate of the elements in <paramref name="range"/>, or <see cref="IMonoid{T}.Identity"/> if it is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not a valid range of elements.</exception>
    public T Aggregate(Range range)
    {
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, _count);
        return Aggregate(index, count);
    }

    #endregion

    #region Searching

    /// <summary>
    /// Returns how far a range that begins at <paramref name="start"/> can extend while
    /// <paramref name="predicate"/> holds for its aggregate. O(log n) calls to the predicate.
    /// </summary>
    /// <param name="start">The zero-based index at which the range begins; may equal <see cref="Count"/>.</param>
    /// <param name="predicate">
    /// A test of an aggregate. It must return <see langword="true"/> for <see cref="IMonoid{T}.Identity"/>, and
    /// must be <em>monotone</em>: once it fails for a range, it fails for every longer range with the same start.
    /// </param>
    /// <returns>
    /// An index <c>end</c>, with <paramref name="start"/> ≤ <c>end</c> ≤ <see cref="Count"/>, such that
    /// <paramref name="predicate"/> holds for <c>Aggregate(start, end - start)</c> and, unless <c>end</c> is
    /// <see cref="Count"/>, fails for <c>Aggregate(start, end - start + 1)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is less than zero or greater than <see cref="Count"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="predicate"/> returns <see langword="false"/> for the identity.</exception>
    /// <remarks>See <see cref="SegmentTree{T, TOp}.MaxRight"/> for examples.</remarks>
    public int MaxRight(int start, Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if ((uint)start > (uint)_count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(start, nameof(start));
        }

        ValidatePredicate(predicate);
        if (start == _count)
        {
            return _count;
        }

        T[] nodes = _nodes;
        int leafCount = _leafCount;
        int k = leafCount + start;
        PushPathTo(k);
        T sum = TPolicy.Identity;
        do
        {
            while ((k & 1) == 0)
            {
                k >>= 1;
            }

            T next = TPolicy.Combine(sum, nodes[k]);
            if (!predicate(next))
            {
                while (k < leafCount)
                {
                    Push(k);
                    k *= 2;
                    next = TPolicy.Combine(sum, nodes[k]);
                    if (predicate(next))
                    {
                        sum = next;
                        k++;
                    }
                }

                return k - leafCount;
            }

            sum = next;
            k++;
        }
        while (!BitOperations.IsPow2(k));

        return _count;
    }

    /// <summary>
    /// Returns how far a range that ends just before <paramref name="end"/> can extend to the left while
    /// <paramref name="predicate"/> holds for its aggregate. O(log n) calls to the predicate.
    /// </summary>
    /// <param name="end">The zero-based index just past the end of the range; may equal <see cref="Count"/>.</param>
    /// <param name="predicate">
    /// A test of an aggregate. It must return <see langword="true"/> for <see cref="IMonoid{T}.Identity"/>, and
    /// must be <em>monotone</em>: once it fails for a range, it fails for every longer range with the same end.
    /// </param>
    /// <returns>
    /// An index <c>start</c>, with 0 ≤ <c>start</c> ≤ <paramref name="end"/>, such that <paramref name="predicate"/>
    /// holds for <c>Aggregate(start, end - start)</c> and, unless <c>start</c> is 0, fails for
    /// <c>Aggregate(start - 1, end - start + 1)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="end"/> is less than zero or greater than <see cref="Count"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="predicate"/> returns <see langword="false"/> for the identity.</exception>
    public int MinLeft(int end, Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if ((uint)end > (uint)_count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(end, nameof(end));
        }

        ValidatePredicate(predicate);
        if (end == 0)
        {
            return 0;
        }

        T[] nodes = _nodes;
        int leafCount = _leafCount;
        int k = leafCount + end;
        PushPathTo(k - 1);
        T sum = TPolicy.Identity;
        do
        {
            k--;
            while (k > 1 && (k & 1) != 0)
            {
                k >>= 1;
            }

            T next = TPolicy.Combine(nodes[k], sum);
            if (!predicate(next))
            {
                while (k < leafCount)
                {
                    Push(k);
                    k = (2 * k) + 1;
                    next = TPolicy.Combine(nodes[k], sum);
                    if (predicate(next))
                    {
                        sum = next;
                        k--;
                    }
                }

                return k + 1 - leafCount;
            }

            sum = next;
        }
        while (!BitOperations.IsPow2(k));

        return 0;
    }

    #endregion

    #region Copying

    /// <summary>Copies the elements, in order, to a new array. O(n).</summary>
    /// <returns>An array containing the elements of the tree.</returns>
    /// <remarks>Pushes every pending tag down to the leaves first.</remarks>
    public T[] ToArray()
    {
        PushAll();
        return _nodes.AsSpan(_leafCount, _count).ToArray();
    }

    #endregion

    #region Lazy propagation

    /// <summary>Applies an update to node <paramref name="k"/>, which covers <paramref name="length"/> leaves, and tags it if it is internal.</summary>
    private void ApplyToNode(int k, TAction action, int length)
    {
        _nodes[k] = TPolicy.Apply(action, _nodes[k], length);
        if (k < _leafCount)
        {
            _tags[k] = TPolicy.Compose(action, _tags[k]);
        }
    }

    /// <summary>Passes internal node <paramref name="k"/>'s tag to its children and clears it.</summary>
    private void Push(int k)
    {
        ref TAction tag = ref _tags[k];
        int childLength = _leafCount >> (BitOperations.Log2((uint)k) + 1);
        ApplyToNode(2 * k, tag, childLength);
        ApplyToNode((2 * k) + 1, tag, childLength);
        tag = TPolicy.IdentityAction;
    }

    /// <summary>Recomputes internal node <paramref name="k"/> from its children, which are up to date.</summary>
    private void Pull(int k) => _nodes[k] = TPolicy.Combine(_nodes[2 * k], _nodes[(2 * k) + 1]);

    /// <summary>Pushes every tag from the root down to node <paramref name="k"/>'s parent, so that node <paramref name="k"/> is up to date.</summary>
    private void PushPathTo(int k)
    {
        for (int i = _height; i >= 1; i--)
        {
            Push(k >> i);
        }
    }

    /// <summary>
    /// Pushes the tags above the two ends of the leaf range [<paramref name="left"/>, <paramref name="right"/>), so that
    /// every block inside it is up to date. Blocks that start at <paramref name="left"/> or end at
    /// <paramref name="right"/> need no push from that side.
    /// </summary>
    private void PushBoundaries(int left, int right)
    {
        for (int i = _height; i >= 1; i--)
        {
            if (((left >> i) << i) != left)
            {
                Push(left >> i);
            }

            if (((right >> i) << i) != right)
            {
                Push((right - 1) >> i);
            }
        }
    }

    /// <summary>Pushes every tag down to the leaves. O(n).</summary>
    private void PushAll()
    {
        // Parents have smaller indexes than their children, so one forward pass pushes top-down.
        for (int k = 1; k < _leafCount; k++)
        {
            Push(k);
        }
    }

    #endregion

    #region Helpers

    private static ReadOnlySpan<T> ToSpan(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return collection switch
        {
            T[] array => array,
            List<T> list => CollectionsMarshal.AsSpan(list),
            _ => collection.ToArray(),
        };
    }

    private static void ValidatePredicate(Predicate<T> predicate)
    {
        if (!predicate(TPolicy.Identity))
        {
            ThrowHelper.ThrowPredicateRejectsIdentity();
        }
    }

    #endregion
}
