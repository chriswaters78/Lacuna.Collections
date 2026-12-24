using System.Collections;
using System.Collections.ObjectModel;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeDictionary<TKey, TValue>
{
    /// <summary>Returns an enumerator over the keys and their values.</summary>
    /// <returns>The enumerator.</returns>
    /// <remarks>
    /// <para>
    /// Weakly consistent and safe to use while other threads write: it never throws, and returns each key at most
    /// once. A key present for the whole enumeration is returned, with a value it had at some instant during the
    /// enumeration; a key added or removed during it may or may not be. The order is the table's, which isn't
    /// meaningful.
    /// </para>
    /// <para>
    /// Walks the table that was current when the enumeration started, then any tables it was being copied into at
    /// that moment, and no others, so it ends even while the table keeps growing. O(capacity). Writes nothing. The
    /// enumerator is a struct and doesn't allocate, except a small array if it starts while the table is being copied
    /// twice over, which is rare. Until it is let go, it keeps those tables' slots in memory, with any keys removed
    /// from them since, but no table that replaced them.
    /// </para>
    /// </remarks>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>A copy of the keys.</summary>
    /// <remarks>
    /// Weakly consistent, as enumeration is: not a snapshot of one instant. O(capacity); allocates the copy. Unlike
    /// <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}.Keys"/>, it takes no locks.
    /// </remarks>
    public ICollection<TKey> Keys
    {
        get
        {
            var keys = new List<TKey>(Count);
            foreach (KeyValuePair<TKey, TValue> pair in this)
            {
                keys.Add(pair.Key);
            }

            return new ReadOnlyCollection<TKey>(keys);
        }
    }

    /// <summary>A copy of the values.</summary>
    /// <remarks>Weakly consistent, as enumeration is. O(capacity); allocates the copy.</remarks>
    public ICollection<TValue> Values
    {
        get
        {
            var values = new List<TValue>(Count);
            foreach (KeyValuePair<TKey, TValue> pair in this)
            {
                values.Add(pair.Value);
            }

            return new ReadOnlyCollection<TValue>(values);
        }
    }

    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;

    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

    /// <summary>Copies the keys and their values to a new array.</summary>
    /// <returns>The pairs, in the table's order.</returns>
    /// <remarks>
    /// Weakly consistent, as enumeration is: not a snapshot of one instant. Safe while other threads write. O(capacity).
    /// </remarks>
    public KeyValuePair<TKey, TValue>[] ToArray() => [.. ToList()];

    /// <summary>Copies the keys and their values to a new list.</summary>
    /// <returns>The pairs, in the table's order.</returns>
    /// <remarks>
    /// Weakly consistent, as enumeration is: not a snapshot of one instant. O(capacity). Safe while other threads write,
    /// unlike <see cref="Enumerable.ToList{TSource}(IEnumerable{TSource})"/>, which this member replaces when it is called
    /// on a variable of this type (see <b>Copying</b> in the remarks on the type).
    /// </remarks>
    public List<KeyValuePair<TKey, TValue>> ToList()
    {
        var pairs = new List<KeyValuePair<TKey, TValue>>(Count);
        foreach (KeyValuePair<TKey, TValue> pair in this)
        {
            pairs.Add(pair);
        }

        return pairs;
    }

    // ---- Explicit interface members ----

    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

    void IDictionary<TKey, TValue>.Add(TKey key, TValue value)
    {
        if (!TryAdd(key, value))
        {
            ThrowHelper.ThrowDuplicateKey(key);
        }
    }

    bool IDictionary<TKey, TValue>.Remove(TKey key) => TryRemove(key, out _);

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => ((IDictionary<TKey, TValue>)this).Add(item.Key, item.Value);

    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
        TryGetValue(item.Key, out TValue? value) && EqualityComparer<TValue>.Default.Equals(value, item.Value);

    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => TryRemove(item);

    void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        KeyValuePair<TKey, TValue>[] pairs = ToArray();
        CollectionHelpers.ValidateCopyToArguments(pairs.Length, array, arrayIndex);
        pairs.CopyTo(array, arrayIndex);
    }

    /// <summary>Enumerates the keys and values of a <see cref="LockFreeDictionary{TKey, TValue}"/>; see <see cref="GetEnumerator"/>.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly LockFreeDictionary<TKey, TValue> _dictionary;
        private LockFreeHashTable<TKey, long, PackedStates>.Cursor _packed;
        private LockFreeHashTable<TKey, ValueState, BoxedStates>.Cursor _boxed;
        private KeyValuePair<TKey, TValue> _current;

        internal Enumerator(LockFreeDictionary<TKey, TValue> dictionary)
        {
            _dictionary = dictionary;
            _packed = default;
            _boxed = default;
            _current = default;
            Reset();
        }

        /// <summary>The key and value at the enumerator's position.</summary>
        public readonly KeyValuePair<TKey, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Moves to the next key.</summary>
        /// <returns><see langword="false"/> after the last key.</returns>
        public bool MoveNext()
        {
            if (Packed)
            {
                if (_packed.MoveNext(ref _dictionary._packed, out var entry, out long state))
                {
                    _current = new KeyValuePair<TKey, TValue>(entry.Key, PackedStates.ValueOf(state));
                    return true;
                }
            }
            else if (_boxed.MoveNext(ref _dictionary._boxed, out var entry, out ValueState state))
            {
                _current = new KeyValuePair<TKey, TValue>(entry.Key, state.Value);
                return true;
            }

            _current = default;
            return false;
        }

        /// <summary>Starts again, from the tables that exist now.</summary>
        public void Reset()
        {
            if (Packed)
            {
                _packed = _dictionary._packed.Walk();
            }
            else
            {
                _boxed = _dictionary._boxed.Walk();
            }

            _current = default;
        }

        /// <summary>Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }
}
