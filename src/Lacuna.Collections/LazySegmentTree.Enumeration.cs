using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LazySegmentTree<T, TAction, TPolicy>
{
    /// <summary>Returns an enumerator that iterates through the elements in order. O(n) to start, then O(1) per element.</summary>
    /// <returns>An <see cref="Enumerator"/> for the tree.</returns>
    /// <remarks>Pushes every pending tag down to the leaves first, so that the enumerator can read them directly.</remarks>
    public Enumerator GetEnumerator()
    {
        PushAll();
        return new Enumerator(this);
    }

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the elements of a <see cref="LazySegmentTree{T, TAction, TPolicy}"/> in order.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly LazySegmentTree<T, TAction, TPolicy> _tree;
        private readonly int _version;
        private readonly int _end;
        private int _next;
        private T _current;

        internal Enumerator(LazySegmentTree<T, TAction, TPolicy> tree)
        {
            _tree = tree;
            _version = tree._version;
            _end = tree._leafCount + tree._count;
            _next = tree._leafCount;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next element.</summary>
        /// <returns><see langword="true"/> if there is a next element; <see langword="false"/> at the end.</returns>
        /// <exception cref="InvalidOperationException">The tree was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_next < _end)
            {
                _current = _tree._nodes[_next++];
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

            _next = _tree._leafCount;
            _current = default!;
        }

        /// <summary>Releases nothing; present to implement <see cref="IDisposable"/>.</summary>
        public readonly void Dispose()
        {
        }
    }
}
