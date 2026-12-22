using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class FenwickTree<T>
{
    /// <summary>Returns an enumerator that iterates through the values in index order. O(n) in total.</summary>
    /// <returns>An <see cref="Enumerator"/> for the tree.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the values of a <see cref="FenwickTree{T}"/> in index order.</summary>
    /// <remarks>Each step recovers one value from the tree, which is O(1) on average.</remarks>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly FenwickTree<T> _tree;
        private readonly int _version;
        private int _index;
        private T _current;

        internal Enumerator(FenwickTree<T> tree)
        {
            _tree = tree;
            _version = tree._version;
            _index = 0;
            _current = default!;
        }

        /// <summary>Gets the value at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next value.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to a value; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The tree was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_index < _tree.Count)
            {
                _current = _tree.GetCore(_index++);
                return true;
            }

            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _tree._version)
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
