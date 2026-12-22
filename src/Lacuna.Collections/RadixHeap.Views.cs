using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class RadixHeap<TElement, TPriority>
{
    /// <summary>Enumerates the entries of a <see cref="RadixHeap{TElement, TPriority}"/> in no particular order.</summary>
    /// <remarks>Enumerating after the queue has changed throws <see cref="InvalidOperationException"/>.</remarks>
    public sealed class UnorderedItemsCollection : IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
    {
        private readonly RadixHeap<TElement, TPriority> _queue;

        internal UnorderedItemsCollection(RadixHeap<TElement, TPriority> queue) => _queue = queue;

        /// <summary>Gets the number of entries in the queue.</summary>
        public int Count => _queue._count;

        object ICollection.SyncRoot => this;

        bool ICollection.IsSynchronized => false;

        /// <summary>Returns an enumerator over the entries.</summary>
        /// <returns>An <see cref="Enumerator"/> for the queue.</returns>
        public Enumerator GetEnumerator() => new(_queue);

        IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void ICollection.CopyTo(Array array, int index)
        {
            CollectionHelpers.CopyTo(this, Count, array, index);
        }

        /// <summary>Enumerates the entries of a <see cref="RadixHeap{TElement, TPriority}"/> in no particular order.</summary>
        public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
        {
            private readonly RadixHeap<TElement, TPriority> _queue;
            private readonly int _version;
            private int _bucket;
            private int _position;
            private (TElement Element, TPriority Priority) _current;

            internal Enumerator(RadixHeap<TElement, TPriority> queue)
            {
                _queue = queue;
                _version = queue._version;
                _bucket = 0;
                _position = 0;
                _current = default;
            }

            /// <summary>Gets the entry at the current position of the enumerator.</summary>
            public readonly (TElement Element, TPriority Priority) Current => _current;

            readonly object IEnumerator.Current => _current;

            /// <summary>Advances the enumerator to the next entry.</summary>
            /// <returns><see langword="true"/> if there was another entry; otherwise <see langword="false"/>.</returns>
            /// <exception cref="InvalidOperationException">The queue was changed after the enumerator was created.</exception>
            public bool MoveNext()
            {
                RadixHeap<TElement, TPriority> queue = _queue;
                if (_version != queue._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                Bucket[] buckets = queue._buckets;
                for (; _bucket < buckets.Length; _bucket++, _position = 0)
                {
                    ref Bucket bucket = ref buckets[_bucket];
                    _position = Math.Max(_position, bucket.Start);
                    while (_position < bucket.End)
                    {
                        ref Item item = ref bucket.Items[_position++];
                        if (item.Slot != Dead)
                        {
                            _current = (item.Element, item.Priority);
                            return true;
                        }
                    }
                }

                _current = default;
                return false;
            }

            /// <summary>Sets the enumerator back to before the first entry.</summary>
            /// <exception cref="InvalidOperationException">The queue was changed after the enumerator was created.</exception>
            public void Reset()
            {
                if (_version != _queue._version)
                {
                    ThrowHelper.ThrowVersionChanged();
                }

                _bucket = 0;
                _position = 0;
                _current = default;
            }

            /// <summary>Releases nothing; present for <see cref="IDisposable"/>.</summary>
            public readonly void Dispose()
            {
            }
        }
    }
}
