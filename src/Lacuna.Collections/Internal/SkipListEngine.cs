using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// The indexable skip list behind <see cref="IndexableSortedDictionary{TKey, TValue}"/>: storage, search,
/// insertion, removal and validation. The public dictionaries are thin wrappers that hold one of these in a field
/// and forward to it.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <typeparam name="TAug">What the links keep besides widths; see <see cref="ISkipListAugmentation{TValue}"/>.</typeparam>
/// <remarks>
/// <para>
/// This is a mutable <see langword="struct"/> so that a dictionary reaches its nodes with no extra indirection.
/// Hold it only in a non-<see langword="readonly"/> field and call it through that field or by <see langword="ref"/>:
/// a copy would update its own count and level and leave the original stale. Members that don't change the list are
/// marked <see langword="readonly"/>, so calling them never makes a defensive copy.
/// </para>
/// <para>
/// Argument validation lives here too, with the public parameter names, so every dictionary built on the engine
/// throws the same exceptions.
/// </para>
/// </remarks>
internal struct SkipListEngine<TKey, TValue, TAug>
    where TKey : notnull
    where TAug : struct, ISkipListAugmentation<TValue>
{
    /// <summary>The maximum number of levels; see <see cref="SkipListLevels"/>.</summary>
    internal const int MaxLevel = SkipListLevels.MaxLevel;

    // Node layout
    // -----------
    // As in IndexableSkipList<T>, a node is a single SkipListSlot[] whose length is the node's height.
    //   node[0]       Next/Prev: level-0 links. Key/Value: the entry. Width: always 1.
    //   node[i], i>0  Next/Width: the level-i link. Key: a copy of Next's key, so a search can decide
    //                 whether to move forward without loading the next node. Prev and Value are unused
    //                 unless the augmentation is enabled (below).
    // The head is a SkipListSlot[MaxLevel]; head[0].Prev is the last node (the head itself when empty).
    // Nodes never move, so a reference to node[0].Value stays valid for as long as the entry exists.
    //
    // Augmentation (TAug.IsEnabled)
    // -----------------------------
    //   node[i].Value, i>0  The summary of the link: Combine of the values from this node (inclusive) to
    //                       Next (exclusive), in key order. For the head the span starts at the first node.
    //   node[i].Prev, i>0   The node whose level-i link points here. head[i].Prev is the last node on
    //                       level i (the head if none), mirroring head[0].Prev.
    //   head[0].Value       The identity, so a head link's summary folds the same way as any other.
    //   _total              Combine of every value, refreshed from the top level after each change.
    // A general monoid has no inverse, so a summary that changes is recomputed from the level below: see
    // Recompute. Everything here is skipped when the augmentation is off, and the fields stay default.

    private readonly OrderComparer<TKey> _comparer;
    private readonly SkipListSlot<TKey, TValue>[] _head;

    /// <summary>Scratch array of per-level predecessors, reused to avoid allocating on every update.</summary>
    private SkipListSlot<TKey, TValue>[]?[]? _update;
    private int _count;
    private int _level;
    private int _version;
    private SkipListLevels _levels;

    /// <summary>The combination of every value, when the augmentation is enabled.</summary>
    private TValue _total;

    /// <summary>Initializes an empty list that orders keys with the specified comparer.</summary>
    /// <param name="comparer">The comparer to order keys with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    internal SkipListEngine(IComparer<TKey>? comparer)
    {
        _comparer = new OrderComparer<TKey>(comparer);
        _head = new SkipListSlot<TKey, TValue>[MaxLevel];
        _head[0].Prev = _head;
        _update = null;
        _count = 0;
        _level = 1;
        _version = 0;
        _levels = SkipListLevels.Create();
        _total = default!;
        ResetAugmentation();
    }

    #region Properties

    /// <summary>Gets the number of entries.</summary>
    internal readonly int Count => _count;

    /// <summary>Gets the comparer that orders the keys.</summary>
    internal readonly IComparer<TKey> Comparer => _comparer.Comparer;

    /// <summary>Gets a number that changes whenever an entry is added or removed; enumerators compare it.</summary>
    internal readonly int Version => _version;

    /// <summary>Gets the node with the smallest key, or <see langword="null"/> if the list is empty.</summary>
    internal readonly SkipListSlot<TKey, TValue>[]? First => _head[0].Next;

    /// <summary>Gets the node with the largest key, or <see langword="null"/> if the list is empty.</summary>
    internal readonly SkipListSlot<TKey, TValue>[]? Last => _count == 0 ? null : _head[0].Prev;

    /// <summary>Gets the combination of every value in key order; the identity when empty. Augmented lists only.</summary>
    internal readonly TValue Total
    {
        get
        {
            Debug.Assert(TAug.IsEnabled);
            return _total;
        }
    }

    #endregion

    #region Adding and updating

    /// <summary>Adds an entry, or throws if its key is present.</summary>
    internal void Add(TKey key, TValue value)
    {
        if (!TryAdd(key, value))
        {
            ThrowHelper.ThrowDuplicateKey(key);
        }
    }

    /// <summary>Adds an entry if its key is not already present, with a single search.</summary>
    internal bool TryAdd(TKey key, TValue value)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        if (FindPredecessorsOrMatch(key, update, ranks) is not null)
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        InsertAfterPredecessors(NewNode(key, value), update, ranks);
        return true;
    }

    /// <summary>Adds the entries of a collection; a duplicate key throws and leaves the list unchanged.</summary>
    internal void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);

        KeyValuePair<TKey, TValue>[] items = collection.ToArray();
        if (items.Length == 0)
        {
            return;
        }

        foreach (KeyValuePair<TKey, TValue> item in items)
        {
            ThrowHelper.ThrowIfNull(item.Key, "key");
        }

        if (!IsStrictlySorted(items))
        {
            var keys = new TKey[items.Length];
            for (int k = 0; k < items.Length; k++)
            {
                keys[k] = items[k].Key;
            }

            Array.Sort(keys, items, _comparer.Comparer);
            for (int k = 1; k < keys.Length; k++)
            {
                if (Compare(keys[k - 1], keys[k]) == 0)
                {
                    ThrowHelper.ThrowDuplicateKey(keys[k]);
                }
            }
        }

        // Adding m items one by one costs about m log n comparisons; merging costs about n + m.
        bool merge = _count == 0 || (long)items.Length * BitOperations.Log2((uint)_count) >= _count;
        if (merge)
        {
            MergeSorted(items);
            return;
        }

        // Check every key before adding any, so that a duplicate leaves the list unchanged.
        foreach (KeyValuePair<TKey, TValue> item in items)
        {
            if (FindNode(item.Key) is not null)
            {
                ThrowHelper.ThrowDuplicateKey(item.Key);
            }
        }

        foreach (KeyValuePair<TKey, TValue> item in items)
        {
            TryAdd(item.Key, item.Value);
        }
    }

    /// <summary>Adds an entry or replaces the value of an existing one, with a single search.</summary>
    internal void SetValue(TKey key, TValue value)
    {
        // The augmented path lives in its own method so that this one stays small enough to inline.
        if (TAug.IsEnabled)
        {
            SetValueAugmented(key, value);
            return;
        }

        GetValueRefOrAddDefault(key, out _) = value;
    }

    /// <summary>Replaces the value of the entry at an index.</summary>
    internal void SetValueAtIndex(int index, TValue value)
    {
        ValidateIndex(index);
        if (TAug.IsEnabled)
        {
            SetValueAtIndexAugmented(index, value);
            return;
        }

        NodeAt(index)[0].Value = value;
    }

    private void SetValueAugmented(TKey key, TValue value)
    {
        // Replacing a value changes every summary that spans it, so take the full path rather than stopping
        // at the first cached key that matches.
        ThrowHelper.ThrowIfNull(key, nameof(key));
        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        if (FindPredecessors(key, update, ranks)[0].Next is { } match && Compare(match[0].Key, key) == 0)
        {
            match[0].Value = value;
            RecomputeSpans(match, update);
            Array.Clear(update, 0, _level);
            return;
        }

        InsertAfterPredecessors(NewNode(key, value), update, ranks);
    }

    private void SetValueAtIndexAugmented(int index, TValue value)
    {
        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[] node = FindPredecessorsAt(index, update, ranks)[0].Next!;
        node[0].Value = value;
        RecomputeSpans(node, update);
        Array.Clear(update, 0, _level);
    }

    #endregion

    #region Removing

    /// <summary>Removes the entry with a key and returns its value, with a single search.</summary>
    internal bool Remove(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (_count == 0)
        {
            value = default;
            return false;
        }

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[]? target = FindPredecessors(key, update, ranks)[0].Next;
        if (target is null || Compare(target[0].Key, key) != 0)
        {
            Array.Clear(update, 0, _level);
            value = default;
            return false;
        }

        value = target[0].Value;
        Unlink(target, update);
        return true;
    }

    /// <summary>Removes an entry only if both its key and its value match; for <see cref="ICollection{T}.Remove"/>.</summary>
    internal bool RemoveEntry(KeyValuePair<TKey, TValue> item)
    {
        ThrowHelper.ThrowIfNull(item.Key, "key");
        if (_count == 0)
        {
            return false;
        }

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[]? target = FindPredecessors(item.Key, update, ranks)[0].Next;
        if (target is null
            || Compare(target[0].Key, item.Key) != 0
            || !EqualityComparer<TValue>.Default.Equals(target[0].Value, item.Value))
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        Unlink(target, update);
        return true;
    }

    /// <summary>Removes the entry at an index.</summary>
    internal void RemoveAt(int index)
    {
        ValidateIndex(index);

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[] pred = FindPredecessorsAt(index, update, ranks);
        Unlink(pred[0].Next!, update);
    }

    /// <summary>Removes a range of entries by index.</summary>
    internal void RemoveRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            return;
        }

        if (count == _count)
        {
            Clear();
            return;
        }

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[] pred = FindPredecessorsAt(index, update, ranks);
        SpliceOut(pred, count, update, ranks);
    }

    /// <summary>Removes every entry whose key lies between two keys, inclusive, and returns how many there were.</summary>
    internal int RemoveBetween(TKey lowerKey, TKey upperKey)
    {
        ValidateBounds(lowerKey, upperKey);

        Locate(upperKey, inclusive: true, out int last);
        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[] pred = FindPredecessors(lowerKey, update, ranks);
        int count = last - ranks[0];
        if (count == 0)
        {
            Array.Clear(update, 0, _level);
            return 0;
        }

        if (count == _count)
        {
            Array.Clear(update, 0, _level);
            Clear();
            return count;
        }

        SpliceOut(pred, count, update, ranks);
        return count;
    }

    /// <summary>Removes the entry with the smallest key, if any, and returns it.</summary>
    internal bool TryRemoveMin(out KeyValuePair<TKey, TValue> entry)
    {
        if (_count == 0)
        {
            entry = default;
            return false;
        }

        // The head precedes the first node on every level, so no search is needed.
        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        for (int i = 0; i < _level; i++)
        {
            update[i] = _head;
        }

        SkipListSlot<TKey, TValue>[] first = _head[0].Next!;
        entry = Entry(first);
        Unlink(first, update);
        return true;
    }

    /// <summary>Removes the entry with the largest key, if any, and returns it.</summary>
    internal bool TryRemoveMax(out KeyValuePair<TKey, TValue> entry)
    {
        if (_count == 0)
        {
            entry = default;
            return false;
        }

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        SkipListSlot<TKey, TValue>[] last = FindPredecessorsAt(_count - 1, update, ranks)[0].Next!;
        entry = Entry(last);
        Unlink(last, update);
        return true;
    }

    /// <summary>Removes all entries.</summary>
    internal void Clear()
    {
        Array.Clear(_head);
        _head[0].Prev = _head;
        _count = 0;
        _level = 1;
        _version++;
        ResetAugmentation();
    }

    #endregion

    #region Lookup

    /// <summary>Gets the value of a key, or throws <see cref="KeyNotFoundException"/>.</summary>
    internal readonly TValue GetValue(TKey key)
    {
        SkipListSlot<TKey, TValue>[]? node = FindNode(key);
        if (node is null)
        {
            ThrowHelper.ThrowKeyNotFound(key);
        }

        return node[0].Value;
    }

    /// <summary>Gets the value of a key, if present.</summary>
    internal readonly bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        SkipListSlot<TKey, TValue>[]? node = FindNode(key);
        if (node is null)
        {
            value = default;
            return false;
        }

        value = node[0].Value;
        return true;
    }

    /// <summary>Determines whether a key is present.</summary>
    internal readonly bool ContainsKey(TKey key) => FindNode(key) is not null;

    /// <summary>Determines whether an entry has both this key and this value; for <see cref="ICollection{T}.Contains"/>.</summary>
    internal readonly bool ContainsEntry(KeyValuePair<TKey, TValue> item) =>
        FindNode(item.Key) is { } node && EqualityComparer<TValue>.Default.Equals(node[0].Value, item.Value);

    /// <summary>Returns the index of a key, or -1.</summary>
    internal readonly int IndexOfKey(TKey key)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        SkipListSlot<TKey, TValue>[]? candidate = Locate(key, inclusive: false, out int rank)[0].Next;
        return candidate is not null && Compare(candidate[0].Key, key) == 0 ? rank + 1 : -1;
    }

    /// <summary>Returns the index of the first entry with a value, or -1. O(n).</summary>
    internal readonly int IndexOfValue(TValue value)
    {
        int index = 0;
        for (SkipListSlot<TKey, TValue>[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            if (EqualityComparer<TValue>.Default.Equals(node[0].Value, value))
            {
                return index;
            }

            index++;
        }

        return -1;
    }

    /// <summary>Returns the index of the first entry whose key is not less than a key.</summary>
    internal readonly int LowerBound(TKey key)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        Locate(key, inclusive: false, out int rank);
        return rank + 1;
    }

    /// <summary>Returns the index of the first entry whose key is greater than a key.</summary>
    internal readonly int UpperBound(TKey key)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        Locate(key, inclusive: true, out int rank);
        return rank + 1;
    }

    /// <summary>Returns the number of keys between two keys, inclusive.</summary>
    internal readonly int CountBetween(TKey lowerKey, TKey upperKey)
    {
        ValidateBounds(lowerKey, upperKey);
        Locate(lowerKey, inclusive: false, out int before);
        Locate(upperKey, inclusive: true, out int last);
        return last - before;
    }

    /// <summary>Gets the entry at an index.</summary>
    internal readonly KeyValuePair<TKey, TValue> GetAt(int index)
    {
        ValidateIndex(index);
        return Entry(NodeAt(index));
    }

    /// <summary>Gets the key at an index.</summary>
    internal readonly TKey GetKeyAtIndex(int index)
    {
        ValidateIndex(index);
        return NodeAt(index)[0].Key;
    }

    /// <summary>Gets the value at an index.</summary>
    internal readonly TValue GetValueAtIndex(int index)
    {
        ValidateIndex(index);
        return NodeAt(index)[0].Value;
    }

    #endregion

    #region Navigation

    /// <summary>Gets the entry with the smallest key, or the default value if the list is empty.</summary>
    internal readonly KeyValuePair<TKey, TValue> Min => _count == 0 ? default : Entry(_head[0].Next!);

    /// <summary>Gets the entry with the largest key, or the default value if the list is empty.</summary>
    internal readonly KeyValuePair<TKey, TValue> Max => _count == 0 ? default : Entry(_head[0].Prev!);

    /// <summary>Gets the entry with the smallest key, if any.</summary>
    internal readonly bool TryGetMin(out KeyValuePair<TKey, TValue> entry) => TryGetEntry(_head[0].Next, out entry);

    /// <summary>Gets the entry with the largest key, if any.</summary>
    internal readonly bool TryGetMax(out KeyValuePair<TKey, TValue> entry) => TryGetEntry(_head[0].Prev, out entry);

    /// <summary>Gets the entry with the largest key that is less than or equal to a key.</summary>
    internal readonly bool TryGetFloor(TKey key, out KeyValuePair<TKey, TValue> entry)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        return TryGetEntry(Locate(key, inclusive: true, out _), out entry);
    }

    /// <summary>Gets the entry with the smallest key that is greater than or equal to a key.</summary>
    internal readonly bool TryGetCeiling(TKey key, out KeyValuePair<TKey, TValue> entry)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        return TryGetEntry(Locate(key, inclusive: false, out _)[0].Next, out entry);
    }

    /// <summary>Gets the entry with the largest key that is strictly less than a key.</summary>
    internal readonly bool TryGetPredecessor(TKey key, out KeyValuePair<TKey, TValue> entry)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        return TryGetEntry(Locate(key, inclusive: false, out _), out entry);
    }

    /// <summary>Gets the entry with the smallest key that is strictly greater than a key.</summary>
    internal readonly bool TryGetSuccessor(TKey key, out KeyValuePair<TKey, TValue> entry)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        return TryGetEntry(Locate(key, inclusive: true, out _)[0].Next, out entry);
    }

    #endregion

    #region Ranges and copying

    /// <summary>Validates a range of indexes and returns its first node, or <see langword="null"/> if it is empty.</summary>
    internal readonly SkipListSlot<TKey, TValue>[]? StartOfRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        return count == 0 ? null : NodeAt(index);
    }

    /// <summary>
    /// Validates two keys and returns the first node whose key lies between them, inclusive, and how many do;
    /// <see langword="null"/> if none does.
    /// </summary>
    internal readonly SkipListSlot<TKey, TValue>[]? StartOfKeyRange(TKey lowerKey, TKey upperKey, out int count)
    {
        ValidateBounds(lowerKey, upperKey);
        SkipListSlot<TKey, TValue>[] first = Locate(lowerKey, inclusive: false, out int before);
        Locate(upperKey, inclusive: true, out int last);
        count = last - before;
        return count == 0 ? null : first[0].Next;
    }

    /// <summary>Copies all entries, in key order, to an array.</summary>
    internal readonly void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);
        for (SkipListSlot<TKey, TValue>[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            array[arrayIndex++] = Entry(node);
        }
    }

    /// <summary>Copies all keys, in order, to an array.</summary>
    internal readonly void CopyKeysTo(TKey[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);
        for (SkipListSlot<TKey, TValue>[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            array[arrayIndex++] = node[0].Key;
        }
    }

    /// <summary>Copies all values, in key order, to an array.</summary>
    internal readonly void CopyValuesTo(TValue[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);
        for (SkipListSlot<TKey, TValue>[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            array[arrayIndex++] = node[0].Value;
        }
    }

    /// <summary>Returns a node's entry.</summary>
    internal static KeyValuePair<TKey, TValue> Entry(SkipListSlot<TKey, TValue>[] node) => new(node[0].Key, node[0].Value);

    #endregion

    #region Aggregation (augmented lists only)

    /// <summary>Returns the combination of the values of a range of entries by index; the identity if it is empty.</summary>
    internal readonly TValue AggregateRange(int index, int count)
    {
        Debug.Assert(TAug.IsEnabled);
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            return TAug.Identity;
        }

        return count == _count ? _total : FoldForward(NodeAt(index), count);
    }

    /// <summary>Returns the combination of the values whose keys lie between two keys, inclusive; the identity if none do.</summary>
    /// <remarks>
    /// Two passes rather than three: one search for the lower key, then a fold that stops at the upper key by itself,
    /// reading the copy of the next key that each upper slot keeps, instead of a second search to count the range.
    /// </remarks>
    internal readonly TValue AggregateBetween(TKey lowerKey, TKey upperKey)
    {
        Debug.Assert(TAug.IsEnabled);
        ValidateBounds(lowerKey, upperKey);
        SkipListSlot<TKey, TValue>[] before = Locate(lowerKey, inclusive: false, out int beforeIndex);
        SkipListSlot<TKey, TValue>[]? start = before[0].Next;
        if (start is null)
        {
            return TAug.Identity;
        }

        // When the last key is within the bound, the range runs to the end and its length is known: fold by width,
        // with no comparisons at all.
        if (Compare(_head[0].Prev![0].Key, upperKey) <= 0)
        {
            int count = _count - beforeIndex - 1;
            return count == _count ? _total : FoldForward(start, count);
        }

        return Compare(start[0].Key, upperKey) > 0 ? TAug.Identity : FoldThrough(start, upperKey);
    }

    /// <summary>
    /// Returns the largest <c>end</c> such that <paramref name="predicate"/> holds for the combination of the
    /// values at indexes <paramref name="start"/> to <c>end - 1</c>.
    /// </summary>
    internal readonly int MaxRight(int start, Predicate<TValue> predicate)
    {
        Debug.Assert(TAug.IsEnabled);
        ArgumentNullException.ThrowIfNull(predicate);
        if ((uint)start > (uint)_count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(start, nameof(start));
        }

        ValidatePredicate(predicate);
        if (start == _count)
        {
            return _count;
        }

        // Walk forward, at each node trying its links from the highest down, and take a link while the
        // predicate holds for the fold so far combined with the link's summary. After a link fails on level i,
        // every node inside its span has height at most i, so the levels tried only fall from then on: the
        // walk climbs, then descends, like a search. From index 0 it starts at the head, which has every level.
        SkipListSlot<TKey, TValue>[] x;
        int position;
        int level;
        if (start == 0 && _level > 1)
        {
            x = _head;
            position = -1;
            level = _level - 1;
        }
        else
        {
            x = NodeAt(start);
            position = start;
            level = x.Length - 1;
        }

        TValue fold = TAug.Identity;
        while (true)
        {
            if (level == 0 && ReferenceEquals(x, _head))
            {
                // The head's level-0 link covers no entry; step onto the first node.
                x = _head[0].Next!;
                position = 0;
                level = x.Length - 1;
                continue;
            }

            ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, level);
            TValue candidate = TAug.Combine(fold, link.Value);
            if (predicate(candidate))
            {
                if (link.Next is null)
                {
                    return _count;
                }

                fold = candidate;
                position += link.Width;
                x = link.Next;
                level = x.Length - 1;
            }
            else if (level == 0)
            {
                return position; // the fold covers [start, position); adding this node's value fails
            }
            else
            {
                level--;
            }
        }
    }

    /// <summary>
    /// Returns the smallest <c>start</c> such that <paramref name="predicate"/> holds for the combination of the
    /// values at indexes <c>start</c> to <paramref name="end"/> - 1.
    /// </summary>
    internal readonly int MinLeft(int end, Predicate<TValue> predicate)
    {
        Debug.Assert(TAug.IsEnabled);
        ArgumentNullException.ThrowIfNull(predicate);
        if ((uint)end > (uint)_count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(end, nameof(end));
        }

        ValidatePredicate(predicate);
        if (end == 0)
        {
            return 0;
        }

        // The mirror image of MaxRight, along the back links. y is the boundary: the fold covers
        // [position, end). From Count the boundary is the head, whose back links point at the last node on
        // each level. A link's summary is folded in on the left, to keep key order.
        SkipListSlot<TKey, TValue>[] y;
        int position;
        int level;
        if (end == _count)
        {
            y = _head;
            position = _count;
            level = _level - 1;
        }
        else
        {
            y = NodeAt(end);
            position = end;
            level = y.Length - 1;
        }

        TValue fold = TAug.Identity;
        while (true)
        {
            SkipListSlot<TKey, TValue>[] x = SlotAt(y, level).Prev!;
            ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, level);
            TValue candidate = TAug.Combine(link.Value, fold);
            if (predicate(candidate))
            {
                if (ReferenceEquals(x, _head))
                {
                    return 0; // a head link's span starts at the first entry
                }

                fold = candidate;
                position -= link.Width;
                y = x;
                level = y.Length - 1;
            }
            else if (level == 0)
            {
                return position; // adding the value just before position fails
            }
            else
            {
                level--;
            }
        }
    }

    /// <summary>
    /// Returns where a search for matching entries in a range of indexes begins: the node to walk from and the
    /// walk's budget (see <see cref="NextMatch"/>), or <see langword="null"/> if the range is empty.
    /// </summary>
    internal readonly SkipListSlot<TKey, TValue>[]? StartOfSearch(int index, int count, out int budget)
    {
        Debug.Assert(TAug.IsEnabled);
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            budget = 0;
            return null;
        }

        return SearchFrom(index == 0 ? _head : NodeAt(index - 1), index, count, out budget);
    }

    /// <summary>
    /// Returns where a search for matching entries whose keys lie between two keys, inclusive, begins; see
    /// <see cref="StartOfSearch"/>.
    /// </summary>
    internal readonly SkipListSlot<TKey, TValue>[]? StartOfSearchBetween(TKey lowerKey, TKey upperKey, out int budget)
    {
        Debug.Assert(TAug.IsEnabled);
        ValidateBounds(lowerKey, upperKey);
        SkipListSlot<TKey, TValue>[] before = Locate(lowerKey, inclusive: false, out int beforeIndex);
        Locate(upperKey, inclusive: true, out int last);
        int count = last - beforeIndex;
        if (count == 0)
        {
            budget = 0;
            return null;
        }

        return SearchFrom(before, beforeIndex + 1, count, out budget);
    }

    /// <summary>
    /// Chooses the node a non-empty search starts from, given the node just before the range (the head for
    /// index 0). From index 0 it is the head, which has every level, as in <see cref="MaxRight"/>; the head counts
    /// as index -1, so its budget is one more than the count.
    /// </summary>
    private readonly SkipListSlot<TKey, TValue>[] SearchFrom(SkipListSlot<TKey, TValue>[] before, int index, int count, out int budget)
    {
        Debug.Assert(count > 0);
        if (index == 0 && _level > 1)
        {
            budget = count + 1;
            return _head;
        }

        budget = count;
        return before[0].Next!;
    }

    /// <summary>
    /// Walks forward from <paramref name="x"/> to the next entry whose value passes <paramref name="predicate"/>,
    /// skipping every link whose summary the predicate rules out, and returns its node, or <see langword="null"/>
    /// when the range holds no more.
    /// </summary>
    /// <param name="x">
    /// The node to resume from, or <see langword="null"/> when the walk has finished; on return, the node after the
    /// match (or <see langword="null"/>).
    /// </param>
    /// <param name="budget">
    /// The number of positions from <paramref name="x"/> to the end of the range: the entries left, plus one while
    /// <paramref name="x"/> is the head. Updated to match <paramref name="x"/> on return.
    /// </param>
    /// <param name="predicate">
    /// The test, applied to link summaries and to single values. It must be sound: false for a summary implies false
    /// for every value in its span.
    /// </param>
    /// <remarks>
    /// <para>
    /// At each node the walk takes the highest link that stays within the range, as <see cref="FoldForward"/> does.
    /// If the predicate rules out that link's summary, it jumps past the link; otherwise it drops a level. At level 0
    /// it tests the entry itself. Every node inside a level-i link's span has height at most i, so a descent stays
    /// inside the span it chose. With a predicate that is exact on summaries every descent ends at a match, and the
    /// walk between two matches climbs and descends like a search, so k matches cost O((k + 1) log n) expected.
    /// </para>
    /// <para>
    /// It returns between links, never part way down one, so the state it keeps is a node and a budget. Resuming from
    /// any node at its top level is a valid walk, so a value changed between calls is simply seen as it is now.
    /// </para>
    /// </remarks>
    internal readonly SkipListSlot<TKey, TValue>[]? NextMatch(ref SkipListSlot<TKey, TValue>[]? x, ref int budget, Predicate<TValue> predicate)
    {
        Debug.Assert(TAug.IsEnabled);
        SkipListSlot<TKey, TValue>[]? node = x;
        if (node is null)
        {
            return null;
        }

        int remaining = budget;
        int level = ReferenceEquals(node, _head) ? _level - 1 : node.Length - 1;
        while (true)
        {
            Debug.Assert(remaining > 0);
            ref SkipListSlot<TKey, TValue> link = ref SlotAt(node, level);
            if (ReferenceEquals(node, _head) && (level == 0 || link.Width == 1))
            {
                // A head link to the first node covers no entry, and its summary is the identity, which the
                // predicate need not handle: step onto the first node instead.
                node = _head[0].Next!;
                remaining--;
                level = node.Length - 1;
                continue;
            }

            if (link.Width > remaining)
            {
                level--; // terminates: a level-0 link spans one entry, and remaining is at least one
                continue;
            }

            bool possible = predicate(link.Value); // at level 0, the entry's own value
            if (level > 0 && possible)
            {
                level--;
                continue;
            }

            // Either a ruled-out link to jump past, or an entry, which the walk leaves behind either way.
            SkipListSlot<TKey, TValue>[] from = node;
            remaining -= link.Width;
            SkipListSlot<TKey, TValue>[]? next = remaining == 0 ? null : link.Next;
            if (possible)
            {
                x = next;
                budget = remaining;
                return from;
            }

            if (next is null)
            {
                x = null;
                budget = 0;
                return null;
            }

            node = next;
            level = node.Length - 1;
        }
    }

    /// <summary>
    /// Folds <paramref name="count"/> values starting at <paramref name="x"/>, taking at each node its highest link
    /// that doesn't pass the end of the range. O(log n) expected, by the same argument as a search path.
    /// </summary>
    private static TValue FoldForward(SkipListSlot<TKey, TValue>[] x, int count)
    {
        Debug.Assert(count > 0);
        TValue fold = TAug.Identity;
        bool first = true;
        while (true)
        {
            int level = x.Length - 1;
            while (SlotAt(x, level).Width > count)
            {
                level--; // terminates: a level-0 link spans one entry
            }

            ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, level);
            fold = first ? link.Value : TAug.Combine(fold, link.Value);
            first = false;
            count -= link.Width;
            if (count == 0)
            {
                return fold;
            }

            x = link.Next!;
        }
    }

    /// <summary>
    /// Folds the values from <paramref name="x"/> through the last node whose key does not order after
    /// <paramref name="upperKey"/>, taking at each node its highest link whose next key is still within the bound.
    /// O(log n) expected, by the same argument as <see cref="FoldForward"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="x"/>'s key must be within the bound, and some later key must not be, so a link to the end
    /// always runs past the bound. A link on level i covers <paramref name="x"/> up to, not including, its next node, so
    /// it fits when that node's key, which the slot keeps a copy of, is within the bound. When it doesn't, every node
    /// inside the link has height at most i, so the levels tried only fall until the walk moves on. The nearest node
    /// found past the bound is remembered, so a lower link to the same node is refused without a comparison.
    /// </remarks>
    private readonly TValue FoldThrough(SkipListSlot<TKey, TValue>[] x, TKey upperKey)
    {
        TValue fold = TAug.Identity;
        bool first = true;
        int level = x.Length - 1;

        // The nearest node known to lie past the bound. Lower links often lead to the same node, and need no
        // comparison to be refused.
        SkipListSlot<TKey, TValue>[]? beyond = null;
        while (true)
        {
            ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, level);
            if (level > 0)
            {
                SkipListSlot<TKey, TValue>[]? to = link.Next;
                if (to is null || ReferenceEquals(to, beyond))
                {
                    level--;
                }
                else if (Compare(link.Key, upperKey) > 0)
                {
                    beyond = to;
                    level--;
                }
                else
                {
                    fold = first ? link.Value : TAug.Combine(fold, link.Value);
                    first = false;
                    x = to;
                    level = x.Length - 1;
                }

                continue;
            }

            // Level 0: x itself is within the bound; take its value and stop at the first key past the bound.
            fold = first ? link.Value : TAug.Combine(fold, link.Value);
            first = false;
            SkipListSlot<TKey, TValue>[]? next = link.Next;
            if (next is null || ReferenceEquals(next, beyond) || Compare(SlotAt(next, 0).Key, upperKey) > 0)
            {
                return fold;
            }

            x = next;
            level = x.Length - 1;
        }
    }

    private static void ValidatePredicate(Predicate<TValue> predicate)
    {
        if (!predicate(TAug.Identity))
        {
            ThrowHelper.ThrowPredicateRejectsIdentity();
        }
    }

    #endregion

    #region By-reference access

    // A write through one of these references would skip recomputing summaries, so they are for lists without
    // augmentation only.

    internal readonly ref TValue GetValueRefOrNullRef(TKey key)
    {
        Debug.Assert(!TAug.IsEnabled);
        SkipListSlot<TKey, TValue>[]? node = FindNode(key);
        if (node is null)
        {
            return ref Unsafe.NullRef<TValue>();
        }

        return ref node[0].Value;
    }

    internal ref TValue? GetValueRefOrAddDefault(TKey key, out bool exists)
    {
        Debug.Assert(!TAug.IsEnabled);
        ThrowHelper.ThrowIfNull(key, nameof(key));

        SkipListSlot<TKey, TValue>[]?[] update = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        if (FindPredecessorsOrMatch(key, update, ranks) is { } match)
        {
            Array.Clear(update, 0, _level);
            exists = true;
            return ref match[0].Value!;
        }

        SkipListSlot<TKey, TValue>[] node = NewNode(key, default!);
        InsertAfterPredecessors(node, update, ranks);
        exists = false;
        return ref node[0].Value!;
    }

    internal readonly ref TValue GetValueRefAtIndex(int index)
    {
        Debug.Assert(!TAug.IsEnabled);
        ValidateIndex(index);
        return ref NodeAt(index)[0].Value;
    }

    #endregion

    #region Core algorithms

    /// <summary>Finds the node with an equal key, stopping as soon as a cached key matches.</summary>
    private readonly SkipListSlot<TKey, TValue>[]? FindNode(TKey key)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        SkipListSlot<TKey, TValue>[] x = _head;
        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
                if (link.Next is null)
                {
                    break;
                }

                int c = Compare(link.Key, key);
                if (c >= 0)
                {
                    if (c == 0)
                    {
                        return link.Next;
                    }

                    break;
                }

                x = link.Next;
            }
        }

        while (SlotAt(x, 0).Next is { } next)
        {
            int c = Compare(SlotAt(next, 0).Key, key);
            if (c >= 0)
            {
                return c == 0 ? next : null;
            }

            x = next;
        }

        return null;
    }

    /// <summary>
    /// Finds, on every level, the last node whose key orders before <paramref name="key"/>, recording each
    /// node and its index. Returns the level-0 predecessor; the head has index -1.
    /// </summary>
    private readonly SkipListSlot<TKey, TValue>[] FindPredecessors(TKey key, SkipListSlot<TKey, TValue>[]?[] update, Span<int> ranks)
    {
        SkipListSlot<TKey, TValue>[] x = _head;
        int rank = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Key, key) >= 0)
                {
                    break;
                }

                rank += link.Width;
                x = link.Next;
            }

            update[i] = x;
            ranks[i] = rank;
        }

        while (SlotAt(x, 0).Next is { } next && Compare(SlotAt(next, 0).Key, key) < 0)
        {
            rank++;
            x = next;
        }

        update[0] = x;
        ranks[0] = rank;
        return x;
    }

    /// <summary>
    /// The search for an insertion: like <see cref="FindPredecessors"/>, but returns the node with an equal key
    /// as soon as it is seen (often on an upper level, through a cached key), leaving the path incomplete.
    /// Returns <see langword="null"/>, with the full path recorded, when the key is absent.
    /// </summary>
    private readonly SkipListSlot<TKey, TValue>[]? FindPredecessorsOrMatch(TKey key, SkipListSlot<TKey, TValue>[]?[] update, Span<int> ranks)
    {
        SkipListSlot<TKey, TValue>[] x = _head;
        int rank = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
                if (link.Next is null)
                {
                    break;
                }

                int c = Compare(link.Key, key);
                if (c >= 0)
                {
                    if (c == 0)
                    {
                        return link.Next;
                    }

                    break;
                }

                rank += link.Width;
                x = link.Next;
            }

            update[i] = x;
            ranks[i] = rank;
        }

        while (SlotAt(x, 0).Next is { } next)
        {
            int c = Compare(SlotAt(next, 0).Key, key);
            if (c >= 0)
            {
                if (c == 0)
                {
                    return next;
                }

                break;
            }

            rank++;
            x = next;
        }

        update[0] = x;
        ranks[0] = rank;
        return null;
    }

    /// <summary>
    /// Returns the last node whose key orders before <paramref name="key"/> (or, when
    /// <paramref name="inclusive"/>, does not order after it), and its index; the head has index -1.
    /// </summary>
    private readonly SkipListSlot<TKey, TValue>[] Locate(TKey key, bool inclusive, out int rank)
    {
        int limit = inclusive ? 1 : 0;
        SkipListSlot<TKey, TValue>[] x = _head;
        int r = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Key, key) >= limit)
                {
                    break;
                }

                r += link.Width;
                x = link.Next;
            }
        }

        while (SlotAt(x, 0).Next is { } next && Compare(SlotAt(next, 0).Key, key) < limit)
        {
            r++;
            x = next;
        }

        rank = r;
        return x;
    }

    /// <summary>Finds, on every level, the last node whose index is less than <paramref name="index"/>.</summary>
    private readonly SkipListSlot<TKey, TValue>[] FindPredecessorsAt(int index, SkipListSlot<TKey, TValue>[]?[] update, Span<int> ranks)
    {
        SkipListSlot<TKey, TValue>[] x = _head;
        int position = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
                if (link.Next is null || position + link.Width >= index)
                {
                    break;
                }

                position += link.Width;
                x = link.Next;
            }

            update[i] = x;
            ranks[i] = position;
        }

        while (position < index - 1)
        {
            x = x[0].Next!;
            position++;
        }

        update[0] = x;
        ranks[0] = position;
        return x;
    }

    private readonly SkipListSlot<TKey, TValue>[] NodeAt(int index)
    {
        Debug.Assert((uint)index < (uint)_count);
        if (index == _count - 1)
        {
            return _head[0].Prev!;
        }

        SkipListSlot<TKey, TValue>[] x = _head;
        int position = -1;
        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref SkipListSlot<TKey, TValue> link = ref SlotAt(x, i);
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

    private void InsertAfterPredecessors(SkipListSlot<TKey, TValue>[] node, SkipListSlot<TKey, TValue>[]?[] update, Span<int> ranks)
    {
        int level = node.Length;
        int rank0 = ranks[0]; // the new node will sit at index rank0 + 1
        TKey key = node[0].Key;

        if (level > _level)
        {
            for (int i = _level; i < level; i++)
            {
                update[i] = _head;
                ranks[i] = -1;
                _head[i] = new SkipListSlot<TKey, TValue> { Width = _count + 1 };
            }

            _level = level;
        }

        for (int i = 1; i < level; i++)
        {
            ref SkipListSlot<TKey, TValue> pred = ref update[i]![i];
            ref SkipListSlot<TKey, TValue> link = ref node[i];
            link.Next = pred.Next;
            link.Key = pred.Key;
            link.Width = pred.Width - (rank0 - ranks[i]);
            pred.Next = node;
            pred.Key = key;
            pred.Width = rank0 - ranks[i] + 1;
        }

        for (int i = level; i < _level; i++)
        {
            update[i]![i].Width++;
        }

        SkipListSlot<TKey, TValue>[] before = update[0]!;
        SkipListSlot<TKey, TValue>[]? after = before[0].Next;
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

        _count++;
        _version++;

        if (TAug.IsEnabled)
        {
            for (int i = 1; i < _level; i++)
            {
                SkipListSlot<TKey, TValue>[] pred = update[i]!;
                if (i < level)
                {
                    node[i].Prev = pred;
                    SetBackLink(node[i].Next, i, node);
                    Recompute(pred, i);
                    Recompute(node, i);
                }
                else
                {
                    Recompute(pred, i); // the link that now spans the new node
                }
            }

            RefreshTotal();
        }

        Array.Clear(update, 0, _level);
    }

    private void Unlink(SkipListSlot<TKey, TValue>[] node, SkipListSlot<TKey, TValue>[]?[] update)
    {
        for (int i = 1; i < _level; i++)
        {
            ref SkipListSlot<TKey, TValue> pred = ref update[i]![i];
            if (ReferenceEquals(pred.Next, node))
            {
                ref SkipListSlot<TKey, TValue> link = ref node[i];
                pred.Width += link.Width - 1;
                pred.Next = link.Next;
                pred.Key = link.Key;
                if (TAug.IsEnabled)
                {
                    SetBackLink(link.Next, i, update[i]!);
                }
            }
            else
            {
                pred.Width--;
            }
        }

        SkipListSlot<TKey, TValue>[] before = node[0].Prev!;
        SkipListSlot<TKey, TValue>[]? after = node[0].Next;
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
        _count--;
        _version++;
        TrimLevels();
        if (TAug.IsEnabled)
        {
            RecomputePath(update);
        }

        Array.Clear(update, 0, oldLevel);
    }

    /// <summary>
    /// Removes the <paramref name="count"/> nodes that follow <paramref name="pred"/>, given the predecessors
    /// and their indexes on every level. O(levels + count). Removing every node is left to <see cref="Clear"/>.
    /// </summary>
    private void SpliceOut(SkipListSlot<TKey, TValue>[] pred, int count, SkipListSlot<TKey, TValue>[]?[] update, Span<int> ranks)
    {
        Debug.Assert(count > 0 && count < _count);
        int end = ranks[0] + 1 + count; // old index of the first node that survives

        // On each upper level, skip every node whose index falls inside the removed range.
        // The total work is proportional to the number of removed nodes.
        for (int i = 1; i < _level; i++)
        {
            ref SkipListSlot<TKey, TValue> link = ref update[i]![i];
            SkipListSlot<TKey, TValue>[]? next = link.Next;
            TKey nextKey = link.Key;
            int position = ranks[i] + link.Width;
            while (next is not null && position < end)
            {
                ref SkipListSlot<TKey, TValue> skipped = ref next[i];
                position += skipped.Width;
                nextKey = skipped.Key;
                next = skipped.Next;
            }

            link.Next = next;
            link.Key = nextKey;
            link.Width = position - ranks[i] - count;
            if (TAug.IsEnabled)
            {
                SetBackLink(next, i, update[i]!);
            }
        }

        SkipListSlot<TKey, TValue>[] last = pred;
        for (int k = 0; k < count; k++)
        {
            last = last[0].Next!;
        }

        SkipListSlot<TKey, TValue>[]? successor = last[0].Next;
        pred[0].Next = successor;
        if (successor is null)
        {
            _head[0].Prev = pred;
        }
        else
        {
            successor[0].Prev = pred;
        }

        int oldLevel = _level;
        _count -= count;
        _version++;
        TrimLevels();
        if (TAug.IsEnabled)
        {
            RecomputePath(update);
        }

        Array.Clear(update, 0, oldLevel);
    }

    private void TrimLevels()
    {
        while (_level > 1 && _head[_level - 1].Next is null)
        {
            if (TAug.IsEnabled)
            {
                _head[_level - 1] = default; // drop the summary and back link of a level no longer in use
            }

            _level--;
        }
    }

    private void MergeSorted(KeyValuePair<TKey, TValue>[] sorted)
    {
        int existingCount = _count;
        SkipListSlot<TKey, TValue>[][] nodes = ArrayPool<SkipListSlot<TKey, TValue>[]>.Shared.Rent(existingCount + sorted.Length);
        try
        {
            int k = 0;
            int j = 0;
            SkipListSlot<TKey, TValue>[]? existing = _head[0].Next;
            while (j < sorted.Length)
            {
                if (existing is not null)
                {
                    int c = Compare(existing[0].Key, sorted[j].Key);
                    if (c == 0)
                    {
                        ThrowHelper.ThrowDuplicateKey(sorted[j].Key);
                    }

                    if (c < 0)
                    {
                        nodes[k++] = existing;
                        existing = existing[0].Next;
                        continue;
                    }
                }

                nodes[k++] = NewNode(sorted[j].Key, sorted[j].Value);
                j++;
            }

            for (; existing is not null; existing = existing[0].Next)
            {
                nodes[k++] = existing;
            }

            LinkSorted(nodes, k);
        }
        finally
        {
            ArrayPool<SkipListSlot<TKey, TValue>[]>.Shared.Return(nodes, clearArray: true);
        }
    }

    /// <summary>Rebuilds every level from nodes that are already in key order, keeping each node's height. O(count).</summary>
    private void LinkSorted(SkipListSlot<TKey, TValue>[][] nodes, int count)
    {
        SkipListSlot<TKey, TValue>[]?[] last = _update ??= new SkipListSlot<TKey, TValue>[]?[MaxLevel];
        Span<int> lastPosition = stackalloc int[MaxLevel];
        for (int i = 0; i < MaxLevel; i++)
        {
            last[i] = _head;
            lastPosition[i] = -1;
        }

        int maxLevel = 1;
        SkipListSlot<TKey, TValue>[] previous = _head;
        for (int position = 0; position < count; position++)
        {
            SkipListSlot<TKey, TValue>[] node = nodes[position];
            node[0].Prev = previous;
            previous[0].Next = node;
            previous = node;

            int level = node.Length;
            if (level > maxLevel)
            {
                maxLevel = level;
            }

            for (int i = 1; i < level; i++)
            {
                ref SkipListSlot<TKey, TValue> link = ref last[i]![i];
                link.Next = node;
                link.Key = node[0].Key;
                link.Width = position - lastPosition[i];
                if (TAug.IsEnabled)
                {
                    node[i].Prev = last[i];
                }

                last[i] = node;
                lastPosition[i] = position;
            }
        }

        previous[0].Next = null;
        _head[0].Prev = previous;

        for (int i = 1; i < maxLevel; i++)
        {
            ref SkipListSlot<TKey, TValue> link = ref last[i]![i];
            link.Next = null;
            link.Key = default!;
            link.Width = count - lastPosition[i];
            if (TAug.IsEnabled)
            {
                _head[i].Prev = last[i];
            }
        }

        // Drop stale links on head levels that are no longer in use.
        Array.Clear(_head, maxLevel, MaxLevel - maxLevel);

        _count = count;
        _level = maxLevel;
        _version++;
        Array.Clear(last);

        if (TAug.IsEnabled)
        {
            // Bottom up, so each level folds summaries that are already right: O(count) combines in all.
            for (int i = 1; i < maxLevel; i++)
            {
                for (SkipListSlot<TKey, TValue>[]? x = _head; x is not null; x = x[i].Next)
                {
                    Recompute(x, i);
                }
            }

            RefreshTotal();
        }
    }

    #region Augmentation

    /// <summary>Puts the head's identity value and the total back to an empty list's state.</summary>
    private void ResetAugmentation()
    {
        if (TAug.IsEnabled)
        {
            _head[0].Value = TAug.Identity;
            _total = TAug.Identity;
        }
    }

    /// <summary>
    /// Recomputes the summary of <paramref name="x"/>'s link on <paramref name="level"/> from the links one level
    /// down that it spans. The summaries one level down must already be right. About 1/p combines on average.
    /// </summary>
    private static void Recompute(SkipListSlot<TKey, TValue>[] x, int level)
    {
        Debug.Assert(TAug.IsEnabled && level > 0);
        int below = level - 1;
        SkipListSlot<TKey, TValue>[]? end = x[level].Next;
        TValue summary = x[below].Value;
        for (SkipListSlot<TKey, TValue>[]? y = x[below].Next; !ReferenceEquals(y, end); y = SlotAt(y, below).Next)
        {
            Debug.Assert(y is not null, "A link's target must be reachable one level down.");
            summary = TAug.Combine(summary, SlotAt(y, below).Value);
        }

        x[level].Value = summary;
    }

    /// <summary>
    /// After a value or the nodes under a search path change, recomputes, bottom up, the one link per level
    /// that covers the change: <paramref name="update"/>[i]'s.
    /// </summary>
    private void RecomputePath(SkipListSlot<TKey, TValue>[]?[] update)
    {
        for (int i = 1; i < _level; i++)
        {
            Recompute(update[i]!, i);
        }

        RefreshTotal();
    }

    /// <summary>
    /// After <paramref name="node"/>'s value changes, recomputes every link that spans it: its own links up to
    /// its height, then the predecessors' links above. <paramref name="update"/> holds the strict predecessors.
    /// </summary>
    private void RecomputeSpans(SkipListSlot<TKey, TValue>[] node, SkipListSlot<TKey, TValue>[]?[] update)
    {
        for (int i = 1; i < _level; i++)
        {
            Recompute(i < node.Length ? node : update[i]!, i);
        }

        RefreshTotal();
    }

    /// <summary>Folds the top level's links into the cached total. Expected O(1): the top level holds few nodes.</summary>
    private void RefreshTotal()
    {
        int top = _level - 1;
        TValue total = _head[top].Value;
        for (SkipListSlot<TKey, TValue>[]? x = _head[top].Next; x is not null; x = SlotAt(x, top).Next)
        {
            total = TAug.Combine(total, SlotAt(x, top).Value);
        }

        _total = total;
    }

    /// <summary>Records that <paramref name="from"/>'s link on <paramref name="level"/> points to <paramref name="target"/>; null means the end.</summary>
    private readonly void SetBackLink(SkipListSlot<TKey, TValue>[]? target, int level, SkipListSlot<TKey, TValue>[] from)
    {
        (target ?? _head)[level].Prev = from;
    }

    #endregion

    private SkipListSlot<TKey, TValue>[] NewNode(TKey key, TValue value)
    {
        var node = new SkipListSlot<TKey, TValue>[_levels.Next()];
        node[0].Key = key;
        node[0].Value = value;
        node[0].Width = 1;
        return node;
    }

    /// <summary>
    /// Returns a node's slot for a level without a bounds check. Only for the search loops, where the
    /// structure guarantees the level is in range: a node reached on level i has height greater than i.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref SkipListSlot<TKey, TValue> SlotAt(SkipListSlot<TKey, TValue>[] node, int level)
    {
        Debug.Assert((uint)level < (uint)node.Length);
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(node), level);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly int Compare(TKey x, TKey y) =>
        _comparer.Compare(x, y);

    private readonly bool TryGetEntry(SkipListSlot<TKey, TValue>[]? node, out KeyValuePair<TKey, TValue> entry)
    {
        if (node is null || ReferenceEquals(node, _head))
        {
            entry = default;
            return false;
        }

        entry = Entry(node);
        return true;
    }

    /// <summary>Returns <see langword="true"/> if every key is less than the next; throws on two adjacent equal keys.</summary>
    private readonly bool IsStrictlySorted(KeyValuePair<TKey, TValue>[] items)
    {
        for (int k = 1; k < items.Length; k++)
        {
            int c = Compare(items[k - 1].Key, items[k].Key);
            if (c > 0)
            {
                return false;
            }

            if (c == 0)
            {
                ThrowHelper.ThrowDuplicateKey(items[k].Key);
            }
        }

        return true;
    }

    #endregion

    #region Validation helpers

    private readonly void ValidateIndex(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }
    }

    private readonly void ValidateBounds(TKey lowerKey, TKey upperKey)
    {
        ThrowHelper.ThrowIfNull(lowerKey, nameof(lowerKey));
        ThrowHelper.ThrowIfNull(upperKey, nameof(upperKey));

        if (Compare(lowerKey, upperKey) > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(lowerKey), nameof(upperKey));
        }
    }

    #endregion

    #region Diagnostics

    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal readonly void CheckInvariants()
    {
        var positions = new Dictionary<SkipListSlot<TKey, TValue>[], int>(ReferenceEqualityComparer.Instance);
        var heightCounts = new int[MaxLevel + 1];

        Require(_head.Length == MaxLevel, "Head has the wrong number of levels.");
        Require(_level >= 1 && _level <= MaxLevel, "Level out of range.");

        // Level 0: strict key order, back links, count and heights.
        SkipListSlot<TKey, TValue>[] previous = _head;
        int position = 0;
        for (SkipListSlot<TKey, TValue>[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            Require(ReferenceEquals(node[0].Prev, previous), $"Prev link broken at index {position}.");
            Require(node[0].Width == 1, $"Level-0 width is not 1 at index {position}.");
            Require(node.Length >= 1 && node.Length <= _level, $"Node at index {position} has height {node.Length}, level is {_level}.");
            Require(node[0].Key is not null, $"Null key at index {position}.");
            if (!ReferenceEquals(previous, _head))
            {
                Require(Compare(previous[0].Key, node[0].Key) < 0, $"Keys not strictly increasing at index {position}.");
            }

            heightCounts[node.Length]++;
            positions.Add(node, position++);
            previous = node;
        }

        Require(position == _count, $"Count is {_count} but level 0 holds {position} nodes.");
        Require(ReferenceEquals(_head[0].Prev, previous), "Head's Prev is not the last node.");
        Require(_level == 1 || _head[_level - 1].Next is not null, "Top level is empty.");
        for (int i = _level; i < MaxLevel; i++)
        {
            Require(_head[i].Next is null, $"Head level {i} is above the list level but still linked.");
            Require(_head[i].Prev is null, $"Head level {i} is above the list level but keeps a back link.");
        }

        var values = EqualityComparer<TValue>.Default;
        if (TAug.IsEnabled)
        {
            Require(values.Equals(_head[0].Value, TAug.Identity), "Head's level-0 value is not the identity.");
        }
        else
        {
            Require(values.Equals(_head[0].Value, default!), "Head's level-0 value is set without augmentation.");
        }

        // Upper levels: widths match index differences, cached keys match targets,
        // and every tall-enough node is linked.
        var equality = EqualityComparer<TKey>.Default;
        for (int i = 1; i < _level; i++)
        {
            int expected = 0;
            for (int h = i + 1; h <= MaxLevel; h++)
            {
                expected += heightCounts[h];
            }

            int seen = 0;
            SkipListSlot<TKey, TValue>[] x = _head;
            int from = -1;
            while (true)
            {
                SkipListSlot<TKey, TValue> link = x[i];
                if (TAug.IsEnabled)
                {
                    Require(values.Equals(link.Value, FoldBelow(x, i)), $"Level {i}: summary of the link from {from} is not the fold of level {i - 1}.");
                    Require(ReferenceEquals((link.Next ?? _head)[i].Prev, x), $"Level {i}: back link to the node at {from} is broken.");
                }
                else
                {
                    Require(link.Prev is null, $"Level {i}: back link set without augmentation at {from}.");
                    Require(values.Equals(link.Value, default!), $"Level {i}: summary set without augmentation at {from}.");
                }

                if (link.Next is null)
                {
                    Require(link.Width == _count - from, $"Level {i}: width to end is {link.Width}, expected {_count - from}.");
                    break;
                }

                Require(link.Next.Length > i, $"Level {i}: links to a node of height {link.Next.Length}.");
                Require(equality.Equals(link.Key, link.Next[0].Key), $"Level {i}: cached key does not match the node at index {positions[link.Next]}.");
                int to = positions[link.Next];
                Require(link.Width == to - from, $"Level {i}: width {link.Width} from {from} to {to}.");
                seen++;
                x = link.Next;
                from = to;
            }

            Require(seen == expected, $"Level {i}: {seen} nodes linked, {expected} expected.");
        }

        if (TAug.IsEnabled)
        {
            int top = _level - 1;
            TValue total = _head[top].Value;
            for (SkipListSlot<TKey, TValue>[]? x = _head[top].Next; x is not null; x = x[top].Next)
            {
                total = TAug.Combine(total, x[top].Value);
            }

            Require(values.Equals(_total, total), "Cached total is not the fold of the top level.");
        }
    }

    /// <summary>The fold of the level-(<paramref name="level"/> - 1) links that <paramref name="x"/>'s link on <paramref name="level"/> spans.</summary>
    private static TValue FoldBelow(SkipListSlot<TKey, TValue>[] x, int level)
    {
        int below = level - 1;
        SkipListSlot<TKey, TValue>[]? end = x[level].Next;
        TValue summary = x[below].Value;
        for (SkipListSlot<TKey, TValue>[]? y = x[below].Next; !ReferenceEquals(y, end); y = y[below].Next)
        {
            Require(y is not null, $"Level {level}: the link's target is not on level {below}.");
            summary = TAug.Combine(summary, y[below].Value);
        }

        return summary;
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Sorted dictionary", message);

    #endregion
}
