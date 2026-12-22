using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class DoublyLinkedList<T>
{
    /// <summary>Returns an enumerator that iterates through the list from <see cref="First"/> to <see cref="Last"/>.</summary>
    /// <returns>An <see cref="Enumerator"/> for the list.</returns>
    /// <remarks>Each element is visited once, whether or not the list is circular.</remarks>
    public Enumerator GetEnumerator() => new(this, First, backward: false, wrap: false, _version);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the elements from <see cref="Last"/> back to <see cref="First"/>. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates the list backwards.</returns>
    /// <remarks>This does not change the list; <see cref="Reverse()"/> reverses it in place.</remarks>
    public TraversalEnumerable EnumerateBackward() => new(this, Last, backward: true, wrap: false, _version);

    /// <summary>Returns the elements starting at the specified node and moving forwards.</summary>
    /// <param name="node">The node to start at.</param>
    /// <returns>
    /// An enumerable that runs from <paramref name="node"/> to <see cref="Last"/>. If the list is circular it continues
    /// from <see cref="First"/> and stops before reaching <paramref name="node"/> again, so it visits every element once.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public TraversalEnumerable EnumerateFrom(DoublyLinkedListNode<T> node)
    {
        ValidateOwned(node, nameof(node));
        return new TraversalEnumerable(this, node, backward: false, wrap: IsCircular, _version);
    }

    /// <summary>Returns the elements starting at the specified node and moving backwards.</summary>
    /// <param name="node">The node to start at.</param>
    /// <returns>
    /// An enumerable that runs from <paramref name="node"/> back to <see cref="First"/>. If the list is circular it
    /// continues from <see cref="Last"/> and stops before reaching <paramref name="node"/> again, so it visits every
    /// element once.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public TraversalEnumerable EnumerateBackwardFrom(DoublyLinkedListNode<T> node)
    {
        ValidateOwned(node, nameof(node));
        return new TraversalEnumerable(this, node, backward: true, wrap: IsCircular, _version);
    }

    /// <summary>
    /// An enumerable over part or all of a <see cref="DoublyLinkedList{T}"/>, in either direction. It is not a live view:
    /// enumerating it after the list has changed throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public readonly struct TraversalEnumerable : IEnumerable<T>
    {
        private readonly DoublyLinkedList<T> _list;
        private readonly DoublyLinkedListNode<T>? _start;
        private readonly bool _backward;
        private readonly bool _wrap;
        private readonly int _version;

        internal TraversalEnumerable(DoublyLinkedList<T> list, DoublyLinkedListNode<T>? start, bool backward, bool wrap, int version)
        {
            _list = list;
            _start = start;
            _backward = backward;
            _wrap = wrap;
            _version = version;
        }

        /// <summary>Returns an enumerator for the traversal.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        public Enumerator GetEnumerator() => new(_list, _start, _backward, _wrap, _version);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Enumerates the elements of a <see cref="DoublyLinkedList{T}"/>.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly DoublyLinkedList<T> _list;
        private readonly DoublyLinkedListNode<T>? _start;
        private readonly bool _backward;
        private readonly bool _wrap;
        private readonly int _version;
        private DoublyLinkedListNode<T>? _node;
        private bool _started;
        private T _current;

        internal Enumerator(DoublyLinkedList<T> list, DoublyLinkedListNode<T>? start, bool backward, bool wrap, int version)
        {
            _list = list;
            _start = start;
            _backward = backward;
            _wrap = wrap;
            _version = version;
            _node = null;
            _started = false;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next element.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an element; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The list was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            DoublyLinkedListNode<T>? node = _node;
            if (node is not null && !_wrap)
            {
                // Common case: a step that neither wraps nor needs to watch for the start node.
                DoublyLinkedListNode<T> step = _backward ? node._prev! : node._next!;
                if (step._kind == LinkedNodeKind.Element)
                {
                    _node = step;
                    _current = step._value;
                    return true;
                }
            }

            return MoveNextRare();
        }

        private bool MoveNextRare()
        {
            DoublyLinkedListNode<T>? next;
            if (!_started)
            {
                _started = true;
                next = _start;
            }
            else if (_node is null)
            {
                return false;
            }
            else
            {
                next = _backward ? _node._prev! : _node._next!;
                if (next._kind != LinkedNodeKind.Element)
                {
                    next = _wrap ? (_backward ? next._prev : next._next) : null;
                }

                if (_wrap && next == _start)
                {
                    next = null;
                }
            }

            _node = next;
            if (next is null)
            {
                _current = default!;
                return false;
            }

            _current = next._value;
            return true;
        }

        void IEnumerator.Reset()
        {
            if (_version != _list._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _node = null;
            _started = false;
            _current = default!;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
