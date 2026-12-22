using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class Deque<T>
{
    /// <summary>Returns an enumerator that iterates through the deque from the first element to the last.</summary>
    /// <returns>An <see cref="Enumerator"/> for the deque.</returns>
    public Enumerator GetEnumerator() => new(this, backward: false, _version);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the elements from the last back to the first. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates the deque backwards.</returns>
    public BackwardEnumerable EnumerateBackward() => new(this, _version);

    /// <summary>
    /// An enumerable over a <see cref="Deque{T}"/> from its last element to its first. It is not a live view:
    /// enumerating it after the deque has changed throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public readonly struct BackwardEnumerable : IEnumerable<T>
    {
        private readonly Deque<T> _deque;
        private readonly int _version;

        internal BackwardEnumerable(Deque<T> deque, int version)
        {
            _deque = deque;
            _version = version;
        }

        /// <summary>Returns an enumerator that iterates from the last element to the first.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        public Enumerator GetEnumerator() => new(_deque, backward: true, _version);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Enumerates the elements of a <see cref="Deque{T}"/>.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly Deque<T> _deque;
        private readonly int _version;
        private readonly bool _backward;
        private int _position;
        private T _current;

        internal Enumerator(Deque<T> deque, bool backward, int version)
        {
            _deque = deque;
            _version = version;
            _backward = backward;
            _position = 0;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next element.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an element; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The deque was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            Deque<T> deque = _deque;
            if (_version != deque._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            int position = _position;
            int count = deque._count;
            if ((uint)position < (uint)count)
            {
                int index = _backward ? count - 1 - position : position;
                _current = deque._array[deque.PhysicalIndex(index)];
                _position = position + 1;
                return true;
            }

            _position = count;
            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _deque._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _position = 0;
            _current = default!;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
