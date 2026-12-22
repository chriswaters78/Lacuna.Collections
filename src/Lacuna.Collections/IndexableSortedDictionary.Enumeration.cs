using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IndexableSortedDictionary<TKey, TValue>
{
    /// <summary>Returns an enumerator that iterates through the entries in key order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the dictionary.</returns>
    public Enumerator GetEnumerator() => new(this, _engine.First, _engine.Count, _engine.Version);

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the entries in descending key order. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates from the largest key to the smallest.</returns>
    /// <remarks>Like <see cref="SortedSet{T}.Reverse"/>, this does not change the dictionary.</remarks>
    public ReverseEnumerable Reverse() => new(this, _engine.Last, _engine.Count, _engine.Version);

    /// <summary>Returns the entries in a range of indexes, in key order. O(log n) to start, then O(1) per entry.</summary>
    /// <param name="index">The zero-based index of the first entry.</param>
    /// <param name="count">The number of entries.</param>
    /// <returns>An enumerable over the range.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>
    /// The range is fixed when this method is called. Enumerating it after an entry has been added or
    /// removed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateRange(int index, int count)
    {
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfRange(index, count);
        return new RangeEnumerable(this, start, count, _engine.Version);
    }

    /// <summary>Returns the entries whose keys lie between two keys, inclusive, in key order. O(log n) to start, then O(1) per entry.</summary>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>An enumerable over every entry whose key <c>k</c> satisfies <paramref name="lowerKey"/> ≤ <c>k</c> ≤ <paramref name="upperKey"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>
    /// Unlike <see cref="SortedSet{T}.GetViewBetween"/> this is not a live view and does not allocate: the range
    /// is fixed when this method is called, and enumerating it after an entry has been added or removed throws
    /// <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateBetween(TKey lowerKey, TKey upperKey)
    {
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfKeyRange(lowerKey, upperKey, out int count);
        return new RangeEnumerable(this, start, count, _engine.Version);
    }

    /// <summary>Enumerates the entries of an <see cref="IndexableSortedDictionary{TKey, TValue}"/> in ascending key order.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly IndexableSortedDictionary<TKey, TValue> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _total;
        private readonly int _version;
        private SkipListSlot<TKey, TValue>[]? _next;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal Enumerator(IndexableSortedDictionary<TKey, TValue> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                SkipListSlot<TKey, TValue>[] node = _next!;
                _current = Entry(node);
                _next = node[0].Next;
                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset() => ResetCore();

        /// <summary>Rewinds in place; lets the key and value enumerators reset the enumerator they wrap without boxing it.</summary>
        internal void ResetCore()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>Enumerates the entries of an <see cref="IndexableSortedDictionary{TKey, TValue}"/> in descending key order.</summary>
    public struct ReverseEnumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly IndexableSortedDictionary<TKey, TValue> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _total;
        private readonly int _version;
        private SkipListSlot<TKey, TValue>[]? _next;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal ReverseEnumerator(IndexableSortedDictionary<TKey, TValue> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next (smaller) key.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                SkipListSlot<TKey, TValue>[] node = _next!;
                _current = Entry(node);
                _next = node[0].Prev;
                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>A range of an <see cref="IndexableSortedDictionary{TKey, TValue}"/>, enumerated in ascending key order without allocating.</summary>
    public readonly struct RangeEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly IndexableSortedDictionary<TKey, TValue> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal RangeEnumerable(IndexableSortedDictionary<TKey, TValue> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Gets the number of entries in the range.</summary>
        public int Count => _count;

        /// <summary>Returns an enumerator over the range.</summary>
        /// <returns>An <see cref="Enumerator"/> for the range.</returns>
        public Enumerator GetEnumerator() => new(_dictionary, _start, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The entries of an <see cref="IndexableSortedDictionary{TKey, TValue}"/>, enumerated in descending key order without allocating.</summary>
    public readonly struct ReverseEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly IndexableSortedDictionary<TKey, TValue> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal ReverseEnumerable(IndexableSortedDictionary<TKey, TValue> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Returns an enumerator that iterates from the largest key to the smallest.</summary>
        /// <returns>A <see cref="ReverseEnumerator"/>.</returns>
        public ReverseEnumerator GetEnumerator() => new(_dictionary, _start, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
