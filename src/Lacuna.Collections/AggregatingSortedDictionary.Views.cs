using System.Collections;
using System.Diagnostics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class AggregatingSortedDictionary<TKey, TValue, TOp>
{
    /// <summary>
    /// A read-only, live view of the keys of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>, in sorted
    /// order. Supports access by index and <see cref="IndexOf"/> in O(log n) expected time.
    /// </summary>
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(AggregatingSortedDictionaryKeyCollectionDebugView<,,>))]
    public sealed class KeyCollection : IList<TKey>, IReadOnlyList<TKey>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;

        internal KeyCollection(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary) => _dictionary = dictionary;

        /// <summary>Gets the number of keys.</summary>
        public int Count => _dictionary.Count;

        bool ICollection<TKey>.IsReadOnly => true;

        /// <summary>Gets the key at the specified index. O(log n) expected.</summary>
        /// <param name="index">The zero-based index of the key.</param>
        /// <returns>The key at <paramref name="index"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
        /// </exception>
        public TKey this[int index] => _dictionary.GetKeyAtIndex(index);

        TKey IList<TKey>.this[int index]
        {
            get => this[index];
            set => throw new NotSupportedException(SR.KeyCollectionSet);
        }

        /// <summary>Determines whether the dictionary contains a key. O(log n) expected.</summary>
        /// <param name="item">The key to locate.</param>
        /// <returns><see langword="true"/> if the key is present; otherwise <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
        public bool Contains(TKey item) => _dictionary.ContainsKey(item);

        /// <summary>Returns the index of a key. O(log n) expected.</summary>
        /// <param name="item">The key to locate.</param>
        /// <returns>The zero-based index of <paramref name="item"/>, or -1 if it is not present.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
        public int IndexOf(TKey item) => _dictionary.IndexOfKey(item);

        /// <summary>Copies the keys, in sorted order, to an array starting at the specified index.</summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
        /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
        /// <exception cref="ArgumentException">The destination array is too small.</exception>
        public void CopyTo(TKey[] array, int arrayIndex)
        {
            _dictionary._engine.CopyKeysTo(array, arrayIndex);
        }

        /// <summary>Returns an enumerator that iterates through the keys in sorted order.</summary>
        /// <returns>An <see cref="Enumerator"/> for the keys.</returns>
        public Enumerator GetEnumerator() => new(_dictionary.GetEnumerator());

        IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void ICollection<TKey>.Add(TKey item) => throw new NotSupportedException(SR.KeyCollectionSet);

        void ICollection<TKey>.Clear() => throw new NotSupportedException(SR.KeyCollectionSet);

        bool ICollection<TKey>.Remove(TKey item) => throw new NotSupportedException(SR.KeyCollectionSet);

        void IList<TKey>.Insert(int index, TKey item) => throw new NotSupportedException(SR.KeyCollectionSet);

        void IList<TKey>.RemoveAt(int index) => throw new NotSupportedException(SR.KeyCollectionSet);

        /// <summary>Enumerates the keys of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> in sorted order.</summary>
        public struct Enumerator : IEnumerator<TKey>
        {
            private AggregatingSortedDictionary<TKey, TValue, TOp>.Enumerator _inner;

            internal Enumerator(AggregatingSortedDictionary<TKey, TValue, TOp>.Enumerator inner) => _inner = inner;

            /// <summary>Gets the key at the current position of the enumerator.</summary>
            public readonly TKey Current => _inner.Current.Key;

            readonly object? IEnumerator.Current => Current;

            /// <summary>Advances the enumerator to the next key.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a key; <see langword="false"/> if it passed the end.</returns>
            /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
            public bool MoveNext() => _inner.MoveNext();

            void IEnumerator.Reset() => _inner.ResetCore();

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// A read-only, live view of the values of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>, in the
    /// order of their keys. Supports access by index in O(log n) expected time.
    /// </summary>
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(AggregatingSortedDictionaryValueCollectionDebugView<,,>))]
    public sealed class ValueCollection : IList<TValue>, IReadOnlyList<TValue>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;

        internal ValueCollection(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary) => _dictionary = dictionary;

        /// <summary>Gets the number of values.</summary>
        public int Count => _dictionary.Count;

        bool ICollection<TValue>.IsReadOnly => true;

        /// <summary>Gets the value at the specified index. O(log n) expected.</summary>
        /// <param name="index">The zero-based index of the value.</param>
        /// <returns>The value of the entry at <paramref name="index"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="index"/> is less than zero or not less than <see cref="Count"/>.
        /// </exception>
        public TValue this[int index] => _dictionary.GetValueAtIndex(index);

        TValue IList<TValue>.this[int index]
        {
            get => this[index];
            set => throw new NotSupportedException(SR.ValueCollectionSet);
        }

        /// <summary>Determines whether the dictionary contains a value. O(n).</summary>
        /// <param name="item">The value to locate, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
        /// <returns><see langword="true"/> if an entry has an equal value; otherwise <see langword="false"/>.</returns>
        public bool Contains(TValue item) => _dictionary.ContainsValue(item);

        /// <summary>Returns the index of the first entry with a value. O(n).</summary>
        /// <param name="item">The value to locate, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
        /// <returns>The zero-based index of the first entry with an equal value, or -1 if there is none.</returns>
        public int IndexOf(TValue item) => _dictionary.IndexOfValue(item);

        /// <summary>Copies the values, in key order, to an array starting at the specified index.</summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
        /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
        /// <exception cref="ArgumentException">The destination array is too small.</exception>
        public void CopyTo(TValue[] array, int arrayIndex)
        {
            _dictionary._engine.CopyValuesTo(array, arrayIndex);
        }

        /// <summary>Returns an enumerator that iterates through the values in key order.</summary>
        /// <returns>An <see cref="Enumerator"/> for the values.</returns>
        public Enumerator GetEnumerator() => new(_dictionary.GetEnumerator());

        IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void ICollection<TValue>.Add(TValue item) => throw new NotSupportedException(SR.ValueCollectionSet);

        void ICollection<TValue>.Clear() => throw new NotSupportedException(SR.ValueCollectionSet);

        bool ICollection<TValue>.Remove(TValue item) => throw new NotSupportedException(SR.ValueCollectionSet);

        void IList<TValue>.Insert(int index, TValue item) => throw new NotSupportedException(SR.ValueCollectionSet);

        void IList<TValue>.RemoveAt(int index) => throw new NotSupportedException(SR.ValueCollectionSet);

        /// <summary>Enumerates the values of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> in key order.</summary>
        public struct Enumerator : IEnumerator<TValue>
        {
            private AggregatingSortedDictionary<TKey, TValue, TOp>.Enumerator _inner;

            internal Enumerator(AggregatingSortedDictionary<TKey, TValue, TOp>.Enumerator inner) => _inner = inner;

            /// <summary>Gets the value at the current position of the enumerator.</summary>
            public readonly TValue Current => _inner.Current.Value;

            readonly object? IEnumerator.Current => Current;

            /// <summary>Advances the enumerator to the next value.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a value; <see langword="false"/> if it passed the end.</returns>
            /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
            public bool MoveNext() => _inner.MoveNext();

            void IEnumerator.Reset() => _inner.ResetCore();

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }
}
