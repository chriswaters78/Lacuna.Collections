using System.Numerics;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Draws node heights for the skip lists behind <see cref="IndexableSkipList{T}"/>,
/// <see cref="IndexableSortedDictionary{TKey, TValue}"/> and <see cref="SortedMultiMap{TKey, TValue}"/>.
/// </summary>
/// <remarks>
/// A mutable struct: keep it in a non-readonly field and call <see cref="Next"/> on the field itself,
/// so the generator's state advances in place.
/// </remarks>
internal struct SkipListLevels
{
    /// <summary>The maximum number of levels. With p = 1/4 this comfortably covers int.MaxValue nodes.</summary>
    internal const int MaxLevel = 32;

    /// <summary>Node heights are drawn with P(height ≥ k + 1) = 2^-(k × LevelShift); 2 gives p = 1/4.</summary>
    private const int LevelShift = 2;

    private ulong _state;

    /// <summary>Returns a generator seeded from <see cref="Random.Shared"/>, so each instance has its own sequence.</summary>
    internal static SkipListLevels Create() => new() { _state = (ulong)Random.Shared.NextInt64() | 1UL };

    /// <summary>Draws a node height with P(height ≥ k + 1) = 2^-(k × <see cref="LevelShift"/>), capped at <see cref="MaxLevel"/>.</summary>
    internal int Next()
    {
        // xorshift64*: fast, good enough for balancing, and private to the instance.
        ulong x = _state;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        _state = x;
        ulong r = x * 0x2545F4914F6CDD1DUL;

        // Each run of LevelShift leading zero bits is one more level. LZCNT(r | 1) <= 63.
        int level = 1 + (BitOperations.LeadingZeroCount(r | 1) / LevelShift);
        return Math.Min(level, MaxLevel);
    }
}
