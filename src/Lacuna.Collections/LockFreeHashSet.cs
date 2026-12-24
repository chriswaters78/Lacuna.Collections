using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A hash set that any number of threads can add to, remove from and search at once, without locks and without any
/// thread ever waiting for another.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// <para>
/// The .NET class library has no concurrent set; the usual stand-in is <c>ConcurrentDictionary&lt;T, byte&gt;</c>,
/// whose writes take a lock. This set is Cliff Click's lock-free open-addressing table: a power-of-two array of
/// slots probed linearly from a mixed hash, where a slot is claimed once by compare-and-swap and its key never
/// changes, and removing an item only changes its entry's state.
/// </para>
/// <para>
/// <b>Thread safety and linearizability.</b> Every member is thread safe. <see cref="Add"/>, <see cref="Remove"/>,
/// <see cref="Contains"/> and <see cref="TryGetValue"/> are linearizable: each takes effect at one instant between
/// its call and its return, so a <see langword="false"/> means the item really was absent (or present) at that
/// instant. <see cref="Count"/> and <see cref="IsEmpty"/> are not: they read a counter spread over many cells, one
/// after another, so they are exact only when no write is in flight. <see cref="Clear"/>
/// removes each item at an instant during the call, not all at once. Enumeration, <see cref="ToArray"/> and the
/// set comparisons are weakly consistent.
/// </para>
/// <para>
/// <b>Progress.</b> No member takes a lock, blocks, or waits for another thread, including while the table grows.
/// Growing copies the table in chunks of 1,024 slots, shared by the threads that write. An item's entry is shared by
/// the old table and the new one, so a thread that finds an item mid-copy uses its entry at once: nobody waits for
/// the copier, and reads never write. So every member is lock-free: a thread can retry only because another thread's
/// operation succeeded. Unlike <see cref="LockFreeBoundedQueue{T}"/>,
/// nothing here waits for an operation already in flight.
/// </para>
/// <para>
/// <b>Memory.</b> Each item has an entry object (its hash, the item and a state: 32 bytes for an <see cref="int"/> or
/// a reference) and a slot of 8 bytes. The table is kept at most half full, so it has 2 to 4 slots per item, or up
/// to 8 once items have come and gone. Growing moves the entries into the new table rather than copying them, so it
/// allocates only the new table. Removed items keep their entry until the table is next copied, which happens when
/// live and removed entries together fill half of it. The table never shrinks on its own; <see cref="Clear"/> returns
/// it to its starting size.
/// </para>
/// <para>
/// <b>Hashing.</b> Hash codes are mixed (multiplied by 2⁶⁴/φ) before they pick a slot, so sequential integers don't
/// cluster. Keys whose hash codes are all equal still share one probe sequence: each table holds only so many of
/// them, so a comparer with a poor hash makes the table grow far beyond the item count.
/// </para>
/// <para>
/// <b>Copying while other threads write.</b> <see cref="ToArray"/>, <c>new List&lt;T&gt;(set)</c> and LINQ, such as
/// <c>ToList()</c> and <c>OrderBy</c>, are safe: they enumerate the set once. The set doesn't implement
/// <see cref="ICollection{T}"/> because, given one, they would read <see cref="Count"/>, allocate that many places and
/// then call <see cref="CopyTo"/>; a write in between makes that throw, or leaves default values at the end.
/// Spreading the set into an array or a list, as in <c>[.. set]</c>, is not safe: the compiler sizes the result from
/// <see cref="Count"/>, then enumerates. Spread the array instead: <c>[.. set.ToArray()]</c>.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class LockFreeHashSet<T> : IReadOnlySet<T>
{
    private LockFreeHashTable<T, int, SetPolicy> _table;

    /// <summary>Initializes an empty set that uses the default equality comparer.</summary>
    /// <remarks>Allocates the smallest table (8 slots).</remarks>
    public LockFreeHashSet()
        : this(0, null)
    {
    }

    /// <summary>Initializes an empty set that uses the given equality comparer.</summary>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public LockFreeHashSet(IEqualityComparer<T>? comparer)
        : this(0, comparer)
    {
    }

    /// <summary>Initializes an empty set with room for <paramref name="capacity"/> items before it grows.</summary>
    /// <param name="capacity">The number of items to make room for.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeHashSet(int capacity)
        : this(capacity, null)
    {
    }

    /// <summary>
    /// Initializes an empty set with room for <paramref name="capacity"/> items before it grows, using the given
    /// equality comparer.
    /// </summary>
    /// <param name="capacity">The number of items to make room for. <see cref="Clear"/> returns the table to this size.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeHashSet(int capacity, IEqualityComparer<T>? comparer) =>
        _table = new LockFreeHashTable<T, int, SetPolicy>(capacity, comparer);

    /// <summary>Initializes a set that holds the distinct items of a collection.</summary>
    /// <param name="collection">The items to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public LockFreeHashSet(IEnumerable<T> collection)
        : this(collection, null)
    {
    }

    /// <summary>Initializes a set that holds the distinct items of a collection, using the given equality comparer.</summary>
    /// <param name="collection">The items to add.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public LockFreeHashSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer)
        : this(CountOf(collection), comparer)
    {
        foreach (T item in collection)
        {
            Add(item);
        }
    }

    private static int CountOf(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        int count = collection is LockFreeHashSet<T> set ? set.Count : CollectionHelpers.GetCountIfKnown(collection);
        return Math.Min(count, LockFreeHashTable<T, int, SetPolicy>.MaxLength / 2);
    }

    /// <summary>The comparer that decides whether two items are equal.</summary>
    /// <remarks>Wait-free; doesn't allocate.</remarks>
    public IEqualityComparer<T> Comparer => _table.Comparer;

    /// <summary>The number of items: exact when no write is in flight, otherwise an estimate.</summary>
    /// <remarks>
    /// <para>
    /// The sum of a striped counter (one padded cell per processor), read cell by cell. Not linearizable: it can be off
    /// by about the number of writes that other threads make while it is read, and by more if they race for the same item.
    /// That is usually a few, but many if the reading thread loses its processor halfway. It is never more than the number
    /// of slots in the table (two tables while one is copied into the next), and 0 only if the set was empty at an instant
    /// during the call. Use it for monitoring; to act on one item, use <see cref="Add"/>, <see cref="Remove"/> or
    /// <see cref="Contains"/>, whose answers are exact.
    /// </para>
    /// <para>Wait-free (a read of each cell); doesn't allocate. Writers don't slow down while it is read.</para>
    /// </remarks>
    public int Count => _table.CountEstimate;

    /// <summary>Whether the set is empty.</summary>
    /// <remarks>
    /// <see langword="true"/> means the set was empty at an instant during the call, so it is never
    /// <see langword="true"/> while some item is present throughout. <see langword="false"/> can also mean that a write
    /// is in flight, or finished during the call. Wait-free; doesn't allocate.
    /// </remarks>
    public bool IsEmpty => _table.IsEmpty;

    /// <summary>Adds an item, unless the set already contains an equal one.</summary>
    /// <param name="item">The item to add.</param>
    /// <returns><see langword="true"/> if it was added; <see langword="false"/> if an equal item was already present.</returns>
    /// <remarks>
    /// <para>Linearizable. A <see langword="false"/> means an equal item was present at an instant during the call.</para>
    /// <para>
    /// Lock-free; never waits for another thread. Allocates a 32-byte entry when the item has no slot yet; adding an
    /// item that was removed reuses its slot and allocates nothing. While the table grows, a call may also copy one
    /// chunk of it (up to 1,024 slots) into the new table, which moves entries and allocates nothing.
    /// </para>
    /// <para>
    /// If an equal item was removed and the table hasn't been copied since, its slot keeps the earlier instance:
    /// <see cref="TryGetValue"/> and enumeration then return that one, not <paramref name="item"/>.
    /// </para>
    /// </remarks>
    public bool Add(T item)
    {
        var match = _table.Match(item);
        var update = new AddUpdate();
        LockFreeHashWrite result = _table.Write(ref match, ref update, out _);
        return result is LockFreeHashWrite.Created or LockFreeHashWrite.Updated;
    }

    /// <summary>Removes an item equal to <paramref name="item"/>, if there is one.</summary>
    /// <param name="item">The item to remove.</param>
    /// <returns><see langword="true"/> if an item was removed; <see langword="false"/> if none was present.</returns>
    /// <remarks>
    /// <para>Linearizable. A <see langword="false"/> means no equal item was present at an instant during the call.</para>
    /// <para>
    /// Lock-free; never waits for another thread. Doesn't allocate. While the table grows, a call may also copy one
    /// chunk of it (see <see cref="Add"/>). The item's entry stays in the table, marked removed, until the table is
    /// next copied.
    /// </para>
    /// </remarks>
    public bool Remove(T item)
    {
        var match = _table.Match(item);
        var update = new RemoveUpdate();
        return _table.Write(ref match, ref update, out _) is LockFreeHashWrite.Updated;
    }

    /// <summary>Whether the set contains an item equal to <paramref name="item"/>.</summary>
    /// <param name="item">The item to look for.</param>
    /// <returns><see langword="true"/> if an equal item is present.</returns>
    /// <remarks>
    /// <para>Linearizable.</para>
    /// <para>
    /// Lock-free; never waits for another thread. Writes nothing to shared memory and doesn't allocate, even while the
    /// table grows.
    /// </para>
    /// </remarks>
    public bool Contains(T item)
    {
        var match = _table.Match(item);
        return _table.TryFind(ref match, out _, out _);
    }

    /// <summary>Looks for an item equal to <paramref name="equalValue"/> and returns the instance the set holds.</summary>
    /// <param name="equalValue">The item to look for.</param>
    /// <param name="actualValue">The instance in the set, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if an equal item is present.</returns>
    /// <remarks>
    /// <para>Linearizable. Useful for canonical instances, such as interning strings.</para>
    /// <para>Lock-free; never waits for another thread. Writes nothing to shared memory and doesn't allocate.</para>
    /// </remarks>
    public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue)
    {
        var match = _table.Match(equalValue);
        if (_table.TryFind(ref match, out var entry, out _))
        {
            actualValue = entry!.Key;
            return true;
        }

        actualValue = default;
        return false;
    }

    /// <summary>Removes every item.</summary>
    /// <remarks>
    /// <para>
    /// Not atomic: each item is removed at an instant during the call, so a concurrent reader can see some items gone
    /// and others not yet. An <see cref="Add"/> that races with it is either removed with the rest or kept; it is
    /// never lost halfway. Once <see cref="Clear"/> returns, every item added before it was called and not added again
    /// since is gone.
    /// </para>
    /// <para>
    /// Lock-free; never waits for another thread. O(capacity): it finishes any growth under way, then copies the table
    /// into an empty one of the starting size, dropping every entry. Allocates that table.
    /// </para>
    /// </remarks>
    public void Clear() => _table.Clear();

    /// <summary>Gets an object that adds, finds and removes items by an alternate type, such as a span for a string.</summary>
    /// <typeparam name="TAlternate">The alternate type.</typeparam>
    /// <returns>The lookup.</returns>
    /// <exception cref="InvalidOperationException">The comparer doesn't implement <see cref="IAlternateEqualityComparer{TAlternate, T}"/>.</exception>
    /// <remarks>
    /// The default comparer for <see cref="string"/> supports <see cref="ReadOnlySpan{T}"/> of <see cref="char"/>,
    /// as <see cref="HashSet{T}"/>'s does.
    /// </remarks>
    public AlternateLookup<TAlternate> GetAlternateLookup<TAlternate>()
        where TAlternate : allows ref struct
    {
        if (!TryGetAlternateLookup(out AlternateLookup<TAlternate> lookup))
        {
            throw new InvalidOperationException(SR.IncompatibleComparer);
        }

        return lookup;
    }

    /// <summary>Gets an object that adds, finds and removes items by an alternate type, if the comparer supports it.</summary>
    /// <typeparam name="TAlternate">The alternate type.</typeparam>
    /// <param name="lookup">The lookup, if the comparer supports <typeparamref name="TAlternate"/>.</param>
    /// <returns>Whether the comparer implements <see cref="IAlternateEqualityComparer{TAlternate, T}"/>.</returns>
    public bool TryGetAlternateLookup<TAlternate>(out AlternateLookup<TAlternate> lookup)
        where TAlternate : allows ref struct
    {
        IAlternateEqualityComparer<TAlternate, T>? comparer = AlternateComparer<TAlternate>();
        lookup = comparer is null ? default : new AlternateLookup<TAlternate>(this, comparer);
        return comparer is not null;
    }

    private IAlternateEqualityComparer<TAlternate, T>? AlternateComparer<TAlternate>()
        where TAlternate : allows ref struct
    {
        IEqualityComparer<T> comparer = _table.Comparer;
        if (comparer is IAlternateEqualityComparer<TAlternate, T> alternate)
        {
            return alternate;
        }

        // The default string comparer hashes and compares exactly as StringComparer.Ordinal, which supports spans.
        if (typeof(T) == typeof(string) && ReferenceEquals(comparer, EqualityComparer<string>.Default))
        {
            return StringComparer.Ordinal as IAlternateEqualityComparer<TAlternate, T>;
        }

        return null;
    }

    /// <summary>Adds, finds and removes items of a <see cref="LockFreeHashSet{T}"/> by an alternate type.</summary>
    /// <typeparam name="TAlternate">The alternate type.</typeparam>
    /// <remarks>Each member has the same guarantees as its counterpart on the set.</remarks>
    public readonly struct AlternateLookup<TAlternate>
        where TAlternate : allows ref struct
    {
        private readonly IAlternateEqualityComparer<TAlternate, T> _comparer;

        internal AlternateLookup(LockFreeHashSet<T> set, IAlternateEqualityComparer<TAlternate, T> comparer)
        {
            Set = set;
            _comparer = comparer;
        }

        /// <summary>The set this lookup reads and writes.</summary>
        public LockFreeHashSet<T> Set { get; }

        /// <summary>Adds the item <paramref name="item"/> stands for, unless the set already contains it.</summary>
        /// <param name="item">The alternate form of the item.</param>
        /// <returns><see langword="true"/> if it was added.</returns>
        /// <remarks>Creates the item with the comparer's <c>Create</c> only when it gets a new slot.</remarks>
        public bool Add(TAlternate item)
        {
            var match = new AlternateMatch(item, _comparer);
            var update = new AddUpdate();
            return Set._table.Write(ref match, ref update, out _) is LockFreeHashWrite.Created or LockFreeHashWrite.Updated;
        }

        /// <summary>Removes the item <paramref name="item"/> stands for, if present.</summary>
        /// <param name="item">The alternate form of the item.</param>
        /// <returns><see langword="true"/> if an item was removed.</returns>
        public bool Remove(TAlternate item)
        {
            var match = new AlternateMatch(item, _comparer);
            var update = new RemoveUpdate();
            return Set._table.Write(ref match, ref update, out _) is LockFreeHashWrite.Updated;
        }

        /// <summary>Whether the set contains the item <paramref name="item"/> stands for.</summary>
        /// <param name="item">The alternate form of the item.</param>
        /// <returns><see langword="true"/> if it is present.</returns>
        public bool Contains(TAlternate item)
        {
            var match = new AlternateMatch(item, _comparer);
            return Set._table.TryFind(ref match, out _, out _);
        }

        /// <summary>Looks for the item <paramref name="equalValue"/> stands for and returns the instance the set holds.</summary>
        /// <param name="equalValue">The alternate form of the item.</param>
        /// <param name="actualValue">The instance in the set, or the default value.</param>
        /// <returns><see langword="true"/> if it is present.</returns>
        public bool TryGetValue(TAlternate equalValue, [MaybeNullWhen(false)] out T actualValue)
        {
            var match = new AlternateMatch(equalValue, _comparer);
            if (Set._table.TryFind(ref match, out var entry, out _))
            {
                actualValue = entry!.Key;
                return true;
            }

            actualValue = default;
            return false;
        }

        private readonly ref struct AlternateMatch : ILockFreeHashKey<T>
        {
            private readonly TAlternate _item;
            private readonly IAlternateEqualityComparer<TAlternate, T> _comparer;

            public AlternateMatch(TAlternate item, IAlternateEqualityComparer<TAlternate, T> comparer)
            {
                _item = item;
                _comparer = comparer;
                Hash = comparer.GetHashCode(item);
            }

            public int Hash { get; }

            public bool Matches(T stored) => _comparer.Equals(_item, stored);

            public T ToKey() => _comparer.Create(_item);
        }
    }

    /// <summary>
    /// The set's states: bit 0 is "present", bit 1 marks <see cref="Moved"/> (exactly 2), and bits 2 to 31 hold the
    /// generation. A removed entry of generation <c>g</c> is <c>g &lt;&lt; 2</c>, a present one <c>g &lt;&lt; 2 | 1</c>.
    /// </summary>
    internal struct SetPolicy : ILockFreeHashPolicy<int>
    {
        internal const int PresentBit = 1;
        internal const int MovedState = 2;

        public static int Moved => MovedState;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Read(ref int location) => Volatile.Read(ref location);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CompareExchange(ref int location, int value, int comparand) => Interlocked.CompareExchange(ref location, value, comparand);

        public static bool Same(int a, int b) => a == b;

        public static bool IsLive(int state) => (state & PresentBit) != 0;

        public static bool IsMoved(int state) => state == MovedState;

        public static int Generation(int state) => (int)((uint)state >> 2);

        public static int WithGeneration(int state, int generation) => (state & PresentBit) | (generation << 2);
    }

    /// <summary>Adds: creates a present entry, or makes a removed one present.</summary>
    private struct AddUpdate : ILockFreeHashUpdate<int>
    {
        public readonly bool TryCreate(int generation, out int state)
        {
            state = (generation << 2) | SetPolicy.PresentBit;
            return true;
        }

        public readonly bool TryUpdate(int current, out int next)
        {
            next = current | SetPolicy.PresentBit;
            return (current & SetPolicy.PresentBit) == 0;
        }
    }

    /// <summary>Removes: makes a present entry removed; never creates one.</summary>
    private struct RemoveUpdate : ILockFreeHashUpdate<int>
    {
        public readonly bool TryCreate(int generation, out int state)
        {
            state = default;
            return false;
        }

        public readonly bool TryUpdate(int current, out int next)
        {
            next = current & ~SetPolicy.PresentBit;
            return (current & SetPolicy.PresentBit) != 0;
        }
    }
}
