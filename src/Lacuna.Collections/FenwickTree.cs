using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a fixed-length sequence of numbers that supports point updates and prefix or range
/// sums, both in O(log n) time. Also known as a binary indexed tree.
/// </summary>
/// <typeparam name="T">
/// The type of the values. Any type with <c>+</c>, <c>-</c> and an additive identity works, such as
/// <see cref="int"/>, <see cref="long"/>, <see cref="double"/>, <see cref="decimal"/> or <see cref="System.Numerics.Complex"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// A plain array updates a value in O(1) but needs O(n) to sum a range; an array of prefix sums
/// answers a range sum in O(1) but needs O(n) to update a value. <see cref="FenwickTree{T}"/> does
/// both in O(log n), which wins whenever updates and queries are mixed. It uses one array of
/// n + 1 values and no other allocation.
/// </para>
/// <para>
/// Indexes are zero-based. <see cref="PrefixSum(int)"/> takes a count of leading values, and
/// <see cref="RangeSum(int, int)"/> takes an index and a count, like <see cref="List{T}.GetRange"/>.
/// To add a value to every element of a range in O(log n), use <see cref="RangeFenwickTree{T}"/>.
/// </para>
/// <para>
/// Arithmetic is whatever <typeparamref name="T"/>'s operators do, in an unchecked context: integer
/// sums wrap on overflow, <see cref="decimal"/> throws <see cref="OverflowException"/>, and floating-point
/// sums round. Wrapping is harmless for integers: any sum whose true value fits in
/// <typeparamref name="T"/> is returned exactly, even if a partial sum stored inside the tree wrapped.
/// Floating-point sums gather rounding error from the partial sums, and the indexer getter recovers a
/// value by subtraction, so it can differ in the last bits from the value that was set. If an operator
/// throws part-way through an update, the update is partly applied and the contents are no longer
/// meaningful; call <see cref="Clear"/> or build a new tree.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the tree,
/// as with the other generic collections.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class FenwickTree<T> : IReadOnlyList<T>
    where T : IAdditionOperators<T, T, T>, ISubtractionOperators<T, T, T>, IAdditiveIdentity<T, T>
{
    // Tree layout
    // -----------
    // _tree is 1-based: _tree[0] is unused and always the additive identity. For 1 ≤ i ≤ Count,
    // _tree[i] holds the sum of the values at positions (i - lowbit(i), i], where lowbit(i) = i & -i
    // and position p is index p - 1. A prefix sum adds the nodes found by clearing low bits; an update
    // touches the nodes found by adding low bits. Every loop compares as uint so that i + lowbit(i)
    // cannot overflow into a negative index.

    private readonly T[] _tree;
    private int _version;

    #region Constructors

    /// <summary>Initializes a new instance with the specified number of values, all equal to zero.</summary>
    /// <param name="length">The number of values.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is less than zero.</exception>
    public FenwickTree(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _tree = new T[length + 1];
        FillWithZero(_tree);
    }

    /// <summary>Initializes a new instance that holds a copy of the specified values. O(n).</summary>
    /// <param name="values">The initial values.</param>
    public FenwickTree(ReadOnlySpan<T> values)
        : this(BufferFrom(values), build: true)
    {
    }

    /// <summary>Initializes a new instance that holds a copy of the values in the specified collection. O(n).</summary>
    /// <param name="collection">The initial values.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public FenwickTree(IEnumerable<T> collection)
        : this(BufferFrom(collection), build: true)
    {
    }

    /// <summary>
    /// Takes ownership of <paramref name="tree"/>, which holds the values at indexes 1 to n (index 0 is
    /// ignored), and turns it into a tree in place. O(n).
    /// </summary>
    /// <remarks>Private, with a dummy parameter, so that no call site can mistake it for a copying constructor.</remarks>
    private FenwickTree(T[] tree, bool build)
    {
        Debug.Assert(tree.Length >= 1 && build);
        tree[0] = T.AdditiveIdentity;

        // Push each node's total up to its parent once; a node is complete before it is pushed,
        // because all of its children have smaller indexes.
        for (int i = 1; i < tree.Length; i++)
        {
            int parent = i + LowBit(i);
            if ((uint)parent < (uint)tree.Length)
            {
                tree[parent] += tree[i];
            }
        }

        _tree = tree;
    }

    /// <summary>Builds a tree in place from a buffer whose indexes 1 to n hold the values, taking ownership of it. O(n).</summary>
    internal static FenwickTree<T> FromBuffer(T[] tree) => new(tree, build: true);

    #endregion

    #region Properties

    /// <summary>Gets the number of values.</summary>
    public int Count => _tree.Length - 1;

    /// <summary>Gets or sets the value at the specified index. O(log n); the getter is O(1) on average over all indexes.</summary>
    /// <param name="index">The zero-based index of the value.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    /// <remarks>The setter adds the difference between the new value and the current one.</remarks>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            return GetCore(index);
        }

        set
        {
            if ((uint)index >= (uint)Count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            AddCore(index, value - GetCore(index));
            _version++;
        }
    }

    #endregion

    #region Updating

    /// <summary>Adds an amount to the value at the specified index. O(log n).</summary>
    /// <param name="index">The zero-based index of the value.</param>
    /// <param name="delta">The amount to add. Pass a negative amount to subtract.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public void Add(int index, T delta)
    {
        if ((uint)index >= (uint)Count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        AddCore(index, delta);
        _version++;
    }

    /// <summary>Sets every value to zero. O(n).</summary>
    public void Clear()
    {
        FillWithZero(_tree);
        _version++;
    }

    #endregion

    #region Querying

    /// <summary>Returns the sum of the first <paramref name="count"/> values. O(log n).</summary>
    /// <param name="count">The number of leading values to add up, from 0 to <see cref="Count"/>.</param>
    /// <returns>The sum of the values at indexes 0 to <paramref name="count"/> - 1, or zero if <paramref name="count"/> is 0.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is less than zero or greater than <see cref="Count"/>.
    /// </exception>
    public T PrefixSum(int count)
    {
        ValidateCount(count);
        return PrefixSumCore(count);
    }

    /// <summary>Returns the sum of a range of values. O(log n).</summary>
    /// <param name="index">The zero-based index of the first value in the range.</param>
    /// <param name="count">The number of values in the range.</param>
    /// <returns>The sum of the values in the range, or zero if <paramref name="count"/> is 0.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of values.</exception>
    public T RangeSum(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, Count);
        return RangeSumCore(index, count);
    }

    /// <summary>Returns the sum of a range of values. O(log n).</summary>
    /// <param name="range">The range of indexes, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>The sum of the values in the range, or zero if the range is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not within the tree.</exception>
    public T RangeSum(Range range)
    {
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, Count);
        return RangeSumCore(index, count);
    }

    /// <summary>
    /// Returns the smallest index at which the running total of the values reaches a target: the smallest
    /// <c>i</c> with <c>PrefixSum(i + 1) ≥ </c><paramref name="target"/>. O(log n).
    /// </summary>
    /// <param name="target">The running total to reach.</param>
    /// <returns>
    /// The index found, or <see cref="Count"/> if the sum of all the values is less than <paramref name="target"/>.
    /// This is also the number of leading values whose running total stays below <paramref name="target"/>.
    /// Returns 0 when <paramref name="target"/> is zero or negative.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Every value must be zero or positive, so that the running totals never decrease. The tree does
    /// not check this: with a negative value the result is some index, not necessarily the smallest.
    /// </para>
    /// <para>
    /// Values are compared with <see cref="Comparer{T}.Default"/>, so <typeparamref name="T"/> must implement
    /// <see cref="IComparable{T}"/>, as every built-in numeric type does.
    /// </para>
    /// </remarks>
    public int LowerBound(T target) => Search(target, inclusive: false);

    /// <summary>
    /// Returns the smallest index at which the running total of the values exceeds a target: the smallest
    /// <c>i</c> with <c>PrefixSum(i + 1) &gt; </c><paramref name="target"/>. O(log n).
    /// </summary>
    /// <param name="target">The running total to exceed.</param>
    /// <returns>
    /// The index found, or <see cref="Count"/> if the sum of all the values is not greater than
    /// <paramref name="target"/>. This is also the number of leading values whose running total stays
    /// at or below <paramref name="target"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Useful for weighted random choice: with weights as the values and <c>r</c> drawn uniformly from
    /// [0, total), <c>UpperBound(r)</c> picks index <c>i</c> with probability proportional to its weight.
    /// </para>
    /// <para>
    /// The same requirements apply as for <see cref="LowerBound(T)"/>: every value must be zero or positive,
    /// and <typeparamref name="T"/> must implement <see cref="IComparable{T}"/>.
    /// </para>
    /// </remarks>
    public int UpperBound(T target) => Search(target, inclusive: true);

    #endregion

    #region Copying

    /// <summary>Copies all values to an array.</summary>
    /// <param name="array">The destination array.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(T[] array) => CopyTo(array, 0);

    /// <summary>Copies all values to an array starting at the specified index. O(n).</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(T[] array, int arrayIndex) => CopyTo(0, array, arrayIndex, Count);

    /// <summary>Copies a range of values to an array. O(log n + count).</summary>
    /// <param name="index">The zero-based index of the first value to copy.</param>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <param name="count">The number of values to copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/>, <paramref name="arrayIndex"/> or <paramref name="count"/> is less than zero, or <paramref name="arrayIndex"/> is greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The range is not valid for the tree, or the destination array is too small.</exception>
    public void CopyTo(int index, T[] array, int arrayIndex, int count)
    {
        CollectionHelpers.ValidateCopyToArguments(count, array, arrayIndex);
        CollectionHelpers.ValidateRange(index, count, Count);

        CopyValues(index, array.AsSpan(arrayIndex, count));
    }

    /// <summary>Copies the values to a new array. O(n).</summary>
    /// <returns>An array containing the values, in index order.</returns>
    public T[] ToArray()
    {
        if (Count == 0)
        {
            return [];
        }

        var array = new T[Count];
        CopyValues(0, array);
        return array;
    }

    #endregion

    #region Core algorithms

    /// <summary>Adds <paramref name="delta"/> at a valid index, without validation or a version change.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddCore(int index, T delta)
    {
        T[] tree = _tree;
        for (int i = index + 1; (uint)i < (uint)tree.Length; i += LowBit(i))
        {
            tree[i] += delta;
        }
    }

    /// <summary>Returns the sum of the first <paramref name="count"/> values, without validation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal T PrefixSumCore(int count)
    {
        T[] tree = _tree;
        T sum = T.AdditiveIdentity;
        for (int i = count; i > 0; i -= LowBit(i))
        {
            sum += tree[i];
        }

        return sum;
    }

    /// <summary>
    /// Returns the value at a valid index. The node at position p covers (p - lowbit(p), p]; subtracting
    /// the nodes that cover the rest of that span leaves the value at p. That takes one step per trailing
    /// zero bit of p, so O(1) on average and O(log n) at worst.
    /// </summary>
    internal T GetCore(int index)
    {
        T[] tree = _tree;
        int position = index + 1;
        T value = tree[position];
        int stop = position - LowBit(position);
        for (int i = position - 1; i > stop; i -= LowBit(i))
        {
            value -= tree[i];
        }

        return value;
    }

    private T RangeSumCore(int index, int count)
    {
        if (count == 0)
        {
            return T.AdditiveIdentity;
        }

        // Both prefix sums walk down to their common ancestor; only the parts below it differ.
        T[] tree = _tree;
        T sum = T.AdditiveIdentity;
        int high = index + count;
        int low = index;
        while (high > low)
        {
            sum += tree[high];
            high -= LowBit(high);
        }

        while (low > high)
        {
            sum -= tree[low];
            low -= LowBit(low);
        }

        return sum;
    }

    /// <summary>Copies the values from <paramref name="index"/> on into <paramref name="destination"/>. O(log n + length) overall.</summary>
    private void CopyValues(int index, Span<T> destination)
    {
        for (int k = 0; k < destination.Length; k++)
        {
            destination[k] = GetCore(index + k);
        }
    }

    /// <summary>
    /// Binary lifting: descends from the largest power of two, keeping a position whose running total is
    /// still below (or, when <paramref name="inclusive"/>, at or below) the target.
    /// </summary>
    private int Search(T target, bool inclusive)
    {
        T[] tree = _tree;
        int count = Count;
        if (count == 0)
        {
            return 0;
        }

        int limit = inclusive ? 1 : 0;
        int position = 0;
        T remaining = target;
        for (int step = 1 << BitOperations.Log2((uint)count); step > 0; step >>= 1)
        {
            int next = position + step;
            if ((uint)next <= (uint)count && Compare(tree[next], remaining) < limit)
            {
                position = next;
                remaining -= tree[next];
            }
        }

        return position;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LowBit(int i) => i & -i;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Compare(T x, T y) => Comparer<T>.Default.Compare(x, y);

    private static void FillWithZero(T[] array)
    {
        if (EqualityComparer<T>.Default.Equals(T.AdditiveIdentity, default!))
        {
            Array.Clear(array);
        }
        else
        {
            Array.Fill(array, T.AdditiveIdentity);
        }
    }

    private static T[] BufferFrom(ReadOnlySpan<T> values)
    {
        var tree = new T[values.Length + 1];
        values.CopyTo(tree.AsSpan(1));
        return tree;
    }

    private static T[] BufferFrom(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return BufferFrom((collection as T[] ?? collection.ToArray()).AsSpan());
    }

    #endregion

    #region Validation helpers

    /// <summary>Checks that 0 ≤ <paramref name="count"/> ≤ <see cref="Count"/>.</summary>
    internal void ValidateCount(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Count);
    }

    #endregion
}
