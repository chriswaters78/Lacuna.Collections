using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Order statistics for an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> that maps each key to a
/// weight and sums the weights with <see cref="SumMonoid{T}"/>: the key at a running weight, the weight at or below
/// a key, quantiles and the median, and adding and removing weight. Each query is O(log n) expected, where n is the
/// number of distinct keys, not the total weight.
/// </summary>
/// <remarks>
/// <para>
/// The dictionary is a weighted multiset, or a histogram: a key is an item and its value is how many of it there
/// are, or how much it weighs (bytes, tonnes, money). The running total of the weights is a rank, so these methods
/// are short recipes over the dictionary's own public members:
/// </para>
/// <list type="bullet">
///   <item><b>select</b>: <see cref="IndexOfRank"/> is <c>MaxRight(0, w =&gt; w &lt; rank)</c>, and
///   <see cref="GetKeyAtRank"/> passes that to <c>GetKeyAtIndex</c>;</item>
///   <item><b>rank</b>: <see cref="WeightAtOrBelow"/> is <c>AggregateRange(0, UpperBound(key))</c>, and
///   <see cref="WeightBelow"/> uses <c>LowerBound</c>;</item>
///   <item><b>quantile</b> and <b>median</b>: select at a fraction of <c>Aggregate()</c>.</item>
/// </list>
/// <para>
/// They use nothing else, so they cannot break the dictionary, and the same queries can be written by hand for any
/// other monoid. The weights may be counts (<see cref="int"/>, <see cref="long"/>) or any other number type, such
/// as <see cref="decimal"/> or <see cref="double"/>.
/// </para>
/// <para>
/// <b>Weights must not be negative.</b> <see cref="AddWeight"/> and <see cref="RemoveWeight"/> store only positive
/// weights and remove a key whose weight reaches zero, and checking every stored weight would cost O(n), so a weight
/// set through the indexer is not checked. A zero weight is harmless: it adds nothing to a rank, and a select,
/// quantile or median never returns a key whose weight is zero unless it is the last key and rounding made the
/// running total fall short of the total. A negative, NaN or infinite weight makes the running total meaningless:
/// a select, quantile or median then returns an unspecified key, or throws <see cref="OverflowException"/> when a
/// weight cannot be converted to the quantile's type. The dictionary itself is never left in an invalid state.
/// </para>
/// <para>
/// With <see cref="float"/> or <see cref="double"/> weights the sums are rounded, and in a different order from one
/// query to the next, so a select at a rank equal to the total weight could fall just past the last key. Every
/// select is therefore clamped to the last key. For a plain multiset, with no counts, an
/// <see cref="IndexableSkipList{T}"/> is already an order-statistic structure: its index is the rank.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var latencies = new AggregatingSortedDictionary&lt;int, long, SumMonoid&lt;long&gt;&gt;();
/// latencies.AddWeight(30, 1);                       // one request took 30 ms
/// int p95 = latencies.GetQuantile(0.95m);           // nearest rank: the ⌈0.95 · N⌉-th fastest request
/// long fast = latencies.WeightAtOrBelow(100);       // requests within 100 ms
/// latencies.RemoveWeight(30, 1);                    // it left the window; the key goes when its count is zero
/// </code>
/// </example>
public static class OrderStatisticExtensions
{
    #region Select

    /// <summary>
    /// Returns the index of the key at which the running total of the weights, in key order, first reaches
    /// <paramref name="rank"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="rank">
    /// The running weight to find, greater than zero and at most the total weight. With counts, 1 is the smallest
    /// item and the total is the largest.
    /// </param>
    /// <returns>
    /// The smallest index <c>i</c> such that the weights of the keys at indexes 0 to <c>i</c> add up to at least
    /// <paramref name="rank"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="rank"/> is not greater than zero, is greater than the total weight, or is NaN. On an empty
    /// dictionary every rank is out of range.
    /// </exception>
    /// <remarks>The index counts distinct keys. Pass it to <c>GetValueAtIndex</c> for the key's weight.</remarks>
    public static int IndexOfRank<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TWeight rank)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        if (!(rank > TWeight.Zero && rank <= dictionary.Aggregate()))
        {
            ThrowHelper.ThrowRankOutOfRange(rank);
        }

        return Search(dictionary, weight => weight < rank);
    }

    /// <summary>
    /// Returns the key at which the running total of the weights, in key order, first reaches
    /// <paramref name="rank"/>: with counts, the <paramref name="rank"/>-th smallest item. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="rank">
    /// The running weight to find, greater than zero and at most the total weight. With counts, 1 is the smallest
    /// item and the total is the largest.
    /// </param>
    /// <returns>The smallest key whose weight, added to the weights of all smaller keys, is at least <paramref name="rank"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="rank"/> is not greater than zero, is greater than the total weight, or is NaN. On an empty
    /// dictionary every rank is out of range.
    /// </exception>
    /// <remarks>The weighted counterpart of <c>GetKeyAtIndex</c>, which counts each key once.</remarks>
    public static TKey GetKeyAtRank<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TWeight rank)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        int index = IndexOfRank(dictionary, rank);
        return dictionary.GetKeyAtIndex(index);
    }

    #endregion

    #region Rank

    /// <summary>Returns the total weight of the keys less than a key. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <returns>
    /// The sum of the weights of every key less than <paramref name="key"/>, or zero if there is none. With counts,
    /// the number of items less than <paramref name="key"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>The weighted counterpart of <c>LowerBound</c>, which counts each key once.</remarks>
    public static TWeight WeightBelow<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TKey key)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return dictionary.AggregateRange(0, dictionary.LowerBound(key));
    }

    /// <summary>Returns the total weight of the keys less than or equal to a key. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <returns>
    /// The sum of the weights of every key less than or equal to <paramref name="key"/>, or zero if there is none.
    /// With counts, the number of items at or below <paramref name="key"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The weighted counterpart of <c>UpperBound</c>, which counts each key once. Divide by <c>Aggregate()</c> for
    /// the fraction of the weight at or below <paramref name="key"/>, the empirical distribution function.
    /// </remarks>
    public static TWeight WeightAtOrBelow<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TKey key)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return dictionary.AggregateRange(0, dictionary.UpperBound(key));
    }

    #endregion

    #region Quantiles

    /// <summary>
    /// Returns the nearest-rank quantile: the smallest key at which the running total of the weights reaches the
    /// fraction <paramref name="p"/> of the total weight. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="p">The fraction, greater than zero and at most one: 0.95 for the 95th percentile.</param>
    /// <returns>
    /// The smallest key <c>x</c> with <c>WeightAtOrBelow(x) ≥ p · Aggregate()</c>. With counts, the
    /// ⌈<paramref name="p"/> · N⌉-th smallest of the N items. A <paramref name="p"/> of 1 returns the largest key whose weight is not zero.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="p"/> is not greater than zero, is greater than one (such as 95 for 0.95), or is NaN.
    /// </exception>
    /// <exception cref="InvalidOperationException">The dictionary is empty, or its total weight is zero.</exception>
    /// <exception cref="OverflowException">A weight cannot be converted to <see cref="double"/>.</exception>
    /// <remarks>
    /// <para>
    /// The comparison is made in <see cref="double"/>, so it is exact for a fraction that a <see cref="double"/>
    /// holds exactly, such as 0.5 or 0.75, but not for one such as 0.07, whose nearest <see cref="double"/> is a
    /// little more than 0.07: <c>GetQuantile(0.07)</c> over 100 items returns the 8th, not the 7th. Use the
    /// <see cref="decimal"/> overload, <c>GetQuantile(0.07m)</c>, for exact ranks with counts or
    /// <see cref="decimal"/> weights. The overload for <see cref="double"/> suits <see cref="double"/> weights.
    /// </para>
    /// <para>
    /// The result is always a key, never an interpolation between two, so it suits keys that are not numbers.
    /// <c>GetQuantile(1)</c> does not compile, because 1 converts equally well to both overloads: write 1.0.
    /// </para>
    /// </remarks>
    public static TKey GetQuantile<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, double p)
        where TKey : notnull
        where TWeight : INumber<TWeight> =>
        Quantile(dictionary, p);

    /// <summary>
    /// Returns the nearest-rank quantile: the smallest key at which the running total of the weights reaches the
    /// fraction <paramref name="p"/> of the total weight, compared exactly in <see cref="decimal"/>. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="p">The fraction, greater than zero and at most one: 0.95m for the 95th percentile.</param>
    /// <returns>
    /// The smallest key <c>x</c> with <c>WeightAtOrBelow(x) ≥ p · Aggregate()</c>. With counts, the
    /// ⌈<paramref name="p"/> · N⌉-th smallest of the N items. A <paramref name="p"/> of 1 returns the largest key whose weight is not zero.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="p"/> is not greater than zero, or is greater than one (such as 95m for 0.95m).
    /// </exception>
    /// <exception cref="InvalidOperationException">The dictionary is empty, or its total weight is zero.</exception>
    /// <exception cref="OverflowException">
    /// A weight, or <paramref name="p"/> times the total weight, is outside the range of <see cref="decimal"/>.
    /// </exception>
    /// <remarks>
    /// Exact for counts and for <see cref="decimal"/> weights: <c>GetQuantile(0.07m)</c> over 100 items returns the
    /// 7th. A <see cref="double"/> weight is rounded to <see cref="decimal"/> before it is compared, so for
    /// <see cref="double"/> weights use the <see cref="double"/> overload. The result is always a key, never an
    /// interpolation between two.
    /// </remarks>
    public static TKey GetQuantile<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, decimal p)
        where TKey : notnull
        where TWeight : INumber<TWeight> =>
        Quantile(dictionary, p);

    /// <summary>
    /// Returns the median by nearest rank: the smallest key at which the running total of the weights reaches half
    /// of the total weight. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <returns>
    /// The smallest key <c>x</c> with <c>2 · WeightAtOrBelow(x) ≥ Aggregate()</c>: the same key as
    /// <c>GetQuantile(0.5m)</c>. With an even number of items this is the lower of the two middle items; there is
    /// no averaging, so it suits keys that are not numbers.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The dictionary is empty, or its total weight is zero.</exception>
    /// <remarks>Computed in <typeparamref name="TWeight"/>, with no conversion, so it is exact for every weight type and cannot overflow.</remarks>
    public static TKey GetMedian<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        TWeight total = dictionary.Aggregate();
        if (!(total > TWeight.Zero))
        {
            ThrowHelper.ThrowTotalWeightZero();
        }

        // w < total / 2, without dividing (which truncates integers) or doubling (which can overflow).
        return dictionary.GetKeyAtIndex(Search(dictionary, weight => weight < total - weight));
    }

    #endregion

    #region Adding and removing weight

    /// <summary>Adds weight to a key, adding the key if it is absent. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="key">The key to add weight to.</param>
    /// <param name="weight">The weight to add: greater than zero and finite. With counts, the number of items.</param>
    /// <returns>The key's weight afterwards.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="weight"/> is not greater than zero, or is NaN or infinite.</exception>
    /// <exception cref="OverflowException">
    /// The key's weight or the total weight would overflow <typeparamref name="TWeight"/>, or become infinite. The
    /// dictionary is not changed.
    /// </exception>
    public static TWeight AddWeight<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TKey key, TWeight weight)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(key, nameof(key));
        ThrowIfNotPositive(weight);

        TWeight current = dictionary.TryGetValue(key, out TWeight? stored) ? stored : TWeight.Zero;

        // The total is the largest sum while the weights are not negative, but a weight set through the indexer may
        // be, so check both. Both checks come before the dictionary changes.
        if (!TryAddChecked<TWeight>(dictionary.Aggregate(), weight, out _) || !TryAddChecked<TWeight>(current, weight, out TWeight updated))
        {
            ThrowHelper.ThrowWeightOverflow();
            return default;
        }

        dictionary[key] = updated;
        return updated;
    }

    /// <summary>
    /// Removes weight from a key, and removes the key when its weight reaches zero. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TWeight">The type of the weights.</typeparam>
    /// <param name="dictionary">The dictionary of weights.</param>
    /// <param name="key">The key to remove weight from.</param>
    /// <param name="weight">
    /// The weight to remove: greater than zero, finite, and at most the key's weight. With counts, the number of items.
    /// </param>
    /// <returns>The key's weight afterwards, which is zero if the key was removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="weight"/> is not greater than zero, is NaN or infinite, or is greater than the key's weight.
    /// The dictionary is not changed.
    /// </exception>
    /// <exception cref="KeyNotFoundException"><paramref name="key"/> is not present.</exception>
    /// <remarks>
    /// The key is removed only when its weight becomes exactly zero. With <see cref="double"/> weights, rounding can
    /// leave a tiny positive weight (0.1 + 0.2 − 0.3 is not zero); remove the key with <c>Remove</c> if that matters.
    /// </remarks>
    public static TWeight RemoveWeight<TKey, TWeight>(this AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TKey key, TWeight weight)
        where TKey : notnull
        where TWeight : INumber<TWeight>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ThrowHelper.ThrowIfNull(key, nameof(key));
        ThrowIfNotPositive(weight);

        if (!dictionary.TryGetValue(key, out TWeight? current))
        {
            ThrowHelper.ThrowKeyNotFound(key);
        }

        if (weight > current)
        {
            ThrowHelper.ThrowWeightExceedsStored(weight, current);
        }

        TWeight left = current - weight;
        if (TWeight.IsZero(left))
        {
            dictionary.Remove(key);
        }
        else
        {
            dictionary[key] = left;
        }

        return left;
    }

    #endregion

    #region Helpers

    private static TKey Quantile<TKey, TWeight, TFraction>(AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, TFraction p)
        where TKey : notnull
        where TWeight : INumber<TWeight>
        where TFraction : IFloatingPoint<TFraction>
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        if (!(p > TFraction.Zero && p <= TFraction.One))
        {
            ThrowHelper.ThrowQuantileOutOfRange(p);
        }

        TWeight total = dictionary.Aggregate();
        if (!(total > TWeight.Zero))
        {
            ThrowHelper.ThrowTotalWeightZero();
        }

        TFraction target = p * TFraction.CreateChecked(total);
        return dictionary.GetKeyAtIndex(Search(dictionary, weight => TFraction.CreateChecked(weight) < target));
    }

    /// <summary>
    /// The first index at which <paramref name="belowTarget"/> fails for the running total, clamped to the last
    /// index, because rounded sums of floating-point weights can fall just short of the total. The caller has
    /// checked that the dictionary is not empty and that the target is positive, so the identity, zero, passes.
    /// </summary>
    private static int Search<TKey, TWeight>(AggregatingSortedDictionary<TKey, TWeight, SumMonoid<TWeight>> dictionary, Predicate<TWeight> belowTarget)
        where TKey : notnull
        where TWeight : INumber<TWeight> =>
        Math.Min(dictionary.MaxRight(0, belowTarget), dictionary.Count - 1);

    private static void ThrowIfNotPositive<TWeight>(TWeight weight)
        where TWeight : INumber<TWeight>
    {
        if (!(weight > TWeight.Zero && TWeight.IsFinite(weight)))
        {
            ThrowHelper.ThrowWeightNotPositive(weight);
        }
    }

    private static bool TryAddChecked<TWeight>(TWeight left, TWeight right, out TWeight sum)
        where TWeight : INumber<TWeight>
    {
        try
        {
            sum = checked(left + right);
        }
        catch (OverflowException)
        {
            sum = TWeight.Zero;
            return false;
        }

        return TWeight.IsFinite(sum);
    }

    #endregion
}
