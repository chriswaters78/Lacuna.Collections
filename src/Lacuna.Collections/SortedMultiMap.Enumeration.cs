using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class SortedMultiMap<TKey, TValue>
{
    /// <summary>Returns an enumerator over every pair, by key and then by insertion order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the map.</returns>
    public Enumerator GetEnumerator() => new(this, _head[0].Next, 0, _count, _version);

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns every pair in exactly the reverse of enumeration order. Each step is O(1).</summary>
    /// <returns>
    /// An enumerable that goes from the largest key to the smallest and, within a key, from the most
    /// recently added value to the oldest.
    /// </returns>
    /// <remarks>Like <see cref="SortedSet{T}.Reverse"/>, this does not change the map.</remarks>
    public ReverseEnumerable Reverse()
    {
        Slot[]? last = _count == 0 ? null : _head[0].Prev;
        return new ReverseEnumerable(this, last, last is null ? 0 : last[0].PairWidth - 1, _count, _version);
    }

    /// <summary>Returns the pairs in a range of positions, in enumeration order. O(log n) to start, then O(1) per pair.</summary>
    /// <param name="index">The zero-based index of the first pair, counting every value of every key.</param>
    /// <param name="count">The number of pairs.</param>
    /// <returns>An enumerable over the range.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of pairs.</exception>
    /// <remarks>
    /// The range is fixed when this method is called. Enumerating it after the map has changed throws
    /// <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateRange(int index, int count)
    {
        CollectionHelpers.ValidateRange(index, count, _count);
        if (count == 0)
        {
            return new RangeEnumerable(this, null, 0, 0, _version);
        }

        Slot[] node = NodeAtPair(index, out int offset);
        return new RangeEnumerable(this, node, offset, count, _version);
    }

    /// <summary>Returns the pairs whose keys lie between two keys, inclusive, in enumeration order. O(log n) to start, then O(1) per pair.</summary>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>An enumerable over every pair with <paramref name="lowerKey"/> ≤ key ≤ <paramref name="upperKey"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>
    /// This is not a live view: the range is fixed when this method is called, and enumerating it after the
    /// map has changed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateBetween(TKey lowerKey, TKey upperKey)
    {
        ValidateBounds(lowerKey, upperKey);
        Slot[] before = Locate(lowerKey, inclusive: false, out _, out int beforeStart);
        Slot[] last = Locate(upperKey, inclusive: true, out _, out int lastStart);
        int count = lastStart + last[0].PairWidth - (beforeStart + before[0].PairWidth);
        return new RangeEnumerable(this, count == 0 ? null : before[0].Next, 0, count, _version);
    }

    /// <summary>Enumerates the pairs of a <see cref="SortedMultiMap{TKey, TValue}"/> by key and then by insertion order.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly SortedMultiMap<TKey, TValue> _map;
        private readonly Slot[]? _startNode;
        private readonly int _startOffset;
        private readonly int _total;
        private readonly int _version;
        private Slot[]? _node;
        private int _offset;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal Enumerator(SortedMultiMap<TKey, TValue> map, Slot[]? node, int offset, int count, int version)
        {
            _map = map;
            _startNode = node;
            _startOffset = offset;
            _total = count;
            _version = version;
            _node = node;
            _offset = offset;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the pair at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next pair.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to a pair; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The map was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _map._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                ref Slot bucket = ref _node![0];
                _current = new KeyValuePair<TKey, TValue>(bucket.Key, ValueAt(ref bucket, _offset));
                if (++_offset == bucket.PairWidth)
                {
                    _node = bucket.Next;
                    _offset = 0;
                }

                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _map._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _node = _startNode;
            _offset = _startOffset;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>Enumerates the pairs of a <see cref="SortedMultiMap{TKey, TValue}"/> in reverse order.</summary>
    public struct ReverseEnumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly SortedMultiMap<TKey, TValue> _map;
        private readonly Slot[]? _startNode;
        private readonly int _startOffset;
        private readonly int _total;
        private readonly int _version;
        private Slot[]? _node;
        private int _offset;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal ReverseEnumerator(SortedMultiMap<TKey, TValue> map, Slot[]? node, int offset, int count, int version)
        {
            _map = map;
            _startNode = node;
            _startOffset = offset;
            _total = count;
            _version = version;
            _node = node;
            _offset = offset;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the pair at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the previous pair in enumeration order.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to a pair; <see langword="false"/> if it passed the start.</returns>
        /// <exception cref="InvalidOperationException">The map was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _map._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                ref Slot bucket = ref _node![0];
                _current = new KeyValuePair<TKey, TValue>(bucket.Key, ValueAt(ref bucket, _offset));
                if (--_offset < 0)
                {
                    // The head's bucket size is 0, so stepping past the first node leaves _offset at -1.
                    _node = bucket.Prev;
                    _offset = _node![0].PairWidth - 1;
                }

                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _map._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _node = _startNode;
            _offset = _startOffset;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>A range of the pairs of a <see cref="SortedMultiMap{TKey, TValue}"/>, enumerated without allocating.</summary>
    public readonly struct RangeEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly SortedMultiMap<TKey, TValue> _map;
        private readonly Slot[]? _node;
        private readonly int _offset;
        private readonly int _count;
        private readonly int _version;

        internal RangeEnumerable(SortedMultiMap<TKey, TValue> map, Slot[]? node, int offset, int count, int version)
        {
            _map = map;
            _node = node;
            _offset = offset;
            _count = count;
            _version = version;
        }

        /// <summary>Gets the number of pairs in the range.</summary>
        public int Count => _count;

        /// <summary>Returns an enumerator over the range.</summary>
        /// <returns>An <see cref="Enumerator"/> for the range.</returns>
        public Enumerator GetEnumerator() => new(_map, _node, _offset, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The pairs of a <see cref="SortedMultiMap{TKey, TValue}"/> in reverse order, enumerated without allocating.</summary>
    public readonly struct ReverseEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly SortedMultiMap<TKey, TValue> _map;
        private readonly Slot[]? _node;
        private readonly int _offset;
        private readonly int _count;
        private readonly int _version;

        internal ReverseEnumerable(SortedMultiMap<TKey, TValue> map, Slot[]? node, int offset, int count, int version)
        {
            _map = map;
            _node = node;
            _offset = offset;
            _count = count;
            _version = version;
        }

        /// <summary>Returns an enumerator that goes from the last pair to the first.</summary>
        /// <returns>A <see cref="ReverseEnumerator"/>.</returns>
        public ReverseEnumerator GetEnumerator() => new(_map, _node, _offset, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
