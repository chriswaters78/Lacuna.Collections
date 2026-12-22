using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IndexableSkipList<T>
{
    /// <summary>Returns an enumerator that iterates through the list in sorted order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the list.</returns>
    public Enumerator GetEnumerator() => new(this, _head[0].Next, _count, _version);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the elements in descending order. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates from the largest element to the smallest.</returns>
    /// <remarks>Like <see cref="SortedSet{T}.Reverse"/>, this does not change the list.</remarks>
    public ReverseEnumerable Reverse() => new(this, _count == 0 ? null : _head[0].Prev, _count, _version);

    /// <summary>Returns the elements in a range of indexes, in sorted order. O(log n) to start, then O(1) per element.</summary>
    /// <param name="index">The zero-based index of the first element.</param>
    /// <param name="count">The number of elements.</param>
    /// <returns>An enumerable over the range.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of elements.</exception>
    /// <remarks>
    /// The range is fixed when this method is called. Enumerating it after the list has changed throws
    /// <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        return new RangeEnumerable(this, count == 0 ? null : NodeAt(index), count, _version);
    }

    /// <summary>Returns the elements between two values, inclusive, in sorted order. O(log n) to start, then O(1) per element.</summary>
    /// <param name="lowerValue">The lowest value to include.</param>
    /// <param name="upperValue">The highest value to include.</param>
    /// <returns>An enumerable over every element <c>e</c> with <paramref name="lowerValue"/> ≤ <c>e</c> ≤ <paramref name="upperValue"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerValue"/> is greater than <paramref name="upperValue"/>.</exception>
    /// <remarks>
    /// Unlike <see cref="SortedSet{T}.GetViewBetween"/> this is not a live view: the range is fixed when this
    /// method is called, and enumerating it after the list has changed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateBetween(T lowerValue, T upperValue)
    {
        ValidateBounds(lowerValue, upperValue);
        Slot[] first = Locate(lowerValue, inclusive: false, out int before);
        Locate(upperValue, inclusive: true, out int last);
        int count = last - before;
        return new RangeEnumerable(this, count == 0 ? null : first[0].Next, count, _version);
    }

    /// <summary>Enumerates the elements of an <see cref="IndexableSkipList{T}"/> in ascending order.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly IndexableSkipList<T> _list;
        private readonly Slot[]? _start;
        private readonly int _total;
        private readonly int _version;
        private Slot[]? _next;
        private int _remaining;
        private T _current;

        internal Enumerator(IndexableSkipList<T> list, Slot[]? start, int count, int version)
        {
            _list = list;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next element.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an element; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The list was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                Slot[] node = _next!;
                _current = node[0].Value;
                _next = node[0].Next;
                _remaining--;
                return true;
            }

            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default!;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>Enumerates the elements of an <see cref="IndexableSkipList{T}"/> in descending order.</summary>
    public struct ReverseEnumerator : IEnumerator<T>
    {
        private readonly IndexableSkipList<T> _list;
        private readonly Slot[]? _start;
        private readonly int _total;
        private readonly int _version;
        private Slot[]? _next;
        private int _remaining;
        private T _current;

        internal ReverseEnumerator(IndexableSkipList<T> list, Slot[]? start, int count, int version)
        {
            _list = list;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next (smaller) element.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an element; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The list was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                Slot[] node = _next!;
                _current = node[0].Value;
                _next = node[0].Prev;
                _remaining--;
                return true;
            }

            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default!;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>A range of an <see cref="IndexableSkipList{T}"/>, enumerated in ascending order without allocating.</summary>
    public readonly struct RangeEnumerable : IEnumerable<T>
    {
        private readonly IndexableSkipList<T> _list;
        private readonly Slot[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal RangeEnumerable(IndexableSkipList<T> list, Slot[]? start, int count, int version)
        {
            _list = list;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Gets the number of elements in the range.</summary>
        public int Count => _count;

        /// <summary>Returns an enumerator over the range.</summary>
        /// <returns>An <see cref="Enumerator"/> for the range.</returns>
        public Enumerator GetEnumerator() => new(_list, _start, _count, _version);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The elements of an <see cref="IndexableSkipList{T}"/>, enumerated in descending order without allocating.</summary>
    public readonly struct ReverseEnumerable : IEnumerable<T>
    {
        private readonly IndexableSkipList<T> _list;
        private readonly Slot[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal ReverseEnumerable(IndexableSkipList<T> list, Slot[]? start, int count, int version)
        {
            _list = list;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Returns an enumerator that iterates from the largest element to the smallest.</summary>
        /// <returns>A <see cref="ReverseEnumerator"/>.</returns>
        public ReverseEnumerator GetEnumerator() => new(_list, _start, _count, _version);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
