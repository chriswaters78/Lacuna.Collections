using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class CircularBuffer<T>
{
    /// <summary>Returns an enumerator that iterates through the buffer from the oldest element to the newest.</summary>
    /// <returns>An <see cref="Enumerator"/> for the buffer.</returns>
    public Enumerator GetEnumerator() => new(this, backward: false, _version);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the elements from the newest back to the oldest. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates the buffer newest first.</returns>
    public BackwardEnumerable EnumerateBackward() => new(this, _version);

    /// <summary>
    /// An enumerable over a <see cref="CircularBuffer{T}"/> from its newest element to its oldest. It is not a live
    /// view: enumerating it after the buffer has changed throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public readonly struct BackwardEnumerable : IEnumerable<T>
    {
        private readonly CircularBuffer<T> _buffer;
        private readonly int _version;

        internal BackwardEnumerable(CircularBuffer<T> buffer, int version)
        {
            _buffer = buffer;
            _version = version;
        }

        /// <summary>Returns an enumerator that iterates from the newest element to the oldest.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        public Enumerator GetEnumerator() => new(_buffer, backward: true, _version);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Enumerates the elements of a <see cref="CircularBuffer{T}"/>.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly CircularBuffer<T> _buffer;
        private readonly int _version;
        private readonly bool _backward;
        private int _position;
        private T _current;

        internal Enumerator(CircularBuffer<T> buffer, bool backward, int version)
        {
            _buffer = buffer;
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
        /// <exception cref="InvalidOperationException">The buffer was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            CircularBuffer<T> buffer = _buffer;
            if (_version != buffer._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            int position = _position;
            int count = buffer._count;
            if ((uint)position < (uint)count)
            {
                int index = _backward ? count - 1 - position : position;
                _current = buffer._array[buffer.PhysicalIndex(index)];
                _position = position + 1;
                return true;
            }

            _position = count;
            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _buffer._version)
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
