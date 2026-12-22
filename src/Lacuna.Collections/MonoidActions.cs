using System.Numerics;

namespace Lacuna.Collections;

/// <summary>Range add, range sum: adds an amount to every element in a range, and aggregates sums.</summary>
/// <typeparam name="T">A numeric type.</typeparam>
/// <remarks>
/// The update is the amount to add. Integer arithmetic is unchecked, so overflow wraps around and does not
/// throw; the results then still equal those of the same wrapped arithmetic done element by element.
/// </remarks>
/// <example>
/// <code>
/// var tree = new LazySegmentTree&lt;long, long, RangeAddSum&lt;long&gt;&gt;(5); // five zeros
/// tree.Apply(1, 3, 10);               // add 10 to [1, 4)
/// long sum = tree.Aggregate(0, 2);    // 10
/// </code>
/// </example>
public readonly struct RangeAddSum<T> : IMonoidAction<T, T>
    where T : INumberBase<T>
{
    /// <summary>Gets zero, the sum of no elements.</summary>
    public static T Identity => T.Zero;

    /// <summary>Gets zero, the amount that changes nothing.</summary>
    public static T IdentityAction => T.Zero;

    /// <summary>Returns <c>left + right</c>, unchecked.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The sum.</returns>
    public static T Combine(T left, T right) => left + right;

    /// <summary>Returns <c>newer + older</c>: two additions in a row add both amounts.</summary>
    /// <param name="newer">The amount added second.</param>
    /// <param name="older">The amount added first.</param>
    /// <returns>The total amount.</returns>
    public static T Compose(T newer, T older) => newer + older;

    /// <summary>Returns <c>value + action × length</c>, unchecked.</summary>
    /// <param name="action">The amount added to each element.</param>
    /// <param name="value">The sum of the block.</param>
    /// <param name="length">The number of elements in the block.</param>
    /// <returns>The sum of the block after the addition.</returns>
    public static T Apply(T action, T value, int length) => value + (action * T.CreateTruncating(length));
}

/// <summary>Range add, range minimum: adds an amount to every element in a range, and aggregates minimums.</summary>
/// <typeparam name="T">A numeric type.</typeparam>
/// <remarks>
/// The update is the amount to add. Aggregation is that of <see cref="MinMonoid{T}"/>. Integer arithmetic is
/// unchecked; if an addition overflows, the order of the elements changes and later minimums are not meaningful.
/// </remarks>
public readonly struct RangeAddMin<T> : IMonoidAction<T, T>
    where T : INumber<T>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MaxValue</c>, or positive infinity for floating-point types.</summary>
    public static T Identity => MinMonoid<T>.Identity;

    /// <summary>Gets zero, the amount that changes nothing.</summary>
    public static T IdentityAction => T.Zero;

    /// <summary>Returns the smaller of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The minimum.</returns>
    public static T Combine(T left, T right) => MinMonoid<T>.Combine(left, right);

    /// <summary>Returns <c>newer + older</c>: two additions in a row add both amounts.</summary>
    /// <param name="newer">The amount added second.</param>
    /// <param name="older">The amount added first.</param>
    /// <returns>The total amount.</returns>
    public static T Compose(T newer, T older) => newer + older;

    /// <summary>Returns <c>value + action</c>: adding the same amount to every element adds it to the minimum.</summary>
    /// <param name="action">The amount added to each element.</param>
    /// <param name="value">The minimum of the block.</param>
    /// <param name="length">The number of elements in the block; not needed.</param>
    /// <returns>The minimum of the block after the addition.</returns>
    public static T Apply(T action, T value, int length) => value + action;
}

/// <summary>Range add, range maximum: adds an amount to every element in a range, and aggregates maximums.</summary>
/// <typeparam name="T">A numeric type.</typeparam>
/// <remarks>
/// The update is the amount to add. Aggregation is that of <see cref="MaxMonoid{T}"/>. Integer arithmetic is
/// unchecked; if an addition overflows, the order of the elements changes and later maximums are not meaningful.
/// </remarks>
public readonly struct RangeAddMax<T> : IMonoidAction<T, T>
    where T : INumber<T>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MinValue</c>, or negative infinity for floating-point types.</summary>
    public static T Identity => MaxMonoid<T>.Identity;

    /// <summary>Gets zero, the amount that changes nothing.</summary>
    public static T IdentityAction => T.Zero;

    /// <summary>Returns the larger of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The maximum.</returns>
    public static T Combine(T left, T right) => MaxMonoid<T>.Combine(left, right);

    /// <summary>Returns <c>newer + older</c>: two additions in a row add both amounts.</summary>
    /// <param name="newer">The amount added second.</param>
    /// <param name="older">The amount added first.</param>
    /// <returns>The total amount.</returns>
    public static T Compose(T newer, T older) => newer + older;

    /// <summary>Returns <c>value + action</c>: adding the same amount to every element adds it to the maximum.</summary>
    /// <param name="action">The amount added to each element.</param>
    /// <param name="value">The maximum of the block.</param>
    /// <param name="length">The number of elements in the block; not needed.</param>
    /// <returns>The maximum of the block after the addition.</returns>
    public static T Apply(T action, T value, int length) => value + action;
}

/// <summary>Range assign, range sum: sets every element in a range to one value, and aggregates sums.</summary>
/// <typeparam name="T">A numeric value type.</typeparam>
/// <remarks>
/// The update is the value to assign, or <see langword="null"/> for no change. Integer arithmetic is
/// unchecked, so overflow wraps around and does not throw.
/// </remarks>
/// <example>
/// <code>
/// var tree = new LazySegmentTree&lt;int, int?, RangeAssignSum&lt;int&gt;&gt;([1, 2, 3, 4]);
/// tree.Apply(1..3, 7);                // [1, 7, 7, 4]
/// int sum = tree.Aggregate();         // 19
/// </code>
/// </example>
public readonly struct RangeAssignSum<T> : IMonoidAction<T, T?>
    where T : struct, INumberBase<T>
{
    /// <summary>Gets zero, the sum of no elements.</summary>
    public static T Identity => T.Zero;

    /// <summary>Gets <see langword="null"/>, meaning no change.</summary>
    public static T? IdentityAction => null;

    /// <summary>Returns <c>left + right</c>, unchecked.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The sum.</returns>
    public static T Combine(T left, T right) => left + right;

    /// <summary>Returns <paramref name="newer"/> if it assigns a value; otherwise <paramref name="older"/>.</summary>
    /// <param name="newer">The assignment made second.</param>
    /// <param name="older">The assignment made first.</param>
    /// <returns>The assignment that wins.</returns>
    public static T? Compose(T? newer, T? older) => newer.HasValue ? newer : older;

    /// <summary>Returns <c>action × length</c>, or <paramref name="value"/> if <paramref name="action"/> is <see langword="null"/>.</summary>
    /// <param name="action">The value assigned to each element, or <see langword="null"/>.</param>
    /// <param name="value">The sum of the block.</param>
    /// <param name="length">The number of elements in the block.</param>
    /// <returns>The sum of the block after the assignment.</returns>
    public static T Apply(T? action, T value, int length) =>
        action.HasValue ? action.GetValueOrDefault() * T.CreateTruncating(length) : value;
}

/// <summary>Range assign, range minimum: sets every element in a range to one value, and aggregates minimums.</summary>
/// <typeparam name="T">An ordered value type with a maximum value, such as a primitive numeric type or <see cref="decimal"/>.</typeparam>
/// <remarks>The update is the value to assign, or <see langword="null"/> for no change. Aggregation is that of <see cref="MinMonoid{T}"/>.</remarks>
public readonly struct RangeAssignMin<T> : IMonoidAction<T, T?>
    where T : struct, IComparisonOperators<T, T, bool>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MaxValue</c>, or positive infinity for floating-point types.</summary>
    public static T Identity => MinMonoid<T>.Identity;

    /// <summary>Gets <see langword="null"/>, meaning no change.</summary>
    public static T? IdentityAction => null;

    /// <summary>Returns the smaller of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The minimum.</returns>
    public static T Combine(T left, T right) => MinMonoid<T>.Combine(left, right);

    /// <summary>Returns <paramref name="newer"/> if it assigns a value; otherwise <paramref name="older"/>.</summary>
    /// <param name="newer">The assignment made second.</param>
    /// <param name="older">The assignment made first.</param>
    /// <returns>The assignment that wins.</returns>
    public static T? Compose(T? newer, T? older) => newer.HasValue ? newer : older;

    /// <summary>Returns the assigned value, or <paramref name="value"/> if <paramref name="action"/> is <see langword="null"/>.</summary>
    /// <param name="action">The value assigned to each element, or <see langword="null"/>.</param>
    /// <param name="value">The minimum of the block.</param>
    /// <param name="length">The number of elements in the block; not needed.</param>
    /// <returns>The minimum of the block after the assignment.</returns>
    public static T Apply(T? action, T value, int length) => action.HasValue ? action.GetValueOrDefault() : value;
}

/// <summary>Range assign, range maximum: sets every element in a range to one value, and aggregates maximums.</summary>
/// <typeparam name="T">An ordered value type with a minimum value, such as a primitive numeric type or <see cref="decimal"/>.</typeparam>
/// <remarks>The update is the value to assign, or <see langword="null"/> for no change. Aggregation is that of <see cref="MaxMonoid{T}"/>.</remarks>
public readonly struct RangeAssignMax<T> : IMonoidAction<T, T?>
    where T : struct, IComparisonOperators<T, T, bool>, IMinMaxValue<T>
{
    /// <summary>Gets <c>T.MinValue</c>, or negative infinity for floating-point types.</summary>
    public static T Identity => MaxMonoid<T>.Identity;

    /// <summary>Gets <see langword="null"/>, meaning no change.</summary>
    public static T? IdentityAction => null;

    /// <summary>Returns the larger of two values, or NaN if either is NaN.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The maximum.</returns>
    public static T Combine(T left, T right) => MaxMonoid<T>.Combine(left, right);

    /// <summary>Returns <paramref name="newer"/> if it assigns a value; otherwise <paramref name="older"/>.</summary>
    /// <param name="newer">The assignment made second.</param>
    /// <param name="older">The assignment made first.</param>
    /// <returns>The assignment that wins.</returns>
    public static T? Compose(T? newer, T? older) => newer.HasValue ? newer : older;

    /// <summary>Returns the assigned value, or <paramref name="value"/> if <paramref name="action"/> is <see langword="null"/>.</summary>
    /// <param name="action">The value assigned to each element, or <see langword="null"/>.</param>
    /// <param name="value">The maximum of the block.</param>
    /// <param name="length">The number of elements in the block; not needed.</param>
    /// <returns>The maximum of the block after the assignment.</returns>
    public static T Apply(T? action, T value, int length) => action.HasValue ? action.GetValueOrDefault() : value;
}
