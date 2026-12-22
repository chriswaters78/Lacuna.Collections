using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A sorted multiset that keeps each distinct value once with a count of its copies, and answers order statistics over
/// the copies: the value at a position, how many copies are below a value, quantiles and the median, each in
/// O(log d) expected, where d is the number of distinct values, however many copies there are.
/// </summary>
/// <typeparam name="T">The type of the values.</typeparam>
/// <remarks>
/// <para>
/// A bag suits values that repeat heavily, such as latencies in whole milliseconds, scores or sizes: a million copies
/// of a few hundred distinct values cost a few hundred entries, and adding or removing a copy changes one count. For
/// values that seldom repeat, or when every element must be kept as it was added (for example when the comparer looks
/// at only part of it), use <see cref="IndexableSkipList{T}"/>, which keeps each copy and is a multiset in its own
/// right.
/// </para>
/// <para>
/// Equal values share one entry, which keeps the first value added; <see cref="TryGetValue"/> returns it. The bag
/// enumerates its distinct values with their counts, in ascending order, so <see cref="Count"/> is the number of
/// distinct values and <see cref="TotalCount"/> the number of copies. Positions such as the argument of
/// <see cref="GetAt"/>, and the results of <see cref="CountBelow"/> and <see cref="CountAtOrBelow"/>, count copies.
/// </para>
/// <para>
/// It is a thin wrapper over an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> from each value to its
/// count with <see cref="SumMonoid{T}"/>, using the queries that <see cref="OrderStatisticExtensions"/> names. Use the
/// dictionary and those extensions directly for weights that are not whole counts, such as bytes or money.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var latencies = new SortedBag&lt;int&gt;();
/// latencies.Add(30);                          // one request took 30 ms
/// latencies.Add(120, 3);                      // three took 120 ms
/// int p95 = latencies.GetQuantile(0.95m);     // nearest rank: the ⌈0.95 · N⌉-th fastest request
/// long fast = latencies.CountAtOrBelow(100);  // requests within 100 ms
/// latencies.Remove(30);                       // it left the window; 30 goes when its count is zero
/// </code>
/// </example>
[DebuggerDisplay("Count = {Count}, TotalCount = {TotalCount}")]
[DebuggerTypeProxy(typeof(SortedBagDebugView<>))]
public sealed partial class SortedBag<T> : IReadOnlyCollection<KeyValuePair<T, long>>
    where T : notnull
{
    private readonly AggregatingSortedDictionary<T, long, SumMonoid<long>> _counts;

    #region Constructors

    /// <summary>Initializes a new, empty bag that orders values with the default comparer.</summary>
    public SortedBag()
        : this(comparer: null)
    {
    }

    /// <summary>Initializes a new, empty bag that orders values with the given comparer.</summary>
    /// <param name="comparer">The comparer to order values with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    public SortedBag(IComparer<T>? comparer) => _counts = new AggregatingSortedDictionary<T, long, SumMonoid<long>>(comparer);

    /// <summary>
    /// Initializes a new bag that holds one copy of each element of a collection, ordered with the default comparer.
    /// O(m log d) expected for m elements.
    /// </summary>
    /// <param name="collection">The elements to add; an element that appears k times gets a count of k.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its elements is <see langword="null"/>.</exception>
    public SortedBag(IEnumerable<T> collection)
        : this(collection, comparer: null)
    {
    }

    /// <summary>
    /// Initializes a new bag that holds one copy of each element of a collection, ordered with the given comparer.
    /// O(m log d) expected for m elements.
    /// </summary>
    /// <param name="collection">The elements to add; an element that appears k times gets a count of k.</param>
    /// <param name="comparer">The comparer to order values with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its elements is <see langword="null"/>.</exception>
    public SortedBag(IEnumerable<T> collection, IComparer<T>? comparer)
        : this(comparer)
    {
        ArgumentNullException.ThrowIfNull(collection);
        AddRange(collection);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of distinct values. O(1).</summary>
    /// <remarks>The number of entries that enumerating the bag returns. <see cref="TotalCount"/> counts the copies.</remarks>
    public int Count => _counts.Count;

    /// <summary>Gets the number of copies of all the values. O(1).</summary>
    public long TotalCount => _counts.Aggregate();

    /// <summary>Gets the comparer that orders the values.</summary>
    public IComparer<T> Comparer => _counts.Comparer;

    /// <summary>Gets the smallest value, or the default value of <typeparamref name="T"/> if the bag is empty. O(1).</summary>
    /// <remarks>Like <see cref="SortedSet{T}.Min"/>. Use <see cref="TryGetMin"/> to tell an empty bag apart.</remarks>
    public T? Min => _counts.Count == 0 ? default : _counts.Min.Key;

    /// <summary>Gets the largest value, or the default value of <typeparamref name="T"/> if the bag is empty. O(1).</summary>
    /// <remarks>Like <see cref="SortedSet{T}.Max"/>. Use <see cref="TryGetMax"/> to tell an empty bag apart.</remarks>
    public T? Max => _counts.Count == 0 ? default : _counts.Max.Key;

    #endregion

    #region Adding and removing

    /// <summary>Adds one copy of a value. O(log d) expected.</summary>
    /// <param name="item">The value to add.</param>
    /// <returns>The number of copies of <paramref name="item"/> now in the bag.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="OverflowException">The bag already holds <see cref="long.MaxValue"/> copies.</exception>
    public long Add(T item) => Add(item, 1);

    /// <summary>Adds copies of a value. O(log d) expected.</summary>
    /// <param name="item">The value to add.</param>
    /// <param name="count">The number of copies to add; zero changes nothing.</param>
    /// <returns>The number of copies of <paramref name="item"/> now in the bag.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <exception cref="OverflowException">The bag would hold more than <see cref="long.MaxValue"/> copies.</exception>
    public long Add(T item, long count)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        long current = CountOf(item);
        if (count == 0)
        {
            return current;
        }

        // The total is at least the item's count, so if the total does not overflow, neither does the count.
        if (TotalCount > long.MaxValue - count)
        {
            ThrowHelper.ThrowBagOverflow();
        }

        long updated = current + count;
        _counts[item] = updated;
        return updated;
    }

    /// <summary>Adds one copy of each element of a collection. O(m log d) expected for m elements.</summary>
    /// <param name="collection">The elements to add; an element that appears k times gains k copies.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its elements is <see langword="null"/>.</exception>
    /// <exception cref="OverflowException">The bag would hold more than <see cref="long.MaxValue"/> copies.</exception>
    /// <remarks>If an element is <see langword="null"/>, the elements before it stay added.</remarks>
    public void AddRange(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        foreach (T item in collection)
        {
            Add(item, 1);
        }
    }

    /// <summary>Removes one copy of a value. O(log d) expected.</summary>
    /// <param name="item">The value to remove.</param>
    /// <returns><see langword="true"/> if a copy was removed; <see langword="false"/> if the bag held none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <remarks>The value leaves the bag when its last copy goes.</remarks>
    public bool Remove(T item) => Remove(item, 1) == 1;

    /// <summary>Removes up to a number of copies of a value. O(log d) expected.</summary>
    /// <param name="item">The value to remove.</param>
    /// <param name="count">The most copies to remove; zero changes nothing.</param>
    /// <returns>
    /// The number of copies removed: <paramref name="count"/>, or fewer if the bag held fewer, in which case every
    /// copy is removed.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <remarks>The value leaves the bag when its last copy goes. <c>SetCount(item, 0)</c> removes every copy.</remarks>
    public long Remove(T item, long count)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0 || !_counts.TryGetValue(item, out long current))
        {
            return 0;
        }

        if (count >= current)
        {
            _counts.Remove(item);
            return current;
        }

        _counts[item] = current - count;
        return count;
    }

    /// <summary>Sets the number of copies of a value. O(log d) expected.</summary>
    /// <param name="item">The value.</param>
    /// <param name="count">The number of copies to keep; zero removes the value.</param>
    /// <returns>The number of copies <paramref name="item"/> had before.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <exception cref="OverflowException">The bag would hold more than <see cref="long.MaxValue"/> copies.</exception>
    public long SetCount(T item, long count)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        long previous = CountOf(item);
        if (count == previous)
        {
            return previous;
        }

        if (count == 0)
        {
            _counts.Remove(item);
            return previous;
        }

        // The rest of the bag, TotalCount - previous, cannot overflow; adding the new count might.
        if (TotalCount - previous > long.MaxValue - count)
        {
            ThrowHelper.ThrowBagOverflow();
        }

        _counts[item] = count;
        return previous;
    }

    /// <summary>
    /// Removes every copy of every value between two values, inclusive. O(log d + k) expected for k distinct values
    /// removed.
    /// </summary>
    /// <param name="lowerValue">The lowest value to remove.</param>
    /// <param name="upperValue">The highest value to remove.</param>
    /// <returns>The number of copies removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerValue"/> or <paramref name="upperValue"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerValue"/> is greater than <paramref name="upperValue"/>.</exception>
    public long RemoveBetween(T lowerValue, T upperValue)
    {
        long removed = CountBetween(lowerValue, upperValue);
        _counts.RemoveBetween(lowerValue, upperValue);
        return removed;
    }

    /// <summary>Removes every value. O(d).</summary>
    public void Clear() => _counts.Clear();

    #endregion

    #region Lookups

    /// <summary>Returns whether the bag holds at least one copy of a value. O(log d) expected.</summary>
    /// <param name="item">The value to look for.</param>
    /// <returns><see langword="true"/> if the bag holds <paramref name="item"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public bool Contains(T item)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        return _counts.ContainsKey(item);
    }

    /// <summary>Returns the number of copies of a value. O(log d) expected.</summary>
    /// <param name="item">The value to count.</param>
    /// <returns>The number of copies of <paramref name="item"/>, or zero if the bag holds none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public long CountOf(T item)
    {
        ThrowHelper.ThrowIfNull(item, nameof(item));
        return _counts.TryGetValue(item, out long count) ? count : 0;
    }

    /// <summary>
    /// Searches for a value equal to a given one and returns the one the bag kept, which is the first one added.
    /// O(log d) expected.
    /// </summary>
    /// <param name="equalValue">The value to search for.</param>
    /// <param name="actualValue">The value the bag holds, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an equal value was found; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="equalValue"/> is <see langword="null"/>.</exception>
    /// <remarks>Like <see cref="SortedSet{T}.TryGetValue"/>: useful when the comparer looks at only part of a value.</remarks>
    public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue)
    {
        ThrowHelper.ThrowIfNull(equalValue, nameof(equalValue));
        int index = _counts.IndexOfKey(equalValue);
        if (index < 0)
        {
            actualValue = default;
            return false;
        }

        actualValue = _counts.GetKeyAtIndex(index);
        return true;
    }

    /// <summary>Gets the smallest value. O(1).</summary>
    /// <param name="value">The smallest value, if the bag is not empty; otherwise the default value.</param>
    /// <returns><see langword="true"/> if the bag is not empty; otherwise <see langword="false"/>.</returns>
    public bool TryGetMin([MaybeNullWhen(false)] out T value) => KeyOf(_counts.TryGetMin(out var entry), entry, out value);

    /// <summary>Gets the largest value. O(1).</summary>
    /// <param name="value">The largest value, if the bag is not empty; otherwise the default value.</param>
    /// <returns><see langword="true"/> if the bag is not empty; otherwise <see langword="false"/>.</returns>
    public bool TryGetMax([MaybeNullWhen(false)] out T value) => KeyOf(_counts.TryGetMax(out var entry), entry, out value);

    /// <summary>Gets the largest value less than or equal to a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <param name="result">The value found, if any; otherwise the default value.</param>
    /// <returns><see langword="true"/> if such a value exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public bool TryGetFloor(T value, [MaybeNullWhen(false)] out T result)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return KeyOf(_counts.TryGetFloor(value, out var entry), entry, out result);
    }

    /// <summary>Gets the smallest value greater than or equal to a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <param name="result">The value found, if any; otherwise the default value.</param>
    /// <returns><see langword="true"/> if such a value exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public bool TryGetCeiling(T value, [MaybeNullWhen(false)] out T result)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return KeyOf(_counts.TryGetCeiling(value, out var entry), entry, out result);
    }

    /// <summary>Gets the largest value strictly less than a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <param name="result">The value found, if any; otherwise the default value.</param>
    /// <returns><see langword="true"/> if such a value exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public bool TryGetPredecessor(T value, [MaybeNullWhen(false)] out T result)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return KeyOf(_counts.TryGetPredecessor(value, out var entry), entry, out result);
    }

    /// <summary>Gets the smallest value strictly greater than a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <param name="result">The value found, if any; otherwise the default value.</param>
    /// <returns><see langword="true"/> if such a value exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public bool TryGetSuccessor(T value, [MaybeNullWhen(false)] out T result)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return KeyOf(_counts.TryGetSuccessor(value, out var entry), entry, out result);
    }

    #endregion

    #region Order statistics

    /// <summary>
    /// Returns the value at a position among all the copies in ascending order: the (<paramref name="index"/> + 1)-th
    /// smallest copy. O(log d) expected.
    /// </summary>
    /// <param name="index">The zero-based position, from zero to <see cref="TotalCount"/> - 1.</param>
    /// <returns>The value of the copy at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not less than <see cref="TotalCount"/>.
    /// </exception>
    /// <remarks>
    /// The copies of a value <c>x</c> are at positions <c>CountBelow(x)</c> to <c>CountAtOrBelow(x) - 1</c>, as the
    /// elements equal to <c>x</c> are at <c>LowerBound(x)</c> to <c>UpperBound(x) - 1</c> in an
    /// <see cref="IndexableSkipList{T}"/>.
    /// </remarks>
    public T GetAt(long index)
    {
        if ((ulong)index >= (ulong)TotalCount)
        {
            ThrowHelper.ThrowBagIndexOutOfRange(index);
        }

        // The longest prefix with at most `index` copies ends just before the entry that holds copy `index`.
        return _counts.GetKeyAtIndex(_counts.MaxRight(0, copies => copies <= index));
    }

    /// <summary>Returns the number of copies of every value less than a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <returns>The number of copies less than <paramref name="value"/>, which is the position of its first copy, if any.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public long CountBelow(T value)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return _counts.WeightBelow(value);
    }

    /// <summary>Returns the number of copies of every value less than or equal to a given value. O(log d) expected.</summary>
    /// <param name="value">The value to compare against; it need not be in the bag.</param>
    /// <returns>The number of copies less than or equal to <paramref name="value"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public long CountAtOrBelow(T value)
    {
        ThrowHelper.ThrowIfNull(value, nameof(value));
        return _counts.WeightAtOrBelow(value);
    }

    /// <summary>Returns the number of copies of every value between two values, inclusive. O(log d) expected.</summary>
    /// <param name="lowerValue">The lowest value to count.</param>
    /// <param name="upperValue">The highest value to count.</param>
    /// <returns>The number of copies <c>x</c> with <paramref name="lowerValue"/> ≤ <c>x</c> ≤ <paramref name="upperValue"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerValue"/> or <paramref name="upperValue"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerValue"/> is greater than <paramref name="upperValue"/>.</exception>
    public long CountBetween(T lowerValue, T upperValue)
    {
        ThrowHelper.ThrowIfNull(lowerValue, nameof(lowerValue));
        ThrowHelper.ThrowIfNull(upperValue, nameof(upperValue));
        if (Comparer.Compare(lowerValue, upperValue) > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(lowerValue), nameof(upperValue));
        }

        return _counts.AggregateBetween(lowerValue, upperValue);
    }

    /// <summary>
    /// Returns the nearest-rank quantile: the ⌈<paramref name="p"/> · N⌉-th smallest of the N copies. O(log d)
    /// expected.
    /// </summary>
    /// <param name="p">The fraction, greater than zero and at most one: 0.5 for the median, 0.95 for the 95th percentile.</param>
    /// <returns>The value of that copy, so always a value in the bag, never an interpolation between two.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="p"/> is not greater than zero, is greater than one, or is NaN.</exception>
    /// <exception cref="InvalidOperationException">The bag is empty.</exception>
    /// <remarks>
    /// Prefer the <see cref="decimal"/> overload with a literal such as <c>0.07m</c>: 0.07m · 100 is exactly 7, but the
    /// <see cref="double"/> nearest 0.07 is a little more, so <c>GetQuantile(0.07)</c> returns the 8th of 100 copies.
    /// </remarks>
    public T GetQuantile(double p)
    {
        if (!(p > 0 && p <= 1))
        {
            ThrowHelper.ThrowQuantileOutOfRange(p);
        }

        ThrowIfEmpty();
        return _counts.GetQuantile(p);
    }

    /// <summary>
    /// Returns the nearest-rank quantile: the ⌈<paramref name="p"/> · N⌉-th smallest of the N copies. O(log d)
    /// expected.
    /// </summary>
    /// <param name="p">The fraction, greater than zero and at most one: 0.5m for the median, 0.95m for the 95th percentile.</param>
    /// <returns>The value of that copy, so always a value in the bag, never an interpolation between two.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="p"/> is not greater than zero or is greater than one.</exception>
    /// <exception cref="InvalidOperationException">The bag is empty.</exception>
    /// <remarks>Exact: ⌈p · N⌉ is computed in <see cref="decimal"/>, which holds every count.</remarks>
    public T GetQuantile(decimal p)
    {
        if (!(p > 0 && p <= 1))
        {
            ThrowHelper.ThrowQuantileOutOfRange(p);
        }

        ThrowIfEmpty();
        return _counts.GetQuantile(p);
    }

    /// <summary>
    /// Returns the median: the ⌈N / 2⌉-th smallest of the N copies, which is the lower of the two middle copies when
    /// N is even. O(log d) expected.
    /// </summary>
    /// <returns>The value of the middle copy.</returns>
    /// <exception cref="InvalidOperationException">The bag is empty.</exception>
    /// <remarks>The same as <c>GetQuantile(0.5m)</c>.</remarks>
    public T GetMedian()
    {
        ThrowIfEmpty();
        return _counts.GetMedian();
    }

    #endregion

    #region Helpers

    private static bool KeyOf(bool found, KeyValuePair<T, long> entry, [MaybeNullWhen(false)] out T value)
    {
        value = found ? entry.Key : default;
        return found;
    }

    private void ThrowIfEmpty()
    {
        if (_counts.Count == 0)
        {
            ThrowHelper.ThrowEmptyBag();
        }
    }

    #endregion
}
