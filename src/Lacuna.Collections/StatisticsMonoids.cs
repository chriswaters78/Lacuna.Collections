using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

// Ready-made statistics. Each is a summary type, which is what the structure stores as a value, and a monoid that
// combines two summaries. Make a summary of one value with its one-argument constructor:
//
//     var temperatures = new AggregatingSortedDictionary<DateTime, VarianceSummary<double>, VarianceMonoid<double>>();
//     temperatures[time] = new(21.5);
//     VarianceSummary<double> hour = temperatures.AggregateBetween(from, to);
//     double mean = hour.Mean, deviation = hour.StandardDeviation;

/// <summary>A count and a sum: enough to give the mean of the values it summarizes. Combine with <see cref="MeanMonoid{T}"/>.</summary>
/// <typeparam name="T">A floating-point type, including <see cref="decimal"/>.</typeparam>
/// <param name="Count">The number of values.</param>
/// <param name="Sum">The sum of the values.</param>
/// <remarks>
/// The default value summarizes no values. For the spread of the values as well, use <see cref="VarianceSummary{T}"/>,
/// which also tracks the mean, more accurately than a sum does for large counts of <see cref="double"/> values.
/// </remarks>
public readonly record struct MeanSummary<T>(long Count, T Sum)
    where T : IFloatingPoint<T>
{
    /// <summary>Initializes a summary of one value.</summary>
    /// <param name="value">The value.</param>
    public MeanSummary(T value)
        : this(1, value)
    {
    }

    /// <summary>Gets the mean of the values.</summary>
    /// <exception cref="InvalidOperationException">The summary covers no values, as with <see cref="Enumerable.Average(IEnumerable{double})"/>.</exception>
    public T Mean => Count == 0 ? throw new InvalidOperationException(SR.NoValues) : Sum / T.CreateChecked(Count);

    /// <summary>Returns the mean and the count, or "Empty".</summary>
    /// <returns>A string such as <c>Mean = 2.5, Count = 4</c>.</returns>
    public override string ToString() => Count == 0 ? "Empty" : $"Mean = {Mean}, Count = {Count}";
}

/// <summary>Combines two <see cref="MeanSummary{T}"/>s by adding their counts and sums. The identity summarizes no values.</summary>
/// <typeparam name="T">A floating-point type, including <see cref="decimal"/>.</typeparam>
/// <remarks>Commutative. Floating-point sums can differ in the last bits from a left-to-right loop.</remarks>
public readonly struct MeanMonoid<T> : IMonoid<MeanSummary<T>>
    where T : IFloatingPoint<T>
{
    /// <summary>Gets the summary of no values.</summary>
    public static MeanSummary<T> Identity => default;

    /// <summary>Returns the summary of the values of both operands.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static MeanSummary<T> Combine(MeanSummary<T> left, MeanSummary<T> right) =>
        new(left.Count + right.Count, left.Sum + right.Sum);
}

/// <summary>
/// A count, a mean and the sum of squared deviations from the mean: enough to give the mean, variance and standard
/// deviation of the values it summarizes. Combine with <see cref="VarianceMonoid{T}"/>.
/// </summary>
/// <typeparam name="T">An IEEE floating-point type: <see cref="double"/>, <see cref="float"/>, <see cref="Half"/> or <see cref="System.Runtime.InteropServices.NFloat"/>.</typeparam>
/// <param name="Count">The number of values.</param>
/// <param name="Mean">The mean of the values; zero when there are none.</param>
/// <param name="SumOfSquaredDeviations">The sum of the squared differences between each value and the mean (often called M2).</param>
/// <remarks>
/// This is the state of Welford's algorithm, which <see cref="VarianceMonoid{T}"/> combines with Chan's parallel
/// formula. It avoids the cancellation of the textbook <c>Σx² − (Σx)² / n</c>, which loses every significant digit
/// when the values are large and close together, such as timestamps or readings around 1,000,000. The default value
/// summarizes no values.
/// </remarks>
public readonly record struct VarianceSummary<T>(long Count, T Mean, T SumOfSquaredDeviations)
    where T : IFloatingPointIeee754<T>
{
    /// <summary>Initializes a summary of one value.</summary>
    /// <param name="value">The value.</param>
    public VarianceSummary(T value)
        : this(1, value, T.Zero)
    {
    }

    /// <summary>Gets the population variance: the mean squared deviation, dividing by <see cref="Count"/>.</summary>
    /// <exception cref="InvalidOperationException">The summary covers no values.</exception>
    public T Variance => Count == 0 ? throw new InvalidOperationException(SR.NoValues) : SumOfSquaredDeviations / T.CreateChecked(Count);

    /// <summary>Gets the sample variance, dividing by <see cref="Count"/> − 1 (Bessel's correction).</summary>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two values.</exception>
    public T SampleVariance => Count < 2 ? throw new InvalidOperationException(SR.SampleNeedsTwoValues) : SumOfSquaredDeviations / T.CreateChecked(Count - 1);

    /// <summary>Gets the population standard deviation: the square root of <see cref="Variance"/>.</summary>
    /// <exception cref="InvalidOperationException">The summary covers no values.</exception>
    public T StandardDeviation => T.Sqrt(Variance);

    /// <summary>Gets the sample standard deviation: the square root of <see cref="SampleVariance"/>.</summary>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two values.</exception>
    public T SampleStandardDeviation => T.Sqrt(SampleVariance);

    /// <summary>Returns the mean, the standard deviation and the count, or "Empty".</summary>
    /// <returns>A string such as <c>Mean = 2.5, StandardDeviation = 1.1, Count = 4</c>.</returns>
    public override string ToString() =>
        Count == 0 ? "Empty" : $"Mean = {Mean}, StandardDeviation = {StandardDeviation}, Count = {Count}";
}

/// <summary>
/// Combines two <see cref="VarianceSummary{T}"/>s with Chan's parallel formula, which is numerically stable. The identity
/// summarizes no values.
/// </summary>
/// <typeparam name="T">An IEEE floating-point type.</typeparam>
/// <remarks>
/// <para>
/// For summaries <c>a</c> and <c>b</c>, with <c>n = a.Count + b.Count</c> and <c>δ = b.Mean − a.Mean</c>: the mean is
/// <c>a.Mean + δ · b.Count / n</c>, and the sum of squared deviations is <c>a.M2 + b.M2 + δ² · a.Count · b.Count / n</c>.
/// </para>
/// <para>
/// The result is exact in real arithmetic and associative, so any grouping gives the same answer. In floating point
/// the last few bits can depend on the grouping, as with <see cref="SumMonoid{T}"/>.
/// </para>
/// </remarks>
public readonly struct VarianceMonoid<T> : IMonoid<VarianceSummary<T>>
    where T : IFloatingPointIeee754<T>
{
    /// <summary>Gets the summary of no values.</summary>
    public static VarianceSummary<T> Identity => default;

    /// <summary>Returns the summary of the values of both operands.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static VarianceSummary<T> Combine(VarianceSummary<T> left, VarianceSummary<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        long count = left.Count + right.Count;
        T n = T.CreateChecked(count);
        T leftCount = T.CreateChecked(left.Count);
        T rightCount = T.CreateChecked(right.Count);
        T delta = right.Mean - left.Mean;
        T mean = left.Mean + (delta * (rightCount / n));
        T m2 = left.SumOfSquaredDeviations + right.SumOfSquaredDeviations + (delta * delta * (leftCount * rightCount / n));
        return new VarianceSummary<T>(count, mean, m2);
    }
}

/// <summary>
/// An extreme value and where it occurred: what <see cref="ArgMaxMonoid{T, TArg}"/> and <see cref="ArgMinMonoid{T, TArg}"/>
/// combine. For example, the highest reading and its timestamp.
/// </summary>
/// <typeparam name="T">The type of the values compared.</typeparam>
/// <typeparam name="TArg">The type of what identifies where a value occurred, such as a key or a timestamp.</typeparam>
/// <remarks>
/// A structure stores values, not keys, so to learn which key held the extreme, store the key in the value:
/// <c>map[time] = new(reading, time)</c>. The default value is empty: it summarizes no values.
/// </remarks>
public readonly record struct ArgExtremum<T, TArg>
{
    /// <summary>Initializes a summary of one value and where it occurred.</summary>
    /// <param name="value">The value.</param>
    /// <param name="arg">Where it occurred, such as its key.</param>
    public ArgExtremum(T value, TArg arg)
    {
        Value = value;
        Arg = arg;
        HasValue = true;
    }

    /// <summary>Gets the extreme value, or the default when <see cref="HasValue"/> is <see langword="false"/>.</summary>
    public T Value { get; }

    /// <summary>Gets where the extreme value occurred, or the default when <see cref="HasValue"/> is <see langword="false"/>.</summary>
    public TArg Arg { get; }

    /// <summary>Gets whether the summary covers any value. <see langword="false"/> for the identity.</summary>
    public bool HasValue { get; }

    /// <summary>Returns the value and where it occurred, or "Empty".</summary>
    /// <returns>A string such as <c>9.5 at 14:00</c>.</returns>
    public override string ToString() => HasValue ? $"{Value} at {Arg}" : "Empty";
}

/// <summary>
/// Keeps the larger of two <see cref="ArgExtremum{T, TArg}"/>s, and on a tie the earlier one, like
/// <see cref="Enumerable.MaxBy{TSource, TKey}(IEnumerable{TSource}, Func{TSource, TKey})"/>. The identity is empty.
/// </summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <typeparam name="TArg">The type of what identifies where a value occurred.</typeparam>
/// <remarks>
/// <para>
/// Values compare with <see cref="Comparer{T}.Default"/>, so any comparable type works, such as <see cref="DateTime"/>
/// or <see cref="string"/>. For <see cref="double"/> and <see cref="float"/> that comparer orders NaN below every
/// number, so NaN is the maximum only when every value is NaN, as with <c>MaxBy</c>.
/// </para>
/// <para>
/// Not commutative: of equal values, the one in <c>left</c> wins, so a range reports the first occurrence of its
/// maximum in sequence or key order.
/// </para>
/// </remarks>
public readonly struct ArgMaxMonoid<T, TArg> : IMonoid<ArgExtremum<T, TArg>>
{
    /// <summary>Gets the empty summary.</summary>
    public static ArgExtremum<T, TArg> Identity => default;

    /// <summary>Returns the operand with the larger value; <paramref name="left"/> on a tie.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The summary with the larger value.</returns>
    public static ArgExtremum<T, TArg> Combine(ArgExtremum<T, TArg> left, ArgExtremum<T, TArg> right) =>
        !right.HasValue || (left.HasValue && Comparer<T>.Default.Compare(right.Value, left.Value) <= 0) ? left : right;
}

/// <summary>
/// Keeps the smaller of two <see cref="ArgExtremum{T, TArg}"/>s, and on a tie the earlier one, like
/// <see cref="Enumerable.MinBy{TSource, TKey}(IEnumerable{TSource}, Func{TSource, TKey})"/>. The identity is empty.
/// </summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <typeparam name="TArg">The type of what identifies where a value occurred.</typeparam>
/// <remarks>
/// The mirror image of <see cref="ArgMaxMonoid{T, TArg}"/>; see its remarks. NaN orders below every number, so the
/// minimum of a range that contains NaN is NaN, as with <c>MinBy</c>.
/// </remarks>
public readonly struct ArgMinMonoid<T, TArg> : IMonoid<ArgExtremum<T, TArg>>
{
    /// <summary>Gets the empty summary.</summary>
    public static ArgExtremum<T, TArg> Identity => default;

    /// <summary>Returns the operand with the smaller value; <paramref name="left"/> on a tie.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The summary with the smaller value.</returns>
    public static ArgExtremum<T, TArg> Combine(ArgExtremum<T, TArg> left, ArgExtremum<T, TArg> right) =>
        !right.HasValue || (left.HasValue && Comparer<T>.Default.Compare(right.Value, left.Value) >= 0) ? left : right;
}

/// <summary>
/// The first, highest, lowest and last of a run of values, and how many there were: a price candle (open, high, low,
/// close). Combine with <see cref="OhlcMonoid{T}"/>.
/// </summary>
/// <typeparam name="T">A numeric type, such as <see cref="decimal"/> or <see cref="double"/>.</typeparam>
/// <param name="Open">The first value.</param>
/// <param name="High">The highest value.</param>
/// <param name="Low">The lowest value.</param>
/// <param name="Close">The last value.</param>
/// <param name="Count">The number of values; 0 for the empty summary, whose other fields are then meaningless.</param>
/// <remarks>
/// "First" and "last" are in sequence or key order: in an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>
/// keyed by time, the earliest and latest. To add the traded volume, write a small monoid of your own over a type
/// that also holds it; see <see cref="IMonoid{T}"/>.
/// </remarks>
public readonly record struct OhlcSummary<T>(T Open, T High, T Low, T Close, long Count)
    where T : INumber<T>
{
    /// <summary>Initializes a summary of one value, which is its open, high, low and close.</summary>
    /// <param name="value">The value.</param>
    public OhlcSummary(T value)
        : this(value, value, value, value, 1)
    {
    }

    /// <summary>Returns the four values and the count, or "Empty".</summary>
    /// <returns>A string such as <c>O 10 H 12 L 9 C 11 (4)</c>.</returns>
    public override string ToString() => Count == 0 ? "Empty" : $"O {Open} H {High} L {Low} C {Close} ({Count})";
}

/// <summary>
/// Combines two <see cref="OhlcSummary{T}"/>s: the open of the first, the higher high, the lower low and the close of the
/// second. The identity, with a count of zero, summarizes no values.
/// </summary>
/// <typeparam name="T">A numeric type.</typeparam>
/// <remarks>
/// Not commutative: the left operand must be the earlier run, which every structure in this library ensures. NaN
/// in a high or low propagates, as with <see cref="MaxMonoid{T}"/> and <see cref="MinMonoid{T}"/>.
/// </remarks>
public readonly struct OhlcMonoid<T> : IMonoid<OhlcSummary<T>>
    where T : INumber<T>
{
    /// <summary>Gets the summary of no values.</summary>
    public static OhlcSummary<T> Identity => default;

    /// <summary>Returns the summary of the earlier run followed by the later one.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static OhlcSummary<T> Combine(OhlcSummary<T> left, OhlcSummary<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        return new OhlcSummary<T>(
            left.Open,
            T.Max(left.High, right.High),
            T.Min(left.Low, right.Low),
            right.Close,
            left.Count + right.Count);
    }
}

/// <summary>The lowest and highest of a run of values, and how many there were. Combine with <see cref="MinMaxMonoid{T}"/>.</summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Count">The number of values; 0 for the empty summary, whose other fields are then meaningless.</param>
/// <remarks>
/// One aggregate instead of two structures with <see cref="MinMonoid{T}"/> and <see cref="MaxMonoid{T}"/>. It works
/// for any comparable type, such as <see cref="DateTime"/> or <see cref="string"/>. For <see cref="double"/>, NaN
/// orders below every number, as with <see cref="Enumerable.Min{TSource}(IEnumerable{TSource})"/>: it is the
/// minimum of any run that contains it, and the maximum only of a run of NaNs.
/// </remarks>
public readonly record struct MinMaxSummary<T>(T Min, T Max, long Count)
{
    /// <summary>Initializes a summary of one value, which is its minimum and maximum.</summary>
    /// <param name="value">The value.</param>
    public MinMaxSummary(T value)
        : this(value, value, 1)
    {
    }

    /// <summary>Returns the minimum, maximum and count, or "Empty".</summary>
    /// <returns>A string such as <c>3 to 9 (4)</c>.</returns>
    public override string ToString() => Count == 0 ? "Empty" : $"{Min} to {Max} ({Count})";
}

/// <summary>Combines two <see cref="MinMaxSummary{T}"/>s: the lower minimum, the higher maximum and the total count. The identity is empty.</summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
public readonly struct MinMaxMonoid<T> : IMonoid<MinMaxSummary<T>>
{
    /// <summary>Gets the summary of no values.</summary>
    public static MinMaxSummary<T> Identity => default;

    /// <summary>Returns the summary of the values of both operands.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static MinMaxSummary<T> Combine(MinMaxSummary<T> left, MinMaxSummary<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        Comparer<T> comparer = Comparer<T>.Default;
        return new MinMaxSummary<T>(
            comparer.Compare(right.Min, left.Min) < 0 ? right.Min : left.Min,
            comparer.Compare(right.Max, left.Max) > 0 ? right.Max : left.Max,
            left.Count + right.Count);
    }
}

/// <summary>
/// An extreme value and how many times it occurs: what <see cref="MaxCountMonoid{T}"/> and <see cref="MinCountMonoid{T}"/>
/// combine. For example, the top score and how many players share it.
/// </summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <param name="Value">The extreme value.</param>
/// <param name="Count">How many values equal it; 0 for the empty summary, whose value is then meaningless.</param>
public readonly record struct ExtremumCount<T>(T Value, long Count)
{
    /// <summary>Initializes a summary of one value, which occurs once.</summary>
    /// <param name="value">The value.</param>
    public ExtremumCount(T value)
        : this(value, 1)
    {
    }

    /// <summary>Returns the value and its count, or "Empty".</summary>
    /// <returns>A string such as <c>9 (×2)</c>.</returns>
    public override string ToString() => Count == 0 ? "Empty" : $"{Value} (×{Count})";
}

/// <summary>Keeps the larger of two <see cref="ExtremumCount{T}"/>s, adding the counts when they are equal. The identity is empty.</summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <remarks>Commutative. Values are equal when <see cref="Comparer{T}.Default"/> returns 0, so NaN equals NaN.</remarks>
public readonly struct MaxCountMonoid<T> : IMonoid<ExtremumCount<T>>
{
    /// <summary>Gets the empty summary.</summary>
    public static ExtremumCount<T> Identity => default;

    /// <summary>Returns the operand with the larger value, or their value with the counts added if they are equal.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static ExtremumCount<T> Combine(ExtremumCount<T> left, ExtremumCount<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        int c = Comparer<T>.Default.Compare(left.Value, right.Value);
        return c > 0 ? left : c < 0 ? right : new ExtremumCount<T>(left.Value, left.Count + right.Count);
    }
}

/// <summary>Keeps the smaller of two <see cref="ExtremumCount{T}"/>s, adding the counts when they are equal. The identity is empty.</summary>
/// <typeparam name="T">The type of the values, compared with <see cref="Comparer{T}.Default"/>.</typeparam>
/// <remarks>The mirror image of <see cref="MaxCountMonoid{T}"/>.</remarks>
public readonly struct MinCountMonoid<T> : IMonoid<ExtremumCount<T>>
{
    /// <summary>Gets the empty summary.</summary>
    public static ExtremumCount<T> Identity => default;

    /// <summary>Returns the operand with the smaller value, or their value with the counts added if they are equal.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static ExtremumCount<T> Combine(ExtremumCount<T> left, ExtremumCount<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        int c = Comparer<T>.Default.Compare(left.Value, right.Value);
        return c < 0 ? left : c > 0 ? right : new ExtremumCount<T>(left.Value, left.Count + right.Count);
    }
}

/// <summary>The first and last of a run of values, and how many there were. Combine with <see cref="FirstLastMonoid{T}"/>.</summary>
/// <typeparam name="T">The type of the values; any type.</typeparam>
/// <param name="First">The earliest value in sequence or key order.</param>
/// <param name="Last">The latest value.</param>
/// <param name="Count">The number of values; 0 for the empty summary, whose other fields are then meaningless.</param>
/// <remarks>
/// <para>
/// Its main use is with gaps: in a <see cref="SegmentTree{T, TOp}"/> where most positions hold the empty summary
/// (<see langword="default"/>), the aggregate of <c>[0, i]</c> has as <see cref="Last"/> the last value recorded at
/// or before <c>i</c>, the "last known value", and the aggregate of <c>[i, n)</c> has as <see cref="First"/> the next
/// one. It is also a building block for a monoid of your own that needs an opening or closing value.
/// </para>
/// <para>
/// In an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> every entry holds a value, so the first and
/// last value of a key range are plain lookups: use <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}.LowerBound"/>
/// and <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}.GetValueAtIndex"/> rather than this monoid.
/// </para>
/// </remarks>
public readonly record struct FirstLastSummary<T>(T First, T Last, long Count)
{
    /// <summary>Initializes a summary of one value, which is its first and last.</summary>
    /// <param name="value">The value.</param>
    public FirstLastSummary(T value)
        : this(value, value, 1)
    {
    }

    /// <summary>Returns the first and last values and the count, or "Empty".</summary>
    /// <returns>A string such as <c>Idle … Running (5)</c>.</returns>
    public override string ToString() => Count == 0 ? "Empty" : $"{First} … {Last} ({Count})";
}

/// <summary>
/// Combines two <see cref="FirstLastSummary{T}"/>s: the first of the earlier one, the last of the later one, and the total
/// count. The identity is empty.
/// </summary>
/// <typeparam name="T">The type of the values.</typeparam>
/// <remarks>Not commutative: the left operand must be the earlier run, which every structure in this library ensures.</remarks>
public readonly struct FirstLastMonoid<T> : IMonoid<FirstLastSummary<T>>
{
    /// <summary>Gets the summary of no values.</summary>
    public static FirstLastSummary<T> Identity => default;

    /// <summary>Returns the summary of the earlier run followed by the later one.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static FirstLastSummary<T> Combine(FirstLastSummary<T> left, FirstLastSummary<T> right) =>
        left.Count == 0 ? right
        : right.Count == 0 ? left
        : new FirstLastSummary<T>(left.First, right.Last, left.Count + right.Count);
}

/// <summary>
/// A total weight and a weighted sum: enough to give a weighted mean, such as a volume-weighted average price (VWAP).
/// Combine with <see cref="WeightedMeanMonoid{T}"/>.
/// </summary>
/// <typeparam name="T">A floating-point type, including <see cref="decimal"/>.</typeparam>
/// <remarks>The default value summarizes nothing. Weights are normally positive; zero and negative weights are accepted.</remarks>
public readonly record struct WeightedMeanSummary<T>
    where T : IFloatingPoint<T>
{
    /// <summary>Initializes a summary of one value with a weight: for a trade, its price and its quantity.</summary>
    /// <param name="value">The value.</param>
    /// <param name="weight">Its weight.</param>
    public WeightedMeanSummary(T value, T weight)
    {
        Weight = weight;
        WeightedSum = value * weight;
    }

    /// <summary>Gets the total weight.</summary>
    public T Weight { get; init; }

    /// <summary>Gets the sum of each value times its weight.</summary>
    public T WeightedSum { get; init; }

    /// <summary>Gets the weighted mean: <see cref="WeightedSum"/> / <see cref="Weight"/>.</summary>
    /// <exception cref="InvalidOperationException">The total weight is zero, as it is for the empty summary.</exception>
    public T Mean => T.IsZero(Weight) ? throw new InvalidOperationException(SR.ZeroWeight) : WeightedSum / Weight;

    /// <summary>Returns the weighted mean and the total weight, or "Empty".</summary>
    /// <returns>A string such as <c>Mean = 250.6, Weight = 120</c>.</returns>
    public override string ToString() => T.IsZero(Weight) ? "Empty" : $"Mean = {Mean}, Weight = {Weight}";
}

/// <summary>Combines two <see cref="WeightedMeanSummary{T}"/>s by adding their weights and weighted sums. The identity is empty.</summary>
/// <typeparam name="T">A floating-point type, including <see cref="decimal"/>.</typeparam>
/// <remarks>Commutative. With <see cref="decimal"/> the result is exact unless a sum overflows.</remarks>
public readonly struct WeightedMeanMonoid<T> : IMonoid<WeightedMeanSummary<T>>
    where T : IFloatingPoint<T>
{
    /// <summary>Gets the summary of no values.</summary>
    public static WeightedMeanSummary<T> Identity => default;

    /// <summary>Returns the summary of the values of both operands.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    /// <returns>The combined summary.</returns>
    public static WeightedMeanSummary<T> Combine(WeightedMeanSummary<T> left, WeightedMeanSummary<T> right) =>
        new() { Weight = left.Weight + right.Weight, WeightedSum = left.WeightedSum + right.WeightedSum };
}

/// <summary>
/// The count, means and co-moments of a run of (x, y) points: enough to give the covariance, the correlation and the
/// least-squares line through them. Combine with <see cref="RegressionMonoid{T}"/>.
/// </summary>
/// <typeparam name="T">An IEEE floating-point type: <see cref="double"/>, <see cref="float"/>, <see cref="Half"/> or <see cref="System.Runtime.InteropServices.NFloat"/>.</typeparam>
/// <param name="Count">The number of points.</param>
/// <param name="MeanX">The mean of the x values.</param>
/// <param name="MeanY">The mean of the y values.</param>
/// <param name="SumOfSquaredDeviationsX">Σ(x − x̄)².</param>
/// <param name="SumOfSquaredDeviationsY">Σ(y − ȳ)².</param>
/// <param name="SumOfCrossDeviations">Σ(x − x̄)(y − ȳ).</param>
/// <remarks>
/// The two-variable form of <see cref="VarianceSummary{T}"/>, and just as stable: x can be a timestamp's ticks or hours
/// since some start without losing precision to cancellation. The default value summarizes no points.
/// </remarks>
public readonly record struct RegressionSummary<T>(
    long Count, T MeanX, T MeanY, T SumOfSquaredDeviationsX, T SumOfSquaredDeviationsY, T SumOfCrossDeviations)
    where T : IFloatingPointIeee754<T>
{
    /// <summary>Initializes a summary of one point.</summary>
    /// <param name="x">The point's x value, such as a time.</param>
    /// <param name="y">The point's y value, such as a reading.</param>
    public RegressionSummary(T x, T y)
        : this(1, x, y, T.Zero, T.Zero, T.Zero)
    {
    }

    /// <summary>Gets the slope of the least-squares line: how much y changes per unit of x.</summary>
    /// <remarks>Positive or negative infinity, or NaN, when every x is equal.</remarks>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two points.</exception>
    public T Slope => Count < 2 ? throw new InvalidOperationException(SR.RegressionNeedsTwoPoints) : SumOfCrossDeviations / SumOfSquaredDeviationsX;

    /// <summary>Gets the intercept of the least-squares line: its y value at x = 0.</summary>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two points.</exception>
    public T Intercept => MeanY - (Slope * MeanX);

    /// <summary>Gets Pearson's correlation coefficient, from −1 to 1. NaN when every x or every y is equal.</summary>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two points.</exception>
    public T Correlation => Count < 2
        ? throw new InvalidOperationException(SR.RegressionNeedsTwoPoints)
        : SumOfCrossDeviations / T.Sqrt(SumOfSquaredDeviationsX * SumOfSquaredDeviationsY);

    /// <summary>Gets the population covariance, dividing by <see cref="Count"/>.</summary>
    /// <exception cref="InvalidOperationException">The summary covers no points.</exception>
    public T Covariance => Count == 0 ? throw new InvalidOperationException(SR.NoValues) : SumOfCrossDeviations / T.CreateChecked(Count);

    /// <summary>Gets the sample covariance, dividing by <see cref="Count"/> − 1.</summary>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two points.</exception>
    public T SampleCovariance => Count < 2 ? throw new InvalidOperationException(SR.RegressionNeedsTwoPoints) : SumOfCrossDeviations / T.CreateChecked(Count - 1);

    /// <summary>Returns the y value the least-squares line gives for <paramref name="x"/>.</summary>
    /// <param name="x">The x value.</param>
    /// <returns><c>MeanY + Slope · (x − MeanX)</c>.</returns>
    /// <exception cref="InvalidOperationException">The summary covers fewer than two points.</exception>
    public T Predict(T x) => MeanY + (Slope * (x - MeanX));

    /// <summary>Returns the slope, the correlation and the count, or "Empty".</summary>
    /// <returns>A string such as <c>Slope = 0.5, Correlation = 0.98, Count = 12</c>.</returns>
    public override string ToString() => Count switch
    {
        0 => "Empty",
        1 => $"One point ({MeanX}, {MeanY})",
        _ => $"Slope = {Slope}, Correlation = {Correlation}, Count = {Count}",
    };
}

/// <summary>
/// Combines two <see cref="RegressionSummary{T}"/>s with the two-variable form of Chan's parallel formula. The identity
/// summarizes no points.
/// </summary>
/// <typeparam name="T">An IEEE floating-point type.</typeparam>
/// <remarks>
/// With <c>n = a.Count + b.Count</c>, <c>δx = b.MeanX − a.MeanX</c> and <c>δy = b.MeanY − a.MeanY</c>, each co-moment
/// gains the cross term of the means: Σ(x − x̄)(y − ȳ) becomes <c>a + b + δx · δy · a.Count · b.Count / n</c>, and the
/// squared sums likewise. Associative up to floating-point rounding, like <see cref="VarianceMonoid{T}"/>.
/// </remarks>
public readonly struct RegressionMonoid<T> : IMonoid<RegressionSummary<T>>
    where T : IFloatingPointIeee754<T>
{
    /// <summary>Gets the summary of no points.</summary>
    public static RegressionSummary<T> Identity => default;

    /// <summary>Returns the summary of the points of both operands.</summary>
    /// <param name="left">The summary of the earlier points.</param>
    /// <param name="right">The summary of the later points.</param>
    /// <returns>The combined summary.</returns>
    public static RegressionSummary<T> Combine(RegressionSummary<T> left, RegressionSummary<T> right)
    {
        if (left.Count == 0)
        {
            return right;
        }

        if (right.Count == 0)
        {
            return left;
        }

        long count = left.Count + right.Count;
        T n = T.CreateChecked(count);
        T rightShare = T.CreateChecked(right.Count) / n;
        T weight = T.CreateChecked(left.Count) * rightShare;   // a.Count · b.Count / n
        T dx = right.MeanX - left.MeanX;
        T dy = right.MeanY - left.MeanY;
        return new RegressionSummary<T>(
            count,
            left.MeanX + (dx * rightShare),
            left.MeanY + (dy * rightShare),
            left.SumOfSquaredDeviationsX + right.SumOfSquaredDeviationsX + (dx * dx * weight),
            left.SumOfSquaredDeviationsY + right.SumOfSquaredDeviationsY + (dy * dy * weight),
            left.SumOfCrossDeviations + right.SumOfCrossDeviations + (dx * dy * weight));
    }
}
