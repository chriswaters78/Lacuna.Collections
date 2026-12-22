namespace Lacuna.Collections.Internal;

/// <summary>
/// What a <see cref="SkipListEngine{TKey, TValue, TAug}"/> keeps on its links besides widths. The members are
/// static and the engine constrains the policy to a <see langword="struct"/>, so the JIT compiles a separate copy
/// of the engine for each policy and drops the code for anything a policy turns off.
/// </summary>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <remarks>
/// When <see cref="IsEnabled"/> is <see langword="true"/>, the values form a monoid under <see cref="Combine"/>.
/// The engine then keeps, on every upper-level link, the combination of the values that link spans, a back link
/// on every upper level, and the combination of all values. When it is <see langword="false"/>,
/// <see cref="Identity"/> and <see cref="Combine"/> are never called.
/// </remarks>
internal interface ISkipListAugmentation<TValue>
{
    /// <summary>
    /// Gets whether the engine keeps summaries of values on its links. A constant in every implementation, so
    /// that a branch on it costs nothing.
    /// </summary>
    static abstract bool IsEnabled { get; }

    /// <summary>Gets the identity of <see cref="Combine"/>: the summary of no values.</summary>
    static abstract TValue Identity { get; }

    /// <summary>Combines two summaries. Must be associative; <paramref name="left"/> covers the values that come first.</summary>
    /// <param name="left">The summary of the earlier values.</param>
    /// <param name="right">The summary of the later values.</param>
    static abstract TValue Combine(TValue left, TValue right);
}

/// <summary>No augmentation: the engine keeps widths only. Used by <see cref="IndexableSortedDictionary{TKey, TValue}"/>.</summary>
/// <typeparam name="TValue">The type of the values.</typeparam>
internal readonly struct NoAugmentation<TValue> : ISkipListAugmentation<TValue>
{
    /// <summary>Gets <see langword="false"/>.</summary>
    public static bool IsEnabled => false;

    /// <summary>Never called.</summary>
    public static TValue Identity => default!;

    /// <summary>Never called.</summary>
    public static TValue Combine(TValue left, TValue right) => left;
}

/// <summary>Keeps summaries of the values on every link, combined with the monoid <typeparamref name="TOp"/>.</summary>
/// <typeparam name="TValue">The type of the values, which are the monoid's elements.</typeparam>
/// <typeparam name="TOp">The monoid.</typeparam>
internal readonly struct MonoidAugmentation<TValue, TOp> : ISkipListAugmentation<TValue>
    where TOp : struct, IMonoid<TValue>
{
    /// <summary>Gets <see langword="true"/>.</summary>
    public static bool IsEnabled => true;

    /// <inheritdoc cref="IMonoid{T}.Identity"/>
    public static TValue Identity => TOp.Identity;

    /// <inheritdoc cref="IMonoid{T}.Combine"/>
    public static TValue Combine(TValue left, TValue right) => TOp.Combine(left, right);
}
