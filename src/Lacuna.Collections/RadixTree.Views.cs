using System.Collections;
using System.Diagnostics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class RadixTree<TValue>
{
    /// <summary>The keys of a <see cref="RadixTree{TValue}"/>, in ordinal order. A live, read-only view.</summary>
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(RadixTreeKeyCollectionDebugView<>))]
    public sealed class KeyCollection : ICollection<string>, IReadOnlyCollection<string>
    {
        private readonly RadixTree<TValue> _tree;

        internal KeyCollection(RadixTree<TValue> tree) => _tree = tree;

        /// <summary>Gets the number of keys.</summary>
        public int Count => _tree.Count;

        bool ICollection<string>.IsReadOnly => true;

        /// <summary>Returns an enumerator over the keys in ordinal order.</summary>
        /// <returns>An enumerator.</returns>
        public Enumerator GetEnumerator() => new(_tree.GetEnumerator());

        IEnumerator<string> IEnumerable<string>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Determines whether the tree contains a key. O(m) for a key of length m.</summary>
        /// <param name="item">The key to find.</param>
        /// <returns><see langword="true"/> if the key is in the tree; otherwise <see langword="false"/>.</returns>
        public bool Contains(string item) => _tree.ContainsKey(item);

        /// <summary>Copies the keys, in ordinal order, to an array.</summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
        /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
        /// <exception cref="ArgumentException">The destination array is too small.</exception>
        public void CopyTo(string[] array, int arrayIndex)
        {
            CollectionHelpers.ValidateCopyToArguments(_tree.Count, array, arrayIndex);
            foreach (string key in this)
            {
                array[arrayIndex++] = key;
            }
        }

        void ICollection<string>.Add(string item) => throw new NotSupportedException(SR.KeyCollectionSet);

        void ICollection<string>.Clear() => throw new NotSupportedException(SR.KeyCollectionSet);

        bool ICollection<string>.Remove(string item) => throw new NotSupportedException(SR.KeyCollectionSet);

        /// <summary>Enumerates the keys of a <see cref="RadixTree{TValue}"/>.</summary>
        public struct Enumerator : IEnumerator<string>
        {
            private RadixTree<TValue>.Enumerator _inner;

            internal Enumerator(RadixTree<TValue>.Enumerator inner) => _inner = inner;

            /// <summary>Gets the key at the current position.</summary>
            public readonly string Current => _inner.Current.Key;

            readonly object IEnumerator.Current => Current;

            /// <summary>Advances to the next key.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a key; <see langword="false"/> if it passed the end.</returns>
            public bool MoveNext() => _inner.MoveNext();

            void IEnumerator.Reset() => ((IEnumerator)_inner).Reset();

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }

    /// <summary>The values of a <see cref="RadixTree{TValue}"/>, in ordinal order of their keys. A live, read-only view.</summary>
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(CollectionDebugView<>))]
    public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
    {
        private readonly RadixTree<TValue> _tree;

        internal ValueCollection(RadixTree<TValue> tree) => _tree = tree;

        /// <summary>Gets the number of values.</summary>
        public int Count => _tree.Count;

        bool ICollection<TValue>.IsReadOnly => true;

        /// <summary>Returns an enumerator over the values in ordinal order of their keys.</summary>
        /// <returns>An enumerator.</returns>
        public Enumerator GetEnumerator() => new(_tree.GetEnumerator());

        IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Determines whether any key has the specified value. O(n).</summary>
        /// <param name="item">The value to find.</param>
        /// <returns><see langword="true"/> if the value is in the tree; otherwise <see langword="false"/>.</returns>
        public bool Contains(TValue item)
        {
            foreach (TValue value in this)
            {
                if (EqualityComparer<TValue>.Default.Equals(value, item))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Copies the values, in ordinal order of their keys, to an array.</summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The index in <paramref name="array"/> at which copying begins.</param>
        /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
        /// <exception cref="ArgumentException">The destination array is too small.</exception>
        public void CopyTo(TValue[] array, int arrayIndex)
        {
            CollectionHelpers.ValidateCopyToArguments(_tree.Count, array, arrayIndex);
            foreach (TValue value in this)
            {
                array[arrayIndex++] = value;
            }
        }

        void ICollection<TValue>.Add(TValue item) => throw new NotSupportedException(SR.ValueCollectionSet);

        void ICollection<TValue>.Clear() => throw new NotSupportedException(SR.ValueCollectionSet);

        bool ICollection<TValue>.Remove(TValue item) => throw new NotSupportedException(SR.ValueCollectionSet);

        /// <summary>Enumerates the values of a <see cref="RadixTree{TValue}"/>.</summary>
        public struct Enumerator : IEnumerator<TValue>
        {
            private RadixTree<TValue>.Enumerator _inner;

            internal Enumerator(RadixTree<TValue>.Enumerator inner) => _inner = inner;

            /// <summary>Gets the value at the current position.</summary>
            public readonly TValue Current => _inner.Current.Value;

            readonly object? IEnumerator.Current => Current;

            /// <summary>Advances to the next value.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to a value; <see langword="false"/> if it passed the end.</returns>
            public bool MoveNext() => _inner.MoveNext();

            void IEnumerator.Reset() => ((IEnumerator)_inner).Reset();

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }
}
