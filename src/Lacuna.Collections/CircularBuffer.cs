using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a fixed-capacity circular buffer (ring buffer): adding to a full buffer overwrites the element at the
/// other end instead of growing, so it always holds the most recent <see cref="Capacity"/> elements.
/// </summary>
/// <typeparam name="T">The type of elements in the buffer.</typeparam>
/// <remarks>
/// <para>
/// Index 0 is the oldest element and index <see cref="Count"/> − 1 the newest. <see cref="AddLast(T)"/> adds a newest
/// element and, when the buffer is full, overwrites the oldest; <see cref="AddFirst(T)"/> does the reverse. The
/// overloads with an <c>out</c> parameter return the element that was overwritten. Every add and remove is O(1) and
/// the buffer never allocates after it is created, unless <see cref="SetCapacity"/> is called.
/// </para>
/// <para>
/// <see cref="GetSpans"/> exposes the contents, oldest first, as two read-only spans without copying, for sums,
/// averages and searches with span or vector code.
/// </para>
/// <para>
/// For a two-ended queue that grows instead of overwriting, use <see cref="Deque{T}"/>.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the buffer, including setting
/// an element through the indexer, as with <see cref="List{T}"/>.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}, Capacity = {Capacity}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class CircularBuffer<T> : IReadOnlyList<T>, ICollection
{
    // Layout
    // ------
    // The elements occupy _count slots of _array, starting at _head (the oldest) and wrapping past the end of the
    // array to index 0. _array.Length is the capacity and never changes except through SetCapacity. _head is always
    // in [0, _array.Length). Free slots hold default(T) when T contains references.

    private T[] _array;
    private int _head;
    private int _count;
    private int _version;

    #region Constructors

    /// <summary>Initializes a new, empty buffer that holds at most the specified number of elements.</summary>
    /// <param name="capacity">The most elements the buffer holds.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is zero or negative.</exception>
    public CircularBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _array = new T[capacity];
    }

    /// <summary>
    /// Initializes a new buffer that holds at most the specified number of elements, and adds the elements of a
    /// collection in order, so it keeps the last <paramref name="capacity"/> of them.
    /// </summary>
    /// <param name="capacity">The most elements the buffer holds.</param>
    /// <param name="collection">The elements to add, oldest first.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is zero or negative.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public CircularBuffer(int capacity, IEnumerable<T> collection)
        : this(capacity)
    {
        ArgumentNullException.ThrowIfNull(collection);
        foreach (T item in collection)
        {
            AddLast(item);
        }
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements in the buffer. O(1).</summary>
    public int Count => _count;

    /// <summary>Gets the most elements the buffer holds. O(1).</summary>
    public int Capacity => _array.Length;

    /// <summary>Gets a value that indicates whether the buffer holds <see cref="Capacity"/> elements, so the next add overwrites one. O(1).</summary>
    public bool IsFull => _count == _array.Length;

    /// <summary>Gets or sets the element at the specified index, where 0 is the oldest. O(1).</summary>
    /// <param name="index">The zero-based index of the element, counting from the oldest.</param>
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

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    #endregion

    #region Adding

    /// <summary>Adds an element as the newest. If the buffer is full, the oldest element is overwritten. O(1).</summary>
    /// <param name="item">The element to add.</param>
    public void AddLast(T item) => AddLast(item, out _);

    /// <summary>
    /// Adds an element as the newest and returns the oldest element if the buffer was full and it was overwritten. O(1).
    /// </summary>
    /// <param name="item">The element to add.</param>
    /// <param name="overwritten">The oldest element, if it was overwritten; otherwise the default value.</param>
    /// <returns><see langword="true"/> if the buffer was full and an element was overwritten; otherwise <see langword="false"/>.</returns>
    public bool AddLast(T item, [MaybeNullWhen(false)] out T overwritten)
    {
        T[] array = _array;
        _version++;
        if (_count == array.Length)
        {
            // Full: the oldest slot becomes the newest.
            int head = _head;
            overwritten = array[head];
            array[head] = item;
            head++;
            _head = head == array.Length ? 0 : head;
            return true;
        }

        array[PhysicalIndex(_count)] = item;
        _count++;
        overwritten = default;
        return false;
    }

    /// <summary>Adds an element as the oldest. If the buffer is full, the newest element is overwritten. O(1).</summary>
    /// <param name="item">The element to add.</param>
    public void AddFirst(T item) => AddFirst(item, out _);

    /// <summary>
    /// Adds an element as the oldest and returns the newest element if the buffer was full and it was overwritten. O(1).
    /// </summary>
    /// <param name="item">The element to add.</param>
    /// <param name="overwritten">The newest element, if it was overwritten; otherwise the default value.</param>
    /// <returns><see langword="true"/> if the buffer was full and an element was overwritten; otherwise <see langword="false"/>.</returns>
    public bool AddFirst(T item, [MaybeNullWhen(false)] out T overwritten)
    {
        T[] array = _array;
        _version++;
        int head = _head - 1;
        if (head < 0)
        {
            head += array.Length;
        }

        _head = head;
        if (_count == array.Length)
        {
            // Full: the slot before the head holds the newest element, which the new oldest replaces.
            overwritten = array[head];
            array[head] = item;
            return true;
        }

        array[head] = item;
        _count++;
        overwritten = default;
        return false;
    }

    #endregion

    #region Removing

    /// <summary>Removes and returns the oldest element. O(1).</summary>
    /// <returns>The element that was at index 0.</returns>
    /// <exception cref="InvalidOperationException">The buffer is empty.</exception>
    public T RemoveFirst()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return RemoveFirstCore();
    }

    /// <summary>Removes and returns the newest element. O(1).</summary>
    /// <returns>The element that was at index <see cref="Count"/> − 1.</returns>
    /// <exception cref="InvalidOperationException">The buffer is empty.</exception>
    public T RemoveLast()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return RemoveLastCore();
    }

    /// <summary>Removes the oldest element, if there is one. O(1).</summary>
    /// <param name="item">The element removed, or the default value if the buffer is empty.</param>
    /// <returns><see langword="true"/> if an element was removed; <see langword="false"/> if the buffer is empty.</returns>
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

    /// <summary>Removes the newest element, if there is one. O(1).</summary>
    /// <param name="item">The element removed, or the default value if the buffer is empty.</param>
    /// <returns><see langword="true"/> if an element was removed; <see langword="false"/> if the buffer is empty.</returns>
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

    /// <summary>Removes every element. O(n) when <typeparamref name="T"/> contains references, otherwise O(1).</summary>
    /// <remarks>The capacity does not change.</remarks>
    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && _count > 0)
        {
            int firstPart = Math.Min(_count, _array.Length - _head);
            Array.Clear(_array, _head, firstPart);
            Array.Clear(_array, 0, _count - firstPart);
        }

        _count = 0;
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

    /// <summary>Returns the oldest element without removing it. O(1).</summary>
    /// <returns>The element at index 0.</returns>
    /// <exception cref="InvalidOperationException">The buffer is empty.</exception>
    public T PeekFirst()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _array[_head];
    }

    /// <summary>Returns the newest element without removing it. O(1).</summary>
    /// <returns>The element at index <see cref="Count"/> − 1.</returns>
    /// <exception cref="InvalidOperationException">The buffer is empty.</exception>
    public T PeekLast()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyQueue();
        }

        return _array[PhysicalIndex(_count - 1)];
    }

    /// <summary>Gets the oldest element, if there is one, without removing it. O(1).</summary>
    /// <param name="item">The oldest element, or the default value if the buffer is empty.</param>
    /// <returns><see langword="true"/> if the buffer has an element; otherwise <see langword="false"/>.</returns>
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

    /// <summary>Gets the newest element, if there is one, without removing it. O(1).</summary>
    /// <param name="item">The newest element, or the default value if the buffer is empty.</param>
    /// <returns><see langword="true"/> if the buffer has an element; otherwise <see langword="false"/>.</returns>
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

    /// <summary>Gets the elements, oldest first, as two read-only spans over the buffer's storage. O(1).</summary>
    /// <param name="first">The oldest elements, up to the end of the storage array.</param>
    /// <param name="second">The rest, from the start of the storage array; empty unless the elements wrap.</param>
    /// <remarks>
    /// The spans are views, not copies: they are valid only until the buffer next changes, and then may show
    /// overwritten or removed elements. Together they hold <see cref="Count"/> elements.
    /// </remarks>
    public void GetSpans(out ReadOnlySpan<T> first, out ReadOnlySpan<T> second)
    {
        int firstPart = Math.Min(_count, _array.Length - _head);
        first = new ReadOnlySpan<T>(_array, _head, firstPart);
        second = new ReadOnlySpan<T>(_array, 0, _count - firstPart);
    }

    /// <summary>Returns the index of the first occurrence of an element, counting from the oldest. O(n).</summary>
    /// <param name="item">The element to find, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns>The zero-based index of the first occurrence, or −1 if the buffer does not contain it.</returns>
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

    /// <summary>Determines whether the buffer contains an element. O(n).</summary>
    /// <param name="item">The element to find, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the element is in the buffer; otherwise <see langword="false"/>.</returns>
    public bool Contains(T item) => IndexOf(item) >= 0;

    /// <summary>Copies the elements, oldest first, to a new array. O(n).</summary>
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

    /// <summary>Copies the elements, oldest first, to an array, starting at the specified index of the array. O(n).</summary>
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
        GetSpans(out ReadOnlySpan<T> first, out ReadOnlySpan<T> second);
        first.CopyTo(destination);
        second.CopyTo(destination[first.Length..]);
    }

    #endregion

    #region Capacity

    /// <summary>Changes the capacity, keeping the newest elements if the buffer has more than the new capacity.</summary>
    /// <param name="capacity">The new capacity.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is zero or negative.</exception>
    /// <remarks>O(min(n, <paramref name="capacity"/>)) if the capacity changes, otherwise O(1). The elements kept are unwrapped to index 0 of the new storage.</remarks>
    public void SetCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (capacity == _array.Length)
        {
            return;
        }

        int keep = Math.Min(_count, capacity);
        var array = new T[capacity];
        for (int i = 0; i < keep; i++)
        {
            array[i] = _array[PhysicalIndex(_count - keep + i)];
        }

        _array = array;
        _head = 0;
        _count = keep;
        _version++;
    }

    #endregion

    /// <summary>The physical index of logical index <paramref name="index"/>, for 0 ≤ index &lt; <c>_array.Length</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int PhysicalIndex(int index)
    {
        // The sum is below 2 × Array.MaxLength, which fits in a uint.
        uint physical = (uint)_head + (uint)index;
        uint length = (uint)_array.Length;
        return (int)(physical >= length ? physical - length : physical);
    }
}
