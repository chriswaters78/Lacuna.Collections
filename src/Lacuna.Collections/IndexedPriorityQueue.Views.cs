using System.Collections;
using System.Diagnostics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IndexedPriorityQueue<TElement, TPriority>
{
    /// <summary>The queue's (element, priority) pairs in no particular order.</summary>
    [DebuggerDisplay("Count = {Count}")]
    public sealed class UnorderedItemsCollection : IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
    {
        private readonly IndexedPriorityQueue<TElement, TPriority> _queue;

        internal UnorderedItemsCollection(IndexedPriorityQueue<TElement, TPriority> queue) => _queue = queue;

        /// <summary>Gets the number of entries in the queue.</summary>
        public int Count => _queue._count;

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;

        void ICollection.CopyTo(Array array, int index)
        {
            CollectionHelpers.CopyTo(this, Count, array, index);
        }

        /// <summary>Returns an enumerator over the entries in heap order.</summary>
        /// <returns>A struct enumerator.</returns>
        public Enumerator GetEnumerator() => new(_queue);

        IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() =>
            _queue._count == 0 ? ((IEnumerable<(TElement, TPriority)>)[]).GetEnumerator() : GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<(TElement Element, TPriority Priority)>)this).GetEnumerator();

        /// <summary>Enumerates the entries in heap order.</summary>
        public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
        {
            private readonly IndexedPriorityQueue<TElement, TPriority> _queue;
            private readonly int _version;
            private int _index;
            private (TElement Element, TPriority Priority) _current;

            internal Enumerator(IndexedPriorityQueue<TElement, TPriority> queue)
            {
                _queue = queue;
                _version = queue._version;
                _index = 0;
                _current = default;
            }

            /// <summary>Gets the current entry.</summary>
            public readonly (TElement Element, TPriority Priority) Current => _current;

            readonly object IEnumerator.Current => _current;

            /// <summary>Advances to the next entry.</summary>
            /// <returns><see langword="true"/> if there was one; otherwise <see langword="false"/>.</returns>
            /// <exception cref="InvalidOperationException">The queue was changed after the enumerator was created.</exception>
            public bool MoveNext()
            {
                IndexedPriorityQueue<TElement, TPriority> queue = _queue;
                if (_version != queue._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                if ((uint)_index < (uint)queue._count)
                {
                    ref Node node = ref queue._nodes[_index];
                    _current = (queue._slots[node.Slot].Element, node.Priority);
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

            /// <summary>Does nothing.</summary>
            public readonly void Dispose()
            {
            }
        }
    }
}
