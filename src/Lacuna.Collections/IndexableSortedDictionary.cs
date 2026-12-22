using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of key/value pairs that is sorted by key and can also be navigated by
/// neighbouring key and accessed by position (index), all in O(log n) expected time.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <remarks>
/// <para>
/// <see cref="IndexableSortedDictionary{TKey, TValue}"/> is a drop-in alternative to
/// <see cref="SortedDictionary{TKey, TValue}"/> that adds what that type lacks: O(1) access to the
/// first and last entries; floor, ceiling, predecessor and successor queries; the index (rank) of a key
/// and the entry at an index; counting, enumerating and removing ranges of keys or indexes without
/// allocating a view; add-or-update and remove-and-return in a single search; and by-reference access
/// to values through <see cref="IndexableSortedDictionaryMarshal"/>.
/// </para>
/// <para>
/// It is a probabilistic skip list in which every forward link also records how many entries it
/// skips (its <em>width</em>), the same technique as <see cref="IndexableSkipList{T}"/>.
/// <see cref="SortedList{TKey, TValue}"/> offers access by index too, but needs O(n) to insert or remove.
/// </para>
/// <para>
/// Keys are unique and may not be <see langword="null"/>. Changing the value of an existing key (through
/// the indexer, <see cref="SetValueAtIndex"/> or a reference) is not a structural change and does not
/// invalidate enumerators, as with <see cref="Dictionary{TKey, TValue}"/>. Adding or removing an entry
/// does. Instance members are not thread safe.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(DictionaryDebugView<,>))]
public sealed partial class IndexableSortedDictionary<TKey, TValue> :
    IDictionary<TKey, TValue>,
    IReadOnlyDictionary<TKey, TValue>,
    IReadOnlyList<KeyValuePair<TKey, TValue>>
    where TKey : notnull
{
    // The skip list. A mutable struct: keep this field non-readonly, and never copy it (see SkipListEngine).
    private SkipListEngine<TKey, TValue, NoAugmentation<TValue>> _engine;
    private KeyCollection? _keys;
    private ValueCollection? _values;

    #region Constructors

    /// <summary>Initializes a new, empty instance that orders keys with the default comparer.</summary>
    public IndexableSortedDictionary()
        : this((IComparer<TKey>?)null)
    {
    }

    /// <summary>Initializes a new, empty instance that orders keys with the specified comparer.</summary>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    public IndexableSortedDictionary(IComparer<TKey>? comparer)
    {
        _engine = new SkipListEngine<TKey, TValue, NoAugmentation<TValue>>(comparer);
    }

    /// <summary>
    /// Initializes a new instance that contains the entries of the specified collection and orders keys
    /// with the default comparer.
    /// </summary>
    /// <param name="collection">The entries to copy, in any order. Accepts any <see cref="IDictionary{TKey, TValue}"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> contains two equal keys.</exception>
    /// <remarks>Runs in O(n) when <paramref name="collection"/> is already sorted by key, otherwise O(n log n).</remarks>
    public IndexableSortedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        : this(collection, null)
    {
    }

    /// <summary>
    /// Initializes a new instance that contains the entries of the specified collection and orders keys
    /// with the specified comparer.
    /// </summary>
    /// <param name="collection">The entries to copy, in any order. Accepts any <see cref="IDictionary{TKey, TValue}"/>.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> contains two keys that <paramref name="comparer"/> considers equal.</exception>
    /// <remarks>Runs in O(n) when <paramref name="collection"/> is already sorted by key, otherwise O(n log n).</remarks>
    public IndexableSortedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection, IComparer<TKey>? comparer)
        : this(comparer)
    {
        ArgumentNullException.ThrowIfNull(collection);
        AddRange(collection);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of entries in the dictionary.</summary>
    public int Count => _engine.Count;

    /// <summary>Gets the comparer that orders the keys.</summary>
    public IComparer<TKey> Comparer => _engine.Comparer;

    /// <summary>Gets a read-only, indexable view of the keys in sorted order.</summary>
    /// <remarks>The view is live: it reflects later changes to the dictionary.</remarks>
    public KeyCollection Keys => _keys ??= new KeyCollection(this);

    /// <summary>Gets a read-only, indexable view of the values, in the order of their keys.</summary>
    /// <remarks>The view is live: it reflects later changes to the dictionary.</remarks>
    public ValueCollection Values => _values ??= new ValueCollection(this);

    /// <summary>
    /// Gets the entry with the smallest key, or the default value of <see cref="KeyValuePair{TKey, TValue}"/>
    /// if the dictionary is empty. O(1).
    /// </summary>
    /// <remarks>Like <see cref="SortedSet{T}.Min"/>. Use <see cref="TryGetMin"/> to tell an empty dictionary apart.</remarks>
    public KeyValuePair<TKey, TValue> Min => _engine.Min;

    /// <summary>
    /// Gets the entry with the largest key, or the default value of <see cref="KeyValuePair{TKey, TValue}"/>
    /// if the dictionary is empty. O(1).
    /// </summary>
    /// <remarks>Like <see cref="SortedSet{T}.Max"/>. Use <see cref="TryGetMax"/> to tell an empty dictionary apart.</remarks>
    public KeyValuePair<TKey, TValue> Max => _engine.Max;

    /// <summary>Gets or sets the value associated with a key. O(log n) expected.</summary>
    /// <param name="key">The key of the value to get or set.</param>
    /// <returns>The value associated with <paramref name="key"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">The getter was called and <paramref name="key"/> is not present.</exception>
    /// <remarks>The setter adds the entry or replaces its value with a single search.</remarks>
    public TValue this[TKey key]
    {
        get => _engine.GetValue(key);
        set => _engine.SetValue(key, value);
    }

    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

    ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;

    ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;

    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;

    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

    KeyValuePair<TKey, TValue> IReadOnlyList<KeyValuePair<TKey, TValue>>.this[int index] => GetAt(index);

    #endregion

    #region Adding and updating

    /// <summary>Adds an entry. O(log n) expected.</summary>
    /// <param name="key">The key of the entry to add.</param>
    /// <param name="value">The value of the entry to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An entry with an equal key is already present.</exception>
    public void Add(TKey key, TValue value) => _engine.Add(key, value);

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

    /// <summary>Adds an entry if its key is not already present, with a single search. O(log n) expected.</summary>
    /// <param name="key">The key of the entry to add.</param>
    /// <param name="value">The value of the entry to add.</param>
    /// <returns><see langword="true"/> if the entry was added; <see langword="false"/> if the key was already present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryAdd(TKey key, TValue value) => _engine.TryAdd(key, value);

    /// <summary>Adds the entries of the specified collection.</summary>
    /// <param name="collection">The entries to add, in any order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A key in <paramref name="collection"/> is already present, or appears twice in <paramref name="collection"/>.
    /// The dictionary is left unchanged.
    /// </exception>
    /// <remarks>
    /// Large batches are sorted and merged into the dictionary in one O(n + m) pass (plus O(m log m) to sort
    /// the batch if it is not already in key order); small batches are added one at a time, O(m log n).
    /// </remarks>
    public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> collection) => _engine.AddRange(collection);

    /// <summary>Replaces the value of the entry at the specified index. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the entry.</param>
    /// <param name="value">The new value.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public void SetValueAtIndex(int index, TValue value) => _engine.SetValueAtIndex(index, value);

    #endregion

    #region Removing

    /// <summary>Removes the entry with the specified key. O(log n) expected.</summary>
    /// <param name="key">The key of the entry to remove.</param>
    /// <returns><see langword="true"/> if an entry was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool Remove(TKey key) => Remove(key, out _);

    /// <summary>Removes the entry with the specified key and returns its value, with a single search. O(log n) expected.</summary>
    /// <param name="key">The key of the entry to remove.</param>
    /// <param name="value">The value that was removed, or the default value if there was no such entry.</param>
    /// <returns><see langword="true"/> if an entry was removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool Remove(TKey key, [MaybeNullWhen(false)] out TValue value) => _engine.Remove(key, out value);

    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => _engine.RemoveEntry(item);

    /// <summary>Removes the entry at the specified index. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the entry to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public void RemoveAt(int index) => _engine.RemoveAt(index);

    /// <summary>Removes a range of entries by index. O(log n + count) expected.</summary>
    /// <param name="index">The zero-based index of the first entry to remove.</param>
    /// <param name="count">The number of entries to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    public void RemoveRange(int index, int count) => _engine.RemoveRange(index, count);

    /// <summary>Removes every entry whose key lies between two keys, inclusive. O(log n + k) expected, where k is the number removed.</summary>
    /// <param name="lowerKey">The lowest key to remove.</param>
    /// <param name="upperKey">The highest key to remove.</param>
    /// <returns>The number of entries removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    public int RemoveBetween(TKey lowerKey, TKey upperKey) => _engine.RemoveBetween(lowerKey, upperKey);

    /// <summary>Removes the entry with the smallest key, if any, and returns it. O(log n) expected.</summary>
    /// <param name="entry">The entry that was removed, or the default value if the dictionary is empty.</param>
    /// <returns><see langword="true"/> if an entry was removed; <see langword="false"/> if the dictionary is empty.</returns>
    public bool TryRemoveMin(out KeyValuePair<TKey, TValue> entry) => _engine.TryRemoveMin(out entry);

    /// <summary>Removes the entry with the largest key, if any, and returns it. O(log n) expected.</summary>
    /// <param name="entry">The entry that was removed, or the default value if the dictionary is empty.</param>
    /// <returns><see langword="true"/> if an entry was removed; <see langword="false"/> if the dictionary is empty.</returns>
    public bool TryRemoveMax(out KeyValuePair<TKey, TValue> entry) => _engine.TryRemoveMax(out entry);

    /// <summary>Removes all entries. O(1).</summary>
    public void Clear() => _engine.Clear();

    #endregion

    #region Lookup

    /// <summary>Gets the value associated with a key. O(log n) expected.</summary>
    /// <param name="key">The key to look up.</param>
    /// <param name="value">The value found, or the default value if the key is not present.</param>
    /// <returns><see langword="true"/> if the key is present; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => _engine.TryGetValue(key, out value);

    /// <summary>Determines whether the dictionary contains a key. O(log n) expected.</summary>
    /// <param name="key">The key to locate.</param>
    /// <returns><see langword="true"/> if the key is present; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool ContainsKey(TKey key) => _engine.ContainsKey(key);

    /// <summary>Determines whether the dictionary contains a value. O(n).</summary>
    /// <param name="value">The value to locate, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if an entry has an equal value; otherwise <see langword="false"/>.</returns>
    public bool ContainsValue(TValue value) => IndexOfValue(value) >= 0;

    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => _engine.ContainsEntry(item);

    /// <summary>Returns the index of a key. O(log n) expected.</summary>
    /// <param name="key">The key to locate.</param>
    /// <returns>The zero-based index of the entry with <paramref name="key"/>, or -1 if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public int IndexOfKey(TKey key) => _engine.IndexOfKey(key);

    /// <summary>Returns the index of the first entry with a value. O(n).</summary>
    /// <param name="value">The value to locate, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns>The zero-based index of the first entry with an equal value, or -1 if there is none.</returns>
    public int IndexOfValue(TValue value) => _engine.IndexOfValue(value);

    /// <summary>Returns the index of the first entry whose key is not less than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <returns>
    /// The index of the first entry with a key greater than or equal to <paramref name="key"/>, or <see cref="Count"/>
    /// if there is none. This is also the number of keys less than <paramref name="key"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public int LowerBound(TKey key) => _engine.LowerBound(key);

    /// <summary>Returns the index of the first entry whose key is greater than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <returns>
    /// The index of the first entry with a key greater than <paramref name="key"/>, or <see cref="Count"/> if there
    /// is none. This is also the number of keys less than or equal to <paramref name="key"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public int UpperBound(TKey key) => _engine.UpperBound(key);

    /// <summary>Returns the number of keys between two keys, inclusive. O(log n) expected.</summary>
    /// <param name="lowerKey">The lowest key to count.</param>
    /// <param name="upperKey">The highest key to count.</param>
    /// <returns>The number of keys <c>k</c> with <paramref name="lowerKey"/> ≤ <c>k</c> ≤ <paramref name="upperKey"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    public int CountBetween(TKey lowerKey, TKey upperKey) => _engine.CountBetween(lowerKey, upperKey);

    /// <summary>Gets the entry at the specified index in key order. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the entry.</param>
    /// <returns>The entry at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public KeyValuePair<TKey, TValue> GetAt(int index) => _engine.GetAt(index);

    /// <summary>Gets the key at the specified index. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the key.</param>
    /// <returns>The key at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public TKey GetKeyAtIndex(int index) => _engine.GetKeyAtIndex(index);

    /// <summary>Gets the value at the specified index. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the value.</param>
    /// <returns>The value of the entry at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public TValue GetValueAtIndex(int index) => _engine.GetValueAtIndex(index);

    #endregion

    #region Navigation

    /// <summary>Gets the entry with the smallest key, if any. O(1).</summary>
    /// <param name="entry">The entry found, or the default value if the dictionary is empty.</param>
    /// <returns><see langword="true"/> if the dictionary is not empty; otherwise <see langword="false"/>.</returns>
    public bool TryGetMin(out KeyValuePair<TKey, TValue> entry) => _engine.TryGetMin(out entry);

    /// <summary>Gets the entry with the largest key, if any. O(1).</summary>
    /// <param name="entry">The entry found, or the default value if the dictionary is empty.</param>
    /// <returns><see langword="true"/> if the dictionary is not empty; otherwise <see langword="false"/>.</returns>
    public bool TryGetMax(out KeyValuePair<TKey, TValue> entry) => _engine.TryGetMax(out entry);

    /// <summary>Gets the entry with the largest key that is less than or equal to a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an entry exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetFloor(TKey key, out KeyValuePair<TKey, TValue> entry) => _engine.TryGetFloor(key, out entry);

    /// <summary>Gets the entry with the smallest key that is greater than or equal to a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an entry exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetCeiling(TKey key, out KeyValuePair<TKey, TValue> entry) => _engine.TryGetCeiling(key, out entry);

    /// <summary>Gets the entry with the largest key that is strictly less than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an entry exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetPredecessor(TKey key, out KeyValuePair<TKey, TValue> entry) => _engine.TryGetPredecessor(key, out entry);

    /// <summary>Gets the entry with the smallest key that is strictly greater than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against; it need not be present.</param>
    /// <param name="entry">The entry found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an entry exists; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetSuccessor(TKey key, out KeyValuePair<TKey, TValue> entry) => _engine.TryGetSuccessor(key, out entry);

    #endregion

    #region Copying

    /// <summary>Copies all entries, in key order, to an array starting at the specified index.</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => _engine.CopyTo(array, arrayIndex);

    #endregion

    #region By-reference access (exposed through IndexableSortedDictionaryMarshal)

    internal ref TValue GetValueRefOrNullRef(TKey key) => ref _engine.GetValueRefOrNullRef(key);

    internal ref TValue? GetValueRefOrAddDefault(TKey key, out bool exists) => ref _engine.GetValueRefOrAddDefault(key, out exists);

    internal ref TValue GetValueRefAtIndex(int index) => ref _engine.GetValueRefAtIndex(index);

    #endregion

    /// <summary>Returns a node's entry; for the enumerators.</summary>
    private static KeyValuePair<TKey, TValue> Entry(SkipListSlot<TKey, TValue>[] node) =>
        SkipListEngine<TKey, TValue, NoAugmentation<TValue>>.Entry(node);
}
