namespace Lacuna.Collections;

/// <summary>
/// Defines a monoid on <typeparamref name="T"/> together with updates (<em>actions</em>) of type
/// <typeparamref name="TAction"/> that can be applied to a whole range at once, for
/// <see cref="LazySegmentTree{T, TAction, TPolicy}"/>.
/// </summary>
/// <typeparam name="T">The type of values, which the inherited <see cref="IMonoid{T}"/> members aggregate.</typeparam>
/// <typeparam name="TAction">The type of an update, such as an amount to add or a value to assign.</typeparam>
/// <remarks>
/// <para>
/// A lazy segment tree applies an update to the aggregate of a block without touching the elements under
/// it, and keeps the update as a pending <em>tag</em> to pass down later. That works when the policy can
/// answer three questions:
/// </para>
/// <list type="bullet">
///   <item><description>
///     <see cref="Apply"/>: given the aggregate of <c>length</c> elements, what is their aggregate after the
///     update? For adding <c>a</c> to every element, a sum grows by <c>a × length</c> and a minimum by <c>a</c>.
///   </description></item>
///   <item><description><see cref="Compose"/>: which single update has the effect of one update followed by another?</description></item>
///   <item><description><see cref="IdentityAction"/>: which update changes nothing?</description></item>
/// </list>
/// <para>The value side and the update side are one type because the answer to <see cref="Apply"/> depends on both.</para>
/// <para>An implementation must obey these laws, as well as those of <see cref="IMonoid{T}"/>:</para>
/// <list type="bullet">
///   <item><description><c>Apply(IdentityAction, x, n)</c> equals <c>x</c>.</description></item>
///   <item><description><c>Compose(f, IdentityAction)</c> and <c>Compose(IdentityAction, f)</c> both equal <c>f</c>.</description></item>
///   <item><description><c>Compose</c> is associative.</description></item>
///   <item><description><c>Apply(Compose(f, g), x, n)</c> equals <c>Apply(f, Apply(g, x, n), n)</c>: <c>g</c> happens first.</description></item>
///   <item><description>
///     <c>Apply(f, Combine(x, y), m + n)</c> equals <c>Combine(Apply(f, x, m), Apply(f, y, n))</c>, where
///     <c>x</c> aggregates <c>m</c> elements and <c>y</c> aggregates <c>n</c>: updating a block equals
///     updating its halves.
///   </description></item>
/// </list>
/// <para>
/// The tree applies an update other than <see cref="IdentityAction"/> only to aggregates of real elements,
/// never to the identity that pads it past the last element, so <see cref="Apply"/> need not handle that case.
/// </para>
/// <para>
/// Ready-made implementations: <see cref="RangeAddSum{T}"/>, <see cref="RangeAddMin{T}"/>,
/// <see cref="RangeAddMax{T}"/>, <see cref="RangeAssignSum{T}"/>, <see cref="RangeAssignMin{T}"/> and
/// <see cref="RangeAssignMax{T}"/>.
/// </para>
/// </remarks>
public interface IMonoidAction<T, TAction> : IMonoid<T>
{
    /// <summary>Gets the update that changes nothing.</summary>
    static abstract TAction IdentityAction { get; }

    /// <summary>Returns the single update that has the effect of <paramref name="older"/> followed by <paramref name="newer"/>.</summary>
    /// <param name="newer">The update applied second.</param>
    /// <param name="older">The update applied first.</param>
    /// <returns>The combined update.</returns>
    static abstract TAction Compose(TAction newer, TAction older);

    /// <summary>Returns the aggregate of a block of elements after an update is applied to every one of them.</summary>
    /// <param name="action">The update.</param>
    /// <param name="value">The aggregate of the block before the update.</param>
    /// <param name="length">The number of elements in the block; at least 1.</param>
    /// <returns>The aggregate of the block after the update.</returns>
    static abstract T Apply(TAction action, T value, int length);
}
