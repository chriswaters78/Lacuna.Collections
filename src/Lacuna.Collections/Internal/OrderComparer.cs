using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// The comparer an ordered collection sorts with, plus whether it is <see cref="Comparer{T}.Default"/>.
/// <see cref="Compare"/> calls <see cref="Comparer{T}.Default"/> directly for value types, which lets the
/// JIT devirtualize and inline the comparison.
/// </summary>
/// <remarks>Keep it in a <see langword="readonly"/> field; the struct is read-only, so calls make no defensive copy.</remarks>
internal readonly struct OrderComparer<T>
{
    private readonly bool _isDefault;

    /// <summary>Wraps <paramref name="comparer"/>, or <see cref="Comparer{T}.Default"/> if it is <see langword="null"/>.</summary>
    internal OrderComparer(IComparer<T>? comparer)
    {
        Comparer = comparer ?? Comparer<T>.Default;
        _isDefault = ReferenceEquals(Comparer, Comparer<T>.Default);
    }

    /// <summary>The comparer, never <see langword="null"/>. This is what a collection's public <c>Comparer</c> property returns.</summary>
    internal IComparer<T> Comparer { get; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Compare(T x, T y)
    {
        if (typeof(T).IsValueType && _isDefault)
        {
            return Comparer<T>.Default.Compare(x, y);
        }

        return Comparer.Compare(x, y);
    }
}
