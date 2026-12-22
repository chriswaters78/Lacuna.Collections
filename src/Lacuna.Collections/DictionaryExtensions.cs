using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Get-or-add, add-or-update and update-if-present for <see cref="Dictionary{TKey, TValue}"/> and its
/// <see cref="Dictionary{TKey, TValue}.AlternateLookup{TAlternateKey}"/>. No method searches the table more often
/// than the equivalent hand-written <c>TryGetValue</c> code, and several search it once where that code searches
/// twice: <c>AddOrUpdate</c> on a key that is present, <c>GetOrAdd</c> with a value on a key that is missing, and
/// <c>TryUpdate</c>.
/// </summary>
/// <remarks>
/// <para>
/// The names, parameter names and overloads follow
/// <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>. These methods are not thread
/// safe, like <see cref="Dictionary{TKey, TValue}"/> itself.
/// </para>
/// <para>
/// Lookups per call: <c>GetOrAdd</c> with a value, <c>AddOrUpdate</c> with an add value, and <c>TryUpdate</c> make
/// one. <c>GetOrAdd</c> and <c>AddOrUpdate</c> with an add factory make one when the key is present and two when it
/// is missing, because the factory runs before the entry is inserted. That keeps a factory free to use the
/// dictionary (for example, a recursive memoized function).
/// </para>
/// <para>
/// An update delegate runs while the method holds a reference to the entry, so it must not add or remove entries
/// or change the dictionary's capacity. A change to <see cref="Dictionary{TKey, TValue}.Count"/> or to the capacity
/// is detected and throws <see cref="InvalidOperationException"/> without storing the new value. Removing the key
/// and adding a different key within the same delegate call is not detected, and the new value could then replace
/// the other key's value.
/// </para>
/// </remarks>
public static class DictionaryExtensions
{
    /// <summary>
    /// Returns the value for a key, adding <paramref name="value"/> first if the key is missing. One lookup.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to find or add.</param>
    /// <param name="value">The value to add if <paramref name="key"/> is missing.</param>
    /// <returns>The existing value for <paramref name="key"/>, or <paramref name="value"/> if it was added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    public static TValue GetOrAdd<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return AddIfMissing(dictionary, key, value);
    }

    /// <summary>
    /// Returns the value for a key, adding the result of <paramref name="valueFactory"/> first if the key is missing.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to find or add.</param>
    /// <param name="valueFactory">Creates the value for <paramref name="key"/>. Called only when the key is missing.</param>
    /// <returns>The existing value for <paramref name="key"/>, or the value that was added.</returns>
    /// <remarks>
    /// One lookup when the key is present, two when it is missing. The factory may use and change the dictionary.
    /// If it adds <paramref name="key"/> itself, that value is kept and returned, and the factory's result is
    /// discarded. If the factory throws, nothing is added.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/>, <paramref name="key"/> or <paramref name="valueFactory"/> is <see langword="null"/>.</exception>
    public static TValue GetOrAdd<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, Func<TKey, TValue> valueFactory)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(valueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(dictionary, key);
        return Unsafe.IsNullRef(ref slot) ? AddIfMissing(dictionary, key, valueFactory(key)) : slot;
    }

    /// <summary>
    /// Returns the value for a key, adding the result of <paramref name="valueFactory"/> first if the key is missing.
    /// The extra argument lets the factory be a static lambda that captures nothing.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TArg">The type of <paramref name="factoryArgument"/>.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to find or add.</param>
    /// <param name="valueFactory">Creates the value for <paramref name="key"/>. Called only when the key is missing.</param>
    /// <param name="factoryArgument">Passed to <paramref name="valueFactory"/>.</param>
    /// <returns>The existing value for <paramref name="key"/>, or the value that was added.</returns>
    /// <remarks>
    /// One lookup when the key is present, two when it is missing. The factory may use and change the dictionary.
    /// If it adds <paramref name="key"/> itself, that value is kept and returned, and the factory's result is
    /// discarded. If the factory throws, nothing is added.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/>, <paramref name="key"/> or <paramref name="valueFactory"/> is <see langword="null"/>.</exception>
    public static TValue GetOrAdd<TKey, TValue, TArg>(
        this Dictionary<TKey, TValue> dictionary, TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
        where TKey : notnull
        where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(valueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(dictionary, key);
        return Unsafe.IsNullRef(ref slot) ? AddIfMissing(dictionary, key, valueFactory(key, factoryArgument)) : slot;
    }

    /// <summary>
    /// Adds <paramref name="addValue"/> for a missing key, or replaces an existing value with the result of
    /// <paramref name="updateValueFactory"/>. One lookup.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to add or update.</param>
    /// <param name="addValue">The value to add if <paramref name="key"/> is missing.</param>
    /// <param name="updateValueFactory">
    /// Given the key and its current value, returns the new value. Must not add or remove entries; see
    /// <see cref="DictionaryExtensions"/>.
    /// </param>
    /// <returns>The value now stored for <paramref name="key"/>.</returns>
    /// <remarks>If <paramref name="updateValueFactory"/> throws, the entry keeps its old value.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/>, <paramref name="key"/> or <paramref name="updateValueFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="updateValueFactory"/> changed the dictionary's count or capacity.</exception>
    public static TValue AddOrUpdate<TKey, TValue>(
        this Dictionary<TKey, TValue> dictionary, TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(updateValueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out bool exists)!;
        if (!exists)
        {
            return slot = addValue;
        }

        int count = dictionary.Count;
        int capacity = dictionary.EnsureCapacity(0);
        TValue updated = updateValueFactory(key, slot);
        ThrowIfModified(dictionary, count, capacity);
        return slot = updated;
    }

    /// <summary>
    /// Adds the result of <paramref name="addValueFactory"/> for a missing key, or replaces an existing value with
    /// the result of <paramref name="updateValueFactory"/>.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to add or update.</param>
    /// <param name="addValueFactory">Creates the value for a missing <paramref name="key"/>.</param>
    /// <param name="updateValueFactory">
    /// Given the key and its current value, returns the new value. Must not add or remove entries; see
    /// <see cref="DictionaryExtensions"/>.
    /// </param>
    /// <returns>The value now stored for <paramref name="key"/>.</returns>
    /// <remarks>
    /// One lookup when the key is present, two when it is missing. <paramref name="addValueFactory"/> runs before
    /// the entry is inserted, so it may use and change the dictionary; if it adds <paramref name="key"/> itself,
    /// its result replaces that value. If either delegate throws, the dictionary keeps what it held.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/>, <paramref name="key"/>, <paramref name="addValueFactory"/> or <paramref name="updateValueFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="updateValueFactory"/> changed the dictionary's count or capacity.</exception>
    public static TValue AddOrUpdate<TKey, TValue>(
        this Dictionary<TKey, TValue> dictionary,
        TKey key,
        Func<TKey, TValue> addValueFactory,
        Func<TKey, TValue, TValue> updateValueFactory)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(addValueFactory);
        ArgumentNullException.ThrowIfNull(updateValueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(dictionary, key);
        if (Unsafe.IsNullRef(ref slot))
        {
            TValue added = addValueFactory(key);
            CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out _) = added;
            return added;
        }

        int count = dictionary.Count;
        int capacity = dictionary.EnsureCapacity(0);
        TValue updated = updateValueFactory(key, slot);
        ThrowIfModified(dictionary, count, capacity);
        return slot = updated;
    }

    /// <summary>
    /// Adds the result of <paramref name="addValueFactory"/> for a missing key, or replaces an existing value with
    /// the result of <paramref name="updateValueFactory"/>. The extra argument lets both delegates be static lambdas
    /// that capture nothing.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TArg">The type of <paramref name="factoryArgument"/>.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to add or update.</param>
    /// <param name="addValueFactory">Creates the value for a missing <paramref name="key"/>.</param>
    /// <param name="updateValueFactory">
    /// Given the key, its current value and <paramref name="factoryArgument"/>, returns the new value. Must not add
    /// or remove entries; see <see cref="DictionaryExtensions"/>.
    /// </param>
    /// <param name="factoryArgument">Passed to whichever delegate is called.</param>
    /// <returns>The value now stored for <paramref name="key"/>.</returns>
    /// <remarks>
    /// One lookup when the key is present, two when it is missing. <paramref name="addValueFactory"/> runs before
    /// the entry is inserted, so it may use and change the dictionary; if it adds <paramref name="key"/> itself,
    /// its result replaces that value. If either delegate throws, the dictionary keeps what it held.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/>, <paramref name="key"/>, <paramref name="addValueFactory"/> or <paramref name="updateValueFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="updateValueFactory"/> changed the dictionary's count or capacity.</exception>
    public static TValue AddOrUpdate<TKey, TValue, TArg>(
        this Dictionary<TKey, TValue> dictionary,
        TKey key,
        Func<TKey, TArg, TValue> addValueFactory,
        Func<TKey, TValue, TArg, TValue> updateValueFactory,
        TArg factoryArgument)
        where TKey : notnull
        where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(addValueFactory);
        ArgumentNullException.ThrowIfNull(updateValueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(dictionary, key);
        if (Unsafe.IsNullRef(ref slot))
        {
            TValue added = addValueFactory(key, factoryArgument);
            CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out _) = added;
            return added;
        }

        int count = dictionary.Count;
        int capacity = dictionary.EnsureCapacity(0);
        TValue updated = updateValueFactory(key, slot, factoryArgument);
        ThrowIfModified(dictionary, count, capacity);
        return slot = updated;
    }

    /// <summary>Replaces the value for a key only if the key is present. One lookup.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="key">The key to update.</param>
    /// <param name="newValue">The new value.</param>
    /// <returns><see langword="true"/> if the key was present and its value replaced; <see langword="false"/> if it was missing.</returns>
    /// <remarks>
    /// Unlike <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}.TryUpdate"/>, there is no
    /// comparison value: the update happens whenever the key is present.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dictionary"/> or <paramref name="key"/> is <see langword="null"/>.</exception>
    public static bool TryUpdate<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue newValue)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(dictionary, key);
        if (Unsafe.IsNullRef(ref slot))
        {
            return false;
        }

        slot = newValue;
        return true;
    }

    /// <summary>
    /// Returns the value for an alternate key (for example a <see cref="ReadOnlySpan{T}"/> of <see cref="char"/> for
    /// a <see cref="string"/> key), adding <paramref name="value"/> first if the key is missing. One lookup, and the
    /// key is converted to <typeparamref name="TKey"/> only when it is added.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <param name="lookup">The alternate lookup, from <see cref="Dictionary{TKey, TValue}.GetAlternateLookup{TAlternateKey}"/>.</param>
    /// <param name="key">The key to find or add.</param>
    /// <param name="value">The value to add if <paramref name="key"/> is missing.</param>
    /// <returns>The existing value for <paramref name="key"/>, or <paramref name="value"/> if it was added.</returns>
    public static TValue GetOrAdd<TKey, TValue, TAlternateKey>(
        this Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> lookup, TAlternateKey key, TValue value)
        where TKey : notnull
        where TAlternateKey : notnull, allows ref struct
    {
        ref TValue slot = ref CollectionsMarshal.GetValueRefOrAddDefault(lookup, key, out bool exists)!;
        if (!exists)
        {
            slot = value;
        }

        return slot;
    }

    /// <summary>
    /// Returns the value for an alternate key, adding the result of <paramref name="valueFactory"/> first if the key
    /// is missing. The key is converted to <typeparamref name="TKey"/> only when it is added.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <param name="lookup">The alternate lookup, from <see cref="Dictionary{TKey, TValue}.GetAlternateLookup{TAlternateKey}"/>.</param>
    /// <param name="key">The key to find or add.</param>
    /// <param name="valueFactory">Creates the value for <paramref name="key"/>. Called only when the key is missing.</param>
    /// <returns>The existing value for <paramref name="key"/>, or the value that was added.</returns>
    /// <remarks>
    /// One lookup when the key is present, two when it is missing. The factory may use and change the dictionary.
    /// If it adds the key itself, that value is kept and returned, and the factory's result is discarded. If the
    /// factory throws, nothing is added.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="valueFactory"/> is <see langword="null"/>.</exception>
    public static TValue GetOrAdd<TKey, TValue, TAlternateKey>(
        this Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> lookup, TAlternateKey key, Func<TAlternateKey, TValue> valueFactory)
        where TKey : notnull
        where TAlternateKey : notnull, allows ref struct
    {
        ArgumentNullException.ThrowIfNull(valueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(lookup, key);
        if (!Unsafe.IsNullRef(ref slot))
        {
            return slot;
        }

        TValue value = valueFactory(key);
        ref TValue added = ref CollectionsMarshal.GetValueRefOrAddDefault(lookup, key, out bool exists)!;
        if (!exists)
        {
            added = value;
        }

        return added;
    }

    /// <summary>
    /// Adds <paramref name="addValue"/> for a missing alternate key, or replaces an existing value with the result
    /// of <paramref name="updateValueFactory"/>. One lookup, and the key is converted to <typeparamref name="TKey"/>
    /// only when it is added.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <param name="lookup">The alternate lookup, from <see cref="Dictionary{TKey, TValue}.GetAlternateLookup{TAlternateKey}"/>.</param>
    /// <param name="key">The key to add or update.</param>
    /// <param name="addValue">The value to add if <paramref name="key"/> is missing.</param>
    /// <param name="updateValueFactory">
    /// Given the key and its current value, returns the new value. Must not add or remove entries; see
    /// <see cref="DictionaryExtensions"/>.
    /// </param>
    /// <returns>The value now stored for <paramref name="key"/>.</returns>
    /// <remarks>If <paramref name="updateValueFactory"/> throws, the entry keeps its old value.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="updateValueFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="updateValueFactory"/> changed the dictionary's count or capacity.</exception>
    public static TValue AddOrUpdate<TKey, TValue, TAlternateKey>(
        this Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> lookup,
        TAlternateKey key,
        TValue addValue,
        Func<TAlternateKey, TValue, TValue> updateValueFactory)
        where TKey : notnull
        where TAlternateKey : notnull, allows ref struct
    {
        ArgumentNullException.ThrowIfNull(updateValueFactory);

        ref TValue slot = ref CollectionsMarshal.GetValueRefOrAddDefault(lookup, key, out bool exists)!;
        if (!exists)
        {
            return slot = addValue;
        }

        Dictionary<TKey, TValue> dictionary = lookup.Dictionary;
        int count = dictionary.Count;
        int capacity = dictionary.EnsureCapacity(0);
        TValue updated = updateValueFactory(key, slot);
        ThrowIfModified(dictionary, count, capacity);
        return slot = updated;
    }

    /// <summary>Replaces the value for an alternate key only if the key is present. One lookup.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <param name="lookup">The alternate lookup, from <see cref="Dictionary{TKey, TValue}.GetAlternateLookup{TAlternateKey}"/>.</param>
    /// <param name="key">The key to update.</param>
    /// <param name="newValue">The new value.</param>
    /// <returns><see langword="true"/> if the key was present and its value replaced; <see langword="false"/> if it was missing.</returns>
    public static bool TryUpdate<TKey, TValue, TAlternateKey>(
        this Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> lookup, TAlternateKey key, TValue newValue)
        where TKey : notnull
        where TAlternateKey : notnull, allows ref struct
    {
        ref TValue slot = ref CollectionsMarshal.GetValueRefOrNullRef(lookup, key);
        if (Unsafe.IsNullRef(ref slot))
        {
            return false;
        }

        slot = newValue;
        return true;
    }

    private static TValue AddIfMissing<TKey, TValue>(Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
        where TKey : notnull
    {
        ref TValue slot = ref CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out bool exists)!;
        if (!exists)
        {
            slot = value;
        }

        return slot;
    }

    private static void ThrowIfModified<TKey, TValue>(Dictionary<TKey, TValue> dictionary, int count, int capacity)
        where TKey : notnull
    {
        if (dictionary.Count != count || dictionary.EnsureCapacity(0) != capacity)
        {
            ThrowModified();
        }
    }

    [DoesNotReturn]
    private static void ThrowModified() => throw new InvalidOperationException(SR.DictionaryModifiedByUpdate);
}
