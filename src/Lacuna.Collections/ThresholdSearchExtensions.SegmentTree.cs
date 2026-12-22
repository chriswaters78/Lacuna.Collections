using System.Numerics;

namespace Lacuna.Collections;

// The same recipes for SegmentTree<T, TOp>, by index only. They follow the dictionary's names and rules (see the
// class remarks), with the tree's own range forms: overloads with (index, count) or a Range, as Aggregate has.
public static partial class ThresholdSearchExtensions
{
    #region Segment tree: at least, with the maximum

    /// <summary>Returns the index of the first element that is greater than or equal to a threshold. O(log n).</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the first element that is at least <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfFirstAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T> =>
        IndexOfFirstAtLeast(tree, threshold, 0);

    /// <summary>
    /// Returns the index of the first element, at or after <paramref name="startIndex"/>, that is greater than or equal
    /// to a threshold. O(log n).
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first element at or after <paramref name="startIndex"/> that is at least
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or greater than <c>Count</c>, or <paramref name="threshold"/> is NaN.
    /// </exception>
    /// <remarks><c>MaxRight(startIndex, max =&gt; max &lt; threshold)</c>, or -1 where that returns <c>Count</c>.</remarks>
    public static int IndexOfFirstAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold, int startIndex)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfStartOutOfRange(tree.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfFirst(tree, startIndex, !(MaxMonoid<T>.Identity < threshold), max => max < threshold);
    }

    /// <summary>Returns the index of the last element that is greater than or equal to a threshold. O(log n).</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the last element that is at least <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfLastAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        return IndexOfLastAtLeast(tree, threshold, tree.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last element, at or before <paramref name="startIndex"/>, that is greater than or equal
    /// to a threshold. O(log n).
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the tree is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last element at or before <paramref name="startIndex"/> that is at least
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty tree),
    /// or <paramref name="threshold"/> is NaN.
    /// </exception>
    /// <remarks><c>MinLeft(startIndex + 1, max =&gt; max &lt; threshold) - 1</c>.</remarks>
    public static int IndexOfLastAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold, int startIndex)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfBackwardStartOutOfRange(tree.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfLast(tree, startIndex, !(MaxMonoid<T>.Identity < threshold), max => max < threshold);
    }

    /// <summary>
    /// Returns every element that is greater than or equal to a threshold, with its index, in order. O((k + 1) log n)
    /// for k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>An enumerable over the index and value of every element that is at least <paramref name="threshold"/>, in index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; !(value &lt; threshold)</c>, which is exact on the maximum, so
    /// the search skips every block with no match. A NaN value counts as meeting every threshold and is returned. The
    /// results are enumerated lazily; see <see cref="SegmentTree{T, TOp}.EnumerateMatches(Predicate{T})"/>.
    /// </remarks>
    public static SegmentTree<T, MaxMonoid<T>>.MatchEnumerable EnumerateAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(value => !(value < threshold));
    }

    /// <summary>
    /// Returns every element in a range that is greater than or equal to a threshold, with its index, in order.
    /// O((k + 1) log n) for k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <returns>
    /// An enumerable over the index and value of every element in the range that is at least
    /// <paramref name="threshold"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="index"/> or <paramref name="count"/> is less than zero.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateAtLeast{T}(SegmentTree{T, MaxMonoid{T}}, T)"/>.</remarks>
    public static SegmentTree<T, MaxMonoid<T>>.MatchEnumerable EnumerateAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold, int index, int count)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(index, count, value => !(value < threshold));
    }

    /// <summary>
    /// Returns every element in a range that is greater than or equal to a threshold, with its index, in order.
    /// O((k + 1) log n) for k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the maximum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>
    /// An enumerable over the index and value of every element in <paramref name="range"/> that is at least
    /// <paramref name="threshold"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="range"/> is not a valid range of elements.
    /// </exception>
    /// <remarks>See <see cref="EnumerateAtLeast{T}(SegmentTree{T, MaxMonoid{T}}, T)"/>.</remarks>
    public static SegmentTree<T, MaxMonoid<T>>.MatchEnumerable EnumerateAtLeast<T>(this SegmentTree<T, MaxMonoid<T>> tree, T threshold, Range range)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(range, value => !(value < threshold));
    }

    #endregion

    #region Segment tree: at most, with the minimum

    /// <summary>Returns the index of the first element that is less than or equal to a threshold. O(log n).</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the first element that is at most <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfFirstAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T> =>
        IndexOfFirstAtMost(tree, threshold, 0);

    /// <summary>
    /// Returns the index of the first element, at or after <paramref name="startIndex"/>, that is less than or equal to
    /// a threshold. O(log n).
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first element at or after <paramref name="startIndex"/> that is at most
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or greater than <c>Count</c>, or <paramref name="threshold"/> is NaN.
    /// </exception>
    /// <remarks><c>MaxRight(startIndex, min =&gt; min &gt; threshold)</c>, or -1 where that returns <c>Count</c>.</remarks>
    public static int IndexOfFirstAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold, int startIndex)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfStartOutOfRange(tree.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfFirst(tree, startIndex, !(MinMonoid<T>.Identity > threshold), min => min > threshold);
    }

    /// <summary>Returns the index of the last element that is less than or equal to a threshold. O(log n).</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the last element that is at most <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfLastAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        return IndexOfLastAtMost(tree, threshold, tree.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last element, at or before <paramref name="startIndex"/>, that is less than or equal to
    /// a threshold. O(log n).
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the tree is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last element at or before <paramref name="startIndex"/> that is at most
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty tree),
    /// or <paramref name="threshold"/> is NaN.
    /// </exception>
    /// <remarks><c>MinLeft(startIndex + 1, min =&gt; min &gt; threshold) - 1</c>.</remarks>
    public static int IndexOfLastAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold, int startIndex)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfBackwardStartOutOfRange(tree.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfLast(tree, startIndex, !(MinMonoid<T>.Identity > threshold), min => min > threshold);
    }

    /// <summary>
    /// Returns every element that is less than or equal to a threshold, with its index, in order. O((k + 1) log n) for
    /// k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>An enumerable over the index and value of every element that is at most <paramref name="threshold"/>, in index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; !(value &gt; threshold)</c>, which is exact on the minimum, so
    /// the search skips every block with no match. A NaN value counts as meeting every threshold and is returned. The
    /// results are enumerated lazily; see <see cref="SegmentTree{T, TOp}.EnumerateMatches(Predicate{T})"/>.
    /// </remarks>
    public static SegmentTree<T, MinMonoid<T>>.MatchEnumerable EnumerateAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(value => !(value > threshold));
    }

    /// <summary>
    /// Returns every element in a range that is less than or equal to a threshold, with its index, in order.
    /// O((k + 1) log n) for k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <returns>
    /// An enumerable over the index and value of every element in the range that is at most
    /// <paramref name="threshold"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="index"/> or <paramref name="count"/> is less than zero.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateAtMost{T}(SegmentTree{T, MinMonoid{T}}, T)"/>.</remarks>
    public static SegmentTree<T, MinMonoid<T>>.MatchEnumerable EnumerateAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold, int index, int count)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(index, count, value => !(value > threshold));
    }

    /// <summary>
    /// Returns every element in a range that is less than or equal to a threshold, with its index, in order.
    /// O((k + 1) log n) for k matches.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="tree">The tree, which keeps the minimum of its elements.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>
    /// An enumerable over the index and value of every element in <paramref name="range"/> that is at most
    /// <paramref name="threshold"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="range"/> is not a valid range of elements.
    /// </exception>
    /// <remarks>See <see cref="EnumerateAtMost{T}(SegmentTree{T, MinMonoid{T}}, T)"/>.</remarks>
    public static SegmentTree<T, MinMonoid<T>>.MatchEnumerable EnumerateAtMost<T>(this SegmentTree<T, MinMonoid<T>> tree, T threshold, Range range)
        where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfNaN(threshold);
        return tree.EnumerateMatches(range, value => !(value > threshold));
    }

    #endregion

    #region Segment tree: every true value, with any

    /// <summary>Returns the index of the first element that is <see langword="true"/>. O(log n).</summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <returns>The zero-based index of the first element that is <see langword="true"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    public static int IndexOfFirstTrue(this SegmentTree<bool, AnyMonoid> tree) => IndexOfFirstTrue(tree, 0);

    /// <summary>
    /// Returns the index of the first element, at or after <paramref name="startIndex"/>, that is
    /// <see langword="true"/>. O(log n).
    /// </summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first element at or after <paramref name="startIndex"/> that is
    /// <see langword="true"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startIndex"/> is less than zero or greater than <c>Count</c>.</exception>
    /// <remarks><c>MaxRight(startIndex, any =&gt; !any)</c>: a block with no <see langword="true"/> element has <see langword="false"/> as its aggregate.</remarks>
    public static int IndexOfFirstTrue(this SegmentTree<bool, AnyMonoid> tree, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfStartOutOfRange(tree.Count, startIndex);
        return IndexOfFirst(tree, startIndex, everyValueMeets: false, IsFalse);
    }

    /// <summary>Returns the index of the last element that is <see langword="true"/>. O(log n).</summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <returns>The zero-based index of the last element that is <see langword="true"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    public static int IndexOfLastTrue(this SegmentTree<bool, AnyMonoid> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return IndexOfLastTrue(tree, tree.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last element, at or before <paramref name="startIndex"/>, that is
    /// <see langword="true"/>. O(log n).
    /// </summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the tree is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last element at or before <paramref name="startIndex"/> that is
    /// <see langword="true"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty tree).
    /// </exception>
    public static int IndexOfLastTrue(this SegmentTree<bool, AnyMonoid> tree, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ThrowIfBackwardStartOutOfRange(tree.Count, startIndex);
        return IndexOfLast(tree, startIndex, everyValueMeets: false, IsFalse);
    }

    /// <summary>Returns every element that is <see langword="true"/>, with its index, in order. O((k + 1) log n) for k matches.</summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <returns>An enumerable over the index (and value) of every element that is <see langword="true"/>, in index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; value</c>: a block whose <see cref="AnyMonoid"/> aggregate is
    /// <see langword="false"/> holds no <see langword="true"/> element, so the search skips it. Suits sparse flags such
    /// as "booked" over a long calendar. The results are enumerated lazily; see
    /// <see cref="SegmentTree{T, TOp}.EnumerateMatches(Predicate{T})"/>.
    /// </remarks>
    public static SegmentTree<bool, AnyMonoid>.MatchEnumerable EnumerateTrue(this SegmentTree<bool, AnyMonoid> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return tree.EnumerateMatches(IsTrue);
    }

    /// <summary>
    /// Returns every element in a range that is <see langword="true"/>, with its index, in order. O((k + 1) log n) for
    /// k matches.
    /// </summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <param name="index">The zero-based index of the first element in the range.</param>
    /// <param name="count">The number of elements in the range.</param>
    /// <returns>An enumerable over the index (and value) of every element in the range that is <see langword="true"/>, in index order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateTrue(SegmentTree{bool, AnyMonoid})"/>.</remarks>
    public static SegmentTree<bool, AnyMonoid>.MatchEnumerable EnumerateTrue(this SegmentTree<bool, AnyMonoid> tree, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return tree.EnumerateMatches(index, count, IsTrue);
    }

    /// <summary>
    /// Returns every element in a range that is <see langword="true"/>, with its index, in order. O((k + 1) log n) for
    /// k matches.
    /// </summary>
    /// <param name="tree">The tree, which keeps whether any of its elements is <see langword="true"/>.</param>
    /// <param name="range">The range of elements, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>
    /// An enumerable over the index (and value) of every element in <paramref name="range"/> that is
    /// <see langword="true"/>, in index order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not a valid range of elements.</exception>
    /// <remarks>See <see cref="EnumerateTrue(SegmentTree{bool, AnyMonoid})"/>.</remarks>
    public static SegmentTree<bool, AnyMonoid>.MatchEnumerable EnumerateTrue(this SegmentTree<bool, AnyMonoid> tree, Range range)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return tree.EnumerateMatches(range, IsTrue);
    }

    #endregion

    #region Segment tree helpers

    /// <summary>As the dictionary's <c>IndexOfFirst</c>, over the tree's <see cref="SegmentTree{T, TOp}.MaxRight"/>.</summary>
    private static int IndexOfFirst<T, TOp>(SegmentTree<T, TOp> tree, int startIndex, bool everyValueMeets, Predicate<T> misses)
        where TOp : struct, IMonoid<T>
    {
        int count = tree.Count;
        if (everyValueMeets)
        {
            return startIndex < count ? startIndex : -1;
        }

        int end = tree.MaxRight(startIndex, misses);
        return end < count ? end : -1;
    }

    /// <summary>As the dictionary's <c>IndexOfLast</c>, over the tree's <see cref="SegmentTree{T, TOp}.MinLeft"/>.</summary>
    private static int IndexOfLast<T, TOp>(SegmentTree<T, TOp> tree, int startIndex, bool everyValueMeets, Predicate<T> misses)
        where TOp : struct, IMonoid<T>
    {
        if (everyValueMeets || startIndex < 0)
        {
            return startIndex;
        }

        return tree.MinLeft(startIndex + 1, misses) - 1;
    }

    #endregion
}
