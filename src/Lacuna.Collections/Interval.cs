namespace Lacuna.Collections;

/// <summary>A pair of endpoints that describes an interval of keys.</summary>
/// <typeparam name="TKey">The type of the endpoints.</typeparam>
/// <remarks>
/// <para>
/// The struct holds only the two endpoints. Whether the end point is included, and how keys are
/// ordered, are supplied by the caller (or by the <see cref="IntervalTree{TKey, TValue}"/> that holds
/// the interval), so the same value can be used with either <see cref="IntervalBounds"/>.
/// </para>
/// <para>
/// The constructor does not check that <see cref="Start"/> is not greater than <see cref="End"/>,
/// because that depends on the comparer. The tree checks it when an interval is added; the methods
/// of this struct give unspecified results for such an interval.
/// </para>
/// </remarks>
public readonly struct Interval<TKey> : IEquatable<Interval<TKey>>
{
    /// <summary>Initializes a new interval.</summary>
    /// <param name="start">The start point, which is always included.</param>
    /// <param name="end">The end point, which is included only for <see cref="IntervalBounds.Closed"/>.</param>
    public Interval(TKey start, TKey end)
    {
        Start = start;
        End = end;
    }

    /// <summary>Gets the start point, which is always included.</summary>
    public TKey Start { get; }

    /// <summary>Gets the end point, which is included only for <see cref="IntervalBounds.Closed"/>.</summary>
    public TKey End { get; }

    /// <summary>Determines whether the interval holds no points: a half-open interval whose start equals its end.</summary>
    /// <param name="bounds">Whether the end point is included.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the interval is empty; otherwise <see langword="false"/>.</returns>
    public bool IsEmpty(IntervalBounds bounds, IComparer<TKey>? comparer = null) =>
        bounds == IntervalBounds.HalfOpen && (comparer ?? Comparer<TKey>.Default).Compare(Start, End) >= 0;

    /// <summary>Determines whether the interval contains a point.</summary>
    /// <param name="point">The point to test.</param>
    /// <param name="bounds">Whether the end point is included.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <returns>
    /// <see langword="true"/> if <c>Start ≤ point &lt; End</c> (half-open) or <c>Start ≤ point ≤ End</c> (closed);
    /// otherwise <see langword="false"/>.
    /// </returns>
    public bool Contains(TKey point, IntervalBounds bounds, IComparer<TKey>? comparer = null)
    {
        comparer ??= Comparer<TKey>.Default;
        int endLimit = bounds == IntervalBounds.Closed ? 0 : 1;
        return comparer.Compare(Start, point) <= 0 && comparer.Compare(End, point) >= endLimit;
    }

    /// <summary>Determines whether the interval shares at least one point with another.</summary>
    /// <param name="other">The interval to test against.</param>
    /// <param name="bounds">Whether end points are included.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <returns>
    /// <see langword="true"/> if the intervals overlap; otherwise <see langword="false"/>. Half-open intervals
    /// that only touch do not overlap, and an empty interval overlaps nothing.
    /// </returns>
    public bool Overlaps(Interval<TKey> other, IntervalBounds bounds, IComparer<TKey>? comparer = null)
    {
        comparer ??= Comparer<TKey>.Default;
        if (bounds == IntervalBounds.Closed)
        {
            return comparer.Compare(Start, other.End) <= 0 && comparer.Compare(other.Start, End) <= 0;
        }

        // For non-empty half-open intervals, a < d && c < b. That test alone would let an empty interval
        // that sits strictly inside the other one overlap it, so emptiness is checked as well.
        return comparer.Compare(Start, other.End) < 0
            && comparer.Compare(other.Start, End) < 0
            && comparer.Compare(Start, End) < 0
            && comparer.Compare(other.Start, other.End) < 0;
    }

    /// <summary>Deconstructs the interval into its endpoints.</summary>
    /// <param name="start">The start point.</param>
    /// <param name="end">The end point.</param>
    public void Deconstruct(out TKey start, out TKey end)
    {
        start = Start;
        end = End;
    }

    /// <summary>Determines whether two intervals have equal endpoints, using <see cref="EqualityComparer{T}.Default"/>.</summary>
    /// <param name="other">The interval to compare with.</param>
    /// <returns><see langword="true"/> if both endpoints are equal; otherwise <see langword="false"/>.</returns>
    public bool Equals(Interval<TKey> other) =>
        EqualityComparer<TKey>.Default.Equals(Start, other.Start) && EqualityComparer<TKey>.Default.Equals(End, other.End);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Interval<TKey> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Start, End);

    /// <summary>Returns the endpoints as <c>Start..End</c>, in the style of <see cref="Range.ToString"/>.</summary>
    /// <returns>A string such as <c>9..17</c>.</returns>
    /// <remarks>The text does not say whether the end is included, because the struct does not know.</remarks>
    public override string ToString() => $"{Start}..{End}";

    /// <summary>Determines whether two intervals have equal endpoints.</summary>
    /// <param name="left">The first interval.</param>
    /// <param name="right">The second interval.</param>
    /// <returns><see langword="true"/> if both endpoints are equal; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(Interval<TKey> left, Interval<TKey> right) => left.Equals(right);

    /// <summary>Determines whether two intervals differ in either endpoint.</summary>
    /// <param name="left">The first interval.</param>
    /// <param name="right">The second interval.</param>
    /// <returns><see langword="true"/> if either endpoint differs; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(Interval<TKey> left, Interval<TKey> right) => !left.Equals(right);
}
