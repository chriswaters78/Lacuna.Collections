using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeHashSet<T>
{
    /// <summary>Returns an enumerator over the items.</summary>
    /// <returns>The enumerator.</returns>
    /// <remarks>
    /// <para>
    /// Weakly consistent and safe to use while other threads write: it never throws, and returns each item at most
    /// once. An item present for the whole enumeration is returned; an item added or removed during it may or may
    /// not be. The order is the table's, which isn't meaningful.
    /// </para>
    /// <para>
    /// Walks the table that was current when the enumeration started, then any tables it was being copied into at
    /// that moment, and no others, so it ends even while the table keeps growing. O(capacity). Writes nothing. The
    /// enumerator is a struct and doesn't allocate, except a small array if it starts while the table is being copied
    /// twice over, which is rare. Until it is let go, it keeps those tables' slots in memory, with any items removed
    /// from them since, but no table that replaced them.
    /// </para>
    /// </remarks>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Copies the items to a new array.</summary>
    /// <returns>The items, in the table's order.</returns>
    /// <remarks>Weakly consistent, as enumeration is: not a snapshot of one instant. O(capacity).</remarks>
    public T[] ToArray()
    {
        var items = new List<T>(Math.Max(0, Count));
        foreach (T item in this)
        {
            items.Add(item);
        }

        return [.. items];
    }

    /// <summary>Copies the items to an array, starting at <paramref name="arrayIndex"/>.</summary>
    /// <param name="array">The destination.</param>
    /// <param name="arrayIndex">Where in <paramref name="array"/> to put the first item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is negative or past the end of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The items don't fit in <paramref name="array"/> after <paramref name="arrayIndex"/>.</exception>
    /// <remarks>Weakly consistent: copies the items <see cref="ToArray"/> returns, so it allocates that array.</remarks>
    public void CopyTo(T[] array, int arrayIndex)
    {
        T[] items = ToArray();
        CollectionHelpers.ValidateCopyToArguments(items.Length, array, arrayIndex);
        items.CopyTo(array, arrayIndex);
    }

    // ---- IReadOnlySet<T> ----
    // Overlaps and IsSupersetOf look each item of other up here, so each lookup is linearizable but the answer as a
    // whole isn't. The others compare other with a weakly consistent copy of this set.

    /// <summary>Whether the set contains at least one item of <paramref name="other"/>.</summary>
    /// <param name="other">The items to look for.</param>
    /// <returns><see langword="true"/> if any of them is present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Calls <see cref="Contains"/> for each item of <paramref name="other"/> until one is found. Not atomic.</remarks>
    public bool Overlaps(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (T item in other)
        {
            if (Contains(item))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the set contains every item of <paramref name="other"/>.</summary>
    /// <param name="other">The items to look for.</param>
    /// <returns><see langword="true"/> if all of them are present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Calls <see cref="Contains"/> for each item of <paramref name="other"/> until one is missing. Not atomic.</remarks>
    public bool IsSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (T item in other)
        {
            if (!Contains(item))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether the set contains every item of <paramref name="other"/> and at least one more.</summary>
    /// <param name="other">The items to compare with.</param>
    /// <returns>The answer for a weakly consistent copy of the set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Copies the set into a <see cref="HashSet{T}"/> with the same comparer, then asks it.</remarks>
    public bool IsProperSupersetOf(IEnumerable<T> other) => Snapshot(other).IsProperSupersetOf(other);

    /// <summary>Whether every item of the set is in <paramref name="other"/>.</summary>
    /// <param name="other">The items to compare with.</param>
    /// <returns>The answer for a weakly consistent copy of the set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Copies the set into a <see cref="HashSet{T}"/> with the same comparer, then asks it.</remarks>
    public bool IsSubsetOf(IEnumerable<T> other) => Snapshot(other).IsSubsetOf(other);

    /// <summary>Whether every item of the set is in <paramref name="other"/>, which has at least one more.</summary>
    /// <param name="other">The items to compare with.</param>
    /// <returns>The answer for a weakly consistent copy of the set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Copies the set into a <see cref="HashSet{T}"/> with the same comparer, then asks it.</remarks>
    public bool IsProperSubsetOf(IEnumerable<T> other) => Snapshot(other).IsProperSubsetOf(other);

    /// <summary>Whether the set and <paramref name="other"/> hold the same items, ignoring duplicates in <paramref name="other"/>.</summary>
    /// <param name="other">The items to compare with.</param>
    /// <returns>The answer for a weakly consistent copy of the set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <remarks>Copies the set into a <see cref="HashSet{T}"/> with the same comparer, then asks it.</remarks>
    public bool SetEquals(IEnumerable<T> other) => Snapshot(other).SetEquals(other);

    private HashSet<T> Snapshot(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);

        // Count is only a starting capacity here, so it doesn't matter if writes change it.
        var copy = new HashSet<T>(Count, Comparer);
        copy.UnionWith(this);
        return copy;
    }

    /// <summary>Enumerates the items of a <see cref="LockFreeHashSet{T}"/>; see <see cref="GetEnumerator"/>.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly LockFreeHashSet<T> _set;
        private LockFreeHashTable<T, int, SetPolicy>.Cursor _cursor;
        private T _current;

        internal Enumerator(LockFreeHashSet<T> set)
        {
            _set = set;
            _cursor = set._table.Walk();
            _current = default!;
        }

        /// <summary>The item at the enumerator's position.</summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>Moves to the next item.</summary>
        /// <returns><see langword="false"/> after the last item.</returns>
        public bool MoveNext()
        {
            if (_cursor.MoveNext(ref _set._table, out var entry, out _))
            {
                _current = entry.Key;
                return true;
            }

            _current = default!;
            return false;
        }

        /// <summary>Starts again, from the tables that exist now.</summary>
        public void Reset()
        {
            _cursor = _set._table.Walk();
            _current = default!;
        }

        /// <summary>Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
