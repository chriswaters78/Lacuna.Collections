namespace Lacuna.Collections;

/// <summary>Uses an <see cref="IMonoid{T}"/> on its own, without a structure.</summary>
public static class Monoid
{
    /// <summary>Combines all the values, first to last.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <typeparam name="TOp">The monoid that combines them.</typeparam>
    /// <param name="values">The values, in sequence order.</param>
    /// <returns>The combined value, or <see cref="IMonoid{T}.Identity"/> if there are no values.</returns>
    /// <remarks>
    /// <para>
    /// O(n), with no allocation. Use it for a single answer, or to join the aggregates of several structures. To ask
    /// about many ranges of the same values, build a <see cref="SegmentTree{T, TOp}"/>, which answers each in O(log n).
    /// </para>
    /// <para>
    /// This is a left-to-right loop, and a structure groups the values differently. With an operation that is only
    /// approximately associative, such as <see cref="double"/> addition, the two can differ in the last bits.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// int[] orders = [12, 18, 24];
    /// int packSize = Monoid.Fold&lt;int, GcdMonoid&lt;int&gt;&gt;(orders);   // 6
    /// </code>
    /// </example>
    public static T Fold<T, TOp>(ReadOnlySpan<T> values)
        where TOp : struct, IMonoid<T>
    {
        T result = TOp.Identity;
        foreach (T value in values)
        {
            result = TOp.Combine(result, value);
        }

        return result;
    }
}
