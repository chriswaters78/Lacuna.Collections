using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of key/value pairs, sorted by key, in which a key can have any number of
/// values. The .NET counterpart of C++'s <c>std::multimap</c>.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <remarks>
/// <para>
/// Keys are ordered by an <see cref="IComparer{T}"/>. The values of one key are kept in the order they
/// were added, so the map enumerates pairs by key and then by insertion order. <see cref="Count"/> is
/// the number of pairs and <see cref="KeyCount"/> the number of distinct keys.
/// </para>
/// <para>
/// Internally it is an indexable skip list of distinct keys in which each key node holds its values: a
/// single value inline, more in a compact array. Each forward link records both how many keys and how many pairs it skips, so the
/// map supports rank and select over pairs (<see cref="GetAt"/>, <see cref="LowerBound"/>,
/// <see cref="EnumerateRange"/>, <see cref="RemoveAt"/>) and over keys (<see cref="GetKeyAtIndex"/>,
/// <see cref="IndexOfKey"/>), all in O(log n) expected time, where n is the number of keys.
/// </para>
/// <para>
/// The map implements <see cref="IEnumerable{T}"/> of <see cref="KeyValuePair{TKey, TValue}"/>. It does not
/// implement <see cref="ILookup{TKey, TElement}"/> directly, because a second <see cref="IEnumerable{T}"/>
/// would make LINQ calls on the map ambiguous; call <see cref="AsLookup"/> for a live
/// <see cref="ILookup{TKey, TElement}"/> view.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators and <see cref="ValueList"/> views are invalidated
/// by any change to the map, as with the other generic collections.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, KeyCount = {KeyCount}")]
[DebuggerTypeProxy(typeof(SortedMultiMapDebugView<,>))]
public sealed partial class SortedMultiMap<TKey, TValue> :
    ICollection<KeyValuePair<TKey, TValue>>,
    IReadOnlyCollection<KeyValuePair<TKey, TValue>>
{
    /// <summary>The maximum number of levels; see <see cref="SkipListLevels"/>.</summary>
    internal const int MaxLevel = SkipListLevels.MaxLevel;

    /// <summary>The capacity of the array a key's values move into when it gets a second value.</summary>
    private const int MinGrownBucket = 4;

    // Node layout
    // -----------
    // One node per distinct key: a single Slot[] whose length is the node's height.
    //   node[0]       Key: the node's key. Next/Prev: level-0 links. PairWidth: how many values the key
    //                 has (always ≥ 1). Width: always 1. Values: the bucket array, in insertion order;
    //                 null while the key has its first and only value, which then sits inline in Value.
    //                 Most keys in a typical map have one value, so this saves an allocation per key
    //                 and keeps the nodes, which every search walks, close together in memory.
    //   node[i], i>0  Next: the level-i link. Key: a copy of Next's key, so a search can decide whether
    //                 to move forward without loading the next node. Width: key index of Next minus key
    //                 index of this node. PairWidth: number of pairs from this node (inclusive) to Next
    //                 (exclusive), i.e. the pair index of Next's first value minus that of this node's.
    // The head is a Slot[MaxLevel] at key index -1 holding no values; head[0].Prev is the last node (the
    // head itself when empty). A link to the end measures to key index KeyCount and pair index Count.
    // With this definition level 0 is just the i = 0 case of the width rules, so changing a bucket's
    // size by d adds d to exactly one link per level: the link that leaves the changed node, or that
    // jumps over it.

    private readonly OrderComparer<TKey> _comparer;
    private readonly Slot[] _head;

    /// <summary>Scratch arrays of per-level predecessors, reused to avoid allocating on every update.</summary>
    private Slot[]?[]? _update;
    private Slot[]?[]? _updateUpper;
    private int _keyCount;
    private int _count;
    private int _level = 1;
    private int _version;
    private SkipListLevels _levels = SkipListLevels.Create();

    #region Constructors

    /// <summary>Initializes a new, empty instance that orders keys with the default comparer.</summary>
    public SortedMultiMap()
        : this((IComparer<TKey>?)null)
    {
    }

    /// <summary>Initializes a new, empty instance that orders keys with the specified comparer.</summary>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    public SortedMultiMap(IComparer<TKey>? comparer)
    {
        _comparer = new OrderComparer<TKey>(comparer);
        _head = new Slot[MaxLevel];
        _head[0].Prev = _head;
    }

    /// <summary>
    /// Initializes a new instance that contains the specified pairs and orders keys with the default comparer.
    /// </summary>
    /// <param name="collection">The pairs to copy into the new map.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public SortedMultiMap(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        : this(collection, null)
    {
    }

    /// <summary>
    /// Initializes a new instance that contains the specified pairs and orders keys with the specified comparer.
    /// </summary>
    /// <param name="collection">The pairs to copy into the new map.</param>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Runs in O(m) when <paramref name="collection"/> is already sorted by key, otherwise O(m log m).
    /// Values of equal keys keep the order in which they were supplied.
    /// </remarks>
    public SortedMultiMap(IEnumerable<KeyValuePair<TKey, TValue>> collection, IComparer<TKey>? comparer)
        : this(comparer)
    {
        ArgumentNullException.ThrowIfNull(collection);
        AddRange(collection);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of key/value pairs in the map.</summary>
    public int Count => _count;

    /// <summary>Gets the number of distinct keys in the map.</summary>
    public int KeyCount => _keyCount;

    /// <summary>Gets the comparer that orders the keys.</summary>
    public IComparer<TKey> Comparer => _comparer.Comparer;

    /// <summary>
    /// Gets the smallest key, or the default value of <typeparamref name="TKey"/> if the map is empty. O(1).
    /// </summary>
    /// <remarks>Like <see cref="SortedSet{T}.Min"/>. Check <see cref="Count"/> first if the default value is a valid key.</remarks>
    public TKey? MinKey => _keyCount == 0 ? default : _head[0].Next![0].Key;

    /// <summary>
    /// Gets the largest key, or the default value of <typeparamref name="TKey"/> if the map is empty. O(1).
    /// </summary>
    /// <remarks>Like <see cref="SortedSet{T}.Max"/>. Check <see cref="Count"/> first if the default value is a valid key.</remarks>
    public TKey? MaxKey => _keyCount == 0 ? default : _head[0].Prev![0].Key;

    /// <summary>Gets the distinct keys in ascending order.</summary>
    public KeyCollection Keys => new(this);

    /// <summary>Gets a read-only view of the values of a key, in insertion order. O(log n) expected.</summary>
    /// <param name="key">The key whose values to get.</param>
    /// <returns>The key's values; an empty view if the key is not present, as with <see cref="ILookup{TKey, TElement}"/>.</returns>
    /// <remarks>The view is valid until the map is next changed.</remarks>
    public ValueList this[TKey key] => GetValues(key);

    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

    #endregion

    #region Adding

    /// <summary>Adds a value under a key, after any values the key already has. O(log n) expected.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    public void Add(TKey key, TValue value)
    {
        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Span<int> starts = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessors(key, inclusive: false, update, ranks, starts);

        if (pred[0].Next is { } node && Compare(node[0].Key, key) == 0)
        {
            ref Slot bucket = ref node[0];
            int n = bucket.PairWidth;
            EnsureCapacity(ref bucket, n + 1)[n] = value;
            AdjustPairWidths(node, update, 1);
            return;
        }

        InsertAfterPredecessors(NewNode(key, value), update, ranks, starts);
    }

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

    /// <summary>Adds several values under one key, after any values the key already has. O(log n + m) expected.</summary>
    /// <param name="key">The key.</param>
    /// <param name="values">The values to add, in order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    /// <remarks>An empty <paramref name="values"/> leaves the map unchanged; it does not add the key.</remarks>
    public void AddRange(TKey key, IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        TValue[] items = values.ToArray();
        int m = items.Length;
        if (m == 0)
        {
            return;
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Span<int> starts = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessors(key, inclusive: false, update, ranks, starts);

        if (pred[0].Next is { } node && Compare(node[0].Key, key) == 0)
        {
            ref Slot bucket = ref node[0];
            int n = bucket.PairWidth;
            items.CopyTo(EnsureCapacity(ref bucket, n + m), n);
            AdjustPairWidths(node, update, m);
            return;
        }

        InsertAfterPredecessors(m == 1 ? NewNode(key, items[0]) : NewNode(key, items, m), update, ranks, starts);
    }

    /// <summary>Adds key/value pairs. Values of equal keys keep the order in which they were supplied.</summary>
    /// <param name="collection">The pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Large batches are sorted by key and merged into the map in one O(n + m) pass (plus O(m log m) to
    /// sort the batch if it is not already in key order); small batches are added one at a time. If the
    /// comparer throws, the map is left unchanged by a merged batch, or holds the pairs added before the
    /// failure otherwise.
    /// </remarks>
    public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);

        KeyValuePair<TKey, TValue>[] items = collection.ToArray();
        if (items.Length == 0)
        {
            return;
        }

        // Adding m pairs one by one costs about m log n comparisons; merging costs about n + m.
        bool merge = _keyCount == 0 || (long)items.Length * BitOperations.Log2((uint)_keyCount) >= _keyCount;
        if (!merge)
        {
            foreach (KeyValuePair<TKey, TValue> item in items)
            {
                Add(item.Key, item.Value);
            }

            return;
        }

        if (!IsSortedByKey(items))
        {
            // Stable, so that values of equal keys keep the order in which they were supplied.
            items = [.. items.OrderBy(static pair => pair.Key, _comparer.Comparer)];
        }

        MergeSorted(items);
    }

    #endregion

    #region Removing

    /// <summary>Removes a key and all of its values. O(log n) expected.</summary>
    /// <param name="key">The key to remove.</param>
    /// <returns><see langword="true"/> if the key was present; otherwise <see langword="false"/>.</returns>
    public bool Remove(TKey key)
    {
        if (_keyCount == 0)
        {
            return false;
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Span<int> starts = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessors(key, inclusive: false, update, ranks, starts);

        Slot[]? node = pred[0].Next;
        if (node is null || Compare(node[0].Key, key) != 0)
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        Unlink(node, update);
        return true;
    }

    /// <summary>
    /// Removes the first value of a key that equals <paramref name="value"/> under the default equality comparer.
    /// O(log n + k) expected, where k is the number of values the key has.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value to remove.</param>
    /// <returns><see langword="true"/> if a pair was removed; otherwise <see langword="false"/>.</returns>
    /// <remarks>Removing a key's last value removes the key.</remarks>
    public bool Remove(TKey key, TValue value) => Remove(key, value, null);

    /// <summary>
    /// Removes the first value of a key that equals <paramref name="value"/> under the specified equality comparer.
    /// O(log n + k) expected, where k is the number of values the key has.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value to remove.</param>
    /// <param name="valueComparer">The comparer to match values with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if a pair was removed; otherwise <see langword="false"/>.</returns>
    /// <remarks>Removing a key's last value removes the key.</remarks>
    public bool Remove(TKey key, TValue value, IEqualityComparer<TValue>? valueComparer)
    {
        if (_keyCount == 0)
        {
            return false;
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Span<int> starts = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessors(key, inclusive: false, update, ranks, starts);

        Slot[]? node = pred[0].Next;
        int offset;
        if (node is null || Compare(node[0].Key, key) != 0 || (offset = IndexOfValue(node, value, valueComparer)) < 0)
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        RemoveValueAt(node, offset, update);
        return true;
    }

    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => Remove(item.Key, item.Value);

    /// <summary>Removes the pair at the specified position in enumeration order. O(log n + k) expected.</summary>
    /// <param name="index">The zero-based index of the pair to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    /// <remarks>k is the number of values the pair's key has. Removing a key's last value removes the key.</remarks>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> starts = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessorsAtPair(index, update, starts);
        RemoveValueAt(pred[0].Next!, index - starts[0] - pred[0].PairWidth, update);
    }

    /// <summary>Removes every key between two keys, inclusive, with all their values. O(log n) expected.</summary>
    /// <param name="lowerKey">The lowest key to remove.</param>
    /// <param name="upperKey">The highest key to remove.</param>
    /// <returns>The number of pairs removed.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>
    /// The time does not depend on how many keys are removed: each level is spliced once, using the
    /// skip widths to count what was cut out.
    /// </remarks>
    public int RemoveBetween(TKey lowerKey, TKey upperKey)
    {
        ValidateBounds(lowerKey, upperKey);
        if (_keyCount == 0)
        {
            return 0;
        }

        Slot[]?[] lower = _update ??= new Slot[]?[MaxLevel];
        Slot[]?[] upper = _updateUpper ??= new Slot[]?[MaxLevel];
        Span<int> lowerRanks = stackalloc int[MaxLevel];
        Span<int> lowerStarts = stackalloc int[MaxLevel];
        Span<int> upperRanks = stackalloc int[MaxLevel];
        Span<int> upperStarts = stackalloc int[MaxLevel];

        // lower[i]: last node on level i before lowerKey. upper[i]: last node on level i not after upperKey.
        Slot[] before = FindPredecessors(lowerKey, inclusive: false, lower, lowerRanks, lowerStarts);
        Slot[] last = FindPredecessors(upperKey, inclusive: true, upper, upperRanks, upperStarts);

        int removedKeys = upperRanks[0] - lowerRanks[0];
        if (removedKeys == 0)
        {
            Array.Clear(lower, 0, _level);
            Array.Clear(upper, 0, _level);
            return 0;
        }

        // Pair index of the first removed value and of the first surviving value after the range.
        int firstRemoved = lowerStarts[0] + before[0].PairWidth;
        int firstAfter = upperStarts[0] + last[0].PairWidth;
        int removedPairs = firstAfter - firstRemoved;

        for (int i = 1; i < _level; i++)
        {
            // Read the upper link first: on levels with no node in the range it is the same slot.
            ref Slot upperLink = ref upper[i]![i];
            Slot[]? next = upperLink.Next;
            TKey nextKey = upperLink.Key;
            int nextRank = upperRanks[i] + upperLink.Width;
            int nextStart = upperStarts[i] + upperLink.PairWidth;

            ref Slot link = ref lower[i]![i];
            link.Next = next;
            link.Key = nextKey;
            link.Width = nextRank - lowerRanks[i] - removedKeys;
            link.PairWidth = nextStart - lowerStarts[i] - removedPairs;
        }

        Slot[]? successor = last[0].Next;
        before[0].Next = successor;
        if (successor is null)
        {
            _head[0].Prev = before;
        }
        else
        {
            successor[0].Prev = before;
        }

        int oldLevel = _level;
        _keyCount -= removedKeys;
        _count -= removedPairs;
        _version++;
        TrimLevels();
        Array.Clear(lower, 0, oldLevel);
        Array.Clear(upper, 0, oldLevel);
        return removedPairs;
    }

    /// <summary>Removes all keys and values. O(1).</summary>
    public void Clear()
    {
        Array.Clear(_head);
        _head[0].Prev = _head;
        _keyCount = 0;
        _count = 0;
        _level = 1;
        _version++;
    }

    #endregion

    #region Lookup

    /// <summary>Gets a read-only view of the values of a key, in insertion order. O(log n) expected.</summary>
    /// <param name="key">The key whose values to get.</param>
    /// <returns>The key's values; an empty view if the key is not present.</returns>
    /// <remarks>The view is valid until the map is next changed.</remarks>
    public ValueList GetValues(TKey key) => new(this, FindNode(key), _version);

    /// <summary>Gets the values of a key, if it is present. O(log n) expected.</summary>
    /// <param name="key">The key whose values to get.</param>
    /// <param name="values">The key's values, or an empty view if the key is not present.</param>
    /// <returns><see langword="true"/> if the key is present; otherwise <see langword="false"/>.</returns>
    public bool TryGetValues(TKey key, out ValueList values)
    {
        Slot[]? node = FindNode(key);
        values = new ValueList(this, node, _version);
        return node is not null;
    }

    /// <summary>Determines whether the map contains a key. O(log n) expected.</summary>
    /// <param name="key">The key to locate.</param>
    /// <returns><see langword="true"/> if the key is present; otherwise <see langword="false"/>.</returns>
    public bool ContainsKey(TKey key) => FindNode(key) is not null;

    /// <summary>
    /// Determines whether a key has a value equal to <paramref name="value"/> under the default equality comparer.
    /// O(log n + k) expected.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value to locate.</param>
    /// <returns><see langword="true"/> if the pair is present; otherwise <see langword="false"/>.</returns>
    public bool Contains(TKey key, TValue value) => Contains(key, value, null);

    /// <summary>
    /// Determines whether a key has a value equal to <paramref name="value"/> under the specified equality comparer.
    /// O(log n + k) expected.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value to locate.</param>
    /// <param name="valueComparer">The comparer to match values with, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the pair is present; otherwise <see langword="false"/>.</returns>
    public bool Contains(TKey key, TValue value, IEqualityComparer<TValue>? valueComparer) =>
        FindNode(key) is { } node && IndexOfValue(node, value, valueComparer) >= 0;

    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => Contains(item.Key, item.Value);

    /// <summary>Returns the number of values a key has. O(log n) expected.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The number of values, or 0 if the key is not present.</returns>
    public int CountOf(TKey key) => FindNode(key) is { } node ? node[0].PairWidth : 0;

    /// <summary>Returns the number of pairs whose keys lie between two keys, inclusive. O(log n) expected.</summary>
    /// <param name="lowerKey">The lowest key to count.</param>
    /// <param name="upperKey">The highest key to count.</param>
    /// <returns>The number of pairs with <paramref name="lowerKey"/> ≤ key ≤ <paramref name="upperKey"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    public int CountBetween(TKey lowerKey, TKey upperKey)
    {
        ValidateBounds(lowerKey, upperKey);
        return UpperBound(upperKey) - LowerBound(lowerKey);
    }

    #endregion

    #region Navigation

    /// <summary>Gets the largest key that is less than or equal to a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetFloor(TKey key, [MaybeNullWhen(false)] out TKey result) =>
        TryGetKey(Locate(key, inclusive: true, out _, out _), out result, out _);

    /// <summary>Gets the largest key that is less than or equal to a key, and its values. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <param name="values">The values of the key found, or an empty view if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetFloor(TKey key, [MaybeNullWhen(false)] out TKey result, out ValueList values) =>
        TryGetKey(Locate(key, inclusive: true, out _, out _), out result, out values);

    /// <summary>Gets the smallest key that is greater than or equal to a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetCeiling(TKey key, [MaybeNullWhen(false)] out TKey result) =>
        TryGetKey(Locate(key, inclusive: false, out _, out _)[0].Next, out result, out _);

    /// <summary>Gets the smallest key that is greater than or equal to a key, and its values. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <param name="values">The values of the key found, or an empty view if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetCeiling(TKey key, [MaybeNullWhen(false)] out TKey result, out ValueList values) =>
        TryGetKey(Locate(key, inclusive: false, out _, out _)[0].Next, out result, out values);

    /// <summary>Gets the largest key that is strictly less than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetPredecessor(TKey key, [MaybeNullWhen(false)] out TKey result) =>
        TryGetKey(Locate(key, inclusive: false, out _, out _), out result, out _);

    /// <summary>Gets the largest key that is strictly less than a key, and its values. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <param name="values">The values of the key found, or an empty view if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetPredecessor(TKey key, [MaybeNullWhen(false)] out TKey result, out ValueList values) =>
        TryGetKey(Locate(key, inclusive: false, out _, out _), out result, out values);

    /// <summary>Gets the smallest key that is strictly greater than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetSuccessor(TKey key, [MaybeNullWhen(false)] out TKey result) =>
        TryGetKey(Locate(key, inclusive: true, out _, out _)[0].Next, out result, out _);

    /// <summary>Gets the smallest key that is strictly greater than a key, and its values. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <param name="result">The key found, or the default value if there is none.</param>
    /// <param name="values">The values of the key found, or an empty view if there is none.</param>
    /// <returns><see langword="true"/> if such a key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetSuccessor(TKey key, [MaybeNullWhen(false)] out TKey result, out ValueList values) =>
        TryGetKey(Locate(key, inclusive: true, out _, out _)[0].Next, out result, out values);

    #endregion

    #region Rank and select

    /// <summary>Gets the pair at the specified position in enumeration order. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the pair, counting every value of every key.</param>
    /// <returns>The pair at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public KeyValuePair<TKey, TValue> GetAt(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        Slot[] node = NodeAtPair(index, out int offset);
        return new KeyValuePair<TKey, TValue>(node[0].Key, ValueAt(ref node[0], offset));
    }

    /// <summary>Returns the index of the first pair whose key is not less than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <returns>
    /// The index of the first pair with a key greater than or equal to <paramref name="key"/>, or <see cref="Count"/>
    /// if there is none. This is also the number of pairs whose keys are less than <paramref name="key"/>.
    /// </returns>
    public int LowerBound(TKey key)
    {
        Slot[] x = Locate(key, inclusive: false, out _, out int start);
        return start + x[0].PairWidth;
    }

    /// <summary>Returns the index of the first pair whose key is greater than a key. O(log n) expected.</summary>
    /// <param name="key">The key to compare against.</param>
    /// <returns>
    /// The index of the first pair with a key greater than <paramref name="key"/>, or <see cref="Count"/> if there
    /// is none. This is also the number of pairs whose keys are less than or equal to <paramref name="key"/>.
    /// </returns>
    public int UpperBound(TKey key)
    {
        Slot[] x = Locate(key, inclusive: true, out _, out int start);
        return start + x[0].PairWidth;
    }

    /// <summary>Gets the key at the specified position among the distinct keys. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the key, counting each distinct key once.</param>
    /// <returns>The key at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="KeyCount"/>.
    /// </exception>
    /// <remarks>Named after <see cref="SortedList{TKey, TValue}.GetKeyAtIndex"/>.</remarks>
    public TKey GetKeyAtIndex(int index)
    {
        if ((uint)index >= (uint)_keyCount)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        return NodeAtKey(index)[0].Key;
    }

    /// <summary>Returns the position of a key among the distinct keys. O(log n) expected.</summary>
    /// <param name="key">The key to locate.</param>
    /// <returns>The zero-based index of the key among the distinct keys, or -1 if it is not present.</returns>
    /// <remarks>Behaves like <see cref="SortedList{TKey, TValue}.IndexOfKey"/>.</remarks>
    public int IndexOfKey(TKey key)
    {
        Slot[]? candidate = Locate(key, inclusive: false, out int rank, out _)[0].Next;
        return candidate is not null && Compare(candidate[0].Key, key) == 0 ? rank + 1 : -1;
    }

    #endregion

    #region Copying and lookup view

    /// <summary>Copies every pair, in enumeration order, to an array starting at the specified index.</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);

        for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            TKey key = node[0].Key;
            foreach (TValue value in ValuesOf(node))
            {
                array[arrayIndex++] = new KeyValuePair<TKey, TValue>(key, value);
            }
        }
    }

    /// <summary>Copies every pair, in enumeration order, to a new array. O(n + Count).</summary>
    /// <returns>An array containing the pairs of the map.</returns>
    public KeyValuePair<TKey, TValue>[] ToArray()
    {
        if (_count == 0)
        {
            return [];
        }

        var array = new KeyValuePair<TKey, TValue>[_count];
        CopyTo(array, 0);
        return array;
    }

    /// <summary>Returns a live <see cref="ILookup{TKey, TElement}"/> view of the map. O(1).</summary>
    /// <returns>
    /// A view whose <see cref="ILookup{TKey, TElement}.Count"/> is <see cref="KeyCount"/>, whose indexer returns an
    /// empty sequence for a missing key, and which enumerates one <see cref="IGrouping{TKey, TElement}"/> per key in
    /// key order. It reflects later changes to the map.
    /// </returns>
    public ILookup<TKey, TValue> AsLookup() => new LookupView(this);

    /// <summary>Returns each key with a copy of its values, for the debugger view. O(n + Count).</summary>
    internal KeyValuePair<TKey, TValue[]>[] ToGroupArray()
    {
        var groups = new KeyValuePair<TKey, TValue[]>[_keyCount];
        int k = 0;
        for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            groups[k++] = new KeyValuePair<TKey, TValue[]>(node[0].Key, ValuesOf(node).ToArray());
        }

        return groups;
    }
    #endregion

    #region Core algorithms

    /// <summary>
    /// Finds, on every level, the last node whose key orders before <paramref name="key"/> (or, when
    /// <paramref name="inclusive"/>, the last node whose key does not order after it), recording each
    /// node, its key index and its pair start. Returns the level-0 predecessor; the head has key index -1
    /// and pair start 0.
    /// </summary>
    private Slot[] FindPredecessors(TKey key, bool inclusive, Slot[]?[] update, Span<int> ranks, Span<int> starts)
    {
        int limit = inclusive ? 1 : 0;
        Slot[] x = _head;
        int rank = -1;
        int start = 0;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                // The link caches the next node's key, so a "stop here" decision costs no memory hop.
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Key, key) >= limit)
                {
                    break;
                }

                rank += link.Width;
                start += link.PairWidth;
                x = link.Next;
            }

            update[i] = x;
            ranks[i] = rank;
            starts[i] = start;
        }

        while (true)
        {
            ref Slot slot = ref SlotAt(x, 0);
            if (slot.Next is not { } next || Compare(SlotAt(next, 0).Key, key) >= limit)
            {
                break;
            }

            rank++;
            start += slot.PairWidth;
            x = next;
        }

        update[0] = x;
        ranks[0] = rank;
        starts[0] = start;
        return x;
    }

    /// <summary>Same search as <see cref="FindPredecessors"/>, without recording the path.</summary>
    private Slot[] Locate(TKey key, bool inclusive, out int rank, out int start)
    {
        int limit = inclusive ? 1 : 0;
        Slot[] x = _head;
        int r = -1;
        int s = 0;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Key, key) >= limit)
                {
                    break;
                }

                r += link.Width;
                s += link.PairWidth;
                x = link.Next;
            }
        }

        while (true)
        {
            ref Slot slot = ref SlotAt(x, 0);
            if (slot.Next is not { } next || Compare(SlotAt(next, 0).Key, key) >= limit)
            {
                break;
            }

            r++;
            s += slot.PairWidth;
            x = next;
        }

        rank = r;
        start = s;
        return x;
    }

    /// <summary>Returns the node for a key, or <see langword="null"/> if the key is not present.</summary>
    private Slot[]? FindNode(TKey key)
    {
        Slot[]? candidate = Locate(key, inclusive: false, out _, out _)[0].Next;
        return candidate is not null && Compare(candidate[0].Key, key) == 0 ? candidate : null;
    }

    /// <summary>Finds, on every level, the last node that lies wholly before the pair at <paramref name="index"/>.</summary>
    private Slot[] FindPredecessorsAtPair(int index, Slot[]?[] update, Span<int> starts)
    {
        Slot[] x = _head;
        int start = 0;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                // Move to Next only if all of Next's values come before the index.
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || start + link.PairWidth + SlotAt(link.Next, 0).PairWidth > index)
                {
                    break;
                }

                start += link.PairWidth;
                x = link.Next;
            }

            update[i] = x;
            starts[i] = start;
        }

        while (true)
        {
            ref Slot slot = ref SlotAt(x, 0);
            Slot[] next = slot.Next!;
            if (start + slot.PairWidth + SlotAt(next, 0).PairWidth > index)
            {
                break;
            }

            start += slot.PairWidth;
            x = next;
        }

        update[0] = x;
        starts[0] = start;
        return x;
    }

    /// <summary>Returns the node holding the pair at <paramref name="index"/> and the pair's offset in its bucket.</summary>
    private Slot[] NodeAtPair(int index, out int offset)
    {
        Debug.Assert((uint)index < (uint)_count);
        Slot[] x = _head;
        int start = 0; // pair index of x's first value

        // Find the last node whose first value is at or before the index.
        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || start + link.PairWidth > index)
                {
                    break;
                }

                start += link.PairWidth;
                x = link.Next;
            }
        }

        while (true)
        {
            ref Slot slot = ref SlotAt(x, 0);
            if (slot.Next is not { } next || start + slot.PairWidth > index)
            {
                break;
            }

            start += slot.PairWidth;
            x = next;
        }

        offset = index - start;
        return x;
    }

    private Slot[] NodeAtKey(int index)
    {
        Debug.Assert((uint)index < (uint)_keyCount);
        if (index == _keyCount - 1)
        {
            return _head[0].Prev!;
        }

        Slot[] x = _head;
        int position = -1;
        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || position + link.Width > index)
                {
                    break;
                }

                position += link.Width;
                x = link.Next;
            }

            if (position == index)
            {
                return x;
            }
        }

        while (position < index)
        {
            x = x[0].Next!;
            position++;
        }

        return x;
    }

    /// <summary>
    /// Adds <paramref name="delta"/> to the pair width of the one link per level that covers
    /// <paramref name="node"/>: the node's own link where the path reaches it, otherwise the link that
    /// jumps over it. Then updates the count and version and clears the path.
    /// </summary>
    private void AdjustPairWidths(Slot[] node, Slot[]?[] update, int delta)
    {
        for (int i = 0; i < _level; i++)
        {
            ref Slot pred = ref update[i]![i];
            if (ReferenceEquals(pred.Next, node))
            {
                node[i].PairWidth += delta;
            }
            else
            {
                pred.PairWidth += delta;
            }
        }

        _count += delta;
        _version++;
        Array.Clear(update, 0, _level);
    }

    /// <summary>Removes one value from a node's bucket, or the whole node if it is the last value.</summary>
    private void RemoveValueAt(Slot[] node, int offset, Slot[]?[] update)
    {
        ref Slot bucket = ref node[0];
        int n = bucket.PairWidth;
        Debug.Assert((uint)offset < (uint)n);
        if (n == 1)
        {
            Unlink(node, update);
            return;
        }

        TValue[] values = bucket.Values!; // a key with two or more values always has its array
        Array.Copy(values, offset + 1, values, offset, n - offset - 1);
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
        {
            values[n - 1] = default!;
        }

        AdjustPairWidths(node, update, -1);
    }

    private void InsertAfterPredecessors(Slot[] node, Slot[]?[] update, Span<int> ranks, Span<int> starts)
    {
        int level = node.Length;
        int c = node[0].PairWidth;
        int rank0 = ranks[0];                                   // the new node will have key index rank0 + 1
        int start = starts[0] + update[0]![0].PairWidth;        // ... and pair start this
        TKey key = node[0].Key;

        if (level > _level)
        {
            for (int i = _level; i < level; i++)
            {
                update[i] = _head;
                ranks[i] = -1;
                starts[i] = 0;
                _head[i] = new Slot { Width = _keyCount + 1, PairWidth = _count };
            }

            _level = level;
        }

        for (int i = 1; i < level; i++)
        {
            ref Slot pred = ref update[i]![i];
            ref Slot link = ref node[i];
            link.Next = pred.Next;
            link.Key = pred.Key;
            link.Width = pred.Width - (rank0 - ranks[i]);
            link.PairWidth = starts[i] + pred.PairWidth + c - start;
            pred.Next = node;
            pred.Key = key;
            pred.Width = rank0 - ranks[i] + 1;
            pred.PairWidth = start - starts[i];
        }

        for (int i = level; i < _level; i++)
        {
            ref Slot pred = ref update[i]![i];
            pred.Width++;
            pred.PairWidth += c;
        }

        Slot[] before = update[0]!;
        Slot[]? after = before[0].Next;
        node[0].Prev = before;
        node[0].Next = after;
        if (after is null)
        {
            _head[0].Prev = node;
        }
        else
        {
            after[0].Prev = node;
        }

        before[0].Next = node;

        _keyCount++;
        _count += c;
        _version++;
        Array.Clear(update, 0, _level);
    }

    private void Unlink(Slot[] node, Slot[]?[] update)
    {
        int c = node[0].PairWidth;
        for (int i = 1; i < _level; i++)
        {
            ref Slot pred = ref update[i]![i];
            if (ReferenceEquals(pred.Next, node))
            {
                ref Slot link = ref node[i];
                pred.Width += link.Width - 1;
                pred.PairWidth += link.PairWidth - c;
                pred.Next = link.Next;
                pred.Key = link.Key;
            }
            else
            {
                pred.Width--;
                pred.PairWidth -= c;
            }
        }

        Slot[] before = node[0].Prev!;
        Slot[]? after = node[0].Next;
        before[0].Next = after;
        if (after is null)
        {
            _head[0].Prev = before;
        }
        else
        {
            after[0].Prev = before;
        }

        int oldLevel = _level;
        _keyCount--;
        _count -= c;
        _version++;
        TrimLevels();
        Array.Clear(update, 0, oldLevel);
    }

    private void TrimLevels()
    {
        while (_level > 1 && _head[_level - 1].Next is null)
        {
            _level--;
        }
    }

    /// <summary>
    /// Merges pairs sorted by key with the current keys, then relinks every level in one pass. Every
    /// comparison happens before the map is changed, so a comparer that throws leaves it as it was.
    /// </summary>
    private void MergeSorted(KeyValuePair<TKey, TValue>[] sorted)
    {
        int existingCount = _keyCount;
        Slot[][] nodes = ArrayPool<Slot[]>.Shared.Rent(existingCount + sorted.Length);

        // Runs of new pairs whose key is already present: (node, first index in sorted, length).
        var appends = new List<(Slot[] Node, int Start, int Length)>();
        try
        {
            int k = 0;
            int j = 0;
            Slot[]? existing = _head[0].Next;
            while (j < sorted.Length)
            {
                TKey key = sorted[j].Key;
                int runEnd = j + 1;
                while (runEnd < sorted.Length && Compare(sorted[runEnd].Key, key) == 0)
                {
                    runEnd++;
                }

                int c = 0;
                while (existing is not null && (c = Compare(existing[0].Key, key)) < 0)
                {
                    nodes[k++] = existing;
                    existing = existing[0].Next;
                }

                if (existing is not null && c == 0)
                {
                    appends.Add((existing, j, runEnd - j));
                    nodes[k++] = existing;
                    existing = existing[0].Next;
                }
                else if (runEnd - j == 1)
                {
                    nodes[k++] = NewNode(key, sorted[j].Value);
                }
                else
                {
                    var values = new TValue[runEnd - j];
                    for (int v = 0; v < values.Length; v++)
                    {
                        values[v] = sorted[j + v].Value;
                    }

                    nodes[k++] = NewNode(key, values, values.Length);
                }

                j = runEnd;
            }

            while (existing is not null)
            {
                nodes[k++] = existing;
                existing = existing[0].Next;
            }

            // No comparisons from here on.
            foreach ((Slot[] node, int start, int length) in appends)
            {
                ref Slot bucket = ref node[0];
                int n = bucket.PairWidth;
                TValue[] values = EnsureCapacity(ref bucket, n + length);
                for (int v = 0; v < length; v++)
                {
                    values[n + v] = sorted[start + v].Value;
                }

                bucket.PairWidth = n + length;
            }

            LinkSorted(nodes, k);
        }
        finally
        {
            ArrayPool<Slot[]>.Shared.Return(nodes, clearArray: true);
        }
    }

    /// <summary>Rebuilds every level from nodes that are already in key order, keeping each node's height and bucket. O(count).</summary>
    private void LinkSorted(Slot[][] nodes, int count)
    {
        Slot[]?[] last = _update ??= new Slot[]?[MaxLevel];
        Span<int> lastRank = stackalloc int[MaxLevel];
        Span<int> lastStart = stackalloc int[MaxLevel];
        for (int i = 0; i < MaxLevel; i++)
        {
            last[i] = _head;
            lastRank[i] = -1;
            lastStart[i] = 0;
        }

        int maxLevel = 1;
        int pairs = 0; // pair start of the current node
        Slot[] previous = _head;
        for (int rank = 0; rank < count; rank++)
        {
            Slot[] node = nodes[rank];
            node[0].Prev = previous;
            node[0].Width = 1;
            previous[0].Next = node;
            previous = node;

            int level = node.Length;
            if (level > maxLevel)
            {
                maxLevel = level;
            }

            for (int i = 1; i < level; i++)
            {
                ref Slot link = ref last[i]![i];
                link.Next = node;
                link.Key = node[0].Key;
                link.Width = rank - lastRank[i];
                link.PairWidth = pairs - lastStart[i];
                last[i] = node;
                lastRank[i] = rank;
                lastStart[i] = pairs;
            }

            pairs += node[0].PairWidth;
        }

        previous[0].Next = null;
        _head[0].Prev = previous;

        for (int i = 1; i < maxLevel; i++)
        {
            ref Slot link = ref last[i]![i];
            link.Next = null;
            link.Key = default!;
            link.Width = count - lastRank[i];
            link.PairWidth = pairs - lastStart[i];
        }

        // Drop stale links on head levels that are no longer in use.
        Array.Clear(_head, maxLevel, MaxLevel - maxLevel);

        _keyCount = count;
        _count = pairs;
        _level = maxLevel;
        _version++;
        Array.Clear(last);
    }

    /// <summary>Creates a node for a key with one value, held inline.</summary>
    private Slot[] NewNode(TKey key, TValue value)
    {
        var node = new Slot[_levels.Next()];
        ref Slot bucket = ref node[0];
        bucket.Key = key;
        bucket.Value = value;
        bucket.PairWidth = 1;
        bucket.Width = 1;
        return node;
    }

    /// <summary>Creates a node for a key whose values are the first <paramref name="count"/> of <paramref name="values"/>.</summary>
    private Slot[] NewNode(TKey key, TValue[] values, int count)
    {
        var node = new Slot[_levels.Next()];
        ref Slot bucket = ref node[0];
        bucket.Key = key;
        bucket.Values = values;
        bucket.PairWidth = count;
        bucket.Width = 1;
        return node;
    }

    /// <summary>
    /// Returns the array of a key's values with room for <paramref name="required"/> values, first moving an
    /// inline value into a new array or growing a full one.
    /// </summary>
    private static TValue[] EnsureCapacity(ref Slot bucket, int required)
    {
        TValue[]? values = bucket.Values;
        if (values is null)
        {
            Debug.Assert(bucket.PairWidth == 1);
            values = new TValue[Math.Max(required, MinGrownBucket)];
            values[0] = bucket.Value;
            bucket.Value = default!;
            bucket.Values = values;
        }
        else if (values.Length < required)
        {
            values = Grow(values, required);
            bucket.Values = values;
        }

        return values;
    }

    /// <summary>Returns a key's values, given its node's level-0 slot.</summary>
    internal static ReadOnlySpan<TValue> ValuesOf(Slot[] node)
    {
        ref Slot bucket = ref node[0];
        return bucket.Values is { } values
            ? new ReadOnlySpan<TValue>(values, 0, bucket.PairWidth)
            : new ReadOnlySpan<TValue>(ref bucket.Value);
    }

    /// <summary>Returns one of a key's values, given its node's level-0 slot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TValue ValueAt(ref Slot bucket, int offset)
    {
        Debug.Assert((uint)offset < (uint)bucket.PairWidth);
        return bucket.Values is { } values ? values[offset] : bucket.Value;
    }

    private static TValue[] Grow(TValue[] values, int required)
    {
        int capacity = Math.Max(Math.Max(values.Length * 2, MinGrownBucket), required);
        if ((uint)capacity > (uint)Array.MaxLength)
        {
            capacity = Math.Max(required, Array.MaxLength);
        }

        var grown = new TValue[capacity];
        Array.Copy(values, grown, values.Length);
        return grown;
    }

    private static int IndexOfValue(Slot[] node, TValue value, IEqualityComparer<TValue>? valueComparer)
    {
        ref Slot bucket = ref node[0];
        bool isDefault = valueComparer is null || ReferenceEquals(valueComparer, EqualityComparer<TValue>.Default);
        if (bucket.Values is not { } values)
        {
            bool equal = isDefault ? EqualityComparer<TValue>.Default.Equals(bucket.Value, value) : valueComparer!.Equals(bucket.Value, value);
            return equal ? 0 : -1;
        }

        int n = bucket.PairWidth;
        if (isDefault)
        {
            // Vectorized for primitive types.
            return Array.IndexOf(values, value, 0, n);
        }

        for (int j = 0; j < n; j++)
        {
            if (valueComparer!.Equals(values[j], value))
            {
                return j;
            }
        }

        return -1;
    }

    /// <summary>
    /// Returns a node's slot for a level without a bounds check. Only for the search loops, where the
    /// structure guarantees the level is in range: a node reached on level i has height greater than i.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref Slot SlotAt(Slot[] node, int level)
    {
        Debug.Assert((uint)level < (uint)node.Length);
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(node), level);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Compare(TKey x, TKey y) =>
        _comparer.Compare(x, y);

    private bool TryGetKey(Slot[]? node, [MaybeNullWhen(false)] out TKey key, out ValueList values)
    {
        if (node is null || ReferenceEquals(node, _head))
        {
            key = default;
            values = new ValueList(this, null, _version);
            return false;
        }

        key = node[0].Key;
        values = new ValueList(this, node, _version);
        return true;
    }

    private bool IsSortedByKey(KeyValuePair<TKey, TValue>[] items)
    {
        for (int k = 1; k < items.Length; k++)
        {
            if (Compare(items[k - 1].Key, items[k].Key) > 0)
            {
                return false;
            }
        }

        return true;
    }

    #endregion

    #region Validation helpers

    private void ValidateBounds(TKey lowerKey, TKey upperKey)
    {
        if (Compare(lowerKey, upperKey) > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(lowerKey), nameof(upperKey));
        }
    }

    #endregion

    /// <summary>One level of a node. See the layout notes at the top of the class.</summary>
    internal struct Slot
    {
        /// <summary>The next node on this level, or <see langword="null"/> at the end.</summary>
        internal Slot[]? Next;

        /// <summary>Level 0 only: the previous node (the head for the first node).</summary>
        internal Slot[]? Prev;

        /// <summary>
        /// Level 0 only: the node's values in insertion order, of which the first <see cref="PairWidth"/> are in use;
        /// <see langword="null"/> while the key has a single value, held in <see cref="Value"/>.
        /// </summary>
        internal TValue[]? Values;

        /// <summary>Level 0 only: the key's only value while <see cref="Values"/> is <see langword="null"/>; otherwise default.</summary>
        internal TValue Value;

        /// <summary>Level 0: the node's key. Upper levels: a copy of <see cref="Next"/>'s key.</summary>
        internal TKey Key;

        /// <summary>Key index of <see cref="Next"/> minus key index of this node (1 on level 0).</summary>
        internal int Width;

        /// <summary>
        /// Pair index of <see cref="Next"/>'s first value minus that of this node's: the number of pairs from
        /// this node, inclusive, to <see cref="Next"/>, exclusive. On level 0 that is the size of this node's bucket.
        /// </summary>
        internal int PairWidth;
    }
}
