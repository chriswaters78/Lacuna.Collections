using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IndexedPriorityQueue<TElement, TPriority>
{
    /// <summary>
    /// Enumerates the entries in the order they would be dequeued, without removing them.
    /// Producing the first k entries costs O(k log k), so this is a cheap way to look at the top k.
    /// </summary>
    /// <returns>An enumerable of (element, priority) pairs, lowest priority first. It is not a live view.</returns>
    public OrderedItemsEnumerable EnumerateOrdered() => new(this);

    /// <summary>
    /// Returns an array of the entries in the order they would be dequeued, without removing them. O(n log n).
    /// </summary>
    /// <returns>A new array of (element, priority) pairs, lowest priority first.</returns>
    public (TElement Element, TPriority Priority)[] ToOrderedArray()
    {
        var result = new (TElement Element, TPriority Priority)[_count];
        int i = 0;
        foreach ((TElement Element, TPriority Priority) item in EnumerateOrdered())
        {
            result[i++] = item;
        }

        return result;
    }

    /// <summary>The queue's (element, priority) pairs in the order they would be dequeued.</summary>
    public readonly struct OrderedItemsEnumerable : IEnumerable<(TElement Element, TPriority Priority)>
    {
        private readonly IndexedPriorityQueue<TElement, TPriority> _queue;

        internal OrderedItemsEnumerable(IndexedPriorityQueue<TElement, TPriority> queue) => _queue = queue;

        /// <summary>Returns an enumerator over the entries, lowest priority first.</summary>
        /// <returns>A struct enumerator.</returns>
        public OrderedItemsEnumerator GetEnumerator() => new(_queue);

        IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Enumerates the entries lowest priority first by walking the heap with a small auxiliary heap of
    /// candidate positions: the next entry is always the best candidate, and its children become candidates.
    /// </summary>
    public struct OrderedItemsEnumerator : IEnumerator<(TElement Element, TPriority Priority)>
    {
        private readonly IndexedPriorityQueue<TElement, TPriority> _queue;
        private readonly int _version;

        /// <summary>A binary min-heap of indices into the queue's heap, ordered like the queue.</summary>
        private int[]? _frontier;
        private int _frontierCount;
        private bool _started;
        private (TElement Element, TPriority Priority) _current;

        internal OrderedItemsEnumerator(IndexedPriorityQueue<TElement, TPriority> queue)
        {
            _queue = queue;
            _version = queue._version;
            _frontier = null;
            _frontierCount = 0;
            _started = false;
            _current = default;
        }

        /// <summary>Gets the current entry.</summary>
        public readonly (TElement Element, TPriority Priority) Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances to the next entry in priority order.</summary>
        /// <returns><see langword="true"/> if there was one; otherwise <see langword="false"/>.</returns>
        /// <exception cref="InvalidOperationException">The queue was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            IndexedPriorityQueue<TElement, TPriority> queue = _queue;
            if (_version != queue._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (!_started)
            {
                _started = true;
                if (queue._count != 0)
                {
                    _frontier = new int[16];
                    _frontier[0] = 0;
                    _frontierCount = 1;
                }
            }

            if (_frontierCount == 0)
            {
                _current = default;
                return false;
            }

            int[] frontier = _frontier!;
            int index = frontier[0];
            ref Node node = ref queue._nodes[index];
            _current = (queue._slots[node.Slot].Element, node.Priority);

            // Pop the best candidate, then add its children.
            int last = frontier[--_frontierCount];
            if (_frontierCount != 0)
            {
                SiftDown(last, 0);
            }

            int firstChild = (index << Log2Arity) + 1;
            int end = Math.Min(firstChild + Arity, queue._count);
            for (int child = firstChild; child < end; child++)
            {
                Push(child);
            }

            return true;
        }

        private void Push(int heapIndex)
        {
            if (_frontierCount == _frontier!.Length)
            {
                Array.Resize(ref _frontier, _frontier.Length * 2);
            }

            int[] frontier = _frontier;
            Node[] nodes = _queue._nodes;
            int i = _frontierCount++;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (!_queue.Precedes(nodes[heapIndex], nodes[frontier[parent]]))
                {
                    break;
                }

                frontier[i] = frontier[parent];
                i = parent;
            }

            frontier[i] = heapIndex;
        }

        private readonly void SiftDown(int heapIndex, int i)
        {
            int[] frontier = _frontier!;
            Node[] nodes = _queue._nodes;
            int count = _frontierCount;
            int child;
            while ((child = (i << 1) + 1) < count)
            {
                if (child + 1 < count && _queue.Precedes(nodes[frontier[child + 1]], nodes[frontier[child]]))
                {
                    child++;
                }

                if (!_queue.Precedes(nodes[frontier[child]], nodes[heapIndex]))
                {
                    break;
                }

                frontier[i] = frontier[child];
                i = child;
            }

            frontier[i] = heapIndex;
        }

        void IEnumerator.Reset()
        {
            if (_version != _queue._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _frontier = null;
            _frontierCount = 0;
            _started = false;
            _current = default;
        }

        /// <summary>Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
