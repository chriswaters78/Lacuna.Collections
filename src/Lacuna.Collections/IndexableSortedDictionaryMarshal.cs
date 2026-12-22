using System.Runtime.CompilerServices;

namespace Lacuna.Collections;

/// <summary>
/// By-reference access to the values of an <see cref="IndexableSortedDictionary{TKey, TValue}"/>, in the style of
/// <see cref="System.Runtime.InteropServices.CollectionsMarshal"/>.
/// </summary>
/// <remarks>
/// <para>
/// A reference lets a caller read, update or add-and-initialize a value with a single search, and avoids copying
/// large struct values. Entries never move, so a reference stays valid while its entry is in the dictionary, even
/// as other entries are added or removed (unlike <see cref="Dictionary{TKey, TValue}"/>, whose storage can be
/// reallocated).
/// </para>
/// <para>
/// Once the entry is removed, or the dictionary cleared, the reference points at a detached node: reads return the
/// last value and writes are silently lost. Do not hold a reference across a call that might remove its entry.
/// Writing through a reference does not invalidate enumerators.
/// </para>
/// </remarks>
public static class IndexableSortedDictionaryMarshal
{
    /// <summary>Gets a reference to the value of a key, or a null reference if the key is not present. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary to search.</param>
    /// <param name="key">The key to look up.</param>
    /// <returns>
    /// A reference to the value, or a null reference (test it with <see cref="Unsafe.IsNullRef{T}(ref readonly T)"/>)
    /// if <paramref name="key"/> is not present.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    public static ref TValue GetValueRefOrNullRef<TKey, TValue>(IndexableSortedDictionary<TKey, TValue> dictionary, TKey key)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return ref dictionary.GetValueRefOrNullRef(key);
    }

    /// <summary>
    /// Gets a reference to the value of a key, first adding an entry with the default value if the key is not
    /// present. One search either way. O(log n) expected.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary to search and, if needed, add to.</param>
    /// <param name="key">The key to look up or add.</param>
    /// <param name="exists"><see langword="true"/> if the key was already present; <see langword="false"/> if it was added.</param>
    /// <returns>A reference to the value of <paramref name="key"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    /// <example>
    /// Counting occurrences with one search per word:
    /// <code>
    /// ref int count = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(counts, word, out _);
    /// count++;
    /// </code>
    /// </example>
    public static ref TValue? GetValueRefOrAddDefault<TKey, TValue>(IndexableSortedDictionary<TKey, TValue> dictionary, TKey key, out bool exists)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return ref dictionary.GetValueRefOrAddDefault(key, out exists);
    }

    /// <summary>Gets a reference to the value of the entry at the specified index. O(log n) expected.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary to index into.</param>
    /// <param name="index">The zero-based index of the entry.</param>
    /// <returns>A reference to the value of the entry at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than the dictionary's <c>Count</c>.
    /// </exception>
    public static ref TValue GetValueRefAtIndex<TKey, TValue>(IndexableSortedDictionary<TKey, TValue> dictionary, int index)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return ref dictionary.GetValueRefAtIndex(index);
    }
}
