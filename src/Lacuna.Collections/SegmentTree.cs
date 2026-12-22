using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a fixed-length sequence of values that can aggregate any range of them with an associative
/// operation, and change any one of them, both in O(log n) time.
/// </summary>
/// <typeparam name="T">The type of elements in the tree.</typeparam>
/// <typeparam name="TOp">
/// The operation that aggregates elements: a <see langword="struct"/> that implements <see cref="IMonoid{T}"/>,
/// such as <see cref="SumMonoid{T}"/>, <see cref="MinMonoid{T}"/> or <see cref="MaxMonoid{T}"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// A segment tree keeps, for every power-of-two-aligned block of elements, the aggregate of that block. Any
/// range <c>[index, index + count)</c> is covered by at most 2 log n blocks, so <see cref="Aggregate(int, int)"/>
/// combines at most that many values instead of scanning the range. Changing an element updates the log n
/// blocks that contain it. The aggregate of every element is kept at the root and read in O(1).
/// </para>
/// <para>
/// The block aggregates also drive searches: <see cref="MaxRight"/> and <see cref="MinLeft"/> find where a running
/// aggregate crosses a boundary, and <see cref="EnumerateMatches(Predicate{T})"/> finds every element that passes a test
/// by skipping the blocks whose aggregates rule it out. <see cref="ThresholdSearchExtensions"/> builds threshold
/// searches on them for <see cref="MaxMonoid{T}"/>, <see cref="MinMonoid{T}"/> and <see cref="AnyMonoid"/>.
/// </para>
/// <para>
/// The operation must be associative and <see cref="IMonoid{T}.Identity"/> must be its identity; see
/// <see cref="IMonoid{T}"/>. It need not be commutative: operands are always combined in sequence order.
/// Arithmetic is whatever <typeparamref name="TOp"/> does; the ready-made monoids are unchecked, so integer
/// overflow wraps around and does not throw.
/// </para>
/// <para>
/// Use <see cref="LazySegmentTree{T, TAction, TPolicy}"/> to change a whole range of elements in O(log n).
/// </para>
/// <para>
/// The length is fixed when the tree is created. Instance members are not thread safe. Because the length
/// never changes, enumerating while elements are being set is allowed and sees the current values, as with
/// an array.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var sums = new SegmentTree&lt;int, SumMonoid&lt;int&gt;&gt;([5, 3, 8, 6, 1]);
/// int total = sums.Aggregate();          // 23, O(1)
/// int middle = sums.Aggregate(1, 3);     // 3 + 8 + 6 = 17
/// sums[2] = 0;                           // O(log n)
/// int prefix = sums.Aggregate(..3);      // 5 + 3 + 0 = 8
/// int end = sums.MaxRight(0, s =&gt; s &lt;= 10); // 3: the longest prefix with a sum of at most 10 is [0, 3)
///
/// var peaks = new SegmentTree&lt;int, MaxMonoid&lt;int&gt;&gt;([5, 3, 8, 6, 1]);
/// foreach (var (index, value) in peaks.EnumerateAtLeast(6)) // (2, 8) and (3, 6), skipping blocks whose max is below 6
///     Console.WriteLine($"{index}: {value}");
/// </code>
/// </example>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(SegmentTreeDebugView<,>))]
public sealed partial class SegmentTree<T, TOp> : IReadOnlyList<T>
    where TOp : struct, IMonoid<T>
{
    /// <summary>The largest supported length: 2^29, the most for which the node array fits in an array.</summary>
    public const int MaxLength = 1 << 29;

    // Layout
    // ------
    // A complete binary tree in one array of 2 × _leafCount values, where _leafCount is the smallest power
    // of two that is at least Count (and at least 1). Node 1 is the root, node k has children 2k and 2k + 1,
    // and element i is the leaf at _leafCount + i. Leaves past Count hold the identity, so every internal
    // node is simply Combine(left child, right child) and searches never need a bounds special case.
    // Node 0 is unused. Rounding up to a power of two (rather than the 2n-node layout) keeps operands in
    // sequence order for non-commutative operations and lets MaxRight and MinLeft descend the tree.

    private readonly T[] _nodes;
    private readonly int _leafCount;
    private readonly int _count;

    #region Constructors

    /// <summary>Initializes a new instance with <paramref name="length"/> elements, each equal to the identity. O(n).</summary>
    /// <param name="length">The number of elements.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="length"/> is less than zero or greater than <see cref="MaxLength"/>.
    /// </exception>
    public SegmentTree(int length)
        : this(length, nameof(length))
    {
        Array.Fill(_nodes, TOp.Identity);
    }

    /// <summary>Initializes a new instance that holds a copy of the specified values. O(n).</summary>
    /// <param name="values">The elements, in order.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="values"/> is longer than <see cref="MaxLength"/>.</exception>
    public SegmentTree(ReadOnlySpan<T> values)
        : this(values.Length, nameof(values))
    {
        values.CopyTo(_nodes.AsSpan(_leafCount));
        Build();
    }

    /// <summary>Initializes a new instance that holds the elements of the specified collection, in order. O(n).</summary>
    /// <param name="collection">The elements to copy into the tree.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="collection"/> has more than <see cref="MaxLength"/> elements.</exception>
    public SegmentTree(IEnumerable<T> collection)
        : this(ToSpan(collection))
    {
    }

    private SegmentTree(int length, string paramName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length, paramName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxLength, paramName);

        _count = length;
        _leafCount = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(length, 1));
        _nodes = new T[2 * _leafCount];
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements, which is fixed when the tree is created.</summary>
    public int Count => _count;

    /// <summary>Gets or sets the element at the specified index. Getting is O(1); setting is O(log n).</summary>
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

            return _nodes[_leafCount + index];
        }

        set
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            T[] nodes = _nodes;
            int k = _leafCount + index;
            nodes[k] = value;
            for (k >>= 1; k > 0; k >>= 1)
            {
                NodeAt(nodes, k) = TOp.Combine(NodeAt(nodes, 2 * k), NodeAt(nodes, (2 * k) + 1));
            }
        }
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

        T[] nodes = _nodes;
        int left = _leafCount + index;
        int right = left + count;
        T leftSum = TOp.Identity;
        T rightSum = TOp.Identity;

        // Climb from both ends, folding in each block that lies wholly inside the range. Blocks taken on
        // the left come after everything already in leftSum; those on the right come before rightSum.
        while (left < right)
        {
            if ((left & 1) != 0)
            {
                leftSum = TOp.Combine(leftSum, NodeAt(nodes, left++));
            }

            if ((right & 1) != 0)
            {
                rightSum = TOp.Combine(NodeAt(nodes, --right), rightSum);
            }

            left >>= 1;
            right >>= 1;
        }

        return TOp.Combine(leftSum, rightSum);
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
    /// <remarks>
    /// <para>
    /// This is a binary search on the tree rather than over indexes, so it costs O(log n), not O(log² n).
    /// Examples: with <see cref="SumMonoid{T}"/> of non-negative values and <c>s =&gt; s &lt;= budget</c>, the
    /// result is the end of the longest affordable run from <paramref name="start"/>. With
    /// <see cref="MaxMonoid{T}"/> and <c>m =&gt; m &lt; threshold</c>, the result is the index of the first
    /// element at or after <paramref name="start"/> that is at least <c>threshold</c>, or <see cref="Count"/>
    /// if there is none.
    /// </para>
    /// <para>If the predicate is not monotone, the result is some index at which it changes from true to false.</para>
    /// </remarks>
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
        T sum = TOp.Identity;
        do
        {
            // Climb while k is a left child: its parent's block starts at the same index and is larger.
            while ((k & 1) == 0)
            {
                k >>= 1;
            }

            T next = TOp.Combine(sum, NodeAt(nodes, k));
            if (!predicate(next))
            {
                // The answer is inside block k: descend, taking each left child that still passes.
                while (k < leafCount)
                {
                    k *= 2;
                    next = TOp.Combine(sum, NodeAt(nodes, k));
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
        while (!BitOperations.IsPow2(k)); // reaching a power of two means the block ran past the last leaf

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
    /// <remarks>The mirror image of <see cref="MaxRight"/>; see its remarks.</remarks>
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
        T sum = TOp.Identity;
        do
        {
            // Step to the block that ends at the current boundary, then climb while it is a right child.
            k--;
            while (k > 1 && (k & 1) != 0)
            {
                k >>= 1;
            }

            T next = TOp.Combine(NodeAt(nodes, k), sum);
            if (!predicate(next))
            {
                // The answer is inside block k: descend, taking each right child that still passes.
                while (k < leafCount)
                {
                    k = (2 * k) + 1;
                    next = TOp.Combine(NodeAt(nodes, k), sum);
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
        while (!BitOperations.IsPow2(k)); // a power of two is a leftmost block: nothing remains to its left

        return 0;
    }

    /// <summary>
    /// Returns every element whose value passes <paramref name="predicate"/>, with its index, in order, skipping each
    /// block of elements whose aggregate the predicate rules out. O((k + 1) log n) calls to the predicate for k
    /// matches when the predicate is exact on aggregates.
    /// </summary>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of blocks of elements and to single elements. It must be
    /// <em>sound</em>: if it returns <see langword="false"/> for the aggregate of a block, it must return
    /// <see langword="false"/> for every element in the block. For example, <c>v =&gt; v &gt;= x</c> with
    /// <see cref="MaxMonoid{T}"/>, for values that are never NaN.
    /// </param>
    /// <returns>An enumerable over the index and value of every element that passes <paramref name="predicate"/>, in index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The result is that of filtering every element with <paramref name="predicate"/>, but the search walks the
    /// tree: a block whose aggregate the predicate rules out is skipped whole, a block it does not rule out is searched
    /// one level down, and each element reached at the bottom is tested on its own. This is the third kind of query an
    /// aggregate supports, after folding a range (<see cref="Aggregate(int, int)"/>) and finding where a running
    /// aggregate crosses a boundary (<see cref="MaxRight"/>): <see cref="MaxRight"/> finds the first match, this finds
    /// them all.
    /// </para>
    /// <para>
    /// The cost is O((k + 1) log n) predicate calls for k matches when the predicate is also <em>exact</em> on
    /// aggregates, true for a block only if some element in it passes, as <c>max &gt;= x</c>, <c>min &lt;= x</c> and
    /// <see cref="AnyMonoid"/>'s <c>b =&gt; b</c> are. A looser predicate makes the search descend into blocks that
    /// hold no match; it still tests each node at most once, so it never costs more than about two calls per element
    /// searched.
    /// </para>
    /// <para>
    /// Every element returned has been tested on its own value, so a predicate that is not sound never adds an element
    /// that fails; it can only miss elements in the blocks it wrongly rules out. The predicate never sees a block that
    /// reaches outside the range searched, so it is never called with the identity that pads the tree.
    /// </para>
    /// <para>
    /// The predicate runs as the result is enumerated, not when this method is called. Setting elements while
    /// enumerating is allowed, as with <see cref="GetEnumerator"/>: elements not yet reached are tested with their
    /// current values, and elements already passed are not revisited.
    /// </para>
    /// <para>
    /// <see cref="ThresholdSearchExtensions"/> has ready-made searches: every value at least a threshold with
    /// <see cref="MaxMonoid{T}"/>, at most one with <see cref="MinMonoid{T}"/>, and every <see langword="true"/>
    /// value with <see cref="AnyMonoid"/>.
    /// </para>
    /// </remarks>
    public MatchEnumerable EnumerateMatches(Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return new MatchEnumerable(this, 0, _count, predicate);
    }

    /// <summary>
    /// Returns every element in a range whose value passes <paramref name="predicate"/>, with its index, in order,
    /// skipping each block of elements whose aggregate the predicate rules out. O((k + 1) log n) calls to the
    /// predicate for k matches when the predicate is exact on aggregates.
    /// </summary>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of blocks of elements and to single elements. It must be
    /// <em>sound</em>: if it returns <see langword="false"/> for the aggregate of a block, it must return
    /// <see langword="false"/> for every element in the block.
    /// </param>
    /// <returns>
    /// An enumerable over the index and value of every element in the range that passes <paramref name="predicate"/>,
    /// in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateMatches(Predicate{T})"/> for the predicate's contract and the cost.</remarks>
    public MatchEnumerable EnumerateMatches(int index, int count, Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        CollectionHelpers.ValidateRange(index, count, _count);
        return new MatchEnumerable(this, index, index + count, predicate);
    }

    /// <summary>
    /// Returns every element in a range whose value passes <paramref name="predicate"/>, with its index, in order,
    /// skipping each block of elements whose aggregate the predicate rules out. O((k + 1) log n) calls to the
    /// predicate for k matches when the predicate is exact on aggregates.
    /// </summary>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of blocks of elements and to single elements. It must be
    /// <em>sound</em>: if it returns <see langword="false"/> for the aggregate of a block, it must return
    /// <see langword="false"/> for every element in the block.
    /// </param>
    /// <returns>
    /// An enumerable over the index and value of every element in <paramref name="range"/> that passes
    /// <paramref name="predicate"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateMatches(Predicate{T})"/> for the predicate's contract and the cost.</remarks>
    public MatchEnumerable EnumerateMatches(Range range, Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, _count);
        return new MatchEnumerable(this, index, index + count, predicate);
    }

    /// <summary>
    /// Returns the index of the first element in [<paramref name="position"/>, <paramref name="end"/>) whose value
    /// passes <paramref name="predicate"/>, skipping every block the predicate rules out, and moves
    /// <paramref name="position"/> just past it; or returns -1 and moves <paramref name="position"/> to
    /// <paramref name="end"/>.
    /// </summary>
    /// <remarks>
    /// From the current position, the walk climbs to the largest aligned block that starts there and still ends by
    /// <paramref name="end"/>. If the predicate rules the block out, the walk moves past it; otherwise it descends,
    /// testing each child it might enter: into the left child if it passes, else into the right child if that
    /// passes, else past the whole block. Only blocks that start at the position are climbed to, and a node is tested
    /// only on the way into it, so each node is tested at most once per enumeration. Between matches the blocks
    /// climbed to first grow and then shrink, as in <see cref="MaxRight"/>, so an exact predicate costs O(log n)
    /// calls per match. The state kept between calls is the position alone; if the predicate throws, it is left
    /// unchanged.
    /// </remarks>
    internal int NextMatch(ref int position, int end, Predicate<T> predicate)
    {
        T[] nodes = _nodes;
        int leafCount = _leafCount;
        int start = position;
        while (start < end)
        {
            // k is the block [start, start + size). Climb while k is a left child whose parent still fits.
            int k = leafCount + start;
            int size = 1;
            while ((k & 1) == 0 && start + (size << 1) <= end)
            {
                k >>= 1;
                size <<= 1;
            }

            bool found = predicate(NodeAt(nodes, k));
            while (found && size > 1)
            {
                k <<= 1;
                size >>= 1;
                if (!predicate(NodeAt(nodes, k)))
                {
                    start += size;
                    k++;
                    found = predicate(NodeAt(nodes, k));
                }
            }

            if (found)
            {
                position = start + 1;
                return start;
            }

            start += size;
        }

        position = end;
        return -1;
    }

    #endregion

    #region Copying

    /// <summary>Returns a read-only view of the elements, in order. O(1).</summary>
    /// <returns>A span over the tree's own storage; it sees later changes to the elements.</returns>
    public ReadOnlySpan<T> AsSpan() => new(_nodes, _leafCount, _count);

    /// <summary>Copies the elements, in order, to a new array. O(n).</summary>
    /// <returns>An array containing the elements of the tree.</returns>
    public T[] ToArray() => AsSpan().ToArray();

    #endregion

    #region Helpers

    private void Build()
    {
        T[] nodes = _nodes;
        nodes.AsSpan(_leafCount + _count).Fill(TOp.Identity);
        for (int k = _leafCount - 1; k > 0; k--)
        {
            nodes[k] = TOp.Combine(nodes[2 * k], nodes[(2 * k) + 1]);
        }
    }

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

    /// <summary>
    /// Returns a node without a bounds check. Only for the loops above, whose indexes stay within
    /// [1, 2 × _leafCount) by construction.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref T NodeAt(T[] nodes, int k)
    {
        Debug.Assert((uint)k < (uint)nodes.Length);
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(nodes), k);
    }

    private static void ValidatePredicate(Predicate<T> predicate)
    {
        if (!predicate(TOp.Identity))
        {
            ThrowHelper.ThrowPredicateRejectsIdentity();
        }
    }

    #endregion
}
