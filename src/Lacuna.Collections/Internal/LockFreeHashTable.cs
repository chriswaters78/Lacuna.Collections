using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// How an engine user (the set or the dictionary) represents an entry's state. Static abstract members on a
/// struct, so the JIT compiles each user's engine separately and the set pays nothing for values.
/// </summary>
/// <typeparam name="TState">
/// The state stored in each entry: an <see cref="int"/> for the set; for the dictionary, a <see cref="long"/> with the
/// value packed into it when the value is small and unmanaged, otherwise an immutable object holding the value.
/// </typeparam>
/// <remarks>
/// <para>
/// An entry is shared by every table it has been copied into, and its state is always the key's current state.
/// A state is <see cref="Moved"/> (terminal: the key's entry, if any, is in a later table) or carries a
/// <b>generation</b>: that of the newest table the entry is in, or is being copied into. A migration moves a live
/// entry on by raising its generation to the next table's, and places the same entry there; a dead (removed) entry
/// becomes <see cref="Moved"/> instead. Generations only rise, so a late or repeated copier can never mistake a state
/// it read before for one it reads now.
/// </para>
/// <para>
/// An update (<see cref="ILockFreeHashUpdate{TState}"/>) keeps a state's generation; only migrations change it.
/// </para>
/// </remarks>
internal interface ILockFreeHashPolicy<TState>
{
    /// <summary>An acquire read of a state.</summary>
    static abstract TState Read(ref TState location);

    /// <summary>A compare-and-swap of a state (a full fence); returns the state it found.</summary>
    static abstract TState CompareExchange(ref TState location, TState value, TState comparand);

    /// <summary>Whether two states are the same one (identity, for a reference state).</summary>
    static abstract bool Same(TState a, TState b);

    /// <summary>Whether a state is live: the key is in the collection.</summary>
    static abstract bool IsLive(TState state);

    /// <summary>Whether a state is <see cref="Moved"/>.</summary>
    static abstract bool IsMoved(TState state);

    /// <summary>The terminal state of an entry a migration didn't carry on (it was dead, or cleared).</summary>
    static abstract TState Moved { get; }

    /// <summary>The generation of a state that isn't <see cref="Moved"/>, below 2³⁰.</summary>
    static abstract int Generation(TState state);

    /// <summary>The same state with another generation (below 2³⁰).</summary>
    static abstract TState WithGeneration(TState state, int generation);
}

/// <summary>A key to look for: its hash, how to compare it with a stored key, and how to store it.</summary>
/// <typeparam name="TKey">The type of the stored keys.</typeparam>
internal interface ILockFreeHashKey<TKey>
{
    /// <summary>The key's hash code, from the table's comparer.</summary>
    int Hash { get; }

    /// <summary>Whether a stored key (whose hash code matched) is this key.</summary>
    bool Matches(TKey stored);

    /// <summary>The key to store in a new entry.</summary>
    TKey ToKey();
}

/// <summary>What a write does to a key's entry.</summary>
/// <typeparam name="TState">The entry state.</typeparam>
internal interface ILockFreeHashUpdate<TState>
{
    /// <summary>Whether an absent key gets an entry, and its first state, of the given generation.</summary>
    bool TryCreate(int generation, out TState state);

    /// <summary>Whether to replace an entry's current state (never <c>Moved</c>), and with what: of the same generation.</summary>
    bool TryUpdate(TState current, out TState next);
}

/// <summary>What <see cref="LockFreeHashTable{TKey, TState, TPolicy}.Write"/> did.</summary>
internal enum LockFreeHashWrite
{
    /// <summary>The key had no entry and the update didn't create one.</summary>
    Absent,

    /// <summary>The key had no entry; one was created.</summary>
    Created,

    /// <summary>The key's entry was given a new state.</summary>
    Updated,

    /// <summary>The key's entry was left as it was.</summary>
    Unchanged,
}

/// <summary>
/// The lock-free open-addressing hash table under <see cref="LockFreeHashSet{T}"/> and
/// <see cref="LockFreeDictionary{TKey, TValue}"/>: Cliff Click's design, with linear probing, cooperative incremental migration, and no operation that
/// ever waits for another thread.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TState">The state kept in each entry (see <see cref="ILockFreeHashPolicy{TState}"/>).</typeparam>
/// <typeparam name="TPolicy">How states are read, swapped and moved between tables.</typeparam>
/// <remarks>
/// <para>
/// <b>Layout.</b> A <see cref="Table"/> is a power-of-two array of slots, each null, the <see cref="Entry.Sealed"/>
/// sentinel, or an <see cref="Entry"/> holding a hash, a key and a state. A slot goes from null to an entry (or to
/// sealed) once, by compare-and-swap, and never changes again; its key is fixed for the table's life. Removing a key
/// changes its entry's state, never the slot, and adding it again swaps the state back. So two threads adding one
/// key always meet at the same slot: both probe the key's sequence to its first null, and only one compare-and-swap
/// claims it.
/// </para>
/// <para>
/// <b>Lookups</b> hash with <see cref="HashMixer"/>, probe linearly from the home slot, and stop at the key, at a
/// null (the key is absent), or at the reprobe limit. No insert ever claims a slot past the limit, so a lookup that
/// reaches it has seen every slot the key could have.
/// </para>
/// <para>
/// <b>Migration.</b> When claimed slots (live entries and dead ones) pass half the table, or an insert reaches the
/// reprobe limit, a new table is installed by compare-and-swap on the old one's <see cref="Table.Next"/>. Threads
/// copy it in chunks of <see cref="ChunkSize"/> slots, claimed by fetch-and-add; each write helps with one chunk
/// while there are any left to claim, and later ones redo a chunk whose copier seems to have stalled.
/// Copying a slot seals it if it is null. Otherwise it moves the entry on: a compare-and-swap raises a live entry's
/// generation to the next table's and the same entry is placed there, or marks a dead entry <c>Moved</c>. Entries
/// are shared between tables, so copying allocates nothing. Every step is idempotent, so any number of threads can
/// copy one slot. When every chunk is done, the root moves to the new table.
/// </para>
/// <para>
/// <b>No waiting.</b> An entry's state is always its key's current state, whichever table a thread found it in, so
/// readers and writers use it at once: nobody waits for a copier, and nobody needs the entry's place in the next
/// table. Only <c>Moved</c>, a sealed slot, or the reprobe limit with a next table send a thread on to the next
/// table, and each means the key has no entry here. Writes also find nulls sealed during a migration, so new keys
/// go to the new table, and a null always means "absent". A thread never meets a key's entry in a newer table
/// without passing it in the older one first: the entry's slot is claimed before any null on its probe path is
/// sealed.
/// </para>
/// <para>
/// <b>Clear</b> finishes any migration, then installs an empty table whose <see cref="Table.DropsPrevious"/> is set:
/// the copy into it marks every entry <c>Moved</c> and places nothing. A write racing with it lands either before
/// its entry is marked (and is cleared) or in the new table.
/// </para>
/// </remarks>
internal struct LockFreeHashTable<TKey, TState, TPolicy>
    where TPolicy : struct, ILockFreeHashPolicy<TState>
{
    /// <summary>The smallest table.</summary>
    internal const int MinLength = 8;

    /// <summary>The largest table: 2³⁰ slots, so at most 2²⁹ keys before the load trigger fires.</summary>
    internal const int MaxLength = 1 << 30;

    /// <summary>Slots per migration chunk.</summary>
    internal const int ChunkSize = 1024;

    /// <summary>The most writes that leave a claimed chunk to its copier before one of them copies it as well.</summary>
    internal const int CopyGrace = 64;

    /// <summary>The most slots looked at before a table is doubled, to check the count against the table itself.</summary>
    private const int LiveSample = 1024;

    /// <summary>Generations wrap at 2³⁰; only equality is ever tested, between tables at most a few apart.</summary>
    internal const int GenerationMask = (1 << 30) - 1;

    private Table _root;
    private readonly StripedCounter _count;
    private readonly IEqualityComparer<TKey>? _comparer;
    private readonly int _initialLength;

    /// <summary>Initializes an empty table with room for <paramref name="capacity"/> keys before it grows.</summary>
    /// <param name="capacity">The number of keys to make room for.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for the default one.</param>
    public LockFreeHashTable(int capacity, IEqualityComparer<TKey>? comparer)
    {
        if (typeof(TKey).IsValueType && ReferenceEquals(comparer, EqualityComparer<TKey>.Default))
        {
            comparer = null;   // lets the JIT devirtualize the default comparer for value types
        }

        _comparer = comparer;
        _initialLength = LengthFor(capacity);
        _root = new Table(_initialLength, generation: 0, dropsPrevious: false);
        _count = new StripedCounter();
    }

    /// <summary>The comparer given, or <see cref="EqualityComparer{T}.Default"/>.</summary>
    public readonly IEqualityComparer<TKey> Comparer => _comparer ?? EqualityComparer<TKey>.Default;

    /// <summary>The comparer given, or <see langword="null"/> for the default one.</summary>
    public readonly IEqualityComparer<TKey>? RawComparer => _comparer;

    /// <summary>
    /// The number of live keys: exact when no write is in flight. Otherwise off by at most the number of changes to the
    /// counter during the call plus the number of writes under way, but never more than the slots of the tables in use, and
    /// 0 only if there was an instant during the call when no key was live.
    /// </summary>
    /// <remarks>
    /// A write that loses its compare-and-swap takes its count back and may try again, so it can change the counter many
    /// times: the error can be more than the number of writes.
    /// Every live key has a slot in the current table or a later one. So limiting the estimate to their slots only ever
    /// moves it nearer to the number of keys live when they were looked at.
    /// </remarks>
    public int CountEstimate
    {
        get
        {
            long count = _count.Sum();
            if (count <= 0)
            {
                count = _count.UpperBound();
            }

            Table table = Volatile.Read(ref _root);
            long slots = table.Length;
            while (count > slots && Volatile.Read(ref table.Next) is { } next)
            {
                table = next;
                slots += table.Length;
            }

            return (int)Math.Min(Math.Min(count, slots), int.MaxValue);
        }
    }

    /// <summary>
    /// Whether no key is live. If <see langword="true"/>, there was an instant during the call when none was;
    /// <see langword="false"/> can also mean that a write is in flight.
    /// </summary>
    /// <remarks>
    /// A write counts a key before it makes it live, and stops counting it after the key has stopped being live. So the
    /// counter is never less than the number of live keys, and its <see cref="StripedCounter.UpperBound"/> isn't either,
    /// at one instant during the call.
    /// </remarks>
    public readonly bool IsEmpty => _count.UpperBound() <= 0;

    /// <summary>The counter behind <see cref="CountEstimate"/>. For tests.</summary>
    internal readonly StripedCounter Counter => _count;

    /// <summary>The current table. For enumeration and diagnostics.</summary>
    internal Table Root => Volatile.Read(ref _root);

    /// <summary>The smallest table length with room for <paramref name="capacity"/> keys at half load.</summary>
    internal static int LengthFor(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, MaxLength / 2);
        return Math.Max(MinLength, (int)BitOperations.RoundUpToPowerOf2((uint)capacity * 2));
    }

    /// <summary>The hash code of a key under this table's comparer (0 for null).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly int Hash(TKey key)
    {
        if (typeof(TKey).IsValueType && _comparer is null)
        {
            return EqualityComparer<TKey>.Default.GetHashCode(key!);
        }

        return key is null ? 0 : _comparer is null ? EqualityComparer<TKey>.Default.GetHashCode(key) : _comparer.GetHashCode(key);
    }

    /// <summary>The key matcher for a stored key type, using this table's comparer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly KeyMatch Match(TKey key) => new(key, Hash(key), _comparer);

    // ---- Lookup ----

    /// <summary>
    /// Finds the key's entry and its current state. Returns whether the key is live. Linearizable: the answer is the
    /// key's state at the instant that state (or the null that ended the probe) was read. Writes nothing.
    /// </summary>
    public bool TryFind<TMatch>(scoped ref TMatch match, out Entry? entry, out TState state)
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct =>
        TryFindFrom(Volatile.Read(ref _root), ref match, out entry, out state);

    /// <summary>As <see cref="TryFind"/>, starting at a given table rather than the root.</summary>
    private static bool TryFindFrom<TMatch>(Table table, scoped ref TMatch match, out Entry? entry, out TState state)
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        int hash = match.Hash;
        while (true)
        {
            Entry?[] slots = table.Slots;
            int index = table.Home(hash);
            int probe = 0;
            Table? next;
            while (true)
            {
                if (probe == table.ReprobeLimit)
                {
                    // Every slot the key could have was full of other keys: if there is a next table, the key
                    // went there. Read Next after the probe, so an insert that went past the limit (installing
                    // Next first) is seen.
                    next = Volatile.Read(ref table.Next);
                    break;
                }

                Entry? e = Volatile.Read(ref slots[index]);
                if (e is null)
                {
                    entry = null;
                    state = default!;
                    return false;
                }

                if (ReferenceEquals(e, Entry.Sealed))
                {
                    next = Volatile.Read(ref table.Next);
                    Debug.Assert(next is not null, "A slot is only sealed after the next table is installed.");
                    break;
                }

                if (e.Hash == hash && match.Matches(e.Key))
                {
                    ConcurrencyHooks.Point();
                    TState s = TPolicy.Read(ref e.State);
                    if (!TPolicy.IsMoved(s))
                    {
                        // The key's current state, even mid-migration: the entry is shared with the next table.
                        entry = e;
                        state = s;
                        return TPolicy.IsLive(s);
                    }

                    next = Volatile.Read(ref table.Next);
                    Debug.Assert(next is not null, "An entry is only marked moved after the next table is installed.");
                    break;
                }

                index = (index + 1) & table.Mask;
                probe++;
            }

            if (next is null)
            {
                entry = null;
                state = default!;
                return false;
            }

            table = next;
        }
    }

    /// <summary>
    /// Whether a table, given as its slots, holds an entry (in any state) for the key. A pure read, for enumeration.
    /// </summary>
    internal static bool HasEntry<TMatch>(Entry?[] slots, scoped ref TMatch match)
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        int hash = match.Hash;
        int limit = Table.ReprobeLimitFor(slots.Length);
        int index = HashMixer.Index(hash, HashMixer.ShiftFor(slots.Length));
        for (int probe = 0; probe < limit; probe++)
        {
            Entry? e = Volatile.Read(ref slots[index]);
            if (e is null || ReferenceEquals(e, Entry.Sealed))
            {
                return false;
            }

            if (e.Hash == hash && match.Matches(e.Key))
            {
                return true;
            }

            index = (index + 1) & (slots.Length - 1);
        }

        return false;
    }

    // ---- Writes ----

    /// <summary>
    /// Applies an update to the key's entry, creating one if the key has none and the update says so. Lock-free and
    /// linearizable: the write takes effect at its successful compare-and-swap, or (when nothing changes) at the read
    /// of the state it decided on, or of what showed that the key is absent. Allocates an entry only when it creates one.
    /// </summary>
    public LockFreeHashWrite Write<TMatch, TUpdate>(scoped ref TMatch match, ref TUpdate update, out Entry? entry)
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
        where TUpdate : struct, ILockFreeHashUpdate<TState>
    {
        Table table = Volatile.Read(ref _root);
        if (Volatile.Read(ref table.Next) is not null)
        {
            HelpCopy(table);
        }

        int hash = match.Hash;
        Entry? created = null;
        while (true)
        {
            Entry?[] slots = table.Slots;
            int index = table.Home(hash);
            int probe = 0;
            Table? next = null;
            while (true)
            {
                if (probe == table.ReprobeLimit)
                {
                    // Every slot the key could have was full of other keys. Read Next after the probe, as in a lookup: if there
                    // is none, the key is absent, and only a write that adds it needs a next table.
                    next = Volatile.Read(ref table.Next);
                    if (next is null)
                    {
                        if (!update.TryCreate(table.Generation, out _))
                        {
                            entry = null;
                            return LockFreeHashWrite.Absent;
                        }

                        next = Grow(table, crowded: IsCrowded(table, hash));
                    }

                    break;
                }

                Entry? e = Volatile.Read(ref slots[index]);
                if (e is null)
                {
                    if (!update.TryCreate(table.Generation, out TState initial))
                    {
                        entry = null;
                        return LockFreeHashWrite.Absent;
                    }

                    ConcurrencyHooks.Point();
                    if (Volatile.Read(ref table.Next) is not null)
                    {
                        // A migration is under way: seal the slot so no key is claimed here again, and add in the
                        // next table. A thread probing here later meets the seal and follows.
                        e = Interlocked.CompareExchange(ref slots[index], Entry.Sealed, null) ?? Entry.Sealed;
                    }
                    else
                    {
                        if (created is null)
                        {
                            created = new Entry(hash, match.ToKey(), initial);
                        }
                        else
                        {
                            created.State = initial;   // not yet published, so a plain write is safe (the generation may differ)
                        }

                        // Count the key before it is live, never after: see IsEmpty.
                        bool live = TPolicy.IsLive(initial);
                        if (live)
                        {
                            _count.Increment();
                        }

                        e = Interlocked.CompareExchange(ref slots[index], created, null);
                        if (e is null)
                        {
                            table.Claims.Increment();
                            MaybeGrow(table, probe);
                            entry = created;
                            return LockFreeHashWrite.Created;
                        }

                        if (live)
                        {
                            _count.Decrement();
                        }
                    }

                    // The slot was taken (or sealed) under us: examine what is there now.
                }

                if (ReferenceEquals(e, Entry.Sealed))
                {
                    next = Volatile.Read(ref table.Next);
                    break;
                }

                if (e.Hash == hash && match.Matches(e.Key))
                {
                    TState s = TPolicy.Read(ref e.State);
                    while (true)
                    {
                        if (TPolicy.IsMoved(s))
                        {
                            next = Volatile.Read(ref table.Next);
                            break;
                        }

                        // A state of any generation is the key's current one: update the shared entry in place.

                        if (!update.TryUpdate(s, out TState updated))
                        {
                            entry = e;
                            return LockFreeHashWrite.Unchanged;
                        }

                        // Count a key before it is live, and stop only once it no longer is: see IsEmpty.
                        ConcurrencyHooks.Point();
                        int change = (TPolicy.IsLive(updated) ? 1 : 0) - (TPolicy.IsLive(s) ? 1 : 0);
                        if (change > 0)
                        {
                            _count.Increment();
                        }

                        TState found = TPolicy.CompareExchange(ref e.State, updated, s);
                        if (TPolicy.Same(found, s))
                        {
                            if (change < 0)
                            {
                                _count.Decrement();
                            }

                            entry = e;
                            return LockFreeHashWrite.Updated;
                        }

                        if (change > 0)
                        {
                            _count.Decrement();
                        }

                        s = found;
                    }

                    break;
                }

                index = (index + 1) & table.Mask;
                probe++;
            }

            Debug.Assert(next is not null, "A table is only left for its next one.");
            table = next;
        }
    }

    /// <summary>
    /// Places a migrating entry in <paramref name="table"/>, the table its generation names, unless it is there
    /// already. Idempotent: placers race only for nulls on the entry's probe path, and the loser finds the entry. If
    /// <paramref name="table"/> is itself migrating, or the probe path is full (only a very poor hash does that), the
    /// entry is moved on to the table after, with its generation raised to match.
    /// </summary>
    /// <remarks>
    /// The table after is never one a <see cref="Clear"/> is emptying. <see cref="Clear"/> installs its table after
    /// <paramref name="table"/> only once every older table is fully copied, and a copy is done only when each of its
    /// entries is placed. So any placement still running then is a late one whose entry is already in
    /// <paramref name="table"/>, and it finds the entry before it reaches a sealed slot or the limit: every slot on the
    /// path before the entry's was taken before the entry claimed its own, and a slot that is taken stays taken.
    /// </remarks>
    private void Place(Table table, Entry entry)
    {
        int hash = entry.Hash;
        while (true)
        {
            Entry?[] slots = table.Slots;
            int index = table.Home(hash);
            int probe = 0;
            Table? next = null;
            while (true)
            {
                if (probe == table.ReprobeLimit)
                {
                    next = Volatile.Read(ref table.Next) ?? Grow(table, crowded: IsCrowded(table, hash));
                    break;
                }

                Entry? e = Volatile.Read(ref slots[index]);
                if (e is null)
                {
                    ConcurrencyHooks.Point();
                    if (Volatile.Read(ref table.Next) is not null)
                    {
                        e = Interlocked.CompareExchange(ref slots[index], Entry.Sealed, null) ?? Entry.Sealed;
                    }
                    else
                    {
                        e = Interlocked.CompareExchange(ref slots[index], entry, null);
                        if (e is null)
                        {
                            table.Claims.Increment();
                            return;
                        }
                    }
                }

                if (ReferenceEquals(e, entry))
                {
                    return;   // placed already
                }

                if (ReferenceEquals(e, Entry.Sealed))
                {
                    next = Volatile.Read(ref table.Next);
                    break;
                }

                index = (index + 1) & table.Mask;
                probe++;
            }

            Debug.Assert(next is not null);
            Debug.Assert(!next.DropsPrevious, "A placement moved on into a table that Clear is emptying (see the remarks).");
            if (!MoveOn(table, next, entry))
            {
                return;   // it died meanwhile: nothing to place
            }

            table = next;
        }
    }

    /// <summary>
    /// Moves an entry from <paramref name="table"/>'s generation to <paramref name="next"/>'s, or marks it
    /// <c>Moved</c> if it is dead or <paramref name="next"/> drops it (a <see cref="Clear"/>). Returns whether it is
    /// to be placed in <paramref name="next"/>. Idempotent: a state already past this table's generation is left
    /// alone, as someone moved it on.
    /// </summary>
    private bool MoveOn(Table table, Table next, Entry entry)
    {
        TState s = TPolicy.Read(ref entry.State);
        while (true)
        {
            if (TPolicy.IsMoved(s))
            {
                return false;
            }

            if (TPolicy.Generation(s) != table.Generation)
            {
                return true;   // already moved on (generations only rise)
            }

            bool live = TPolicy.IsLive(s);
            TState moved = !live || next.DropsPrevious ? TPolicy.Moved : TPolicy.WithGeneration(s, next.Generation);
            ConcurrencyHooks.Point();
            TState found = TPolicy.CompareExchange(ref entry.State, moved, s);
            if (TPolicy.Same(found, s))
            {
                if (live && next.DropsPrevious)
                {
                    _count.Decrement();   // Clear removed it
                }

                return !TPolicy.IsMoved(moved);
            }

            s = found;
        }
    }

    // ---- Migration ----

    /// <summary>After a claim, starts a migration if claimed slots have reached half the table.</summary>
    private void MaybeGrow(Table table, int probe)
    {
        // Reading the striped counter costs a pass over its cells, so check only after a collision (or in a small
        // table): with a good mixer, collisions only become common as the load nears the trigger.
        if ((probe > 0 || table.Length <= 64) && table.Claims.Sum() * 2 >= table.Length
            && Volatile.Read(ref table.Next) is null
            && Interlocked.CompareExchange(ref table.ResizeStarted, 1, 0) == 0)
        {
            TryGrow(table);
        }
    }

    /// <summary>
    /// Grows a table that still has room. The key being added is in by now, so if there is no memory for the next table
    /// this doesn't throw: it lets the next write that finds the table half full try again.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TryGrow(Table table)
    {
        try
        {
            Grow(table, crowded: false);
        }
        catch (OutOfMemoryException)
        {
            Volatile.Write(ref table.ResizeStarted, 0);
        }
    }

    /// <summary>
    /// Installs the table after <paramref name="table"/>, or returns the one already there. Doubles while a quarter of
    /// the table is live, or if the caller found it <paramref name="crowded"/> (see <see cref="IsCrowded"/>), and
    /// otherwise copies into a table of the same size, which clears its dead entries.
    /// </summary>
    /// <remarks>
    /// The count alone can't decide. <see cref="StripedCounter.Sum"/> reads its cells one after another, so if the
    /// caller is descheduled halfway while some threads add and others remove, it can be far above any count there ever
    /// was. As no copy makes a table smaller, each such mistake would last.
    /// </remarks>
    private Table Grow(Table table, bool crowded)
    {
        Table? next = Volatile.Read(ref table.Next);
        if (next is not null)
        {
            return next;
        }

        int length = table.Length;
        if (crowded || (_count.Sum() * 4 >= length && IsQuarterLive(table)))
        {
            length = Math.Min(MaxLength, length * 2);
        }

        ConcurrencyHooks.AllocationPoint();
        var fresh = new Table(length, table.NextGeneration, dropsPrevious: false);
        return Interlocked.CompareExchange(ref table.Next, fresh, null) ?? fresh;
    }

    /// <summary>
    /// Whether at least a quarter of the entries looked at are live: every slot of a table of up to
    /// <see cref="LiveSample"/> slots, and that many evenly spaced ones of a larger table.
    /// </summary>
    /// <remarks>
    /// Even spacing gives a cluster of keys no more weight than its share of the table. Each slot is read once, so keys
    /// that come and go during the pass can't add up as they can in a counter.
    /// </remarks>
    private static bool IsQuarterLive(Table table)
    {
        int step = Math.Max(1, table.Length / LiveSample);
        int live = 0;
        for (int index = 0; index < table.Length; index += step)
        {
            live += IsLive(Volatile.Read(ref table.Slots[index])) ? 1 : 0;
        }

        return live * 4 >= table.Length / step;
    }

    /// <summary>Whether a slot's content is an entry that is live in that table.</summary>
    private static bool IsLive(Entry? e)
    {
        if (e is null || ReferenceEquals(e, Entry.Sealed))
        {
            return false;
        }

        TState s = TPolicy.Read(ref e.State);
        return !TPolicy.IsMoved(s) && TPolicy.IsLive(s);
    }

    /// <summary>
    /// Whether at least half of a full probe path is live, so that only a larger table makes room: a poor hash can
    /// cluster keys below the load trigger. Called when an insert or a placement has reached the reprobe limit.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A path that is mostly dead needs a copy, not a larger table. That is the usual case under many writers: the
    /// thread that won <see cref="Table.ResizeStarted"/> is held up before it installs the next table (by a garbage
    /// collection, or the scheduler), and meanwhile the others fill this one with keys they add and remove. Doubling
    /// then would double for every such delay, without limit, as no copy ever makes the table smaller.
    /// </para>
    /// <para>
    /// Copies at the same size can't repeat without end, however poor the hash: an entry is live when it is placed in
    /// a new table, so a path there is mostly dead only after at least half a reprobe limit of removals.
    /// </para>
    /// </remarks>
    private static bool IsCrowded(Table table, int hash)
    {
        int live = 0;
        int index = table.Home(hash);
        for (int probe = 0; probe < table.ReprobeLimit; probe++)
        {
            live += IsLive(Volatile.Read(ref table.Slots[index])) ? 1 : 0;
            index = (index + 1) & table.Mask;
        }

        return live * 2 >= table.ReprobeLimit;
    }

    /// <summary>
    /// Copies one chunk of a migrating table: the next unclaimed one, or, once their copiers have had time to finish,
    /// one that isn't done.
    /// </summary>
    private void HelpCopy(Table table)
    {
        int chunks = table.ChunkCount;
        long claimed = Interlocked.Increment(ref table.CopyCursor) - 1;
        int chunk;
        if (claimed < chunks)
        {
            chunk = (int)claimed;
        }
        else
        {
            // If there is nothing left to copy but this table was still the root, the thread that finished the copy is held
            // up before it moves the root. Move it here, or no later table would be copied until that thread runs again.
            if (Volatile.Read(ref table.ChunksDone) >= chunks)
            {
                Promote(table);
                return;
            }

            // Every chunk is claimed but some aren't done. Their copiers are probably at work, and a second thread on
            // the same slots only slows them down, so leave them alone for a few writes (fewer in a small table, whose
            // next one fills sooner). After that they may be stalled, so copy one of their chunks too. If a copier is
            // known to have failed, don't wait.
            if (claimed - chunks < Math.Min(CopyGrace, table.Length / 2) && !Volatile.Read(ref table.CopyFailed))
            {
                return;
            }

            chunk = -1;
            int start = (int)(claimed % chunks);
            for (int i = 0; i < chunks; i++)
            {
                int candidate = (start + i) % chunks;
                if (Volatile.Read(ref table.ChunkDone[candidate]) == 0)
                {
                    chunk = candidate;
                    break;
                }
            }

            if (chunk < 0)
            {
                Promote(table);
                return;
            }
        }

        try
        {
            CopyChunk(table, chunk);
        }
        catch
        {
            // Out of memory for a table after the next one: the chunk isn't done, and this thread won't return to it.
            Volatile.Write(ref table.CopyFailed, true);
            throw;
        }
    }

    /// <summary>
    /// Copies every chunk of a migrating table that isn't done yet, and moves the root on if this table is the root. O(length);
    /// never waits.
    /// </summary>
    private void CopyAll(Table table)
    {
        for (int chunk = 0; chunk < table.ChunkCount; chunk++)
        {
            if (Volatile.Read(ref table.ChunkDone[chunk]) == 0)
            {
                CopyChunk(table, chunk);
            }
        }

        // The thread that finished the last chunk may be held up before it does this: see HelpCopy.
        Promote(table);
    }

    private void CopyChunk(Table table, int chunk)
    {
        int end = Math.Min(table.Length, (chunk + 1) * ChunkSize);
        for (int index = chunk * ChunkSize; index < end; index++)
        {
            CopySlot(table, index);
        }

        ConcurrencyHooks.Point();
        if (Interlocked.CompareExchange(ref table.ChunkDone[chunk], 1, 0) == 0
            && Interlocked.Increment(ref table.ChunksDone) == table.ChunkCount)
        {
            Promote(table);
        }
    }

    /// <summary>Seals a null slot, or moves its entry on to the next table. Idempotent.</summary>
    internal void CopySlot(Table table, int index)
    {
        ref Entry? slot = ref table.Slots[index];
        Entry? e = Volatile.Read(ref slot);
        if (e is null)
        {
            e = Interlocked.CompareExchange(ref slot, Entry.Sealed, null);
            if (e is null)
            {
                return;
            }
        }

        if (ReferenceEquals(e, Entry.Sealed))
        {
            return;
        }

        Table next = Volatile.Read(ref table.Next)!;
        if (MoveOn(table, next, e))
        {
            // Raised to the next table's generation (by us or someone else), or further if a placement there ran
            // into the reprobe limit. Place it in the table its generation names, which may already hold it. If a
            // later migration has marked it moved since, this is a late copier: it was placed before that began.
            TState s = TPolicy.Read(ref e.State);
            if (TPolicy.IsMoved(s))
            {
                return;
            }

            int generation = TPolicy.Generation(s);
            Table target = next;
            while (target.Generation != generation && Volatile.Read(ref target.Next) is { } later)
            {
                target = later;
            }

            Place(target, e);
        }
    }

    /// <summary>
    /// Moves the root past a fully copied table, and past any next tables that are fully copied too. Any thread may call
    /// it once every chunk is marked done, however late: only the root moves, and only on from this table.
    /// </summary>
    private void Promote(Table table)
    {
        while (true)
        {
            Table next = Volatile.Read(ref table.Next)!;
            ConcurrencyHooks.Point();
            if (Interlocked.CompareExchange(ref _root, next, table) != table)
            {
                return;   // the root is older: whoever moves it to this table checks again
            }

            if (Volatile.Read(ref next.Next) is null || Volatile.Read(ref next.ChunksDone) < next.ChunkCount)
            {
                return;
            }

            table = next;
        }
    }

    /// <summary>
    /// Removes every key: finishes any migration, then migrates into an empty table that copies nothing.
    /// O(length). Each key is removed at an instant during the call; a racing write is either cleared or kept.
    /// </summary>
    public void Clear()
    {
        while (true)
        {
            Table table = Volatile.Read(ref _root);
            Table? next;
            while ((next = Volatile.Read(ref table.Next)) is not null)
            {
                CopyAll(table);
                table = next;
            }

            var empty = new Table(_initialLength, table.NextGeneration, dropsPrevious: true);
            if (Interlocked.CompareExchange(ref table.Next, empty, null) is null)
            {
                CopyAll(table);
                return;
            }
        }
    }

    /// <summary>For tests: installs a next table (double the size, or the same) without copying anything yet.</summary>
    internal Table BeginMigration(bool grow)
    {
        Table table = Volatile.Read(ref _root);
        while (Volatile.Read(ref table.Next) is { } next)
        {
            table = next;
        }

        var fresh = new Table(grow ? Math.Min(MaxLength, table.Length * 2) : table.Length, table.NextGeneration, dropsPrevious: false);
        return Interlocked.CompareExchange(ref table.Next, fresh, null) ?? fresh;
    }

    // ---- Enumeration and diagnostics ----

    /// <summary>Starts a walk over the live keys (see <see cref="Cursor"/>).</summary>
    internal Cursor Walk() => new(Volatile.Read(ref _root));

    /// <summary>
    /// A walk over the live keys and their states, for enumeration. It walks the table that was current when it
    /// started, then the tables that one was being copied into at that moment, and no others, so it ends even while
    /// migrations keep starting. Every key present then has its slot in one of those tables. Each key is returned at
    /// most once, a key present for the whole walk is returned, and a key added or removed during it may or may not
    /// be. Writes nothing.
    /// </summary>
    /// <remarks>
    /// It holds those tables' slot arrays, not the tables: a <see cref="Table"/> leads through <see cref="Table.Next"/>
    /// to every later one, so a walk left open would keep them all, and every key removed since, in memory. Two arrays
    /// have fields of their own. Only a walk that starts while a third table is already in use allocates, for the rest.
    /// </remarks>
    internal struct Cursor
    {
        private readonly Entry?[] _first;
        private readonly Entry?[]? _second;
        private readonly Entry?[][]? _others;

        /// <summary>The slots being walked, and the number of their table; null at the end.</summary>
        private Entry?[]? _slots;
        private int _table;
        private int _index;

        public Cursor(Table root)
        {
            _first = _slots = root.Slots;
            if (Volatile.Read(ref root.Next) is { } second)
            {
                _second = second.Slots;
                List<Entry?[]>? others = null;
                for (Table table = second; Volatile.Read(ref table.Next) is { } next; table = next)
                {
                    (others ??= []).Add(next.Slots);
                }

                _others = others?.ToArray();
            }
        }

        /// <summary>
        /// Moves to the next live key: its entry and its state at the instant it was read. <paramref name="current"/>
        /// is the hash table the walk was started on.
        /// </summary>
        public bool MoveNext(ref LockFreeHashTable<TKey, TState, TPolicy> current, out Entry entry, out TState state)
        {
            while (_slots is { } slots)
            {
                while (_index < slots.Length)
                {
                    Entry? e = Volatile.Read(ref slots[_index++]);
                    if (e is null || ReferenceEquals(e, Entry.Sealed) || (_table > 0 && SeenInEarlierTable(e, current._comparer)))
                    {
                        continue;
                    }

                    // The key's current state, whichever table holds the entry. Moved means the key was removed: if it
                    // has been added again, it has another entry, perhaps with another (equal) key object. A lookup from
                    // the current table finds that one, wherever it is by now, so return it and not this entry.
                    TState s = TPolicy.Read(ref e.State);
                    bool live;
                    if (!TPolicy.IsMoved(s))
                    {
                        live = TPolicy.IsLive(s);
                    }
                    else
                    {
                        var match = new KeyMatch(e.Key, e.Hash, current._comparer);
                        live = current.TryFind(ref match, out e, out s);
                    }

                    if (live)
                    {
                        entry = e!;
                        state = s;
                        return true;
                    }
                }

                _slots = SlotsOf(++_table);
                _index = 0;
            }

            entry = null!;
            state = default!;
            return false;
        }

        /// <summary>The slots of the walk's table of the given number, or null past the last.</summary>
        private readonly Entry?[]? SlotsOf(int table) => table switch
        {
            0 => _first,
            1 => _second,
            _ => _others is not null && table - 2 < _others.Length ? _others[table - 2] : null,
        };

        /// <summary>Whether an earlier table of this walk had an entry for the key: it was returned (or not) there.</summary>
        private readonly bool SeenInEarlierTable(Entry entry, IEqualityComparer<TKey>? comparer)
        {
            var match = new KeyMatch(entry.Key, entry.Hash, comparer);
            for (int table = 0; table < _table; table++)
            {
                if (HasEntry(SlotsOf(table)!, ref match))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Checks the tables' structure and throws <see cref="InvalidOperationException"/> if it is broken. Call it only
    /// while no other thread uses the table. A migration may be under way.
    /// </summary>
    /// <param name="name">The collection's name, for the message.</param>
    /// <param name="count">The collection's <c>Count</c>.</param>
    /// <param name="wellFormed">An extra check of each state that isn't <c>Moved</c>, or null.</param>
    internal void CheckInvariants(string name, long count, Func<TState, bool>? wellFormed)
    {
        for (Table? table = Root; table is not null; table = Volatile.Read(ref table.Next))
        {
            CheckTable(table, name, wellFormed);
        }

        Table root = Root;
        if (root.Next is null)
        {
            int live = 0;
            int claimed = 0;
            foreach (Entry? entry in root.Slots)
            {
                if (entry is not null)
                {
                    claimed++;
                    live += TPolicy.IsLive(entry.State) ? 1 : 0;
                }
            }

            Require(name, live == count, $"Count is {count} but the table holds {live} live entries.");
            Require(name, claimed == root.Claims.Sum(), $"The table has {claimed} claimed slots but counted {root.Claims.Sum()}.");
        }

        var seen = new HashSet<TKey>(Comparer);
        Cursor cursor = Walk();
        while (cursor.MoveNext(ref this, out Entry entry, out _))
        {
            Require(name, seen.Add(entry.Key), $"Enumeration returned '{entry.Key}' twice.");
        }

        Require(name, seen.Count == count, $"Count is {count} but enumeration returned {seen.Count} keys.");
    }

    private void CheckTable(Table table, string name, Func<TState, bool>? wellFormed)
    {
        int length = table.Length;
        Require(name, length >= MinLength && (length & (length - 1)) == 0, $"A table's length {length} isn't a power of two of at least {MinLength}.");

        bool migrating = table.Next is not null;
        bool copied = migrating && table.ChunksDone == table.ChunkCount;
        var keys = new HashSet<TKey>(Comparer);
        for (int index = 0; index < length; index++)
        {
            Entry? entry = table.Slots[index];
            if (entry is null)
            {
                Require(name, !copied, $"Slot {index} of a copied table is null, not sealed.");
                continue;
            }

            if (ReferenceEquals(entry, Entry.Sealed))
            {
                Require(name, migrating, $"Slot {index} is sealed but the table isn't migrating.");
                continue;
            }

            TState state = entry.State;
            if (TPolicy.IsMoved(state))
            {
                Require(name, migrating, $"Slot {index} is moved but the table isn't migrating.");
            }
            else
            {
                Require(name, wellFormed is null || wellFormed(state), $"Slot {index} has the malformed state {state}.");
                int generation = TPolicy.Generation(state);
                if (generation == table.Generation)
                {
                    Require(name, !copied, $"Slot {index} of a copied table wasn't moved on.");
                }
                else
                {
                    // Moved on: the entry must be in the later table its generation names.
                    Table? holder = Volatile.Read(ref table.Next);
                    while (holder is not null && holder.Generation != generation)
                    {
                        holder = Volatile.Read(ref holder.Next);
                    }

                    Require(name, holder is not null, $"Slot {index} has generation {generation}, which no later table has.");
                    Require(name, Holds(holder!, entry), $"Slot {index}'s entry moved on to generation {generation} but isn't placed there.");
                }
            }

            Require(name, entry.Hash == Hash(entry.Key), $"Slot {index} holds a hash that isn't its key's.");
            Require(name, keys.Add(entry.Key), $"Two slots of one table hold the key '{entry.Key}'.");

            // Linear probing: every slot from the key's home up to its own was claimed before it, so none is null or
            // sealed, and the distance is within the reprobe limit.
            int home = table.Home(entry.Hash);
            int distance = (index - home) & table.Mask;
            Require(name, distance < table.ReprobeLimit, $"Slot {index} is {distance} slots from its key's home, past the reprobe limit {table.ReprobeLimit}.");
            for (int i = home; i != index; i = (i + 1) & table.Mask)
            {
                Entry? before = table.Slots[i];
                Require(name, before is not null && !ReferenceEquals(before, Entry.Sealed), $"Slot {i}, between the home {home} and slot {index} of a key, is empty or sealed.");
            }
        }
    }

    private static bool Holds(Table table, Entry entry)
    {
        int index = table.Home(entry.Hash);
        for (int probe = 0; probe < table.ReprobeLimit; probe++)
        {
            Entry? slot = table.Slots[index];
            if (ReferenceEquals(slot, entry))
            {
                return true;
            }

            if (slot is null || ReferenceEquals(slot, Entry.Sealed))
            {
                return false;
            }

            index = (index + 1) & table.Mask;
        }

        return false;
    }

    private static void Require(string name, bool condition, string message) => Invariant.Require(condition, name, message);

    /// <summary>For tests: the current table's length, and how far its entries sit from their homes.</summary>
    internal (int Length, int Entries, int MaxDistance, double MeanDistance) ProbeStatistics()
    {
        Table table = Root;
        int entries = 0;
        int max = 0;
        long total = 0;
        for (int index = 0; index < table.Length; index++)
        {
            Entry? entry = table.Slots[index];
            if (entry is null || ReferenceEquals(entry, Entry.Sealed))
            {
                continue;
            }

            int distance = (index - table.Home(entry.Hash)) & table.Mask;
            entries++;
            total += distance;
            max = Math.Max(max, distance);
        }

        return (table.Length, entries, max, entries == 0 ? 0 : (double)total / entries);
    }

    /// <summary>For tests: the number of tables from the current one to the newest (1 when no migration is under way).</summary>
    internal int TableChainLength()
    {
        int length = 1;
        for (Table table = Root; Volatile.Read(ref table.Next) is { } next; table = next)
        {
            length++;
        }

        return length;
    }

    // ---- Types ----

    /// <summary>
    /// A key's entry: hash, key, and state. The hash and key never change. Shared by every table the key has been
    /// copied into; the state's generation says which is newest.
    /// </summary>
    internal sealed class Entry
    {
        /// <summary>The sentinel for a slot sealed by a migration: no key will be claimed in it.</summary>
        public static readonly Entry Sealed = new(0, default!, default!);

        public readonly int Hash;
        public readonly TKey Key;
        public TState State;

        public Entry(int hash, TKey key, TState state)
        {
            Hash = hash;
            Key = key;
            State = state;
        }
    }

    /// <summary>One power-of-two array of slots, and the state of its migration into <see cref="Next"/>.</summary>
    internal sealed class Table
    {
        public readonly Entry?[] Slots;
        public readonly int Mask;
        public readonly int Shift;
        public readonly int ReprobeLimit;

        /// <summary>This table's generation: one more than the table before it's, modulo 2³⁰.</summary>
        public readonly int Generation;

        /// <summary>Whether this table was installed by <see cref="LockFreeHashTable{TKey, TState, TPolicy}.Clear"/>: nothing is copied into it.</summary>
        public readonly bool DropsPrevious;

        /// <summary>Slots claimed: live and dead entries. For the load trigger.</summary>
        public readonly StripedCounter Claims = new();

        /// <summary>The table this one migrates into, or null.</summary>
        public Table? Next;

        /// <summary>1 once a thread has started a load-triggered migration.</summary>
        public int ResizeStarted;

        /// <summary>The next chunk to claim.</summary>
        public long CopyCursor;

        /// <summary>Whether a copier of this table left its chunk because of an exception.</summary>
        public bool CopyFailed;

        /// <summary>Chunks fully copied.</summary>
        public int ChunksDone;

        /// <summary>1 for each chunk fully copied.</summary>
        public readonly int[] ChunkDone;

        public Table(int length, int generation, bool dropsPrevious)
        {
            Generation = generation & GenerationMask;
            Slots = new Entry?[length];
            Mask = length - 1;
            Shift = HashMixer.ShiftFor(length);
            ReprobeLimit = ReprobeLimitFor(length);
            DropsPrevious = dropsPrevious;
            ChunkDone = new int[ChunkCount];
        }

        public int Length => Slots.Length;

        /// <summary>The most slots a key's probe path covers in a table of <paramref name="length"/> slots.</summary>
        public static int ReprobeLimitFor(int length) => Math.Min(length, 16 + (length >> 3));

        /// <summary>The generation of a table installed after this one.</summary>
        public int NextGeneration => (Generation + 1) & GenerationMask;

        public int ChunkCount => (Slots.Length + ChunkSize - 1) / ChunkSize;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Home(int hash) => HashMixer.Index(hash, Shift);
    }

    /// <summary>A stored-type key, compared with the table's comparer.</summary>
    internal readonly struct KeyMatch(TKey key, int hash, IEqualityComparer<TKey>? comparer) : ILockFreeHashKey<TKey>
    {
        public int Hash => hash;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(TKey stored) =>
            typeof(TKey).IsValueType && comparer is null
                ? EqualityComparer<TKey>.Default.Equals(key, stored)
                : (comparer ?? EqualityComparer<TKey>.Default).Equals(key, stored);

        public TKey ToKey() => key;
    }
}
