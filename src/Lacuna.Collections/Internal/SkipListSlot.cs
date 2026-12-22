namespace Lacuna.Collections.Internal;

/// <summary>
/// One level of a node in the skip list behind <see cref="SkipListEngine{TKey, TValue, TAug}"/>. See the layout
/// notes at the top of that type.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
internal struct SkipListSlot<TKey, TValue>
{
    /// <summary>The next node on this level, or <see langword="null"/> at the end.</summary>
    internal SkipListSlot<TKey, TValue>[]? Next;

    /// <summary>
    /// Level 0: the previous node (the head for the first node). Upper levels, only when the engine keeps
    /// summaries: the node whose link on this level points here.
    /// </summary>
    internal SkipListSlot<TKey, TValue>[]? Prev;

    /// <summary>Level 0: the entry's key. Upper levels: a copy of <see cref="Next"/>'s key.</summary>
    internal TKey Key;

    /// <summary>
    /// Level 0: the entry's value. Upper levels, only when the engine keeps summaries: the combination of the
    /// values from this node (inclusive) to <see cref="Next"/> (exclusive).
    /// </summary>
    internal TValue Value;

    /// <summary>Index of <see cref="Next"/> minus index of this node; a link to the end measures to index <c>Count</c>.</summary>
    internal int Width;
}
