using System.Diagnostics;
using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a fixed-length sequence of numbers that supports adding an amount to every value in a
/// range and summing a range, both in O(log n) time.
/// </summary>
/// <typeparam name="T">
/// The type of the values, such as <see cref="int"/>, <see cref="long"/> or <see cref="decimal"/>.
/// It needs multiplication and conversion from <see cref="int"/>, hence <see cref="INumberBase{TSelf}"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// This is the two-tree form of <see cref="FenwickTree{T}"/>. One tree holds the differences
/// d[j] = a[j] - a[j - 1] between neighbouring values and the other holds d[j] × j, so that the sum
/// of the first k values is k × (d[0] + … + d[k-1]) - (0 × d[0] + … + (k-1) × d[k-1]). A range update
/// changes two differences, so it costs four point updates; a prefix sum costs two. It uses about twice
/// the memory of a <see cref="FenwickTree{T}"/> and each operation is about twice as slow, so prefer
/// that type when every update touches a single value.
/// </para>
/// <para>
/// Arithmetic is whatever <typeparamref name="T"/>'s operators do, in an unchecked context. For integers
/// wrapping is harmless: any sum whose true value fits in <typeparamref name="T"/> is returned exactly.
/// <see cref="decimal"/> throws <see cref="OverflowException"/> if k × (partial sum) does not fit, which
/// can happen well before the sums themselves get large. For floating-point types the subtraction
/// above cancels badly once values and lengths are large; use <see cref="FenwickTree{T}"/> instead.
/// If an operator throws part-way through an update, the update is partly applied and the contents
/// are no longer meaningful; call <see cref="Clear"/> or build a new tree.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the tree,
/// as with the other generic collections.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class RangeFenwickTree<T> : IReadOnlyList<T>
    where T : INumberBase<T>
{
    /// <summary>d[j] = a[j] - a[j - 1], with a[-1] = 0. a[i] is the prefix sum of d up to i.</summary>
    private readonly FenwickTree<T> _difference;

    /// <summary>d[j] × j.</summary>
    private readonly FenwickTree<T> _weighted;

    private int _version;

    #region Constructors

    /// <summary>Initializes a new instance with the specified number of values, all equal to zero.</summary>
    /// <param name="length">The number of values.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is less than zero.</exception>
    public RangeFenwickTree(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _difference = new FenwickTree<T>(length);
        _weighted = new FenwickTree<T>(length);
    }

    /// <summary>Initializes a new instance that holds a copy of the specified values. O(n).</summary>
    /// <param name="values">The initial values.</param>
    public RangeFenwickTree(ReadOnlySpan<T> values)
    {
        var difference = new T[values.Length + 1];
        var weighted = new T[values.Length + 1];
        T previous = T.Zero;
        for (int j = 0; j < values.Length; j++)
        {
            T d = values[j] - previous;
            previous = values[j];
            difference[j + 1] = d;
            weighted[j + 1] = d * T.CreateTruncating(j);
        }

        _difference = FenwickTree<T>.FromBuffer(difference);
        _weighted = FenwickTree<T>.FromBuffer(weighted);
    }

    /// <summary>Initializes a new instance that holds a copy of the values in the specified collection. O(n).</summary>
    /// <param name="collection">The initial values.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public RangeFenwickTree(IEnumerable<T> collection)
        : this(AsSpan(collection))
    {
    }

    private static ReadOnlySpan<T> AsSpan(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return collection as T[] ?? collection.ToArray();
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of values.</summary>
    public int Count => _difference.Count;

    /// <summary>Gets or sets the value at the specified index. O(log n).</summary>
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

            return _difference.PrefixSumCore(index + 1);
        }

        set
        {
            if ((uint)index >= (uint)Count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            AddToRangeCore(index, 1, value - _difference.PrefixSumCore(index + 1));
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

        AddToRangeCore(index, 1, delta);
    }

    /// <summary>Adds an amount to every value in a range. O(log n).</summary>
    /// <param name="index">The zero-based index of the first value in the range.</param>
    /// <param name="count">The number of values in the range.</param>
    /// <param name="delta">The amount to add to each value. Pass a negative amount to subtract.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of values.</exception>
    public void AddToRange(int index, int count, T delta)
    {
        CollectionHelpers.ValidateRange(index, count, Count);
        AddToRangeCore(index, count, delta);
    }

    /// <summary>Adds an amount to every value in a range. O(log n).</summary>
    /// <param name="range">The range of indexes, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <param name="delta">The amount to add to each value. Pass a negative amount to subtract.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not within the tree.</exception>
    public void AddToRange(Range range, T delta)
    {
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, Count);
        AddToRangeCore(index, count, delta);
    }

    /// <summary>Sets every value to zero. O(n).</summary>
    public void Clear()
    {
        _difference.Clear();
        _weighted.Clear();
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
        _difference.ValidateCount(count);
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
        return count == 0 ? T.Zero : PrefixSumCore(index + count) - PrefixSumCore(index);
    }

    /// <summary>Returns the sum of a range of values. O(log n).</summary>
    /// <param name="range">The range of indexes, such as <c>2..5</c> or <c>^3..</c>.</param>
    /// <returns>The sum of the values in the range, or zero if the range is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not within the tree.</exception>
    public T RangeSum(Range range)
    {
        (int index, int count) = CollectionHelpers.GetOffsetAndLength(range, Count);
        return count == 0 ? T.Zero : PrefixSumCore(index + count) - PrefixSumCore(index);
    }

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

    private void AddToRangeCore(int index, int count, T delta)
    {
        if (count == 0)
        {
            return;
        }

        // d[index] += delta and d[end] -= delta; a difference at or past Count is never read, so skip it.
        // The products are computed first so that a type that throws on overflow (decimal) usually
        // throws before anything has changed.
        int end = index + count;
        bool hasEnd = end < Count;
        T weightedStart = delta * T.CreateTruncating(index);
        T weightedEnd = hasEnd ? -(delta * T.CreateTruncating(end)) : T.Zero;

        _difference.AddCore(index, delta);
        _weighted.AddCore(index, weightedStart);
        if (hasEnd)
        {
            _difference.AddCore(end, -delta);
            _weighted.AddCore(end, weightedEnd);
        }

        _version++;
    }

    private T PrefixSumCore(int count) =>
        T.CreateTruncating(count) * _difference.PrefixSumCore(count) - _weighted.PrefixSumCore(count);

    private void CopyValues(int index, Span<T> destination)
    {
        if (destination.IsEmpty)
        {
            return;
        }

        T value = _difference.PrefixSumCore(index + 1);
        destination[0] = value;
        for (int k = 1; k < destination.Length; k++)
        {
            value += _difference.GetCore(index + k);
            destination[k] = value;
        }
    }

    #endregion
}
