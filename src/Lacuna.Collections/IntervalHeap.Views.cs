using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IntervalHeap<TElement, TPriority>
{
    /// <summary>Enumerates the entries of an <see cref="IntervalHeap{TElement, TPriority}"/> in no particular order.</summary>
    /// <remarks>The collection is a live view of the queue; its enumerators are invalidated by any change to the queue.</remarks>
    public sealed class UnorderedItemsCollection : IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
    {
        private readonly IntervalHeap<TElement, TPriority> _queue;

        internal UnorderedItemsCollection(IntervalHeap<TElement, TPriority> queue) => _queue = queue;

        /// <summary>Gets the number of entries in the queue.</summary>
        public int Count => _queue._count;

        object ICollection.SyncRoot => this;

        bool ICollection.IsSynchronized => false;

        void ICollection.CopyTo(Array array, int index)
        {
            CollectionHelpers.CopyTo(this, Count, array, index);
        }

        /// <summary>Returns an enumerator that iterates through the entries.</summary>
        /// <returns>An <see cref="Enumerator"/> for the entries.</returns>
        public Enumerator GetEnumerator() => new(_queue);

        IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator()
            => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Enumerates the entries of an <see cref="IntervalHeap{TElement, TPriority}"/> in no particular order.</summary>
        public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
        {
            private readonly IntervalHeap<TElement, TPriority> _queue;
            private readonly int _version;
            private int _index;
            private (TElement Element, TPriority Priority) _current;

            internal Enumerator(IntervalHeap<TElement, TPriority> queue)
            {
                _queue = queue;
                _version = queue._version;
                _index = 0;
                _current = default;
            }

            /// <summary>Gets the entry at the current position of the enumerator.</summary>
            public readonly (TElement Element, TPriority Priority) Current => _current;

            readonly object IEnumerator.Current => _current;

            /// <summary>Advances the enumerator to the next entry.</summary>
            /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
            /// <exception cref="InvalidOperationException">The queue was changed after the enumerator was created.</exception>
            public bool MoveNext()
            {
                IntervalHeap<TElement, TPriority> queue = _queue;
                if (_version != queue._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                if ((uint)_index < (uint)queue._count)
                {
                    _current = queue.ItemAt(_index);
                    _index++;
                    return true;
                }

                _index = queue._count + 1;
                _current = default;
                return false;
            }

            void IEnumerator.Reset()
            {
                if (_version != _queue._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                _index = 0;
                _current = default;
            }

            /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
            public readonly void Dispose()
            {
            }

        }
    }

    private (TElement Element, TPriority Priority) ItemAt(int position)
    {
        Node node = _nodes[position];
        return (_entries[node.Slot].Element, node.Priority);
    }
}
