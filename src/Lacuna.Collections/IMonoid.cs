namespace Lacuna.Collections;

/// <summary>
/// Defines an associative operation on <typeparamref name="T"/> with an identity element (a <em>monoid</em>).
/// Augmented structures such as <see cref="SegmentTree{T, TOp}"/> take the operation as a type argument
/// that implements this interface.
/// </summary>
/// <typeparam name="T">The type of values the operation combines.</typeparam>
/// <remarks>
/// <para>
/// The members are static, and the structures that use them constrain the policy type to a
/// <see langword="struct"/>. The JIT and the AOT compiler then generate code for each policy, so calls to
/// <see cref="Combine"/> are direct and usually inlined: there is no delegate, interface or virtual call.
/// </para>
/// <para>An implementation must obey these laws for every <c>a</c>, <c>b</c> and <c>c</c>:</para>
/// <list type="bullet">
///   <item><description>
///     <b>Associativity.</b> <c>Combine(Combine(a, b), c)</c> equals <c>Combine(a, Combine(b, c))</c>.
///     Structures group the operands in whatever order suits them, so a non-associative operation gives
///     answers that depend on the shape of the structure.
///   </description></item>
///   <item><description>
///     <b>Identity.</b> <c>Combine(Identity, a)</c> and <c>Combine(a, Identity)</c> both equal <c>a</c>.
///     Empty ranges aggregate to <see cref="Identity"/>, and structures pad unused positions with it.
///   </description></item>
/// </list>
/// <para>
/// The operation need not be commutative: structures always pass the operand that comes first in
/// sequence order as <c>left</c>. Floating-point addition is not exactly associative, so sums of
/// <see cref="double"/> can differ in the last bits from a left-to-right loop.
/// </para>
/// <para>
/// Ready-made implementations: <see cref="SumMonoid{T}"/>, <see cref="ProductMonoid{T}"/>,
/// <see cref="MinMonoid{T}"/>, <see cref="MaxMonoid{T}"/>, <see cref="GcdMonoid{T}"/>,
/// <see cref="BitwiseAndMonoid{T}"/>, <see cref="BitwiseOrMonoid{T}"/>, <see cref="BitwiseXorMonoid{T}"/>,
/// <see cref="AnyMonoid"/> and <see cref="AllMonoid"/>; and, over summary types, <see cref="MeanMonoid{T}"/>,
/// <see cref="WeightedMeanMonoid{T}"/>, <see cref="VarianceMonoid{T}"/>, <see cref="RegressionMonoid{T}"/>,
/// <see cref="MinMaxMonoid{T}"/>, <see cref="MaxCountMonoid{T}"/>, <see cref="MinCountMonoid{T}"/>,
/// <see cref="ArgMaxMonoid{T, TArg}"/>, <see cref="ArgMinMonoid{T, TArg}"/>, <see cref="FirstLastMonoid{T}"/> and
/// <see cref="OhlcMonoid{T}"/>.
/// </para>
/// </remarks>
/// <example>
/// The simplest custom monoid is a value that is its own monoid, passed as both type arguments. This one keeps the
/// peak power and the energy of a stretch of hourly readings:
/// <code>
/// public readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid&lt;Demand&gt;
/// {
///     public static Demand Identity =&gt; default;
///
///     public static Demand Combine(Demand left, Demand right) =&gt;
///         new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
/// }
///
/// var hours = new SegmentTree&lt;Demand, Demand&gt;([new(40, 40), new(95, 95), new(80, 80)]);
/// Demand all = hours.Aggregate(); // (95, 215)
/// </code>
/// </example>
public interface IMonoid<T>
{
    /// <summary>Gets the identity element: the value that <see cref="Combine"/> leaves the other operand unchanged with.</summary>
    static abstract T Identity { get; }

    /// <summary>Combines two values. Must be associative; need not be commutative.</summary>
    /// <param name="left">The value that comes first in sequence order.</param>
    /// <param name="right">The value that comes second in sequence order.</param>
    /// <returns>The combination of <paramref name="left"/> and <paramref name="right"/>.</returns>
    static abstract T Combine(T left, T right);
}
