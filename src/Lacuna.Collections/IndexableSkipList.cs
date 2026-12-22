using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a collection of objects that is kept in sorted order and can be accessed
/// by value or by position (index), both in O(log n) expected time.
/// </summary>
/// <typeparam name="T">The type of elements in the list.</typeparam>
/// <remarks>
/// <para>
/// <see cref="IndexableSkipList{T}"/> is a probabilistic skip list in which every forward
/// link also records how many elements it skips (its <em>width</em>). The widths make it an
/// order-statistic structure: as well as the usual sorted-collection operations it can return
/// the element at a given index, the index of a value, and the number of elements in a range,
/// all in O(log n) expected time. <see cref="SortedSet{T}"/> needs O(n) for the same
/// positional queries, and <see cref="SortedList{TKey, TValue}"/> needs O(n) to insert or remove.
/// </para>
/// <para>
/// Duplicates are allowed by default; equal elements are kept in the order they were added.
/// Pass <see langword="false"/> for <c>allowDuplicates</c> to get set semantics, in which
/// <see cref="Add(T)"/> returns <see langword="false"/> for an element that is already present.
/// </para>
/// <para>
/// Because the list orders its own elements, the <see cref="IList{T}"/> members that would place an
/// element at a chosen position (<see cref="IList{T}.Insert"/> and the indexer setter) throw
/// <see cref="NotSupportedException"/>.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the list,
/// as with the other generic collections.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class IndexableSkipList<T> : IList<T>, IReadOnlyList<T>, ICollection
{
    /// <summary>The maximum number of levels; see <see cref="SkipListLevels"/>.</summary>
    internal const int MaxLevel = SkipListLevels.MaxLevel;

    // Node layout
    // -----------
    // A node is a single Slot[] whose length is the node's height, so each element costs one
    // allocation and a search touches one object per step.
    //   node[0]       Next/Prev: level-0 links. Value: the element. Width: always 1.
    //   node[i], i>0  Next/Width: the level-i link. Value: a copy of Next's element, so a search can
    //                 decide whether to move forward without loading the next node.
    // The head is a Slot[MaxLevel]; head[0].Prev is the last node (the head itself when empty).

    private readonly OrderComparer<T> _comparer;
    private readonly bool _allowDuplicates;
    private readonly Slot[] _head;

    /// <summary>Scratch array of per-level predecessors, reused to avoid allocating on every update.</summary>
    private Slot[]?[]? _update;
    private int _count;
    private int _level = 1;
    private int _version;
    private SkipListLevels _levels = SkipListLevels.Create();

    #region Constructors

    /// <summary>
    /// Initializes a new, empty instance that uses the default comparer and allows duplicates.
    /// </summary>
    public IndexableSkipList()
        : this(comparer: null, allowDuplicates: true)
    {
    }

    /// <summary>
    /// Initializes a new, empty instance that uses the specified comparer and duplicate policy.
    /// </summary>
    /// <param name="comparer">The comparer to order elements with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="allowDuplicates">
    /// <see langword="true"/> to keep elements that compare equal to one already in the list;
    /// <see langword="false"/> to reject them (set semantics).
    /// </param>
    /// <remarks>Both parameters are optional, so name the one you need: <c>new IndexableSkipList&lt;int&gt;(allowDuplicates: false)</c>.</remarks>
    public IndexableSkipList(IComparer<T>? comparer = null, bool allowDuplicates = true)
    {
        _comparer = new OrderComparer<T>(comparer);
        _allowDuplicates = allowDuplicates;
        _head = new Slot[MaxLevel];
        _head[0].Prev = _head;
    }

    /// <summary>
    /// Initializes a new instance that contains the elements of the specified collection and
    /// uses the specified comparer and duplicate policy.
    /// </summary>
    /// <param name="collection">The elements to copy into the new list.</param>
    /// <param name="comparer">The comparer to order elements with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="allowDuplicates">
    /// <see langword="true"/> to keep elements that compare equal to one already in the list;
    /// <see langword="false"/> to keep only the first of each group of equal elements.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <remarks>Runs in O(n) when <paramref name="collection"/> is already sorted, otherwise O(n log n).</remarks>
    public IndexableSkipList(IEnumerable<T> collection, IComparer<T>? comparer = null, bool allowDuplicates = true)
        : this(comparer, allowDuplicates)
    {
        ArgumentNullException.ThrowIfNull(collection);
        AddRange(collection);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements in the list.</summary>
    public int Count => _count;

    /// <summary>Gets the comparer that orders the elements.</summary>
    public IComparer<T> Comparer => _comparer.Comparer;

    /// <summary>Gets a value that indicates whether elements that compare equal may both be kept.</summary>
    public bool AllowDuplicates => _allowDuplicates;

    /// <summary>
    /// Gets the smallest element, or the default value of <typeparamref name="T"/> if the list is empty.
    /// O(1).
    /// </summary>
    /// <remarks>Matches <see cref="SortedSet{T}.Min"/>. Check <see cref="Count"/> first if the default value is a valid element.</remarks>
    public T? Min => _count == 0 ? default : _head[0].Next![0].Value;

    /// <summary>
    /// Gets the largest element, or the default value of <typeparamref name="T"/> if the list is empty.
    /// O(1).
    /// </summary>
    /// <remarks>Matches <see cref="SortedSet{T}.Max"/>. Check <see cref="Count"/> first if the default value is a valid element.</remarks>
    public T? Max => _count == 0 ? default : _head[0].Prev![0].Value;

    /// <summary>Gets the element at the specified index in sorted order. O(log n).</summary>
    /// <param name="index">The zero-based index of the element.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            return NodeAt(index)[0].Value;
        }
    }

    bool ICollection<T>.IsReadOnly => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    T IList<T>.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException(SR.PositionalWriteNotSupported);
    }

    #endregion

    #region Adding

    /// <summary>Adds an element in its sorted position. O(log n) expected.</summary>
    /// <param name="item">The element to add.</param>
    /// <returns>
    /// <see langword="true"/> if the element was added; <see langword="false"/> if duplicates are not
    /// allowed and an equal element is already present.
    /// </returns>
    public bool Add(T item)
    {
        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];

        // With duplicates, search past equal elements so that equal elements keep insertion order.
        Slot[] pred = FindPredecessors(item, inclusive: _allowDuplicates, update, ranks);

        if (!_allowDuplicates && pred[0].Next is { } next && Compare(next[0].Value, item) == 0)
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        InsertAfterPredecessors(NewNode(item), update, ranks);
        return true;
    }

    void ICollection<T>.Add(T item) => Add(item);

    /// <summary>Adds the elements of the specified collection in their sorted positions.</summary>
    /// <param name="collection">The elements to add.</param>
    /// <returns>The number of elements added. Without duplicates this can be fewer than the number supplied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Large batches are sorted and merged into the list in one O(n + m) pass (plus O(m log m) to sort
    /// the batch if it is not already in order); small batches are added one at a time. If the comparer
    /// throws, the list is left unchanged by a merged batch, or holds the elements added before the
    /// failure otherwise.
    /// </remarks>
    public int AddRange(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);

        T[] items = collection.ToArray();
        if (items.Length == 0)
        {
            return 0;
        }

        // Adding m items one by one costs about m log n comparisons; merging costs about n + m.
        bool merge = _count == 0 || (long)items.Length * BitOperations.Log2((uint)_count) >= _count;
        if (!merge)
        {
            int added = 0;
            foreach (T item in items)
            {
                if (Add(item))
                {
                    added++;
                }
            }

            return added;
        }

        if (!IsSorted(items))
        {
            // Stable, so that equal elements keep the order in which they were supplied.
            items = [.. items.Order(_comparer.Comparer)];
        }

        return MergeSorted(items);
    }

    #endregion

    #region Removing

    /// <summary>Removes the first occurrence of an element. O(log n) expected.</summary>
    /// <param name="item">The element to remove.</param>
    /// <returns><see langword="true"/> if an element was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(T item)
    {
        if (_count == 0)
        {
            return false;
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessors(item, inclusive: false, update, ranks);

        Slot[]? target = pred[0].Next;
        if (target is null || Compare(target[0].Value, item) != 0)
        {
            Array.Clear(update, 0, _level);
            return false;
        }

        Unlink(target, update);
        return true;
    }

    /// <summary>Removes the element at the specified index. O(log n) expected.</summary>
    /// <param name="index">The zero-based index of the element to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
    /// </exception>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessorsAt(index, update, ranks);
        Unlink(pred[0].Next!, update);
    }

    /// <summary>Removes a range of elements. O(log n + count) expected.</summary>
    /// <param name="index">The zero-based index of the first element to remove.</param>
    /// <param name="count">The number of elements to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    public void RemoveRange(int index, int count)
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

        Slot[]?[] update = _update ??= new Slot[]?[MaxLevel];
        Span<int> ranks = stackalloc int[MaxLevel];
        Slot[] pred = FindPredecessorsAt(index, update, ranks);
        int end = index + count; // old position of the first element that survives

        // On each upper level, skip every node whose position falls inside the removed range.
        // The total work is proportional to the number of removed nodes.
        for (int i = 1; i < _level; i++)
        {
            ref Slot link = ref update[i]![i];
            Slot[]? next = link.Next;
            T nextValue = link.Value;
            int position = ranks[i] + link.Width;
            while (next is not null && position < end)
            {
                ref Slot skipped = ref next[i];
                position += skipped.Width;
                nextValue = skipped.Value;
                next = skipped.Next;
            }

            link.Next = next;
            link.Value = nextValue;
            link.Width = position - ranks[i] - count;
        }

        Slot[] last = pred;
        for (int k = 0; k < count; k++)
        {
            last = last[0].Next!;
        }

        Slot[]? successor = last[0].Next;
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
        Array.Clear(update, 0, oldLevel);
    }

    /// <summary>Removes every element between two values, inclusive. O(log n + k) expected, where k is the number removed.</summary>
    /// <param name="lowerValue">The lowest value to remove.</param>
    /// <param name="upperValue">The highest value to remove.</param>
    /// <returns>The number of elements removed.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerValue"/> is greater than <paramref name="upperValue"/>.</exception>
    public int RemoveBetween(T lowerValue, T upperValue)
    {
        ValidateBounds(lowerValue, upperValue);
        int start = LowerBound(lowerValue);
        int count = UpperBound(upperValue) - start;
        RemoveRange(start, count);
        return count;
    }

    /// <summary>Removes every element that matches the conditions defined by a predicate. O(n).</summary>
    /// <param name="match">The predicate that defines the elements to remove.</param>
    /// <returns>The number of elements removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="match"/> changed the list.</exception>
    public int RemoveAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (_count == 0)
        {
            return 0;
        }

        int version = _version;
        Slot[][] survivors = ArrayPool<Slot[]>.Shared.Rent(_count);
        try
        {
            int kept = 0;
            for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
            {
                bool remove = match(node[0].Value);
                if (version != _version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                if (!remove)
                {
                    survivors[kept++] = node;
                }
            }

            int removed = _count - kept;
            if (removed > 0)
            {
                LinkSorted(survivors, kept);
            }

            return removed;
        }
        finally
        {
            ArrayPool<Slot[]>.Shared.Return(survivors, clearArray: true);
        }
    }

    /// <summary>Removes all elements. O(1).</summary>
    public void Clear()
    {
        Array.Clear(_head);
        _head[0].Prev = _head;
        _count = 0;
        _level = 1;
        _version++;
    }

    #endregion

    #region Searching

    /// <summary>Determines whether the list contains an element. O(log n) expected.</summary>
    /// <param name="item">The element to locate.</param>
    /// <returns><see langword="true"/> if an equal element is present; otherwise <see langword="false"/>.</returns>
    public bool Contains(T item)
    {
        Slot[]? candidate = Locate(item, inclusive: false, out _)[0].Next;
        return candidate is not null && Compare(candidate[0].Value, item) == 0;
    }

    /// <summary>Returns the index of the first occurrence of an element. O(log n) expected.</summary>
    /// <param name="item">The element to locate.</param>
    /// <returns>The zero-based index of the first equal element, or -1 if there is none.</returns>
    public int IndexOf(T item)
    {
        Slot[] pred = Locate(item, inclusive: false, out int rank);
        Slot[]? candidate = pred[0].Next;
        return candidate is not null && Compare(candidate[0].Value, item) == 0 ? rank + 1 : -1;
    }

    /// <summary>Returns the index of the last occurrence of an element. O(log n) expected.</summary>
    /// <param name="item">The element to locate.</param>
    /// <returns>The zero-based index of the last equal element, or -1 if there is none.</returns>
    public int LastIndexOf(T item)
    {
        Slot[] pred = Locate(item, inclusive: true, out int rank);
        return rank >= 0 && Compare(pred[0].Value, item) == 0 ? rank : -1;
    }

    /// <summary>Searches for an element and returns its index, in the style of <see cref="List{T}.BinarySearch(T)"/>. O(log n) expected.</summary>
    /// <param name="item">The element to locate.</param>
    /// <returns>
    /// The zero-based index of the first equal element, if found; otherwise a negative number that is the
    /// bitwise complement of the index of the first element that is larger than <paramref name="item"/>
    /// (or of <see cref="Count"/> if there is none).
    /// </returns>
    public int BinarySearch(T item)
    {
        Slot[] pred = Locate(item, inclusive: false, out int rank);
        Slot[]? candidate = pred[0].Next;
        return candidate is not null && Compare(candidate[0].Value, item) == 0 ? rank + 1 : ~(rank + 1);
    }

    /// <summary>Returns the index of the first element that is not less than a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <returns>
    /// The index of the first element greater than or equal to <paramref name="value"/>, or <see cref="Count"/>
    /// if there is none. This is also the number of elements less than <paramref name="value"/>.
    /// </returns>
    public int LowerBound(T value)
    {
        Locate(value, inclusive: false, out int rank);
        return rank + 1;
    }

    /// <summary>Returns the index of the first element that is greater than a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <returns>
    /// The index of the first element greater than <paramref name="value"/>, or <see cref="Count"/> if there is
    /// none. This is also the number of elements less than or equal to <paramref name="value"/>.
    /// </returns>
    public int UpperBound(T value)
    {
        Locate(value, inclusive: true, out int rank);
        return rank + 1;
    }

    /// <summary>Returns the number of elements equal to a value. O(log n) expected.</summary>
    /// <param name="item">The value to count.</param>
    /// <returns>The number of elements that compare equal to <paramref name="item"/>.</returns>
    public int CountOf(T item) => _allowDuplicates ? UpperBound(item) - LowerBound(item) : Contains(item) ? 1 : 0;

    /// <summary>Returns the number of elements between two values, inclusive. O(log n) expected.</summary>
    /// <param name="lowerValue">The lowest value to count.</param>
    /// <param name="upperValue">The highest value to count.</param>
    /// <returns>The number of elements <c>e</c> with <paramref name="lowerValue"/> ≤ <c>e</c> ≤ <paramref name="upperValue"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerValue"/> is greater than <paramref name="upperValue"/>.</exception>
    public int CountBetween(T lowerValue, T upperValue)
    {
        ValidateBounds(lowerValue, upperValue);
        return UpperBound(upperValue) - LowerBound(lowerValue);
    }

    /// <summary>Searches for an element and returns the equal element held by the list, if any. O(log n) expected.</summary>
    /// <param name="equalValue">The value to search for.</param>
    /// <param name="actualValue">The first equal element in the list, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if an equal element was found; otherwise <see langword="false"/>.</returns>
    /// <remarks>Useful when the comparer only looks at part of the element, such as a key.</remarks>
    public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue)
    {
        Slot[]? candidate = Locate(equalValue, inclusive: false, out _)[0].Next;
        if (candidate is not null && Compare(candidate[0].Value, equalValue) == 0)
        {
            actualValue = candidate[0].Value;
            return true;
        }

        actualValue = default;
        return false;
    }

    /// <summary>Gets the largest element that is less than or equal to a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <param name="result">The element found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an element exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetFloor(T value, [MaybeNullWhen(false)] out T result) =>
        TryGetValue(Locate(value, inclusive: true, out _), out result);

    /// <summary>Gets the smallest element that is greater than or equal to a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <param name="result">The element found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an element exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetCeiling(T value, [MaybeNullWhen(false)] out T result) =>
        TryGetValue(Locate(value, inclusive: false, out _)[0].Next, out result);

    /// <summary>Gets the largest element that is strictly less than a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <param name="result">The element found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an element exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetPredecessor(T value, [MaybeNullWhen(false)] out T result) =>
        TryGetValue(Locate(value, inclusive: false, out _), out result);

    /// <summary>Gets the smallest element that is strictly greater than a value. O(log n) expected.</summary>
    /// <param name="value">The value to compare against.</param>
    /// <param name="result">The element found, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if such an element exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetSuccessor(T value, [MaybeNullWhen(false)] out T result) =>
        TryGetValue(Locate(value, inclusive: true, out _)[0].Next, out result);

    #endregion

    #region Ranges and copying

    /// <summary>Returns a new list that holds a copy of a range of elements. O(log n + count).</summary>
    /// <param name="index">The zero-based index of the first element to copy.</param>
    /// <param name="count">The number of elements to copy.</param>
    /// <returns>A new <see cref="IndexableSkipList{T}"/> with the same comparer and duplicate policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    public IndexableSkipList<T> GetRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);

        var result = new IndexableSkipList<T>(_comparer.Comparer, _allowDuplicates);
        if (count == 0)
        {
            return result;
        }

        var nodes = new Slot[count][];
        Slot[] source = NodeAt(index);
        for (int k = 0; k < count; k++)
        {
            nodes[k] = result.NewNode(source[0].Value);
            source = source[0].Next!;
        }

        result.LinkSorted(nodes, count);
        return result;
    }

    /// <summary>Copies all elements, in sorted order, to an array.</summary>
    /// <param name="array">The destination array.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(T[] array) => CopyTo(array, 0);

    /// <summary>Copies all elements, in sorted order, to an array starting at the specified index.</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(T[] array, int arrayIndex) => CopyTo(0, array, arrayIndex, _count);

    /// <summary>Copies a range of elements, in sorted order, to an array. O(log n + count).</summary>
    /// <param name="index">The zero-based index of the first element to copy.</param>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <param name="count">The number of elements to copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/>, <paramref name="arrayIndex"/> or <paramref name="count"/> is less than zero, or <paramref name="arrayIndex"/> is greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The range is not valid for the list, or the destination array is too small.</exception>
    public void CopyTo(int index, T[] array, int arrayIndex, int count)
    {
        CollectionHelpers.ValidateCopyToArguments(count, array, arrayIndex);
        CollectionHelpers.ValidateRange(index, count, _count);

        if (count == 0)
        {
            return;
        }

        Slot[]? node = NodeAt(index);
        for (int k = 0; k < count; k++)
        {
            array[arrayIndex + k] = node![0].Value;
            node = node[0].Next;
        }
    }

    void ICollection.CopyTo(Array array, int index)
    {
        CollectionHelpers.CopyTo(this, Count, array, index);
    }

    /// <summary>Copies the elements, in sorted order, to a new array. O(n).</summary>
    /// <returns>An array containing the elements of the list.</returns>
    public T[] ToArray()
    {
        if (_count == 0)
        {
            return [];
        }

        var array = new T[_count];
        int k = 0;
        for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            array[k++] = node[0].Value;
        }

        return array;
    }

    #endregion

    #region Unsupported IList<T> members

    void IList<T>.Insert(int index, T item) => throw new NotSupportedException(SR.PositionalWriteNotSupported);

    #endregion

    #region Core algorithms

    /// <summary>
    /// Finds, on every level, the last node that orders before <paramref name="value"/> (or, when
    /// <paramref name="inclusive"/>, the last node that does not order after it), recording each node
    /// and its index. Returns the level-0 predecessor; the head has index -1.
    /// </summary>
    private Slot[] FindPredecessors(T value, bool inclusive, Slot[]?[] update, Span<int> ranks)
    {
        int limit = inclusive ? 1 : 0;
        Slot[] x = _head;
        int rank = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                // The link caches the next node's value, so a "stop here" decision costs no memory hop.
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Value, value) >= limit)
                {
                    break;
                }

                rank += link.Width;
                x = link.Next;
            }

            update[i] = x;
            ranks[i] = rank;
        }

        while (SlotAt(x, 0).Next is { } next && Compare(SlotAt(next, 0).Value, value) < limit)
        {
            rank++;
            x = next;
        }

        update[0] = x;
        ranks[0] = rank;
        return x;
    }

    /// <summary>Same search as <see cref="FindPredecessors"/>, without recording the path.</summary>
    private Slot[] Locate(T value, bool inclusive, out int rank)
    {
        int limit = inclusive ? 1 : 0;
        Slot[] x = _head;
        int r = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref Slot link = ref SlotAt(x, i);
                if (link.Next is null || Compare(link.Value, value) >= limit)
                {
                    break;
                }

                r += link.Width;
                x = link.Next;
            }
        }

        while (SlotAt(x, 0).Next is { } next && Compare(SlotAt(next, 0).Value, value) < limit)
        {
            r++;
            x = next;
        }

        rank = r;
        return x;
    }

    /// <summary>Finds, on every level, the last node whose index is less than <paramref name="index"/>.</summary>
    private Slot[] FindPredecessorsAt(int index, Slot[]?[] update, Span<int> ranks)
    {
        Slot[] x = _head;
        int position = -1;

        for (int i = _level - 1; i >= 1; i--)
        {
            while (true)
            {
                ref Slot link = ref SlotAt(x, i);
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

    private Slot[] NodeAt(int index)
    {
        Debug.Assert((uint)index < (uint)_count);
        if (index == _count - 1)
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

    private void InsertAfterPredecessors(Slot[] node, Slot[]?[] update, Span<int> ranks)
    {
        int level = node.Length;
        int rank0 = ranks[0]; // the new node will sit at index rank0 + 1
        T value = node[0].Value;

        if (level > _level)
        {
            for (int i = _level; i < level; i++)
            {
                update[i] = _head;
                ranks[i] = -1;
                _head[i] = new Slot { Width = _count + 1 };
            }

            _level = level;
        }

        for (int i = 1; i < level; i++)
        {
            ref Slot pred = ref update[i]![i];
            ref Slot link = ref node[i];
            link.Next = pred.Next;
            link.Value = pred.Value;
            link.Width = pred.Width - (rank0 - ranks[i]);
            pred.Next = node;
            pred.Value = value;
            pred.Width = rank0 - ranks[i] + 1;
        }

        for (int i = level; i < _level; i++)
        {
            update[i]![i].Width++;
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

        _count++;
        _version++;
        Array.Clear(update, 0, _level);
    }

    private void Unlink(Slot[] node, Slot[]?[] update)
    {
        for (int i = 1; i < _level; i++)
        {
            ref Slot pred = ref update[i]![i];
            if (ReferenceEquals(pred.Next, node))
            {
                ref Slot link = ref node[i];
                pred.Width += link.Width - 1;
                pred.Next = link.Next;
                pred.Value = link.Value;
            }
            else
            {
                pred.Width--;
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
        _count--;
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

    /// <summary>Merges sorted values with the current elements, then relinks every level in one pass.</summary>
    private int MergeSorted(T[] sorted)
    {
        int existingCount = _count;
        Slot[][] nodes = ArrayPool<Slot[]>.Shared.Rent(existingCount + sorted.Length);
        try
        {
            int k = 0;
            int j = 0;
            Slot[]? existing = _head[0].Next;
            while (existing is not null || j < sorted.Length)
            {
                // Existing elements go before new elements that compare equal to them.
                if (j >= sorted.Length || (existing is not null && Compare(existing[0].Value, sorted[j]) <= 0))
                {
                    nodes[k++] = existing!;
                    existing = existing![0].Next;
                    continue;
                }

                T value = sorted[j++];
                if (!_allowDuplicates && k > 0 && Compare(nodes[k - 1][0].Value, value) == 0)
                {
                    continue;
                }

                nodes[k++] = NewNode(value);
            }

            LinkSorted(nodes, k);
            return k - existingCount;
        }
        finally
        {
            ArrayPool<Slot[]>.Shared.Return(nodes, clearArray: true);
        }
    }

    /// <summary>Rebuilds every level from nodes that are already in sorted order, keeping each node's height. O(count).</summary>
    private void LinkSorted(Slot[][] nodes, int count)
    {
        Slot[]?[] last = _update ??= new Slot[]?[MaxLevel];
        Span<int> lastPosition = stackalloc int[MaxLevel];
        for (int i = 0; i < MaxLevel; i++)
        {
            last[i] = _head;
            lastPosition[i] = -1;
        }

        int maxLevel = 1;
        Slot[] previous = _head;
        for (int position = 0; position < count; position++)
        {
            Slot[] node = nodes[position];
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
                ref Slot link = ref last[i]![i];
                link.Next = node;
                link.Value = node[0].Value;
                link.Width = position - lastPosition[i];
                last[i] = node;
                lastPosition[i] = position;
            }
        }

        previous[0].Next = null;
        _head[0].Prev = previous;

        for (int i = 1; i < maxLevel; i++)
        {
            ref Slot link = ref last[i]![i];
            link.Next = null;
            link.Value = default!;
            link.Width = count - lastPosition[i];
        }

        // Drop stale links on head levels that are no longer in use.
        Array.Clear(_head, maxLevel, MaxLevel - maxLevel);

        _count = count;
        _level = maxLevel;
        _version++;
        Array.Clear(last);
    }

    private Slot[] NewNode(T value)
    {
        var node = new Slot[_levels.Next()];
        node[0].Value = value;
        node[0].Width = 1;
        return node;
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
    private int Compare(T x, T y) =>
        _comparer.Compare(x, y);

    private bool TryGetValue(Slot[]? node, [MaybeNullWhen(false)] out T value)
    {
        if (node is null || ReferenceEquals(node, _head))
        {
            value = default;
            return false;
        }

        value = node[0].Value;
        return true;
    }

    private bool IsSorted(T[] items)
    {
        for (int k = 1; k < items.Length; k++)
        {
            if (Compare(items[k - 1], items[k]) > 0)
            {
                return false;
            }
        }

        return true;
    }

    #endregion

    #region Validation helpers

    private void ValidateBounds(T lowerValue, T upperValue)
    {
        if (Compare(lowerValue, upperValue) > 0)
        {
            ThrowHelper.ThrowLowerGreaterThanUpper(nameof(lowerValue), nameof(upperValue));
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

        /// <summary>Level 0: the element. Upper levels: a copy of <see cref="Next"/>'s element.</summary>
        internal T Value;

        /// <summary>Index of <see cref="Next"/> minus index of this node; a link to the end measures to index <c>Count</c>.</summary>
        internal int Width;
    }
}
