using System.Collections;

namespace Lacuna.Collections;

public sealed partial class SegmentTree<T, TOp>
{
    /// <summary>Returns an enumerator that iterates through the elements in order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the tree.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the elements of a <see cref="SegmentTree{T, TOp}"/> in order.</summary>
    /// <remarks>Like an array's enumerator, it is not invalidated by setting elements: it sees the current values.</remarks>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly T[] _nodes;
        private readonly int _start;
        private readonly int _end;
        private int _next;
        private T _current;

        internal Enumerator(SegmentTree<T, TOp> tree)
        {
            _nodes = tree._nodes;
            _start = tree._leafCount;
            _end = tree._leafCount + tree._count;
            _next = _start;
            _current = default!;
        }

        /// <summary>Gets the element at the current position of the enumerator.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next element.</summary>
        /// <returns><see langword="true"/> if there is a next element; <see langword="false"/> at the end.</returns>
        public bool MoveNext()
        {
            if (_next < _end)
            {
                _current = _nodes[_next++];
                return true;
            }

            _current = default!;
            return false;
        }

        void IEnumerator.Reset()
        {
            _next = _start;
            _current = default!;
        }

        /// <summary>Releases nothing; present to implement <see cref="IDisposable"/>.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>
    /// The elements of a <see cref="SegmentTree{T, TOp}"/> whose values pass a predicate, with their indexes, found by
    /// skipping the blocks whose aggregates it rules out, and enumerated in index order without allocating. Returned by
    /// the <see cref="EnumerateMatches(Predicate{T})"/> overloads.
    /// </summary>
    public readonly struct MatchEnumerable : IEnumerable<(int Index, T Value)>
    {
        private readonly SegmentTree<T, TOp> _tree;
        private readonly int _start;
        private readonly int _end;
        private readonly Predicate<T> _predicate;

        internal MatchEnumerable(SegmentTree<T, TOp> tree, int start, int end, Predicate<T> predicate)
        {
            _tree = tree;
            _start = start;
            _end = end;
            _predicate = predicate;
        }

        /// <summary>Returns an enumerator over the matching elements.</summary>
        /// <returns>A <see cref="MatchEnumerator"/>.</returns>
        public MatchEnumerator GetEnumerator() => new(_tree, _start, _end, _predicate);

        IEnumerator<(int Index, T Value)> IEnumerable<(int Index, T Value)>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Enumerates the elements of a <see cref="SegmentTree{T, TOp}"/> whose values pass a predicate, with their
    /// indexes, in index order.
    /// </summary>
    /// <remarks>
    /// Each <see cref="MoveNext"/> resumes the search from the element after the last match and walks to the next one,
    /// calling the predicate as it goes. Between calls it holds only that position, so, like the tree's
    /// <see cref="Enumerator"/>, it is not invalidated by setting elements: those ahead are tested with their current
    /// values.
    /// </remarks>
    public struct MatchEnumerator : IEnumerator<(int Index, T Value)>
    {
        private readonly SegmentTree<T, TOp> _tree;
        private readonly int _start;
        private readonly int _end;
        private readonly Predicate<T> _predicate;
        private int _next;
        private (int Index, T Value) _current;

        internal MatchEnumerator(SegmentTree<T, TOp> tree, int start, int end, Predicate<T> predicate)
        {
            _tree = tree;
            _start = start;
            _end = end;
            _predicate = predicate;
            _next = start;
            _current = default;
        }

        /// <summary>Gets the index and value of the element at the current position of the enumerator.</summary>
        public readonly (int Index, T Value) Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next matching element.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an element; <see langword="false"/> if there are no more.</returns>
        public bool MoveNext()
        {
            int index = _next < _end ? _tree.NextMatch(ref _next, _end, _predicate) : -1;
            if (index >= 0)
            {
                _current = (index, _tree._nodes[_tree._leafCount + index]);
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            _next = _start;
            _current = default;
        }

        /// <summary>Releases nothing; present to implement <see cref="IDisposable"/>.</summary>
        public readonly void Dispose()
        {
        }
    }
}
