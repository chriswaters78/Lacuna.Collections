namespace Lacuna.Collections;

/// <summary>
/// Two monoids side by side, over a pair of values. Use it to aggregate two things at once, such as a total and a
/// maximum, with one structure and one query.
/// </summary>
/// <typeparam name="T1">The type of the first value of each pair.</typeparam>
/// <typeparam name="T2">The type of the second value of each pair.</typeparam>
/// <typeparam name="TOp1">The monoid that combines the first values.</typeparam>
/// <typeparam name="TOp2">The monoid that combines the second values.</typeparam>
/// <remarks>
/// <para>
/// The two halves are combined separately, so the pair obeys the laws of <see cref="IMonoid{T}"/> whenever both
/// monoids do. A statistic in which one half depends on the other, such as a maximum and how often it occurs, isn't a
/// pair of two monoids: that one is <see cref="MaxCountMonoid{T}"/>.
/// </para>
/// <para>
/// Name the parts of the tuple in the structure's value type and the aggregate has those names too, as in the example.
/// For three or more, make one half a pair, or write a type that holds them all and is its own monoid: see
/// <see cref="IMonoid{T}"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// int[] readings = [12, 48, 93, 30];
///
/// var tree = new SegmentTree&lt;(int Total, int Highest), PairMonoid&lt;int, int, SumMonoid&lt;int&gt;, MaxMonoid&lt;int&gt;&gt;&gt;(
///     readings.Select(x =&gt; (x, x)));
///
/// var firstTwo = tree.Aggregate(0, 2);
/// int total = firstTwo.Total;       // 60
/// int highest = firstTwo.Highest;   // 48
/// </code>
/// </example>
public readonly struct PairMonoid<T1, T2, TOp1, TOp2> : IMonoid<(T1, T2)>
    where TOp1 : struct, IMonoid<T1>
    where TOp2 : struct, IMonoid<T2>
{
    /// <summary>Gets the pair of both identities.</summary>
    public static (T1, T2) Identity => (TOp1.Identity, TOp2.Identity);

    /// <summary>Combines the first values with <typeparamref name="TOp1"/> and the second values with <typeparamref name="TOp2"/>.</summary>
    /// <param name="left">The pair that comes first in sequence order.</param>
    /// <param name="right">The pair that comes second in sequence order.</param>
    /// <returns>The combined pair.</returns>
    public static (T1, T2) Combine((T1, T2) left, (T1, T2) right) =>
        (TOp1.Combine(left.Item1, right.Item1), TOp2.Combine(left.Item2, right.Item2));
}
