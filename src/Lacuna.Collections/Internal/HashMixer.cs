using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Spreads a hash code over a power-of-two table: multiply by 2⁶⁴/φ (Fibonacci hashing) and take the top bits.
/// </summary>
/// <remarks>
/// <c>int.GetHashCode()</c> is the identity, so sequential keys would land in consecutive slots and linear probing
/// would cluster them. The multiplication moves every input bit into the top bits, where consecutive inputs end up
/// far apart. The table index is the top <c>log2(length)</c> bits, so a table that doubles uses one more bit of the
/// same product and needs no new hash.
/// </remarks>
internal static class HashMixer
{
    /// <summary>2⁶⁴ divided by the golden ratio, rounded to odd.</summary>
    private const ulong GoldenRatio = 0x9E3779B97F4A7C15;

    /// <summary>The shift that keeps the top <c>log2(length)</c> bits of the product.</summary>
    /// <param name="length">The table's length: a power of two, at least 2.</param>
    public static int ShiftFor(int length) => 64 - System.Numerics.BitOperations.Log2((uint)length);

    /// <summary>The home slot of a hash code in a table whose <see cref="ShiftFor"/> is <paramref name="shift"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Index(int hash, int shift) => (int)(((ulong)(uint)hash * GoldenRatio) >> shift);
}
