using System.Collections;

namespace Lacuna.Collections;

public sealed partial class LockFreeStack<T>
{
    /// <summary>Returns an enumerator over the items, top first.</summary>
    /// <returns>The enumerator.</returns>
    /// <remarks>
    /// An exact snapshot: the items of the stack as it was when this method was called, whatever other threads do
    /// afterwards, as with <see cref="System.Collections.Concurrent.ConcurrentStack{T}"/>. It never throws and
    /// doesn't allocate (the enumerator is a struct). It keeps the snapshot's nodes alive until it is done.
    /// </remarks>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates a snapshot of a <see cref="LockFreeStack{T}"/>, top first.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly Node? _first;
        private Node? _next;
        private T _current;

        internal Enumerator(LockFreeStack<T> stack)
        {
            _first = Volatile.Read(ref stack._head);
            _next = _first;
            _current = default!;
        }

        /// <summary>The item at the enumerator's position.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Moves to the next item.</summary>
        /// <returns>Whether there was one.</returns>
        public bool MoveNext()
        {
            if (_next is null)
            {
                _current = default!;
                return false;
            }

            _current = _next.Value;
            _next = _next.Next;
            return true;
        }

        /// <summary>Goes back to the start of the same snapshot.</summary>
        public void Reset()
        {
            _next = _first;
            _current = default!;
        }

        /// <summary>Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
