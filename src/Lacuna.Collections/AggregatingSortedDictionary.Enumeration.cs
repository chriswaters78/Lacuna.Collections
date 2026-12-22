using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class AggregatingSortedDictionary<TKey, TValue, TOp>
{
    /// <summary>Returns an enumerator that iterates through the entries in key order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the dictionary.</returns>
    public Enumerator GetEnumerator() => new(this, _engine.First, _engine.Count, _engine.Version);

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the entries in descending key order. Each step is O(1).</summary>
    /// <returns>An enumerable that iterates from the largest key to the smallest.</returns>
    /// <remarks>Like <see cref="SortedSet{T}.Reverse"/>, this does not change the dictionary.</remarks>
    public ReverseEnumerable Reverse() => new(this, _engine.Last, _engine.Count, _engine.Version);

    /// <summary>Returns the entries in a range of indexes, in key order. O(log n) to start, then O(1) per entry.</summary>
    /// <param name="index">The zero-based index of the first entry.</param>
    /// <param name="count">The number of entries.</param>
    /// <returns>An enumerable over the range.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>
    /// The range is fixed when this method is called. Enumerating it after an entry has been added or
    /// removed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateRange(int index, int count)
    {
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfRange(index, count);
        return new RangeEnumerable(this, start, count, _engine.Version);
    }

    /// <summary>Returns the entries whose keys lie between two keys, inclusive, in key order. O(log n) to start, then O(1) per entry.</summary>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <returns>An enumerable over every entry whose key <c>k</c> satisfies <paramref name="lowerKey"/> ≤ <c>k</c> ≤ <paramref name="upperKey"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>
    /// Unlike <see cref="SortedSet{T}.GetViewBetween"/> this is not a live view and does not allocate: the range
    /// is fixed when this method is called, and enumerating it after an entry has been added or removed throws
    /// <see cref="InvalidOperationException"/>.
    /// </remarks>
    public RangeEnumerable EnumerateBetween(TKey lowerKey, TKey upperKey)
    {
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfKeyRange(lowerKey, upperKey, out int count);
        return new RangeEnumerable(this, start, count, _engine.Version);
    }

    /// <summary>
    /// Returns every entry whose value passes <paramref name="predicate"/>, in key order, skipping each run of
    /// entries whose aggregate the predicate rules out. O((k + 1) log n) expected for k matches when the predicate is
    /// exact on aggregates (see remarks).
    /// </summary>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of runs of entries and to single values. It must be <em>sound</em>:
    /// if it returns <see langword="false"/> for the aggregate of a run, it must return <see langword="false"/> for
    /// every value in the run. For example, <c>v =&gt; v &gt;= x</c> with <see cref="MaxMonoid{T}"/>, for values that
    /// are never NaN.
    /// </param>
    /// <returns>An enumerable over every entry whose own value passes <paramref name="predicate"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The result is that of filtering every entry with <paramref name="predicate"/>, but the search walks the skip
    /// list from the top: a link whose aggregate the predicate rules out is skipped whole, a link it does not rule out
    /// is searched one level down, and each entry reached at the bottom is tested on its own value. This is the third
    /// kind of query an aggregate supports, after folding a range (<see cref="AggregateRange(int, int)"/>) and finding
    /// where a running aggregate crosses a boundary (<see cref="MaxRight"/>): <see cref="MaxRight"/> finds the first
    /// match, this finds them all.
    /// </para>
    /// <para>
    /// The cost is O((k + 1) log n) expected predicate calls for k matches when the predicate is also <em>exact</em>
    /// on aggregates, true for a run only if some value in it passes, as <c>max &gt;= x</c>, <c>min &lt;= x</c> and
    /// <see cref="AnyMonoid"/>'s <c>b =&gt; b</c> are. A looser predicate makes the search descend into runs that hold
    /// no match; it still tests each link at most once, so it never costs more than a constant times a scan.
    /// </para>
    /// <para>
    /// Every entry returned has been tested on its own value, so a predicate that is not sound never adds an entry
    /// that fails; it can only miss entries in the runs it wrongly rules out. The predicate is never called with
    /// <see cref="IMonoid{T}.Identity"/>, and every run it sees lies within the range searched.
    /// </para>
    /// <para>
    /// The predicate runs as the result is enumerated, not when this method is called. Enumerating after an entry has
    /// been added or removed throws <see cref="InvalidOperationException"/>. Changing a value is allowed: entries not
    /// yet reached are tested with their current values. Use <see cref="IndexOfKey"/> to find a match's index.
    /// </para>
    /// <para>
    /// <see cref="ThresholdSearchExtensions"/> has ready-made searches: every value at least a threshold with
    /// <see cref="MaxMonoid{T}"/>, at most one with <see cref="MinMonoid{T}"/>, and every <see langword="true"/>
    /// value with <see cref="AnyMonoid"/>.
    /// </para>
    /// </remarks>
    public MatchEnumerable EnumerateMatches(Predicate<TValue> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfSearch(0, _engine.Count, out int budget);
        return new MatchEnumerable(this, start, budget, predicate, _engine.Version);
    }

    /// <summary>
    /// Returns every entry in a range of indexes whose value passes <paramref name="predicate"/>, in key order,
    /// skipping each run of entries whose aggregate the predicate rules out. O(log n) expected to start, then
    /// O((k + 1) log n) expected for k matches when the predicate is exact on aggregates.
    /// </summary>
    /// <param name="index">The zero-based index of the first entry in the range.</param>
    /// <param name="count">The number of entries in the range.</param>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of runs of entries and to single values. It must be <em>sound</em>:
    /// if it returns <see langword="false"/> for the aggregate of a run, it must return <see langword="false"/> for
    /// every value in the run.
    /// </param>
    /// <returns>An enumerable over every entry in the range whose own value passes <paramref name="predicate"/>, in ascending key order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> or <paramref name="count"/> is less than zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="index"/> and <paramref name="count"/> do not denote a valid range of entries.</exception>
    /// <remarks>
    /// See <see cref="EnumerateMatches"/> for the predicate's contract and the cost. Named apart from
    /// <see cref="EnumerateMatchesBetween"/>, as <see cref="AggregateRange(int, int)"/> is from
    /// <see cref="AggregateBetween"/>, so that the two can't be confused when the keys are <see cref="int"/>.
    /// </remarks>
    public MatchEnumerable EnumerateMatchesRange(int index, int count, Predicate<TValue> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfSearch(index, count, out int budget);
        return new MatchEnumerable(this, start, budget, predicate, _engine.Version);
    }

    /// <summary>
    /// Returns every entry whose key lies between two keys, inclusive, and whose value passes
    /// <paramref name="predicate"/>, in key order, skipping each run of entries whose aggregate the predicate rules
    /// out. O(log n) expected to start, then O((k + 1) log n) expected for k matches when the predicate is exact on
    /// aggregates.
    /// </summary>
    /// <param name="lowerKey">The lowest key to include.</param>
    /// <param name="upperKey">The highest key to include.</param>
    /// <param name="predicate">
    /// A test that is applied both to aggregates of runs of entries and to single values. It must be <em>sound</em>:
    /// if it returns <see langword="false"/> for the aggregate of a run, it must return <see langword="false"/> for
    /// every value in the run.
    /// </param>
    /// <returns>
    /// An enumerable over every entry whose key <c>k</c> satisfies <paramref name="lowerKey"/> ≤ <c>k</c> ≤
    /// <paramref name="upperKey"/> and whose own value passes <paramref name="predicate"/>, in ascending key order.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="predicate"/>, <paramref name="lowerKey"/> or <paramref name="upperKey"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="lowerKey"/> is greater than <paramref name="upperKey"/>.</exception>
    /// <remarks>
    /// See <see cref="EnumerateMatches"/> for the predicate's contract and the cost. Both bounds are inclusive, as in
    /// <see cref="AggregateBetween"/> and <see cref="EnumerateBetween"/>.
    /// </remarks>
    public MatchEnumerable EnumerateMatchesBetween(TKey lowerKey, TKey upperKey, Predicate<TValue> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        SkipListSlot<TKey, TValue>[]? start = _engine.StartOfSearchBetween(lowerKey, upperKey, out int budget);
        return new MatchEnumerable(this, start, budget, predicate, _engine.Version);
    }

    /// <summary>Enumerates the entries of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> in ascending key order.</summary>
    public struct Enumerator: IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _total;
        private readonly int _version;
        private SkipListSlot<TKey, TValue>[]? _next;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal Enumerator(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                SkipListSlot<TKey, TValue>[] node = _next!;
                _current = Entry(node);
                _next = node[0].Next;
                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset() => ResetCore();

        /// <summary>Rewinds in place; lets the key and value enumerators reset the enumerator they wrap without boxing it.</summary>
        internal void ResetCore()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>Enumerates the entries of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> in descending key order.</summary>
    public struct ReverseEnumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _total;
        private readonly int _version;
        private SkipListSlot<TKey, TValue>[]? _next;
        private int _remaining;
        private KeyValuePair<TKey, TValue> _current;

        internal ReverseEnumerator(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _total = count;
            _version = version;
            _next = start;
            _remaining = count;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next (smaller) key.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">An entry was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (_remaining > 0)
            {
                SkipListSlot<TKey, TValue>[] node = _next!;
                _current = Entry(node);
                _next = node[0].Prev;
                _remaining--;
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _remaining = _total;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>A range of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>, enumerated in ascending key order without allocating.</summary>
    public readonly struct RangeEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal RangeEnumerable(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Gets the number of entries in the range.</summary>
        public int Count => _count;

        /// <summary>Returns an enumerator over the range.</summary>
        /// <returns>An <see cref="Enumerator"/> for the range.</returns>
        public Enumerator GetEnumerator() => new(_dictionary, _start, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The entries of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>, enumerated in descending key order without allocating.</summary>
    public readonly struct ReverseEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _count;
        private readonly int _version;

        internal ReverseEnumerable(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary, SkipListSlot<TKey, TValue>[]? start, int count, int version)
        {
            _dictionary = dictionary;
            _start = start;
            _count = count;
            _version = version;
        }

        /// <summary>Returns an enumerator that iterates from the largest key to the smallest.</summary>
        /// <returns>A <see cref="ReverseEnumerator"/>.</returns>
        public ReverseEnumerator GetEnumerator() => new(_dictionary, _start, _count, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// The entries of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> whose values pass a predicate,
    /// found by skipping the runs whose aggregates it rules out, and enumerated in ascending key order without
    /// allocating. Returned by <see cref="EnumerateMatches"/>, <see cref="EnumerateMatchesRange"/> and
    /// <see cref="EnumerateMatchesBetween"/>.
    /// </summary>
    public readonly struct MatchEnumerable : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _budget;
        private readonly Predicate<TValue> _predicate;
        private readonly int _version;

        internal MatchEnumerable(
            AggregatingSortedDictionary<TKey, TValue, TOp> dictionary,
            SkipListSlot<TKey, TValue>[]? start,
            int budget,
            Predicate<TValue> predicate,
            int version)
        {
            _dictionary = dictionary;
            _start = start;
            _budget = budget;
            _predicate = predicate;
            _version = version;
        }

        /// <summary>Returns an enumerator over the matching entries.</summary>
        /// <returns>A <see cref="MatchEnumerator"/>.</returns>
        public MatchEnumerator GetEnumerator() => new(_dictionary, _start, _budget, _predicate, _version);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Enumerates the entries of an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> whose values pass a
    /// predicate, in ascending key order.
    /// </summary>
    /// <remarks>
    /// Each <see cref="MoveNext"/> resumes the search from the entry after the last match and walks to the next one,
    /// calling the predicate as it goes. Between calls it holds only that entry and how many are left in the range.
    /// </remarks>
    public struct MatchEnumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;
        private readonly SkipListSlot<TKey, TValue>[]? _start;
        private readonly int _startBudget;
        private readonly Predicate<TValue>? _predicate;
        private readonly int _version;
        private SkipListSlot<TKey, TValue>[]? _next;
        private int _budget;
        private KeyValuePair<TKey, TValue> _current;

        internal MatchEnumerator(
            AggregatingSortedDictionary<TKey, TValue, TOp> dictionary,
            SkipListSlot<TKey, TValue>[]? start,
            int budget,
            Predicate<TValue> predicate,
            int version)
        {
            _dictionary = dictionary;
            _start = start;
            _startBudget = budget;
            _predicate = predicate;
            _version = version;
            _next = start;
            _budget = budget;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next matching entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if there are no more.</returns>
        /// <exception cref="InvalidOperationException">An entry was added or removed after the search was created.</exception>
        public bool MoveNext()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            SkipListSlot<TKey, TValue>[]? match = _dictionary._engine.NextMatch(ref _next, ref _budget, _predicate!);
            if (match is not null)
            {
                _current = Entry(match);
                return true;
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _dictionary._engine.Version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _next = _start;
            _budget = _startBudget;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
