using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IntervalTree<TKey, TValue>
{
    /// <summary>Returns an enumerator that iterates through the entries in (start, end) order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the tree.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<KeyValuePair<Interval<TKey>, TValue>> IEnumerable<KeyValuePair<Interval<TKey>, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Returns the entries whose interval contains a point (a stabbing query), in (start, end) order.
    /// O(log n) to the first match, then at most O(log n) per further match.
    /// </summary>
    /// <param name="point">The point to test.</param>
    /// <returns>
    /// An enumerable over every entry with <c>start ≤ point &lt; end</c> (half-open) or
    /// <c>start ≤ point ≤ end</c> (closed).
    /// </returns>
    /// <remarks>
    /// Enumerating does not allocate. The query is not a live view: enumerating it after the tree has
    /// changed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public OverlapEnumerable EnumerateContaining(TKey point) => new(this, PointQuery(point));

    /// <summary>
    /// Returns the entries whose interval overlaps a range, in (start, end) order.
    /// O(log n) to the first match, then at most O(log n) per further match.
    /// </summary>
    /// <param name="start">The start of the range.</param>
    /// <param name="end">The end of the range, interpreted with the tree's <see cref="Bounds"/>.</param>
    /// <returns>
    /// An enumerable over every entry that shares at least one point with the range: for a half-open tree,
    /// <c>entry.start &lt; end</c> and <c>entry.end &gt; start</c>; for a closed tree, <c>entry.start ≤ end</c>
    /// and <c>entry.end ≥ start</c>.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="start"/> is greater than <paramref name="end"/>.</exception>
    /// <remarks>
    /// For a half-open tree, an empty range (<paramref name="start"/> equal to <paramref name="end"/>)
    /// overlaps nothing; use <see cref="EnumerateContaining(TKey)"/> to find what covers an instant.
    /// Enumerating does not allocate. The query is not a live view: enumerating it after the tree has
    /// changed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public OverlapEnumerable EnumerateOverlapping(TKey start, TKey end) => new(this, RangeQuery(start, end));

    /// <summary>Enumerates the entries of an <see cref="IntervalTree{TKey, TValue}"/> in (start, end) order.</summary>
    /// <remarks>Each node links to its parent, so the walk needs no stack; each step is O(1) amortized.</remarks>
    public struct Enumerator : IEnumerator<KeyValuePair<Interval<TKey>, TValue>>
    {
        private readonly IntervalTree<TKey, TValue> _tree;
        private readonly int _version;
        private Node? _next;
        private KeyValuePair<Interval<TKey>, TValue> _current;

        internal Enumerator(IntervalTree<TKey, TValue> tree)
        {
            _tree = tree;
            _version = tree._version;
            _next = tree._root is null ? null : Leftmost(tree._root);
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<Interval<TKey>, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">The tree was changed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_next is { } node)
            {
                _current = ToPair(node);
                _next = Successor(node);
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _tree._root is null ? null : Leftmost(_tree._root);
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>
    /// The entries of an <see cref="IntervalTree{TKey, TValue}"/> that overlap a range or contain a point,
    /// enumerated in (start, end) order without allocating.
    /// </summary>
    public readonly struct OverlapEnumerable : IEnumerable<KeyValuePair<Interval<TKey>, TValue>>
    {
        private readonly IntervalTree<TKey, TValue> _tree;
        private readonly Query _query;
        private readonly int _version;

        internal OverlapEnumerable(IntervalTree<TKey, TValue> tree, Query query)
        {
            _tree = tree;
            _query = query;
            _version = tree._version;
        }

        /// <summary>Returns an enumerator over the matching entries.</summary>
        /// <returns>An <see cref="OverlapEnumerator"/>.</returns>
        public OverlapEnumerator GetEnumerator() => new(_tree, _query, _version);

        IEnumerator<KeyValuePair<Interval<TKey>, TValue>> IEnumerable<KeyValuePair<Interval<TKey>, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Enumerates the entries of an <see cref="IntervalTree{TKey, TValue}"/> that overlap a range or contain
    /// a point, in (start, end) order.
    /// </summary>
    /// <remarks>
    /// The enumerator holds only the last node it returned. Each step searches onward from that node,
    /// climbing through parent links, so it needs no stack and does not allocate.
    /// </remarks>
    public struct OverlapEnumerator : IEnumerator<KeyValuePair<Interval<TKey>, TValue>>
    {
        private const int NotStarted = 0;
        private const int Running = 1;
        private const int Finished = 2;

        private readonly IntervalTree<TKey, TValue> _tree;
        private readonly Query _query;
        private readonly int _version;
        private Node? _node;
        private int _state;
        private KeyValuePair<Interval<TKey>, TValue> _current;

        internal OverlapEnumerator(IntervalTree<TKey, TValue> tree, Query query, int version)
        {
            _tree = tree;
            _query = query;
            _version = version;
            _node = null;
            _state = NotStarted;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<Interval<TKey>, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next matching entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if there are no more.</returns>
        /// <exception cref="InvalidOperationException">The tree was changed after the query was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            Node? next = _state switch
            {
                NotStarted => _tree.FirstMatch(_tree._root, _query, out _),
                Running => _tree.NextMatch(_node!, _query),
                _ => null,
            };

            if (next is null)
            {
                _node = null;
                _state = Finished;
                _current = default;
                return false;
            }

            _node = next;
            _state = Running;
            _current = ToPair(next);
            return true;
        }

        void IEnumerator.Reset()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _node = null;
            _state = NotStarted;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
