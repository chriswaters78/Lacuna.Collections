using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Threshold searches for an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> or a
/// <see cref="SegmentTree{T, TOp}"/> that keeps the maximum of its values with <see cref="MaxMonoid{T}"/>, or the
/// minimum with <see cref="MinMonoid{T}"/>: the first or last entry, from a starting index or key, whose value is at
/// least (with the maximum) or at most (with the minimum) a threshold. Each search is O(log n) (expected, for the
/// dictionary), however far it has to go. The <c>Enumerate</c> methods list every such entry instead, in
/// O((k + 1) log n) for k matches. The <c>True</c> methods do the same for the <see langword="true"/> values of a
/// dictionary or tree that keeps <see cref="AnyMonoid"/>: the first or last one, or every one.
/// </summary>
/// <remarks>
/// <para>
/// A range has no value at least x exactly when its maximum is less than x, so these are short recipes over the
/// dictionary's own searches. <c>IndexOfFirstAtLeast(x, startIndex)</c> is
/// <c>MaxRight(startIndex, max =&gt; max &lt; x)</c>, and <c>IndexOfLastAtLeast(x, startIndex)</c> is
/// <c>MinLeft(startIndex + 1, …) - 1</c>. The <c>AtMost</c> methods are the same with the minimum and
/// <c>min &gt; x</c>. They use nothing else, so they cannot break the dictionary. Only these pairings can be searched:
/// the maximum cannot tell where the first value at most x is.
/// </para>
/// <para>
/// <c>EnumerateAtLeast(x)</c> is <c>EnumerateMatches(v =&gt; !(v &lt; x))</c>, and <c>EnumerateAtMost(x)</c> is
/// <c>EnumerateMatches(v =&gt; !(v &gt; x))</c>: the test is exact on the maximum (or minimum), so the search skips
/// every run of entries with no match and costs O(log n) per match rather than a scan of the range. They are written
/// as <c>!(v &lt; x)</c> rather than <c>v &gt;= x</c> because a run that contains NaN has NaN as its maximum, and
/// <c>NaN &gt;= x</c> is false: the plain test would skip the run and miss its real matches. The ranges by index
/// and by key follow <c>EnumerateRange</c> and <c>EnumerateBetween</c>.
/// </para>
/// <para>
/// The segment tree's methods have the same names and work the same way, by index only, so there are no
/// <c>TryGet</c> forms: a tree position has no key, and its value is <c>tree[i]</c>, O(1). Its ranges follow
/// <see cref="SegmentTree{T, TOp}.Aggregate(int, int)"/>: overloads with an index and count or a <see cref="Range"/>
/// rather than a <c>Range</c> suffix, and its matches are (index, value) pairs; see
/// <see cref="SegmentTree{T, TOp}.EnumerateMatches(Predicate{T})"/>.
/// </para>
/// <para>
/// The methods by index follow <see cref="List{T}.FindIndex(int, Predicate{T})"/> and
/// <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>: the same start indexes and exceptions, and -1 when there is
/// no such entry. The methods by key follow <c>TryGetCeiling</c> and <c>TryGetFloor</c>: they return
/// <see langword="false"/> when there is no such entry, and the key, which need not be present, is inclusive: <c>fromKey</c> for a forward search and <c>throughKey</c> for a backward one. In
/// both, the threshold comes first, as the item does in <see cref="List{T}.IndexOf(T, int)"/>.
/// </para>
/// <para>
/// A threshold beyond the identity (<c>T.MinValue</c> or −∞ for the maximum, <c>T.MaxValue</c> or +∞ for the minimum)
/// is met by every value. A NaN threshold throws. <see cref="MaxMonoid{T}"/> and <see cref="MinMonoid{T}"/> propagate
/// NaN, so a search cannot see past a NaN value: it counts as meeting every threshold, and a search stops at it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var levels = new AggregatingSortedDictionary&lt;DateTime, decimal, MaxMonoid&lt;decimal&gt;&gt;();
/// // … water levels keyed by time …
/// if (levels.TryGetFirstAtLeast(2.50m, nine, out var alert))         // the first at or above 2.50 m from 09:00
///     Console.WriteLine($"Alert level at {alert.Key:HH:mm}");
/// int last = levels.IndexOfLastAtLeast(2.50m);                       // the index of the latest, or -1
/// foreach (var reading in levels.EnumerateAtLeastBetween(2.50m, nine, five))   // every one from 09:00 to 17:00
///     Console.WriteLine($"{reading.Key:HH:mm} {reading.Value:0.00} m");
/// </code>
/// </example>
public static partial class ThresholdSearchExtensions
{
    #region At least, with the maximum

    /// <summary>Returns the index of the first entry whose value is greater than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the first entry whose value is at least <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfFirstAtLeast<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        IndexOfFirstAtLeast(dictionary, threshold, 0);

    /// <summary>
    /// Returns the index of the first entry, at or after <paramref name="startIndex"/>, whose value is greater than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first entry at or after <paramref name="startIndex"/> whose value is at least
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or greater than <c>Count</c>, or <paramref name="threshold"/> is NaN.
    /// </exception>
    public static int IndexOfFirstAtLeast<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, int startIndex)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfStartOutOfRange(dictionary.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfFirst(dictionary, startIndex, !(MaxMonoid<TValue>.Identity < threshold), max => max < threshold);
    }

    /// <summary>Returns the index of the last entry whose value is greater than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the last entry whose value is at least <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfLastAtLeast<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return IndexOfLastAtLeast(dictionary, threshold, dictionary.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last entry, at or before <paramref name="startIndex"/>, whose value is greater than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the dictionary is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last entry at or before <paramref name="startIndex"/> whose value is at least
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty
    /// dictionary), or <paramref name="threshold"/> is NaN.
    /// </exception>
    public static int IndexOfLastAtLeast<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, int startIndex)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfBackwardStartOutOfRange(dictionary.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfLast(dictionary, startIndex, !(MaxMonoid<TValue>.Identity < threshold), max => max < threshold);
    }

    /// <summary>Gets the entry with the smallest key whose value is greater than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is at least <paramref name="threshold"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetFirstAtLeast<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        TryGetAt(dictionary, IndexOfFirstAtLeast(dictionary, threshold), out entry);

    /// <summary>
    /// Gets the entry with the smallest key, at or after <paramref name="fromKey"/>, whose value is greater than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="fromKey">The lowest key to consider; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or after <paramref name="fromKey"/> has a value at least
    /// <paramref name="threshold"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="fromKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetFirstAtLeast<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, TKey fromKey, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(fromKey, nameof(fromKey));
        return TryGetAt(dictionary, IndexOfFirstAtLeast(dictionary, threshold, dictionary.LowerBound(fromKey)), out entry);
    }

    /// <summary>Gets the entry with the largest key whose value is greater than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is at least <paramref name="threshold"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetLastAtLeast<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        TryGetAt(dictionary, IndexOfLastAtLeast(dictionary, threshold), out entry);

    /// <summary>
    /// Gets the entry with the largest key, at or before <paramref name="throughKey"/>, whose value is greater than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="throughKey">The highest key to consider, where the backward search starts; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or before <paramref name="throughKey"/> has a value at least
    /// <paramref name="threshold"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="throughKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetLastAtLeast<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, TKey throughKey, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(throughKey, nameof(throughKey));
        ThrowIfNaN(threshold);
        int index = IndexOfLast(dictionary, dictionary.UpperBound(throughKey) - 1, !(MaxMonoid<TValue>.Identity < threshold), max => max < threshold);
        return TryGetAt(dictionary, index, out entry);
    }


    /// <summary>
    /// Returns every entry whose value is greater than or equal to a threshold, in key order. O((k + 1) log n) expected
    /// for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>An enumerable over every entry whose value is at least <paramref name="threshold"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; !(value &lt; threshold)</c>, which is exact on the maximum, so the search skips
    /// every run with no match. A NaN value counts as meeting every threshold and is returned. The results are
    /// enumerated lazily; see <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}.EnumerateMatches"/>.
    /// </remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>>.MatchEnumerable EnumerateAtLeast<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatches(value => !(value < threshold));
    }

    /// <summary>
    /// Returns every entry in a range of indexes whose value is greater than or equal to a threshold, in key order.
    /// O(log n) expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="index">The zero-based index of the first entry in the range.</param>
    /// <param name="count">The number of entries in the range.</param>
    /// <returns>An enumerable over every entry in the range whose value is at least <paramref name="threshold"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="index"/> or <paramref name="count"/> is less than zero.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>See <see cref="EnumerateAtLeast{TKey, TValue}(AggregatingSortedDictionary{TKey, TValue, MaxMonoid{TValue}}, TValue)"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>>.MatchEnumerable EnumerateAtLeastRange<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, int index, int count)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatchesRange(index, count, value => !(value < threshold));
    }

    /// <summary>
    /// Returns every entry whose key lies between two keys, inclusive, and whose value is greater than or equal to a
    /// threshold, in key order. O(log n) expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the maximum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>
    /// An enumerable over every entry whose key lies between <paramref name="lowerKey"/> and
    /// <paramref name="upperKey"/>, inclusive, and whose value is at least <paramref name="threshold"/>, in ascending key order.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="dictionary"/>, <paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>See <see cref="EnumerateAtLeast{TKey, TValue}(AggregatingSortedDictionary{TKey, TValue, MaxMonoid{TValue}}, TValue)"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>>.MatchEnumerable EnumerateAtLeastBetween<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MaxMonoid<TValue>> dictionary, TValue threshold, TKey lowerKey, TKey upperKey)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatchesBetween(lowerKey, upperKey, value => !(value < threshold));
    }
    #endregion

    #region At most, with the minimum

    /// <summary>Returns the index of the first entry whose value is less than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the first entry whose value is at most <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfFirstAtMost<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        IndexOfFirstAtMost(dictionary, threshold, 0);

    /// <summary>
    /// Returns the index of the first entry, at or after <paramref name="startIndex"/>, whose value is less than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first entry at or after <paramref name="startIndex"/> whose value is at most
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or greater than <c>Count</c>, or <paramref name="threshold"/> is NaN.
    /// </exception>
    public static int IndexOfFirstAtMost<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, int startIndex)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfStartOutOfRange(dictionary.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfFirst(dictionary, startIndex, !(MinMonoid<TValue>.Identity > threshold), min => min > threshold);
    }

    /// <summary>Returns the index of the last entry whose value is less than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <returns>The zero-based index of the last entry whose value is at most <paramref name="threshold"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static int IndexOfLastAtMost<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return IndexOfLastAtMost(dictionary, threshold, dictionary.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last entry, at or before <paramref name="startIndex"/>, whose value is less than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the dictionary is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last entry at or before <paramref name="startIndex"/> whose value is at most
    /// <paramref name="threshold"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty
    /// dictionary), or <paramref name="threshold"/> is NaN.
    /// </exception>
    public static int IndexOfLastAtMost<TKey, TValue>(this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, int startIndex)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfBackwardStartOutOfRange(dictionary.Count, startIndex);
        ThrowIfNaN(threshold);
        return IndexOfLast(dictionary, startIndex, !(MinMonoid<TValue>.Identity > threshold), min => min > threshold);
    }

    /// <summary>Gets the entry with the smallest key whose value is less than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is at most <paramref name="threshold"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetFirstAtMost<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        TryGetAt(dictionary, IndexOfFirstAtMost(dictionary, threshold), out entry);

    /// <summary>
    /// Gets the entry with the smallest key, at or after <paramref name="fromKey"/>, whose value is less than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="fromKey">The lowest key to consider; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or after <paramref name="fromKey"/> has a value at most
    /// <paramref name="threshold"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="fromKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetFirstAtMost<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, TKey fromKey, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(fromKey, nameof(fromKey));
        return TryGetAt(dictionary, IndexOfFirstAtMost(dictionary, threshold, dictionary.LowerBound(fromKey)), out entry);
    }

    /// <summary>Gets the entry with the largest key whose value is less than or equal to a threshold. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is at most <paramref name="threshold"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetLastAtMost<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue> =>
        TryGetAt(dictionary, IndexOfLastAtMost(dictionary, threshold), out entry);

    /// <summary>
    /// Gets the entry with the largest key, at or before <paramref name="throughKey"/>, whose value is less than or
    /// equal to a threshold. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value to reach; must not be NaN.</param>
    /// <param name="throughKey">The highest key to consider, where the backward search starts; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or before <paramref name="throughKey"/> has a value at most
    /// <paramref name="threshold"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="throughKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    public static bool TryGetLastAtMost<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, TKey throughKey, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(throughKey, nameof(throughKey));
        ThrowIfNaN(threshold);
        int index = IndexOfLast(dictionary, dictionary.UpperBound(throughKey) - 1, !(MinMonoid<TValue>.Identity > threshold), min => min > threshold);
        return TryGetAt(dictionary, index, out entry);
    }


    /// <summary>
    /// Returns every entry whose value is less than or equal to a threshold, in key order. O((k + 1) log n) expected
    /// for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value not to exceed; must not be NaN.</param>
    /// <returns>An enumerable over every entry whose value is at most <paramref name="threshold"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; !(value &gt; threshold)</c>, which is exact on the minimum, so the search skips
    /// every run with no match. A NaN value counts as meeting every threshold and is returned. The results are
    /// enumerated lazily; see <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}.EnumerateMatches"/>.
    /// </remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>>.MatchEnumerable EnumerateAtMost<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatches(value => !(value > threshold));
    }

    /// <summary>
    /// Returns every entry in a range of indexes whose value is less than or equal to a threshold, in key order.
    /// O(log n) expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value not to exceed; must not be NaN.</param>
    /// <param name="index">The zero-based index of the first entry in the range.</param>
    /// <param name="count">The number of entries in the range.</param>
    /// <returns>An enumerable over every entry in the range whose value is at most <paramref name="threshold"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is NaN, or <paramref name="index"/> or <paramref name="count"/> is less than zero.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>See <see cref="EnumerateAtMost{TKey, TValue}(AggregatingSortedDictionary{TKey, TValue, MinMonoid{TValue}}, TValue)"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>>.MatchEnumerable EnumerateAtMostRange<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, int index, int count)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatchesRange(index, count, value => !(value > threshold));
    }

    /// <summary>
    /// Returns every entry whose key lies between two keys, inclusive, and whose value is less than or equal to a
    /// threshold, in key order. O(log n) expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps the minimum of its values.</param>
    /// <param name="threshold">The value not to exceed; must not be NaN.</param>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>
    /// An enumerable over every entry whose key lies between <paramref name="lowerKey"/> and
    /// <paramref name="upperKey"/>, inclusive, and whose value is at most <paramref name="threshold"/>, in ascending key order.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="dictionary"/>, <paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> is NaN.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>See <see cref="EnumerateAtMost{TKey, TValue}(AggregatingSortedDictionary{TKey, TValue, MinMonoid{TValue}}, TValue)"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>>.MatchEnumerable EnumerateAtMostBetween<TKey, TValue>(
        this AggregatingSortedDictionary<TKey, TValue, MinMonoid<TValue>> dictionary, TValue threshold, TKey lowerKey, TKey upperKey)
        where TKey : notnull
        where TValue : IComparisonOperators<TValue, TValue, bool>, IMinMaxValue<TValue>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfNaN(threshold);
        return dictionary.EnumerateMatchesBetween(lowerKey, upperKey, value => !(value > threshold));
    }
    #endregion

    #region True values, with any

    /// <summary>Returns the index of the first entry whose value is <see langword="true"/>. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <returns>The zero-based index of the first entry whose value is <see langword="true"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <remarks><c>MaxRight(0, any =&gt; !any)</c>: a run whose <see cref="AnyMonoid"/> aggregate is <see langword="false"/> holds no <see langword="true"/> value.</remarks>
    public static int IndexOfFirstTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary)
        where TKey : notnull =>
        IndexOfFirstTrue(dictionary, 0);

    /// <summary>
    /// Returns the index of the first entry, at or after <paramref name="startIndex"/>, whose value is
    /// <see langword="true"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="startIndex">The zero-based index at which to start; may equal <c>Count</c>, which finds nothing.</param>
    /// <returns>
    /// The zero-based index of the first entry at or after <paramref name="startIndex"/> whose value is
    /// <see langword="true"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startIndex"/> is less than zero or greater than <c>Count</c>.</exception>
    public static int IndexOfFirstTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, int startIndex)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfStartOutOfRange(dictionary.Count, startIndex);
        return IndexOfFirst(dictionary, startIndex, everyValueMeets: false, IsFalse);
    }

    /// <summary>Returns the index of the last entry whose value is <see langword="true"/>. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <returns>The zero-based index of the last entry whose value is <see langword="true"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    public static int IndexOfLastTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return IndexOfLastTrue(dictionary, dictionary.Count - 1);
    }

    /// <summary>
    /// Returns the index of the last entry, at or before <paramref name="startIndex"/>, whose value is
    /// <see langword="true"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="startIndex">
    /// The zero-based index at which the backward search starts. As in <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>,
    /// it must be less than <c>Count</c>, or -1 when the dictionary is empty.
    /// </param>
    /// <returns>
    /// The zero-based index of the last entry at or before <paramref name="startIndex"/> whose value is
    /// <see langword="true"/>, or -1 if there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="startIndex"/> is less than zero or not less than <c>Count</c> (other than -1 for an empty dictionary).
    /// </exception>
    public static int IndexOfLastTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, int startIndex)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowIfBackwardStartOutOfRange(dictionary.Count, startIndex);
        return IndexOfLast(dictionary, startIndex, everyValueMeets: false, IsFalse);
    }

    /// <summary>Gets the entry with the smallest key whose value is <see langword="true"/>. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is <see langword="true"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    public static bool TryGetFirstTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, out KeyValuePair<TKey, bool> entry)
        where TKey : notnull =>
        TryGetAt(dictionary, IndexOfFirstTrue(dictionary), out entry);

    /// <summary>
    /// Gets the entry with the smallest key, at or after <paramref name="fromKey"/>, whose value is
    /// <see langword="true"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="fromKey">The lowest key to consider; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or after <paramref name="fromKey"/> has the value
    /// <see langword="true"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="fromKey"/> is <see langword="null"/>.</exception>
    public static bool TryGetFirstTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, TKey fromKey, out KeyValuePair<TKey, bool> entry)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(fromKey, nameof(fromKey));
        return TryGetAt(dictionary, IndexOfFirst(dictionary, dictionary.LowerBound(fromKey), everyValueMeets: false, IsFalse), out entry);
    }

    /// <summary>Gets the entry with the largest key whose value is <see langword="true"/>. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns><see langword="true"/> if an entry's value is <see langword="true"/>; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    public static bool TryGetLastTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, out KeyValuePair<TKey, bool> entry)
        where TKey : notnull =>
        TryGetAt(dictionary, IndexOfLastTrue(dictionary), out entry);

    /// <summary>
    /// Gets the entry with the largest key, at or before <paramref name="throughKey"/>, whose value is
    /// <see langword="true"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="throughKey">The highest key to consider, where the backward search starts; it need not be present.</param>
    /// <param name="entry">The entry, if found; otherwise the default value.</param>
    /// <returns>
    /// <see langword="true"/> if an entry with a key at or before <paramref name="throughKey"/> has the value
    /// <see langword="true"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="throughKey"/> is <see langword="null"/>.</exception>
    public static bool TryGetLastTrue<TKey>(this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, TKey throughKey, out KeyValuePair<TKey, bool> entry)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(throughKey, nameof(throughKey));
        return TryGetAt(dictionary, IndexOfLast(dictionary, dictionary.UpperBound(throughKey) - 1, everyValueMeets: false, IsFalse), out entry);
    }

    /// <summary>Returns every entry whose value is <see langword="true"/>, in key order. O((k + 1) log n) expected for k matches.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <returns>An enumerable over every entry whose value is <see langword="true"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <c>EnumerateMatches</c> with the test <c>value =&gt; value</c>: a run whose <see cref="AnyMonoid"/> aggregate is
    /// <see langword="false"/> holds no <see langword="true"/> value, so the search skips it. Suits flags such as
    /// "needs review" kept on sparse keys. The results are enumerated lazily; see
    /// <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}.EnumerateMatches"/>.
    /// </remarks>
    public static AggregatingSortedDictionary<TKey, bool, AnyMonoid>.MatchEnumerable EnumerateTrue<TKey>(
        this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return dictionary.EnumerateMatches(IsTrue);
    }

    /// <summary>
    /// Returns every entry in a range of indexes whose value is <see langword="true"/>, in key order. O(log n)
    /// expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="index">The zero-based index of the first entry in the range.</param>
    /// <param name="count">The number of entries in the range.</param>
    /// <returns>An enumerable over every entry in the range whose value is <see langword="true"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>See <see cref="EnumerateTrue{TKey}(AggregatingSortedDictionary{TKey, bool, AnyMonoid})"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, bool, AnyMonoid>.MatchEnumerable EnumerateTrueRange<TKey>(
        this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, int index, int count)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return dictionary.EnumerateMatchesRange(index, count, IsTrue);
    }

    /// <summary>
    /// Returns every entry whose key lies between two keys, inclusive, and whose value is <see langword="true"/>, in
    /// key order. O(log n) expected to start, then O((k + 1) log n) expected for k matches.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="dictionary">The dictionary, which keeps whether any of its values is <see langword="true"/>.</param>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>
    /// An enumerable over every entry whose key lies between <paramref name="lowerKey"/> and
    /// <paramref name="upperKey"/>, inclusive, and whose value is <see langword="true"/>, in ascending key order.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="dictionary"/>, <paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>See <see cref="EnumerateTrue{TKey}(AggregatingSortedDictionary{TKey, bool, AnyMonoid})"/>.</remarks>
    public static AggregatingSortedDictionary<TKey, bool, AnyMonoid>.MatchEnumerable EnumerateTrueBetween<TKey>(
        this AggregatingSortedDictionary<TKey, bool, AnyMonoid> dictionary, TKey lowerKey, TKey upperKey)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return dictionary.EnumerateMatchesBetween(lowerKey, upperKey, IsTrue);
    }

    #endregion

    #region Helpers

    /// <summary>The test for <see cref="AnyMonoid"/>, cached so the searches for true values allocate nothing.</summary>
    private static readonly Predicate<bool> IsTrue = static value => value;

    /// <summary>
    /// The miss test for <see cref="AnyMonoid"/>'s running aggregate: a run with no <see langword="true"/> value.
    /// Cached, like <see cref="IsTrue"/>.
    /// </summary>
    private static readonly Predicate<bool> IsFalse = static any => !any;

    /// <summary>
    /// The first index at or after <paramref name="startIndex"/> at which <paramref name="misses"/> fails for the
    /// running aggregate, or -1. When <paramref name="everyValueMeets"/>, the threshold is beyond the identity, where
    /// <paramref name="misses"/> would reject the identity, so the answer is the start itself.
    /// </summary>
    private static int IndexOfFirst<TKey, TValue, TOp>(
        AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, int startIndex, bool everyValueMeets, Predicate<TValue> misses)
        where TKey : notnull
        where TOp : struct, IMonoid<TValue>
    {
        int count = dictionary.Count;
        if (everyValueMeets)
        {
            return startIndex < count ? startIndex : -1;
        }

        int end = dictionary.MaxRight(startIndex, misses);
        return end < count ? end : -1;
    }

    /// <summary>
    /// The last index at or before <paramref name="startIndex"/>, which may be -1, at which <paramref name="misses"/>
    /// fails for the running aggregate, or -1.
    /// </summary>
    private static int IndexOfLast<TKey, TValue, TOp>(
        AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, int startIndex, bool everyValueMeets, Predicate<TValue> misses)
        where TKey : notnull
        where TOp : struct, IMonoid<TValue>
    {
        if (everyValueMeets || startIndex < 0)
        {
            return startIndex;
        }

        // MinLeft returns the start of the longest range ending at startIndex whose aggregate still misses the
        // threshold, so the entry just before it is the last one that meets it, or -1 if the range is everything.
        return dictionary.MinLeft(startIndex + 1, misses) - 1;
    }

    private static bool TryGetAt<TKey, TValue, TOp>(
        AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, int index, out KeyValuePair<TKey, TValue> entry)
        where TKey : notnull
        where TOp : struct, IMonoid<TValue>
    {
        if (index < 0)
        {
            entry = default;
            return false;
        }

        entry = dictionary.GetAt(index);
        return true;
    }

    private static void ThrowIfStartOutOfRange(int count, int startIndex)
    {
        if ((uint)startIndex > (uint)count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(startIndex, nameof(startIndex));
        }
    }

    /// <summary>As <see cref="List{T}.FindLastIndex(int, Predicate{T})"/>: less than the count, or -1 when empty.</summary>
    private static void ThrowIfBackwardStartOutOfRange(int count, int startIndex)
    {
        if (count == 0 ? startIndex != -1 : (uint)startIndex >= (uint)count)
        {
            ThrowHelper.ThrowIndexOutOfRange(startIndex, nameof(startIndex));
        }
    }

    private static void ThrowIfNaN<TValue>(TValue threshold)
        where TValue : IComparisonOperators<TValue, TValue, bool>
    {
#pragma warning disable CS1718 // Comparison made to same variable: deliberate, it is the generic NaN test.
        if (threshold != threshold)
#pragma warning restore CS1718
        {
            ThrowHelper.ThrowThresholdIsNaN(threshold);
        }
    }

    #endregion
}
