using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class SortedMultiMap<TKey, TValue>
{
    /// <summary>The distinct keys of a <see cref="SortedMultiMap{TKey, TValue}"/>, in ascending order.</summary>
    /// <remarks>A live view: it reflects the map's current keys. Enumerators are invalidated by changes.</remarks>
    public readonly struct KeyCollection : IReadOnlyCollection<TKey>
    {
        private readonly SortedMultiMap<TKey, TValue> _map;

        internal KeyCollection(SortedMultiMap<TKey, TValue> map) => _map = map;

        /// <summary>Gets the number of distinct keys.</summary>
        public int Count => _map._keyCount;

        /// <summary>Returns an enumerator over the keys in ascending order.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        public Enumerator GetEnumerator() => new(_map);

        IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Enumerates the distinct keys of a <see cref="SortedMultiMap{TKey, TValue}"/>.</summary>
        public struct Enumerator : IEnumerator<TKey>
        {
            private readonly SortedMultiMap<TKey, TValue> _map;
            private readonly int _version;
            private Slot[]? _next;
            private TKey _current;

            internal Enumerator(SortedMultiMap<TKey, TValue> map)
            {
                _map = map;
                _version = map._version;
                _next = map._head[0].Next;
                _current = default!;
            }

            /// <summary>Gets the key at the current position of the enumerator.</summary>
            public readonly TKey Current => _current;

            readonly object? IEnumerator.Current => _current;

            /// <summary>Advances the enumerator to the next key.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a key; <see langword="false"/> if it passed the end.</returns>
            /// <exception cref="InvalidOperationException">The map was changed after the enumerator was created.</exception>
            public bool MoveNext()
            {
                if (_version != _map._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                if (_next is { } node)
                {
                    _current = node[0].Key;
                    _next = node[0].Next;
                    return true;
                }

                _current = default!;
                return false;
            }

            void IEnumerator.Reset()
            {
                if (_version != _map._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                _next = _map._head[0].Next;
                _current = default!;
            }

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }

    /// <summary>A read-only view of the values of one key, in insertion order.</summary>
    /// <remarks>
    /// The view is valid until the map is next changed; after that its members throw
    /// <see cref="InvalidOperationException"/>, as an enumerator would. The view of a missing key, and
    /// <see langword="default"/>, are empty.
    /// </remarks>
    public readonly struct ValueList : IReadOnlyList<TValue>
    {
        private readonly SortedMultiMap<TKey, TValue>? _map;
        private readonly Slot[]? _node;
        private readonly int _version;

        internal ValueList(SortedMultiMap<TKey, TValue> map, Slot[]? node, int version)
        {
            _map = map;
            _node = node;
            _version = version;
        }

        /// <summary>Gets the number of values.</summary>
        /// <exception cref="InvalidOperationException">The map was changed after the view was created.</exception>
        public int Count
        {
            get
            {
                CheckVersion();
                return _node is null ? 0 : _node[0].PairWidth;
            }
        }

        /// <summary>Gets the value at the specified position.</summary>
        /// <param name="index">The zero-based index of the value, in insertion order.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is less than zero or not less than <see cref="Count"/>.</exception>
        /// <exception cref="InvalidOperationException">The map was changed after the view was created.</exception>
        public TValue this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                {
                    ThrowHelper.ThrowIndexOutOfRange(index);
                }

                return ValueAt(ref _node![0], index);
            }
        }

        /// <summary>Returns the values as a span over the map's own storage. O(1).</summary>
        /// <returns>A read-only span of the values, in insertion order.</returns>
        /// <exception cref="InvalidOperationException">The map was changed after the view was created.</exception>
        /// <remarks>The span is not version-checked: do not use it after changing the map.</remarks>
        public ReadOnlySpan<TValue> AsSpan()
        {
            CheckVersion();
            return _node is null ? default : ValuesOf(_node);
        }

        /// <summary>Copies the values to a new array.</summary>
        /// <returns>An array of the values, in insertion order.</returns>
        /// <exception cref="InvalidOperationException">The map was changed after the view was created.</exception>
        public TValue[] ToArray() => AsSpan().ToArray();

        /// <summary>Returns an enumerator over the values in insertion order.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        /// <exception cref="InvalidOperationException">The map was changed after the view was created.</exception>
        public Enumerator GetEnumerator()
        {
            CheckVersion();
            return new Enumerator(_map, _node, _version);
        }

        IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private void CheckVersion()
        {
            if (_map is not null && _version != _map._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }
        }

        /// <summary>Enumerates the values of one key in insertion order.</summary>
        public struct Enumerator : IEnumerator<TValue>
        {
            private readonly SortedMultiMap<TKey, TValue>? _map;
            private readonly TValue[]? _values;
            private readonly TValue _single;
            private readonly int _count;
            private readonly int _version;
            private int _index;
            private TValue _current;

            internal Enumerator(SortedMultiMap<TKey, TValue>? map, Slot[]? node, int version)
            {
                // Take the bucket once, so each step is a version check and an array read.
                _map = map;
                _values = node?[0].Values;
                _single = node is null ? default! : node[0].Value;
                _count = node is null ? 0 : node[0].PairWidth;
                _version = version;
                _index = 0;
                _current = default!;
            }

            /// <summary>Gets the value at the current position of the enumerator.</summary>
            public readonly TValue Current => _current;

            readonly object? IEnumerator.Current => _current;

            /// <summary>Advances the enumerator to the next value.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a value; <see langword="false"/> if it passed the end.</returns>
            /// <exception cref="InvalidOperationException">The map was changed after the enumerator was created.</exception>
            public bool MoveNext()
            {
                if (_map is not null && _version != _map._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                int index = _index;
                if ((uint)index < (uint)_count)
                {
                    _current = _values is null ? _single : _values[index];
                    _index = index + 1;
                    return true;
                }

                _current = default!;
                return false;
            }

            void IEnumerator.Reset()
            {
                if (_map is not null && _version != _map._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                _index = 0;
                _current = default!;
            }

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }

    /// <summary>A live <see cref="ILookup{TKey, TElement}"/> over a map; see <see cref="AsLookup"/>.</summary>
    private sealed class LookupView(SortedMultiMap<TKey, TValue> map) : ILookup<TKey, TValue>
    {
        public int Count => map._keyCount;

        public IEnumerable<TValue> this[TKey key] => map.GetValues(key);

        public bool Contains(TKey key) => map.ContainsKey(key);

        public IEnumerator<IGrouping<TKey, TValue>> GetEnumerator()
        {
            int version = map._version;
            for (Slot[]? node = map._head[0].Next; node is not null; node = node[0].Next)
            {
                yield return new Grouping(node[0].Key, new ValueList(map, node, version));
                if (version != map._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>One key and its values, as an <see cref="IGrouping{TKey, TElement}"/>.</summary>
    private sealed class Grouping(TKey key, ValueList values) : IGrouping<TKey, TValue>, IReadOnlyList<TValue>
    {
        public TKey Key => key;

        public int Count => values.Count;

        public TValue this[int index] => values[index];

        public IEnumerator<TValue> GetEnumerator() => values.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
