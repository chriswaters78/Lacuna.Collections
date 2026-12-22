using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a double-ended queue: a list that adds and removes elements at either end in amortized O(1), and
/// reads or writes any element by index in O(1).
/// </summary>
/// <typeparam name="T">The type of elements in the deque.</typeparam>
/// <remarks>
/// <para>
/// The elements live in one array used as a ring, as in <see cref="Queue{T}"/>, so either end can grow or shrink
/// without moving the others. It does what <see cref="Queue{T}"/>, <see cref="Stack{T}"/> and <see cref="List{T}"/>
/// each do at one end, at both ends, and without the allocation per element and the lack of indexing of
/// <see cref="LinkedList{T}"/>:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Both ends.</b> <see cref="AddFirst"/>, <see cref="AddLast"/>, <see cref="RemoveFirst"/>, <see cref="RemoveLast"/>
/// and the <c>Peek</c> and <c>Try</c> forms are amortized O(1).
/// </description></item>
/// <item><description>
/// <b>A list.</b> It implements <see cref="IList{T}"/>: the indexer is O(1), and <see cref="Insert"/>,
/// <see cref="RemoveAt"/> and <see cref="RemoveRange"/> move only the elements on the shorter side of the change,
/// so they cost O(min(index, <see cref="Count"/> − index)) and are O(1) near either end.
/// </description></item>
/// <item><description>
/// <b>Rotation.</b> <see cref="Rotate"/> moves elements from one end to the other in O(min(k, n − k)), and in O(1)
/// when the deque is full to its <see cref="Capacity"/>.
/// </description></item>
/// </list>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the deque, including setting
/// an element through the indexer, as with <see cref="List{T}"/>.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class Deque<T> : IList<T>, IReadOnlyList<T>, ICollection
{
    // Layout
    // ------
    // The elements occupy _count slots of _array, starting at _head and wrapping past the end of the array to
    // index 0. A logical index i (0 is the first element) is at physical index (_head + i) mod _array.Length.
    // _head is 0 when the array is empty, and otherwise in [0, _array.Length). Free slots hold default(T) when T
    // contains references, so a removed element is never kept alive.
    //
    // Shifting
    // --------
    // Insert and the removals move the elements on the shorter side of the change. CopyForward and CopyBackward
    // move a run of logical positions, which may start before 0 or end past Count, in at most three Array.Copy
    // calls, one per stretch that wraps on neither side.

    private const int MinimumGrow = 4;

    private T[] _array;
    private int _head;
    private int _count;
    private int _version;

    #region Constructors

    /// <summary>Initializes a new, empty deque with no initial capacity.</summary>
    public Deque() => _array = [];

    /// <summary>Initializes a new, empty deque that can hold the specified number of elements before it grows.</summary>
    /// <param name="capacity">The number of elements the deque can hold before it grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public Deque(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _array = capacity == 0 ? [] : new T[capacity];
    }

    /// <summary>Initializes a new deque that contains the elements of the specified collection, in order.</summary>
    /// <param name="collection">The elements to copy into the new deque. The first becomes <see cref="PeekFirst"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public Deque(IEnumerable<T> collection)
    {
        int count = CollectionHelpers.GetCountIfKnown(collection);
        _array = count == 0 ? [] : new T[count];
        AddRange(collection);
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements in the deque. O(1).</summary>
    public int Count => _count;

    /// <summary>Gets the number of elements the deque can hold before it has to grow. O(1).</summary>
    public int Capacity => _array.Length;

    /// <summary>Gets or sets the element at the specified index, counting from the first element. O(1).</summary>
    /// <param name="index">The zero-based index of the element.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative, or not less than <see cref="Count"/>.</exception>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            return _array[PhysicalIndex(index)];
        }
        set
        {
            if ((uint)index >= (uint)_count)
            {
                ThrowHelper.ThrowIndexOutOfRange(index);
            }

            _array[PhysicalIndex(index)] = value;
            _version++;
        }
    }

    bool ICollection<T>.IsReadOnly => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    #endregion

    #region Adding

    /// <summary>Adds an element at the start of the deque. Amortized O(1).</summary>
    /// <param name="item">The element to add. It becomes the element at index 0.</param>
    public void AddFirst(T item)
    {
        if (_count == _array.Length)
        {
            Grow(_count + 1);
        }

        int head = _head - 1;
        if (head < 0)
        {
            head += _array.Length;
        }

        _array[head] = item;
        _head = head;
        _count++;
        _version++;
    }

    /// <summary>Adds an element at the end of the deque. Amortized O(1).</summary>
    /// <param name="item">The element to add. It becomes the element at index <see cref="Count"/> − 1.</param>
    public void AddLast(T item)
    {
        int count = _count;
        if (count == _array.Length)
        {
            Grow(count + 1);
        }

        _array[PhysicalIndex(count)] = item;
        _count = count + 1;
        _version++;
    }

    /// <summary>Adds the elements of a collection, in order, at the end of the deque.</summary>
    /// <param name="collection">The elements to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// O(m) for m added elements. An <see cref="ICollection{T}"/> is copied in bulk, after growing the deque at most
    /// once. The collection may be this deque.
    /// </remarks>
    public void AddRange(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (collection is not ICollection<T> source)
        {
            foreach (T item in collection)
            {
                AddLast(item);
            }

            return;
        }

        int added = source.Count;
        if (added == 0)
        {
            return;
        }

        if (_array.Length - _count < added)
        {
            Grow(checked(_count + added));
        }

        // After growing, _count < _array.Length, so the slot after the last element is a valid physical index.
        int tail = PhysicalIndex(_count);
        int firstPart = Math.Min(added, _array.Length - tail);
        if (firstPart == added)
        {
            source.CopyTo(_array, tail);
        }
        else
        {
            T[] buffer = ArrayPool<T>.Shared.Rent(added);
            try
            {
                source.CopyTo(buffer, 0);
                Array.Copy(buffer, 0, _array, tail, firstPart);
                Array.Copy(buffer, firstPart, _array, 0, added - firstPart);
            }
            finally
            {
                ArrayPool<T>.Shared.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            }
        }

        _count += added;
        _version++;
    }

    /// <summary>Inserts an element at the specified index.</summary>
    /// <param name="index">The zero-based index at which to insert. <see cref="Count"/> adds at the end.</param>
    /// <param name="item">The element to insert.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative, or greater than <see cref="Count"/>.</exception>
    /// <remarks>O(min(index, <see cref="Count"/> − index)) amortized: only the elements on the shorter side move.</remarks>
    public void Insert(int index, T item)
    {
        if ((uint)index > (uint)_count)
        {
            ThrowHelper.ThrowIndexMustBeLessOrEqual(index, nameof(index));
        }

        if (index == 0)
        {
            AddFirst(item);
            return;
        }

        if (index == _count)
        {
            AddLast(item);
            return;
        }

        if (_count == _array.Length)
        {
            Grow(_count + 1);
        }

        if (index < _count - index)
        {
            // The elements before index move one place towards the front, into the slot before the head.
            CopyForward(0, -1, index);
            _head = PhysicalOf(-1);
        }
        else
        {
            CopyBackward(index, index + 1, _count - index);
        }

        _array[PhysicalIndex(index)] = item;
        _count++;
        _version++;
    }

    void ICollection<T>.Add(T item) => AddLast(item);

    #endregion

    #region Removing

    /// <summary>Removes and returns the first element. O(1).</summary>
    /// <returns>The element that was at index 0.</returns>
    /// <exception cref="InvalidOperationException">The deque is empty.</exception>
    public T RemoveFirst()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return RemoveFirstCore();
    }

    /// <summary>Removes and returns the last element. O(1).</summary>
    /// <returns>The element that was at index <see cref="Count"/> − 1.</returns>
    /// <exception cref="InvalidOperationException">The deque is empty.</exception>
    public T RemoveLast()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return RemoveLastCore();
    }

    /// <summary>Removes the first element, if there is one. O(1).</summary>
    /// <param name="item">The element removed, or the default value if the deque is empty.</param>
    /// <returns><see langword="true"/> if an element was removed; <see langword="false"/> if the deque is empty.</returns>
    public bool TryRemoveFirst([MaybeNullWhen(false)] out T item)
    {
        if (_count == 0)
        {
            item = default;
            return false;
        }

        item = RemoveFirstCore();
        return true;
    }

    /// <summary>Removes the last element, if there is one. O(1).</summary>
    /// <param name="item">The element removed, or the default value if the deque is empty.</param>
    /// <returns><see langword="true"/> if an element was removed; <see langword="false"/> if the deque is empty.</returns>
    public bool TryRemoveLast([MaybeNullWhen(false)] out T item)
    {
        if (_count == 0)
        {
            item = default;
            return false;
        }

        item = RemoveLastCore();
        return true;
    }

    /// <summary>Removes the first occurrence of an element. O(n).</summary>
    /// <param name="item">The element to remove, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if an element was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(T item)
    {
        int index = IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        RemoveAt(index);
        return true;
    }

    /// <summary>Removes the element at the specified index.</summary>
    /// <param name="index">The zero-based index of the element to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative, or not less than <see cref="Count"/>.</exception>
    /// <remarks>O(min(index, <see cref="Count"/> − index)): only the elements on the shorter side move.</remarks>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            ThrowHelper.ThrowIndexOutOfRange(index);
        }

        int after = _count - 1 - index;
        if (index < after)
        {
            CopyBackward(0, 1, index);
            ClearSlots(0, 1);
            _head = PhysicalOf(1);
        }
        else
        {
            CopyForward(index + 1, index, after);
            ClearSlots(_count - 1, 1);
        }

        _count--;
        _version++;
    }

    /// <summary>Removes a range of elements.</summary>
    /// <param name="index">The zero-based index of the first element to remove.</param>
    /// <param name="count">The number of elements to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a range of elements in the deque.</exception>
    /// <remarks>
    /// O(<paramref name="count"/> + min(<paramref name="index"/>, elements after the range)) when <typeparamref name="T"/>
    /// contains references, which have to be cleared, and O(min(<paramref name="index"/>, elements after the range))
    /// otherwise. Removing a prefix or a suffix moves nothing.
    /// </remarks>
    public void RemoveRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            return;
        }

        int after = _count - index - count;
        if (index < after)
        {
            CopyBackward(0, count, index);
            ClearSlots(0, count);
            _head = PhysicalOf(count);
        }
        else
        {
            CopyForward(index + count, index, after);
            ClearSlots(_count - count, count);
        }

        _count -= count;
        _version++;
    }

    /// <summary>Removes every element. O(n) when <typeparamref name="T"/> contains references, otherwise O(1).</summary>
    /// <remarks>The capacity does not change; call <see cref="TrimExcess()"/> to release the array.</remarks>
    public void Clear()
    {
        if (_count > 0)
        {
            ClearSlots(0, _count);
            _count = 0;
        }

        _head = 0;
        _version++;
    }

    private T RemoveFirstCore()
    {
        T[] array = _array;
        int head = _head;
        T item = array[head];
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            array[head] = default!;
        }

        head++;
        _head = head == array.Length ? 0 : head;
        _count--;
        _version++;
        return item;
    }

    private T RemoveLastCore()
    {
        int last = PhysicalIndex(_count - 1);
        T item = _array[last];
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            _array[last] = default!;
        }

        _count--;
        _version++;
        return item;
    }

    #endregion

    #region Reading

    /// <summary>Returns the first element without removing it. O(1).</summary>
    /// <returns>The element at index 0.</returns>
    /// <exception cref="InvalidOperationException">The deque is empty.</exception>
    public T PeekFirst()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _array[_head];
    }

    /// <summary>Returns the last element without removing it. O(1).</summary>
    /// <returns>The element at index <see cref="Count"/> − 1.</returns>
    /// <exception cref="InvalidOperationException">The deque is empty.</exception>
    public T PeekLast()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _array[PhysicalIndex(_count - 1)];
    }

    /// <summary>Gets the first element, if there is one, without removing it. O(1).</summary>
    /// <param name="item">The first element, or the default value if the deque is empty.</param>
    /// <returns><see langword="true"/> if the deque has an element; otherwise <see langword="false"/>.</returns>
    public bool TryPeekFirst([MaybeNullWhen(false)] out T item)
    {
        if (_count == 0)
        {
            item = default;
            return false;
        }

        item = _array[_head];
        return true;
    }

    /// <summary>Gets the last element, if there is one, without removing it. O(1).</summary>
    /// <param name="item">The last element, or the default value if the deque is empty.</param>
    /// <returns><see langword="true"/> if the deque has an element; otherwise <see langword="false"/>.</returns>
    public bool TryPeekLast([MaybeNullWhen(false)] out T item)
    {
        if (_count == 0)
        {
            item = default;
            return false;
        }

        item = _array[PhysicalIndex(_count - 1)];
        return true;
    }

    /// <summary>Returns the index of the first occurrence of an element. O(n).</summary>
    /// <param name="item">The element to find, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns>The zero-based index of the first occurrence, or −1 if the deque does not contain it.</returns>
    public int IndexOf(T item)
    {
        if (_count == 0)
        {
            return -1;
        }

        int firstPart = Math.Min(_count, _array.Length - _head);
        int index = Array.IndexOf(_array, item, _head, firstPart);
        if (index >= 0)
        {
            return index - _head;
        }

        if (firstPart < _count)
        {
            index = Array.IndexOf(_array, item, 0, _count - firstPart);
            if (index >= 0)
            {
                return index + firstPart;
            }
        }

        return -1;
    }

    /// <summary>Determines whether the deque contains an element. O(n).</summary>
    /// <param name="item">The element to find, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the element is in the deque; otherwise <see langword="false"/>.</returns>
    public bool Contains(T item) => IndexOf(item) >= 0;

    /// <summary>Copies the elements, first to last, to a new array. O(n).</summary>
    /// <returns>An array that holds the elements in order.</returns>
    public T[] ToArray()
    {
        if (_count == 0)
        {
            return [];
        }

        var result = new T[_count];
        CopyTo(result.AsSpan());
        return result;
    }

    /// <summary>Copies the elements, first to last, to an array, starting at the specified index of the array. O(n).</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is negative or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The elements do not fit in <paramref name="array"/> from <paramref name="arrayIndex"/>.</exception>
    public void CopyTo(T[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, arrayIndex);
        CopyTo(array.AsSpan(arrayIndex));
    }

    void ICollection.CopyTo(Array array, int index) => CollectionHelpers.CopyTo(this, _count, array, index);

    private void CopyTo(Span<T> destination)
    {
        int firstPart = Math.Min(_count, _array.Length - _head);
        _array.AsSpan(_head, firstPart).CopyTo(destination);
        _array.AsSpan(0, _count - firstPart).CopyTo(destination[firstPart..]);
    }

    #endregion

    #region Rotating

    /// <summary>Moves elements from the start of the deque to the end, or the other way.</summary>
    /// <param name="count">
    /// How many elements to move from the start to the end, so that the element at index <paramref name="count"/>
    /// becomes the first. A negative value moves elements from the end to the start. Any value is reduced modulo
    /// <see cref="Count"/>.
    /// </param>
    /// <remarks>
    /// O(min(k, n − k)), where k is <paramref name="count"/> modulo n, as it moves only the smaller of the two parts.
    /// O(1) when <see cref="Count"/> equals <see cref="Capacity"/>, as then only the start of the ring moves. To make
    /// later rotations O(1), call <c>TrimExcess(Count)</c> first.
    /// </remarks>
    public void Rotate(int count)
    {
        int n = _count;
        if (n <= 1)
        {
            return;
        }

        int k = count % n;
        if (k < 0)
        {
            k += n;
        }

        if (k == 0)
        {
            return;
        }

        int length = _array.Length;
        if (n == length)
        {
            _head = PhysicalOf(k);
        }
        else if (k <= n - k)
        {
            // The first k elements move to the free slots after the last. When those wrap round into the first k
            // slots, they overwrite only slots already copied; the slots not overwritten are cleared.
            CopyForward(0, n, k);
            int stale = Math.Max(0, n + k - length);
            ClearSlots(stale, k - stale);
            _head = PhysicalOf(k);
        }
        else
        {
            int r = n - k;
            CopyBackward(n - r, -r, r);
            ClearSlots(n - r, Math.Min(n, length - r) - (n - r));
            _head = PhysicalOf(-r);
        }

        _version++;
    }

    #endregion

    #region Capacity

    /// <summary>Ensures that the deque can hold at least the specified number of elements without growing.</summary>
    /// <param name="capacity">The number of elements to make room for.</param>
    /// <returns>The new <see cref="Capacity"/>, which is at least <paramref name="capacity"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    /// <remarks>O(n) if the deque grows, otherwise O(1).</remarks>
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        if (_array.Length < capacity)
        {
            Grow(capacity);
        }

        return _array.Length;
    }

    /// <summary>
    /// Sets the capacity to the number of elements, if that is less than 90% of the current capacity. O(n) if it
    /// shrinks, otherwise O(1).
    /// </summary>
    public void TrimExcess()
    {
        int threshold = (int)(_array.Length * 0.9);
        if (_count < threshold)
        {
            SetCapacity(_count);
        }
    }

    /// <summary>Sets the capacity to the specified number of elements. O(n) if it changes, otherwise O(1).</summary>
    /// <param name="capacity">The new capacity.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is less than <see cref="Count"/>.</exception>
    public void TrimExcess(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, _count);
        if (capacity != _array.Length)
        {
            SetCapacity(capacity);
        }
    }

    private void Grow(int capacity)
    {
        Debug.Assert(_array.Length < capacity, "Grow is only called when the deque is too small.");

        int newCapacity = 2 * _array.Length;
        if ((uint)newCapacity > (uint)Array.MaxLength)
        {
            newCapacity = Array.MaxLength;
        }

        newCapacity = Math.Max(newCapacity, _array.Length + MinimumGrow);
        if (newCapacity < capacity)
        {
            newCapacity = capacity;
        }

        SetCapacity(newCapacity);
    }

    private void SetCapacity(int capacity)
    {
        T[] array = capacity == 0 ? [] : new T[capacity];
        if (_count > 0)
        {
            CopyTo(array.AsSpan());
        }

        _array = array;
        _head = 0;
        _version++;
    }

    #endregion

    #region Ring arithmetic

    /// <summary>The physical index of logical index <paramref name="index"/>, for 0 ≤ index &lt; <c>_array.Length</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int PhysicalIndex(int index)
    {
        // The sum is below 2 × Array.MaxLength, which fits in a uint.
        uint physical = (uint)_head + (uint)index;
        uint length = (uint)_array.Length;
        return (int)(physical >= length ? physical - length : physical);
    }

    /// <summary>The physical index of any logical position, including ones before 0 or past the end of the array.</summary>
    private int PhysicalOf(long logical)
    {
        long length = _array.Length;
        long physical = (_head + logical) % length;
        return (int)(physical < 0 ? physical + length : physical);
    }

    /// <summary>
    /// Copies <paramref name="length"/> elements from logical position <paramref name="source"/> to
    /// <paramref name="destination"/>, lowest position first. Correct when the destination is before the source, and
    /// when a destination slot that wraps round aliases a source slot already copied.
    /// </summary>
    private void CopyForward(long source, long destination, int length)
    {
        T[] array = _array;
        while (length > 0)
        {
            int from = PhysicalOf(source);
            int to = PhysicalOf(destination);
            int chunk = Math.Min(length, Math.Min(array.Length - from, array.Length - to));
            Array.Copy(array, from, array, to, chunk);
            source += chunk;
            destination += chunk;
            length -= chunk;
        }
    }

    /// <summary>
    /// Copies <paramref name="length"/> elements from logical position <paramref name="source"/> to
    /// <paramref name="destination"/>, highest position first. Correct when the destination is after the source, and
    /// when a destination slot that wraps round aliases a source slot already copied.
    /// </summary>
    private void CopyBackward(long source, long destination, int length)
    {
        T[] array = _array;
        while (length > 0)
        {
            int fromEnd = PhysicalOf(source + length - 1) + 1;
            int toEnd = PhysicalOf(destination + length - 1) + 1;
            int chunk = Math.Min(length, Math.Min(fromEnd, toEnd));
            Array.Copy(array, fromEnd - chunk, array, toEnd - chunk, chunk);
            length -= chunk;
        }
    }

    /// <summary>Clears <paramref name="length"/> slots from logical position <paramref name="start"/>, if <typeparamref name="T"/> contains references.</summary>
    private void ClearSlots(long start, int length)
    {
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            return;
        }

        T[] array = _array;
        while (length > 0)
        {
            int from = PhysicalOf(start);
            int chunk = Math.Min(length, array.Length - from);
            Array.Clear(array, from, chunk);
            start += chunk;
            length -= chunk;
        }
    }

    #endregion
}
