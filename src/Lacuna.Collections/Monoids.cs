using System.Numerics;
using System.Runtime.InteropServices;

namespace Lacuna.Collections;

/// <summary>Addition, with identity zero. Use it to aggregate sums.</summary>
/// <typeparam name="T">
/// A type with <c>+</c> and an additive identity: any numeric type, including <see cref="BigInteger"/> and <see cref="Complex"/>.
/// </typeparam>
/// <remarks>
/// Integer addition is unchecked: a sum that overflows wraps around, as it does in an unchecked C# context,
/// and no exception is thrown. Wrapping addition is still associative, so the result equals the wrapped
/// result of a plain loop. Floating-point addition is not exactly associative, so a sum of
/// <see cref="double"/> values can differ in the last bits from a left-to-right loop.
/// </remarks>
public readonly struct SumMonoid<T> : IMonoid<T>
    where T : IAdditionOperators<T, T, T>, IAdditiveIdentity<T, T>
{
    /// <summary>Gets zero.</summary>
    public static T Identity => T.AdditiveIdentity;

    /// <summary>Returns <c>left + right</c>, unchecked.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The sum.</returns>
    public static T Combine(T left, T right) => left + right;
}

/// <summary>Multiplication, with identity one. Use it to aggregate products.</summary>
/// <typeparam name="T">A type with <c>*</c> and a multiplicative identity, such as any numeric type.</typeparam>
/// <remarks>Integer multiplication is unchecked: a product that overflows wraps around and no exception is thrown.</remarks>
public readonly struct ProductMonoid<T> : IMonoid<T>
    where T : IMultiplyOperators<T, T, T>, IMultiplicativeIdentity<T, T>
{
    /// <summary>Gets one.</summary>
    public static T Identity => T.MultiplicativeIdentity;

    /// <summary>Returns <c>left * right</c>, unchecked.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The product.</returns>
    public static T Combine(T left, T right) => left * right;
}

/// <summary>The minimum of two values. Use it to aggregate the smallest value in a range.</summary>
/// <typeparam name="T">
/// An ordered type with a maximum value, such as any primitive numeric type, <see cref="decimal"/>,
/// <see cref="Int128"/> or <see cref="char"/>. To use a type without the generic math interfaces, such as
/// <see cref="DateTime"/>, aggregate its ticks or write a small <see cref="IMonoid{T}"/> of your own.
/// </typeparam>
/// <remarks>
/// <para>
/// The identity is <c>T.MaxValue</c>, except for the floating-point types <see cref="double"/>,
/// <see cref="float"/>, <see cref="Half"/> and <see cref="NFloat"/>, where it is positive infinity, so that
/// an element equal to infinity is handled correctly. An empty range therefore aggregates to that value.
/// </para>
/// <para>
/// NaN propagates, as with <see cref="Math.Min(double, double)"/>: the minimum of a range that contains
/// NaN is NaN. Of two equal values, the later one in sequence order is returned, which matters only for
/// values that compare equal but differ, such as -0.0 and +0.0.
/// </para>
/// </remarks>
public readonly struct MinMonoid<T> : IMonoid<T>
    where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MaxValue</c>, or positive infinity for floating-point types.</summary>
    public static T Identity => OrderBounds<T>.Highest;

    /// <summary>Returns the smaller of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The minimum.</returns>
    public static T Combine(T left, T right) =>
        left < right || OrderBounds<T>.IsNaN(left) ? left : right;
}

/// <summary>The maximum of two values. Use it to aggregate the largest value in a range.</summary>
/// <typeparam name="T">
/// An ordered type with a minimum value, such as any primitive numeric type, <see cref="decimal"/>,
/// <see cref="Int128"/> or <see cref="char"/>. To use a type without the generic math interfaces, such as
/// <see cref="DateTime"/>, aggregate its ticks or write a small <see cref="IMonoid{T}"/> of your own.
/// </typeparam>
/// <remarks>
/// <para>
/// The identity is <c>T.MinValue</c>, except for the floating-point types <see cref="double"/>,
/// <see cref="float"/>, <see cref="Half"/> and <see cref="NFloat"/>, where it is negative infinity.
/// An empty range therefore aggregates to that value.
/// </para>
/// <para>
/// NaN propagates, as with <see cref="Math.Max(double, double)"/>: the maximum of a range that contains
/// NaN is NaN. Of two equal values, the later one in sequence order is returned.
/// </para>
/// </remarks>
public readonly struct MaxMonoid<T> : IMonoid<T>
    where T : IComparisonOperators<T, T, bool>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MinValue</c>, or negative infinity for floating-point types.</summary>
    public static T Identity => OrderBounds<T>.Lowest;

    /// <summary>Returns the larger of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The maximum.</returns>
    public static T Combine(T left, T right) =>
        left > right || OrderBounds<T>.IsNaN(left) ? left : right;
}

/// <summary>The greatest common divisor, with identity zero. Use it to aggregate the gcd of a range.</summary>
/// <typeparam name="T">An integer type.</typeparam>
/// <remarks>
/// <para>
/// This is a monoid on <em>non-negative</em> integers, which covers the usual uses and every unsigned type.
/// Negative operands are accepted and <see cref="Combine"/> returns the non-negative gcd of their absolute
/// values, but then <c>Combine(Identity, a)</c> is <c>|a|</c> rather than <c>a</c>, so a range of one
/// negative element may aggregate to the element itself or to its absolute value.
/// </para>
/// <para>
/// Each <see cref="Combine"/> runs Euclid's algorithm, O(log min(|left|, |right|)) divisions. The one
/// unrepresentable result, 2^(bits - 1) for a signed type (the gcd of <c>T.MinValue</c> and zero or
/// itself), wraps to <c>T.MinValue</c> like unchecked negation; no exception is thrown.
/// </para>
/// </remarks>
public readonly struct GcdMonoid<T> : IMonoid<T>
    where T : IBinaryInteger<T>
{
    /// <summary>Gets zero, which every integer divides.</summary>
    public static T Identity => T.Zero;

    /// <summary>Returns the greatest common divisor of two integers, which is never negative except as described in the remarks.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The greatest common divisor; zero if both operands are zero.</returns>
    public static T Combine(T left, T right)
    {
        while (right != T.Zero)
        {
            // T.MinValue % -1 throws OverflowException on .NET; the remainder is zero for any divisor of ±1.
            T remainder = T.IsNegative(right) && right == -T.One ? T.Zero : left % right;
            left = right;
            right = remainder;
        }

        return T.IsNegative(left) ? -left : left;
    }
}

/// <summary>Bitwise AND, with identity all-bits-set.</summary>
/// <typeparam name="T">An integer type.</typeparam>
public readonly struct BitwiseAndMonoid<T> : IMonoid<T>
    where T : IBinaryInteger<T>
{
    /// <summary>Gets a value with every bit set.</summary>
    public static T Identity => T.AllBitsSet;

    /// <summary>Returns <c>left &amp; right</c>.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise AND.</returns>
    public static T Combine(T left, T right) => left & right;
}

/// <summary>Bitwise OR, with identity zero.</summary>
/// <typeparam name="T">An integer type.</typeparam>
public readonly struct BitwiseOrMonoid<T> : IMonoid<T>
    where T : IBinaryInteger<T>
{
    /// <summary>Gets zero.</summary>
    public static T Identity => T.Zero;

    /// <summary>Returns <c>left | right</c>.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise OR.</returns>
    public static T Combine(T left, T right) => left | right;
}

/// <summary>Bitwise exclusive OR, with identity zero.</summary>
/// <typeparam name="T">An integer type.</typeparam>
/// <remarks>XOR is its own inverse, so the XOR of <c>[i, j)</c> is also the XOR of two prefix aggregates.</remarks>
public readonly struct BitwiseXorMonoid<T> : IMonoid<T>
    where T : IBinaryInteger<T>
{
    /// <summary>Gets zero.</summary>
    public static T Identity => T.Zero;

    /// <summary>Returns <c>left ^ right</c>.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise exclusive OR.</returns>
    public static T Combine(T left, T right) => left ^ right;
}

/// <summary>
/// The lowest and highest values of an ordered type, using infinities for the IEEE floating-point types so
/// that they are true identities for <see cref="MaxMonoid{T}"/> and <see cref="MinMonoid{T}"/>.
/// </summary>
internal static class OrderBounds<T>
    where T : IMinMaxValue<T>, IEqualityOperators<T, T, bool>
{
    internal static readonly T Highest =
        typeof(T) == typeof(double) ? (T)(object)double.PositiveInfinity
        : typeof(T) == typeof(float) ? (T)(object)float.PositiveInfinity
        : typeof(T) == typeof(Half) ? (T)(object)Half.PositiveInfinity
        : typeof(T) == typeof(NFloat) ? (T)(object)NFloat.PositiveInfinity
        : T.MaxValue;

    internal static readonly T Lowest =
        typeof(T) == typeof(double) ? (T)(object)double.NegativeInfinity
        : typeof(T) == typeof(float) ? (T)(object)float.NegativeInfinity
        : typeof(T) == typeof(Half) ? (T)(object)Half.NegativeInfinity
        : typeof(T) == typeof(NFloat) ? (T)(object)NFloat.NegativeInfinity
        : T.MinValue;

    /// <summary>Returns <see langword="true"/> only for NaN, the one value that is not equal to itself.</summary>
    /// <remarks>The JIT folds this to <see langword="false"/> for types that have no NaN.</remarks>
    internal static bool IsNaN(T value)
    {
#pragma warning disable CS1718 // Comparison made to same variable: deliberate, it is the generic NaN test.
        return value != value;
#pragma warning restore CS1718
    }
}

/// <summary>Logical OR, with identity <see langword="false"/>: whether any value in a range is <see langword="true"/>.</summary>
/// <remarks>
/// With <see cref="SegmentTree{T, TOp}.MaxRight"/>, <c>MaxRight(start, any =&gt; !any)</c> finds the first
/// <see langword="true"/> value at or after <c>start</c> in O(log n).
/// </remarks>
public readonly struct AnyMonoid : IMonoid<bool>
{
    /// <summary>Gets <see langword="false"/>.</summary>
    public static bool Identity => false;

    /// <summary>Returns <c>left || right</c>.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>Whether either operand is <see langword="true"/>.</returns>
    public static bool Combine(bool left, bool right) => left || right;
}

/// <summary>Logical AND, with identity <see langword="true"/>: whether every value in a range is <see langword="true"/>.</summary>
/// <remarks>
/// With <see cref="SegmentTree{T, TOp}.MaxRight"/>, <c>MaxRight(start, all =&gt; all)</c> finds the end of the run of
/// <see langword="true"/> values that starts at <c>start</c> in O(log n).
/// </remarks>
public readonly struct AllMonoid : IMonoid<bool>
{
    /// <summary>Gets <see langword="true"/>.</summary>
    public static bool Identity => true;

    /// <summary>Returns <c>left &amp;&amp; right</c>.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>Whether both operands are <see langword="true"/>.</returns>
    public static bool Combine(bool left, bool right) => left && right;
}
