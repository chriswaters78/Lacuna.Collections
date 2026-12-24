using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests.Models;

/// <summary>Which hash table is modelled.</summary>
public enum HashDesign
{
    /// <summary><see cref="LockFreeHashTable{TKey, TState, TPolicy}"/> as it is.</summary>
    Current,

    /// <summary>
    /// The same as it was before a fault was fixed: only the thread that counts the last chunk copied moves the root on.
    /// </summary>
    OnlyOneMovesTheRoot,

    /// <summary>
    /// A simpler design, which doesn't exist in code: a table gets a next one only once it is the root, so there is
    /// never more than one migration.
    /// </summary>
    OneMigration,
}

/// <summary>The size of a model.</summary>
/// <param name="Tables">How many tables there can be, one after another. Once the last is installed, no more are.</param>
/// <param name="Slots">The slots of each table. Each is a chunk of its own for copying.</param>
/// <param name="Keys">How many keys are modelled. Their probe paths all start at the same slot of a table.</param>
/// <param name="Limit">The reprobe limit, or 0 for a whole table.</param>
/// <param name="Values">How many values a key can have: 1 for the set, 2 for the dictionary.</param>
/// <param name="Rooms">
/// For <see cref="HashDesign.OneMigration"/> without other keys: the slots of each table that exist, or null for all.
/// Then writes also reserve room in a table that is still being copied into.
/// </param>
internal sealed record HashShape(int Tables, int Slots, int Keys = 1, int Limit = 0, int Values = 1, int[]? Rooms = null);

/// <summary>What a thread relies on just before a step, whatever other threads have done.</summary>
internal delegate bool HashReliance(int[] memory, Registers r);

/// <summary>One operation: its steps, and what the thread relies on before each.</summary>
internal sealed record HashOperation(string Name, HashKind Kind, int Key, Instruction[] Steps, HashReliance[] Relies)
{
    public bool OnlyReads => Kind is HashKind.Find or HashKind.Walk or HashKind.IsEmpty;
}

internal enum HashKind
{
    Find,
    Add,
    Set,
    Remove,
    Copy,
    Clear,
    Grow,
    Walk,
    IsEmpty,
}

/// <summary>
/// The operations of the lock-free hash table as lists of steps, one for each access to shared memory, with the
/// invariant. <see cref="HashReachabilityTests"/>, <see cref="HashInductionTests"/> and
/// <see cref="HashWeakMemoryTests"/> run them. docs/design/proofs/hash-table.md gives the argument.
/// </summary>
/// <remarks>
/// <para>
/// <b>Tables</b> are numbered in the order they are installed, so a table's number is its generation, and the table
/// after <c>t</c> is <c>t + 1</c>.
/// </para>
/// <para>
/// <b>An entry</b> is named by the table it was made for, its key and its first value. Until a slot holds it, it has
/// its first state and nobody else knows of it. So no step is needed to make one.
/// </para>
/// <para>
/// <b>Other keys.</b> A slot can also hold <see cref="Other"/>, an entry of some key that isn't modelled. To the modelled
/// key it is only a slot that is taken. The checkers let other keys take, seal and install at any time.
/// </para>
/// <para>
/// <b>Split up.</b> A write first helps to copy, and <c>Clear</c> copies whatever isn't copied. Here copying is an
/// operation of its own, and <c>Clear</c> waits for it, which allows every order the code does and more.
/// </para>
/// </remarks>
internal sealed class HashPrograms
{
    internal enum Change
    {
        None,

        /// <summary>A lookup takes <c>Moved</c> for "absent".</summary>
        MovedIsAbsent,

        /// <summary>
        /// A write claims a null slot without looking whether the table has a next one. Not a bug: the copy finds the entry.
        /// </summary>
        ClaimWithoutLooking,

        /// <summary>A copier leaves null slots as they are.</summary>
        LeaveNulls,

        /// <summary>A copier that finds the generation raised leaves the placing to whoever raised it.</summary>
        LeavePlacing,

        /// <summary>A copier marks a dead entry moved whatever its generation.</summary>
        IgnoreGenerations,

        /// <summary>A placement goes on to a later table without raising the generation.</summary>
        MoveOnWithoutRaising,

        /// <summary>A copier raises the generation by a write, not a compare-and-swap.</summary>
        RaiseBlindly,

        /// <summary>A placement at the reprobe limit gives up.</summary>
        DropAtTheLimit,

        /// <summary><c>Clear</c> installs its table without finishing the older copies.</summary>
        ClearWithoutFinishing,

        /// <summary><c>Clear</c> leaves the root to whoever counted the last chunk. No answer is wrong, but tables pile up.</summary>
        ClearLeavesTheRoot,

        /// <summary>A slot is marked copied before it is.</summary>
        MarkFirst,

        /// <summary>A key is counted after it goes live.</summary>
        CountLate,

        /// <summary>A lookup reads the next table before the probe that reaches the limit, not after.</summary>
        LookAheadAtTheLimit,

        /// <summary>A remove at the reprobe limit answers "absent" without looking for a next table.</summary>
        RemoveStopsAtTheLimit,

        /// <summary>Enumeration returns what a later table holds without looking for the key in the earlier ones.</summary>
        WalkWithoutLookingBack,

        /// <summary>Enumeration takes <c>Moved</c> for "removed".</summary>
        WalkTakesMovedForRemoved,

        /// <summary>One migration only: a table gets its next one while it is still being copied into.</summary>
        GrowTooEarly,

        /// <summary>One migration only: a write claims a slot in a table still being copied into without reserving it.</summary>
        NoReservation,

        /// <summary>Weak memory only: slots, states and next tables are read by plain reads.</summary>
        PlainReads,
    }

    /// <summary>Where a call goes when it needs a table past the last: the model ends there.</summary>
    public const int OutOfTables = -2;

    public const int Null = 0;
    public const int Sealed = 1;
    public const int Other = 2;
    private const int FirstEntry = 3;

    public const int Moved = 1;

    /// <summary>In <c>N</c>: the slot being copied is above these bits, and the probe is in them.</summary>
    private const int Probe = 7;

    /// <summary>In <c>N</c>: the next table is a <c>Clear</c>'s, so it gets nothing from this one.</summary>
    private const int Drops = 32;

    /// <summary>In <c>N</c>: the write holds a reservation, or has counted a key that isn't live yet.</summary>
    private const int Reserved = 64;

    private readonly HashShape _shape;
    private readonly Change _change;
    private readonly bool _counts;
    private readonly bool _weak;
    private readonly int _limit;
    private readonly int _tableSize;
    private readonly int _allDone;
    private readonly int[]? _ownKeys;

    /// <param name="design">Which design.</param>
    /// <param name="shape">How big.</param>
    /// <param name="change">A planted bug.</param>
    /// <param name="counts">Whether writes count keys.</param>
    /// <param name="ownKeys">
    /// For a weak memory: the key of each entry that will be made, by number. Then an entry's fields and a table's are
    /// written before they are published, and every read of <c>Next</c> that the code makes is a step.
    /// </param>
    public HashPrograms(HashDesign design, HashShape shape, Change change = Change.None, bool counts = false, int[]? ownKeys = null)
    {
        Design = design;
        _shape = shape;
        _change = change;
        _counts = counts;
        _ownKeys = ownKeys;
        _weak = ownKeys is not null;
        _limit = shape.Limit == 0 || One ? shape.Slots : shape.Limit;
        _tableSize = 3 + (2 * shape.Slots);
        _allDone = (1 << shape.Slots) - 1;
        Entries = ownKeys?.Length ?? shape.Tables * shape.Keys * shape.Values;
    }

    public HashDesign Design { get; }

    public HashShape Shape => _shape;

    public Change Planted => _change;

    public int Tables => _shape.Tables;

    public int Slots => _shape.Slots;

    public int Limit => _limit;

    public int Entries { get; }

    private bool One => Design == HashDesign.OneMigration;

    /// <summary>Whether <c>Clear</c> moves the root past each table once it is copied, as <c>CopyAll</c> does.</summary>
    private bool ClearMovesTheRoot => Design == HashDesign.Current && _change != Change.ClearLeavesTheRoot;

    private bool Rooms => _shape.Rooms is not null;

    private Order ReadOrder => _change == Change.PlainReads ? Order.Plain : Order.Acquire;

    /// <summary>Every operation on every key.</summary>
    public HashOperation[] All(bool walk = false, bool isEmpty = false)
    {
        var all = new List<HashOperation>();
        for (int key = 0; key < _shape.Keys; key++)
        {
            all.Add(Find(key));
            all.Add(Write(key, HashKind.Add));
            all.Add(Write(key, HashKind.Remove));
            if (_shape.Values > 1)
            {
                all.Add(Write(key, HashKind.Set));
            }

            if (walk)
            {
                all.Add(Walk(key));
            }
        }

        all.Add(Copy());
        all.Add(Clear());
        all.Add(Grow());
        if (isEmpty)
        {
            all.Add(IsEmpty());
        }

        return [.. all];
    }

    /// <summary>What a call does after moving the root as far as it can.</summary>
    private delegate Outcome Then(Registers r, in Abstract a);

    // ---- Shared memory ----

    public const int Root = 0;

    public int Next(int t) => 1 + (t * _tableSize);

    /// <summary>The slots of a table that are marked copied and counted, one bit each. The code has only their number.</summary>
    public int Counted(int t) => 2 + (t * _tableSize);

    /// <summary>One migration: how many slots of a table a write may still take while the table is being copied into.</summary>
    public int Spare(int t) => 3 + (t * _tableSize);

    public int Slot(int t, int i) => 4 + (t * _tableSize) + i;

    public int Done(int t, int i) => 4 + _shape.Slots + (t * _tableSize) + i;

    public int State(int e) => 1 + (_shape.Tables * _tableSize) + e;

    public int Counter => State(Entries);

    /// <summary>Weak memory: an entry's key.</summary>
    public int KeyField(int e) => Counter + 1 + e;

    /// <summary>Weak memory: a table's fields.</summary>
    public int Fields(int t) => KeyField(Entries) + t;

    public int Locations => _weak ? Fields(_shape.Tables) : Counter + 1;

    public int[] InitialMemory()
    {
        int[] m = new int[Locations];
        for (int e = 0; e < Entries && !_weak; e++)
        {
            m[State(e)] = Live(TableOf(e), ValueOf(e));
        }

        for (int t = 0; t < _shape.Tables && Rooms; t++)
        {
            m[Spare(t)] = t == 0 ? 0 : _shape.Rooms![t] - _shape.Rooms[t - 1];
            for (int i = _shape.Rooms![t]; i < _shape.Slots; i++)
            {
                m[Slot(t, i)] = Other;
            }
        }

        if (_weak)
        {
            m[Fields(0)] = 1;
        }

        return m;
    }

    /// <summary>The slot a key's probe reaches after <paramref name="probe"/> others. Paths start at a different slot in each table.</summary>
    public int Path(int t, int probe) => Rooms ? probe : (t + probe) % _shape.Slots;

    // ---- Entries and states ----

    public static bool IsEntry(int slot) => slot >= FirstEntry;

    public static int EntryIn(int slot) => slot - FirstEntry;

    public static int InSlot(int e) => e + FirstEntry;

    public int EntryFor(int t, int key, int value) => (((t * _shape.Keys) + key) * _shape.Values) + value;

    public int TableOf(int e) => e / (_shape.Keys * _shape.Values);

    public int KeyOf(int e) => _ownKeys?[e] ?? e / _shape.Values % _shape.Keys;

    private int ValueOf(int e) => _weak ? 0 : e % _shape.Values;

    public static int Dead(int generation) => 2 + (3 * generation);

    public static int Live(int generation, int value) => 3 + (3 * generation) + value;

    public static bool IsLive(int s) => s > Moved && (s - 2) % 3 != 0;

    public static int Generation(int s) => (s - 2) / 3;

    /// <summary>What a state means for the map: 0 for absent, otherwise one more than the value.</summary>
    public static int Meaning(int s) => s <= Moved ? 0 : (s - 2) % 3;

    // ---- The abstract map ----

    public static int MapOf(in Abstract a, int key) => (a.Map >> (2 * key)) & 3;

    private static void SetMap(ref Abstract a, int key, int meaning) => a.Map = (a.Map & ~(3 << (2 * key))) | (meaning << (2 * key));

    /// <summary>A write takes effect: the key must be as the write found it.</summary>
    private static string? TakeEffect(ref Abstract a, int key, int from, int to, string wrong)
    {
        if (MapOf(a, key) != from)
        {
            return wrong;
        }

        SetMap(ref a, key, to);
        return null;
    }

    // ---- Lookup ----

    /// <summary><c>P</c> is the table, <c>N</c> the probe, <c>Q</c> the entry found (one more than its number).</summary>
    /// <param name="key">The key.</param>
    /// <param name="expected">Weak memory: whether the key must be there, or null if either answer could be right.</param>
    /// <param name="twice">Weak memory: look again if it was there, and it must be there again. The key is never removed.</param>
    public HashOperation Find(int key, bool? expected = null, bool twice = false)
    {
        var b = new ProgramBuilder();
        if (twice)
        {
            FindSteps(b, key, "", null, () => b.To("read root again", default));
            FindSteps(b, key, " again", true, () => Finish(null));
        }
        else
        {
            FindSteps(b, key, "", expected, () => Finish(null));
        }

        return Operation($"Find({key})", HashKind.Find, key, b, new()
        {
            ["read root"] = Nothing,
            ["read slot"] = (m, r) => r is { X: 0, Q: 0 } && r.N < _limit && At(m, key, r.P) && TakenBefore(m, key, r.P, r.N),
            ["read state"] = (m, r) => r.X == 0 && At(m, key, r.P) && Holds(m, key, r),
            ["at the limit"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && At(m, key, r.P) && TakenBefore(m, key, r.P, _limit),
        });
    }

    private void FindSteps(ProgramBuilder b, int key, string again, bool? expected, Func<Outcome> found)
    {
        b.Read("read root" + again, ReadOrder, _ => Root, (r, v) => Enter(b, v, again));
        if (_weak)
        {
            FieldsStep(b, again);
            NextTableStep(b, again);
        }

        b.Read("read slot" + again, ReadOrder, r => Slot(r.P, Path(r.P, r.N)), (Registers r, int v, ref Abstract a) =>
            v == Null ? Absent(a)
            : v == Sealed ? Leave(b, r, again)
            : IsEntry(v) && KeyOf(EntryIn(v)) == key ? b.To((_weak ? "read key" : "read state") + again, new Registers(r.P, r.N, 0, v - FirstEntry + 1))
            : r.N + 1 < _limit ? b.To("read slot" + again, r with { N = r.N + 1 })
            : _change == Change.LookAheadAtTheLimit ? Absent(a)
            : b.To("at the limit" + again, new Registers(r.P, 0, 0)));
        if (_weak)
        {
            KeyStep(b, again);
        }

        b.Read("read state" + again, ReadOrder, r => State(r.Q - 1), (Registers r, int v, ref Abstract a) =>
            v == Moved ? (_change == Change.MovedIsAbsent ? Absent(a) : Leave(b, r, again))
            : v == 0 ? Finish("a state was read before it was written")
            : a.Instants ? Answer(a, MapOf(a, key) == Meaning(v), "a lookup found a state that isn't the key's")
            : !IsLive(v) ? Absent(a)
            : expected == false ? Finish("a key that was removed was found") : found());
        b.Read("at the limit" + again, ReadOrder, r => Next(r.P), (Registers r, int v, ref Abstract a) =>
            v == 0 ? Absent(a) : Enter(b, r.P + 1, again));

        Outcome Absent(in Abstract a) => expected == true ? Finish("a key that was there wasn't found")
            : Answer(a, MapOf(a, key) == 0, "a lookup didn't find a key that is there");
    }

    // ---- Writes ----

    /// <summary>
    /// <c>P</c> is the table, <c>N</c> the probe, <c>Q</c> the entry found, <c>X</c> its state.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="kind">Add, Set or Remove.</param>
    /// <param name="own">Weak memory: the entry to use.</param>
    public HashOperation Write(int key, HashKind kind, int own = -1)
    {
        int value = kind == HashKind.Set ? 1 : 0;
        var b = new ProgramBuilder();
        if (_weak && kind != HashKind.Remove)
        {
            b.Write("write key", Order.Plain, _ => KeyField(own), _ => key + 1, r => b.To("read root", r));
        }

        b.Read("read root", ReadOrder, _ => Root, (r, v) => Enter(b, v));
        if (_weak)
        {
            FieldsStep(b);
            NextTableStep(b);
        }

        b.Read("read slot", ReadOrder, r => Slot(r.P, Path(r.P, r.N & Probe)), (Registers r, int v, ref Abstract a) =>
            v == Null
                ? kind == HashKind.Remove ? Answer(a, MapOf(a, key) == 0, "a remove didn't find a key that is there")
                    : b.To(_change == Change.ClaimWithoutLooking ? Claiming() : "look for next", r)
                : Examine(r, v));
        if (_weak)
        {
            KeyStep(b);
        }

        if (kind != HashKind.Remove)
        {
            b.Read("look for next", ReadOrder, r => Next(r.P), (r, v) => b.To(v != 0 ? "seal" : Rooms ? "is it the root" : Claiming(), r));
            b.CompareAndSwap("seal", r => Slot(r.P, Path(r.P, r.N)), _ => Null, _ => Sealed, (Registers r, int v, ref Abstract _) =>
                v == Null ? Leave(b, r) : Examine(r, v));
            if (Rooms)
            {
                // A table that is the root isn't being copied into any more. Otherwise take a slot nothing will need.
                b.Read("is it the root", ReadOrder, _ => Root, (r, v) => b.To(v >= r.P || _change == Change.NoReservation ? Claiming() : "reserve", r));
                b.Increase("reserve", r => Spare(r.P), _ => -1, (Registers r, int v, ref Abstract _) =>
                    v > 0 ? b.To(Claiming(), r with { N = r.N | Reserved }) : b.To("give up", r));
                b.Increase("give up", r => Spare(r.P), _ => 1, (Registers r, int _, ref Abstract _) => b.To("wait for the copy", r));
                b.Read("wait for the copy", ReadOrder, _ => Root, (r, v) => b.To(v >= r.P ? Claiming() : "wait for the copy", r));
                b.Increase("give back", r => Spare(r.P), _ => 1, (Registers r, int _, ref Abstract _) => b.To("read slot", r with { N = r.N & Probe }));
            }

            if (_weak)
            {
                b.Write("write state", Order.Plain, _ => State(own), r => Live(r.P, value), r => b.To("claim", r));
            }

            if (_counts)
            {
                b.Increase("count first", _ => Counter, _ => 1, (Registers r, int _, ref Abstract _) => b.To("claim", r));
                b.Increase("uncount claim", _ => Counter, _ => -1, (Registers r, int _, ref Abstract _) => b.To("read slot", r));
            }

            b.CompareAndSwap("claim", r => Slot(r.P, Path(r.P, r.N & Probe)), _ => Null, r => InSlot(own >= 0 ? own : EntryFor(r.P, key, value)), (Registers r, int v, ref Abstract a) =>
            {
                if (v == Null)
                {
                    string? wrong = TakeEffect(ref a, key, 0, value + 1, "a key was added that was there already");
                    return wrong is null && _change == Change.CountLate && _counts ? b.To("count late", default) : Finish(wrong);
                }

                // What is in a slot stays, so reading it again gives the same.
                return (r.N & Reserved) != 0 ? b.To("give back", r)
                    : _counts && _change != Change.CountLate ? b.To("uncount claim", r) : Examine(r, v);
            });
        }

        b.Read("read state", ReadOrder, r => State(r.Q - 1), (Registers r, int v, ref Abstract a) => Decide(r, v, a));
        if (_counts)
        {
            if (kind != HashKind.Remove)
            {
                b.Increase("count", _ => Counter, _ => 1, (Registers r, int _, ref Abstract _) => b.To("swap", r with { N = r.N | Reserved }));
                b.Increase("uncount", _ => Counter, _ => -1, (Registers r, int _, ref Abstract a) =>
                    r.X > Moved && !Updates(r.X) ? Finish(null) : Decide(r with { N = r.N & Probe }, r.X, a));
                if (_change == Change.CountLate)
                {
                    b.Increase("count late", _ => Counter, _ => 1, (Registers r, int _, ref Abstract _) => Finish(null));
                }
            }
            else
            {
                b.Increase("count down", _ => Counter, _ => -1, (Registers r, int _, ref Abstract _) => Finish(null));
            }
        }

        b.CompareAndSwap("swap", r => State(r.Q - 1), r => r.X, r => Updated(r.X), (Registers r, int v, ref Abstract a) =>
        {
            if (v == r.X)
            {
                string? wrong = TakeEffect(ref a, key, Meaning(v), Meaning(Updated(v)), "a write replaced a state that isn't the key's");
                return wrong is not null || !_counts ? Finish(wrong)
                    : kind == HashKind.Remove ? b.To("count down", default)
                    : _change == Change.CountLate && !IsLive(v) ? b.To("count late", default) : Finish(null);
            }

            if ((r.N & Reserved) == 0)
            {
                return Decide(r, v, a);
            }

            // The answer, if this is one, is about this instant, though the call has something to do before it returns.
            Outcome decided = Decide(r, v, a);
            return decided.Wrong is null ? b.To("uncount", r with { X = v }) : decided;
        });

        // Only a write that can add the key makes a next table. For any other, no next table means "absent", as for a lookup.
        b.Read("at the limit", ReadOrder, r => Next(r.P), (Registers r, int v, ref Abstract a) =>
            v != 0 && !(kind == HashKind.Remove && _change == Change.RemoveStopsAtTheLimit) ? Enter(b, r.P + 1)
            : kind == HashKind.Remove ? Answer(a, MapOf(a, key) == 0, "a remove didn't find a key that is there")
            : r.P == _shape.Tables - 1 ? new(OutOfTables, default) : b.To(One ? "wait to grow" : "grow", r));
        if (kind != HashKind.Remove)
        {
            if (One)
            {
                b.Read("wait to grow", ReadOrder, _ => Root, (r, v) => b.To(v >= r.P ? "grow" : "wait to grow", r));
            }

            b.CompareAndSwap("grow", r => Next(r.P), _ => 0, _ => 1, (Registers r, int _, ref Abstract _) => Enter(b, r.P + 1));
        }

        HashReliance atSlot = (m, r) => r is { X: 0, Q: 0 } && r.N < _limit && At(m, key, r.P) && TakenBefore(m, key, r.P, r.N);
        HashReliance atLimit = (m, r) => r is { N: 0, X: 0, Q: 0 } && At(m, key, r.P) && TakenBefore(m, key, r.P, _limit);
        return Operation(kind == HashKind.Remove ? $"Remove({key})" : $"{kind}({key})", kind, key, b, new()
        {
            ["read root"] = Nothing,
            ["read slot"] = atSlot,
            ["look for next"] = atSlot,
            ["seal"] = (m, r) => atSlot(m, r) && m[Next(r.P)] != 0,
            ["claim"] = (m, r) => atSlot(m, r with { N = r.N & Probe }),
            ["read state"] = (m, r) => r.X == 0 && At(m, key, r.P) && Holds(m, key, r),
            ["swap"] = (m, r) => r.X > Moved && Updates(r.X) && At(m, key, r.P) && Holds(m, key, r with { N = r.N & Probe }),
            ["at the limit"] = atLimit,
            ["wait to grow"] = (m, r) => atLimit(m, r) && r.P < _shape.Tables - 1,
            ["grow"] = (m, r) => atLimit(m, r) && r.P < _shape.Tables - 1 && (!One || m[Root] >= r.P),
        });

        string Claiming() => _weak ? "write state" : _counts && _change != Change.CountLate ? "count first" : "claim";

        // There is something in the slot: whose is it?
        Outcome Examine(Registers r, int v) =>
            v == Sealed ? Leave(b, r)
            : IsEntry(v) && KeyOf(EntryIn(v)) == key ? b.To(_weak ? "read key" : "read state", new Registers(r.P, r.N & Probe, 0, v - FirstEntry + 1))
            : (r.N & Probe) + 1 < _limit ? b.To("read slot", new Registers(r.P, (r.N & Probe) + 1, 0))
            : b.To("at the limit", new Registers(r.P, 0, 0));

        bool Updates(int s) => kind == HashKind.Set || (kind == HashKind.Remove) == IsLive(s);

        int Updated(int s) => kind == HashKind.Remove ? Dead(Generation(s)) : Live(Generation(s), value);

        Outcome Decide(Registers r, int s, in Abstract a) =>
            s == 0 ? Finish("a state was read before it was written")
            : s == Moved ? Leave(b, r)
            : !Updates(s) ? Answer(a, MapOf(a, key) == Meaning(s), "a write that changed nothing found a state that isn't the key's")
            : b.To(_counts && !IsLive(s) && _change != Change.CountLate ? "count" : "swap", r with { X = s });
    }

    // ---- Copying ----

    /// <summary>
    /// Copies one slot of a migrating table: <c>CopySlot</c>, <c>MoveOn</c>, <c>Place</c>, the end of <c>CopyChunk</c> and
    /// <c>Promote</c>. <c>P</c> is the table and <c>N</c> the slot (times 8, plus the probe while placing). <c>Q</c> is the
    /// entry, and <c>X</c> the table it is moved from or placed in (times 16, plus the state read).
    /// </summary>
    /// <remarks>Which table and slot are hints, so every one is tried, copied already or not.</remarks>
    public HashOperation Copy()
    {
        bool marksFirst = _change == Change.MarkFirst;
        var b = new ProgramBuilder();
        b.Read("read root", ReadOrder, _ => Root, (r, v) => b.To("read next", new Registers(v, 0, 0)));
        b.Read("read next", ReadOrder, r => Next(r.P), (r, v) => v == 0 ? Finish(null) : b.To("choose slot", r));
        b.Choose("choose slot", _shape.Slots + (Design == HashDesign.OnlyOneMovesTheRoot ? 1 : 2), (r, v) =>
            v < _shape.Slots ? b.To(marksFirst ? "mark" : "look", r with { N = v * 8 })
            : v > _shape.Slots ? b.To("check marks", new Registers(r.P, 0, 0))
            : One ? Finish(null) : b.To("read next", new Registers(r.P + 1, 0, 0)));

        // CopySlot.
        b.Read("look", ReadOrder, r => Slot(r.P, r.N >> 3), (r, v) =>
            v == Null ? _change == Change.LeaveNulls ? Copied(r, dropped: true) : b.To("seal", r)
            : IsEntry(v) ? b.To("read next again", r with { Q = EntryIn(v) + 1 }) : Copied(r, dropped: v == Sealed));
        b.CompareAndSwap("seal", r => Slot(r.P, r.N >> 3), _ => Null, _ => Sealed, (Registers r, int v, ref Abstract _) =>
            IsEntry(v) ? b.To("read next again", r with { Q = EntryIn(v) + 1 }) : Copied(r, dropped: v != Other));
        b.Read("read next again", ReadOrder, r => Next(r.P), (r, v) =>
            v == 0 ? Finish("a table being copied has no next one") : MoveFrom(r, r.P, v));

        // MoveOn, from table X / 16.
        b.Read("read state", ReadOrder, r => State(r.Q - 1), (r, v) => MoveOn(r, v));
        if (_change == Change.RaiseBlindly)
        {
            b.Exchange("move on", r => State(r.Q - 1), MovedOn, AfterMove);
        }
        else
        {
            b.CompareAndSwap("move on", r => State(r.Q - 1), r => r.X & 15, MovedOn, AfterMove);
        }

        if (_counts)
        {
            b.Increase("count down", _ => Counter, _ => -1, (Registers r, int _, ref Abstract _) => Copied(r, dropped: true));
        }

        if (!One)
        {
            // CopySlot again: the generation says where to place it.
            b.Read("read generation", ReadOrder, r => State(r.Q - 1), (r, v) =>
                v == Moved ? Copied(r, dropped: true) : PlaceIn(r, _change == Change.MoveOnWithoutRaising ? r.P + 1 : Generation(v)));
        }

        // Place, in table X / 16.
        b.Read("read place", ReadOrder, r => Slot(r.X >> 4, Path(r.X >> 4, r.N & Probe)), (r, v) =>
            v == Null ? b.To(One ? "place" : "look for next", r) : Examine(r, v));
        b.CompareAndSwap("place", r => Slot(r.X >> 4, Path(r.X >> 4, r.N & Probe)), _ => Null, r => InSlot(r.Q - 1), (Registers r, int v, ref Abstract _) =>
            v == Null ? Copied(r, dropped: false) : Examine(r, v));
        if (!One)
        {
            b.Read("look for next", ReadOrder, r => Next(r.X >> 4), (r, v) => b.To(v != 0 ? "seal place" : "place", r));
            b.CompareAndSwap("seal place", r => Slot(r.X >> 4, Path(r.X >> 4, r.N & Probe)), _ => Null, _ => Sealed, (Registers r, int v, ref Abstract _) =>
                Examine(r, v == Null ? Sealed : v));
            b.Read("read later table", ReadOrder, r => Next(r.X >> 4), (r, v) =>
                v == 0 ? Finish("a table with a sealed slot has no next one") : MoveOnFrom(r, v));
            b.Read("place at the limit", ReadOrder, r => Next(r.X >> 4), (r, v) =>
                _change == Change.DropAtTheLimit ? Copied(r, dropped: false)
                : v != 0 ? MoveOnFrom(r, v) : r.X >> 4 == _shape.Tables - 1 ? new(OutOfTables, default) : b.To("grow", r));
            b.CompareAndSwap("grow", r => Next(r.X >> 4), _ => 0, _ => 1, (Registers r, int v, ref Abstract _) => MoveOnFrom(r, v == 0 ? 1 : v));
        }

        // The end of CopyChunk. X is 1 if the slot's entry, if any, needs no place in the next table.
        b.CompareAndSwap("mark", r => Done(r.P, r.N >> 3), _ => 0, _ => 1, (Registers r, int v, ref Abstract _) =>
            v != 0 ? Finish(null)
            : marksFirst ? b.To("look", r)
            : Rooms && r.X == 1 ? b.To("give room", r with { X = 0 })
            : One ? b.To("check marks", new Registers(r.P, 0, 0)) : b.To("count mark", r with { X = 0 }));
        if (Rooms)
        {
            b.Increase("give room", r => Spare(r.P + 1), _ => 1, (Registers r, int _, ref Abstract _) => b.To("check marks", new Registers(r.P, 0, 0)));
        }

        if (!One)
        {
            b.Increase("count mark", r => Counted(r.P), r => 1 << (r.N >> 3), (Registers r, int v, ref Abstract _) =>
                (v | 1 << (r.N >> 3)) == _allDone ? b.To("move root", new Registers(r.P, 0, 0)) : Finish(null));

            // Promote.
            b.CompareAndSwap("move root", _ => Root, r => r.P, r => r.P + 1, (Registers r, int v, ref Abstract _) =>
                v != r.P ? Finish(null) : b.To("read next root", new Registers(r.P + 1, 0, 0)));
            b.Read("read next root", ReadOrder, r => Next(r.P), (r, v) => v == 0 ? Finish(null) : b.To("read count", r));
            b.Read("read count", ReadOrder, r => Counted(r.P), (r, v) => v == _allDone ? b.To("move root", r) : Finish(null));
        }

        if (Design != HashDesign.OnlyOneMovesTheRoot)
        {
            b.Read("check marks", ReadOrder, r => Done(r.P, r.N), (r, v) =>
                v == 0 ? Finish(null) : r.N + 1 < _shape.Slots ? b.To("check marks", r with { N = r.N + 1 }) : b.To("move root on", new Registers(r.P, 0, 0)));
            b.CompareAndSwap("move root on", _ => Root, r => r.P, r => r.P + 1, (Registers r, int v, ref Abstract _) =>
                One || v != r.P ? Finish(null) : b.To("read next root", new Registers(r.P + 1, 0, 0)));
        }

        return Operation("Copy", HashKind.Copy, -1, b, new()
        {
            ["read root"] = Nothing,
            ["read next"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && Installed(m, r.P),
            ["choose slot"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && m[Next(r.P)] != 0,
            ["look"] = (m, r) => r is { X: 0, Q: 0 } && AtSlot(m, r),
            ["seal"] = (m, r) => r is { X: 0, Q: 0 } && AtSlot(m, r),
            ["read next again"] = (m, r) => r.X == 0 && Copying(m, r),
            ["read state"] = (m, r) => (r.X & 15) == 0 && Moving(m, r),
            ["move on"] = (m, r) => (r.X & 15) > Moved && Generation(r.X & 15) == r.X >> 4 && Moving(m, r),
            ["read generation"] = (m, r) => r.X == 0 && Copying(m, r) && Raised(m, r.Q - 1, r.P),
            ["read place"] = Placing,
            ["look for next"] = Placing,
            ["seal place"] = (m, r) => Placing(m, r) && m[Next(r.X >> 4)] != 0,
            ["place"] = Placing,
            ["read later table"] = (m, r) => (r.N & Probe) == 0 && Placing(m, r) && Blocked(m, KeyOf(r.Q - 1), r.X >> 4) == Sealed,
            ["place at the limit"] = AtTheLimit,
            ["grow"] = (m, r) => AtTheLimit(m, r) && r.X >> 4 < _shape.Tables - 1,
            ["mark"] = (m, r) => r.Q == 0 && r.X <= (Rooms ? 1 : 0) && AtSlot(m, r) && IsCopied(m, r.P, r.N >> 3),
            ["count mark"] = (m, r) => r is { X: 0, Q: 0 } && AtSlot(m, r) && m[Done(r.P, r.N >> 3)] == 1 && (m[Counted(r.P)] >> (r.N >> 3) & 1) == 0,
            ["move root"] = AllCounted,
            ["read next root"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && r.P <= m[Root],
            ["read count"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && m[Next(r.P)] != 0,
            ["check marks"] = (m, r) => r is { X: 0, Q: 0 } && r.N < _shape.Slots && m[Next(r.P)] != 0 && DoneBefore(m, r.P, r.N),
            ["move root on"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && m[Next(r.P)] != 0 && DoneBefore(m, r.P, _shape.Slots),
        });

        Outcome Copied(Registers r, bool dropped) =>
            marksFirst ? One ? b.To("check marks", new Registers(r.P, 0, 0)) : b.To("count mark", new Registers(r.P, r.N & 24, 0))
            : b.To("mark", new Registers(r.P, r.N & 24, dropped && Rooms ? 1 : 0));

        Outcome MoveFrom(Registers r, int from, int next) =>
            b.To("read state", new Registers(r.P, (r.N & 24) | (next == 2 ? Drops : 0), from << 4, r.Q));

        // Place moves on past a table. The code asserts that the table after isn't a Clear's.
        Outcome MoveOnFrom(Registers r, int next) =>
            next == 2 ? Finish("a placement moved on into a table that Clear is emptying")
            : _change == Change.MoveOnWithoutRaising ? PlaceIn(r, (r.X >> 4) + 1) : MoveFrom(r, r.X >> 4, next);

        Outcome MoveOn(Registers r, int s)
        {
            int from = r.X >> 4;
            return s == 0 ? Finish("a state was read before it was written")
                : s == Moved ? Copied(r, dropped: true)
                : Generation(s) != from && !(_change == Change.IgnoreGenerations && !IsLive(s)) ? AlreadyMoved(r)
                : b.To("move on", r with { X = (from << 4) | s });
        }

        int MovedOn(Registers r) =>
            (r.N & Drops) != 0 || !IsLive(r.X & 15) ? Moved : Live((r.X >> 4) + 1, Meaning(r.X & 15) - 1);

        Outcome AfterMove(Registers r, int v, ref Abstract a)
        {
            int s = r.X & 15;
            if (v != s && _change != Change.RaiseBlindly)
            {
                return MoveOn(r with { X = r.X & ~15 }, v);
            }

            int key = KeyOf(r.Q - 1);
            bool moves = MovedOn(r) == Moved;
            string? wrong = TakeEffect(ref a, key, Meaning(s), moves ? 0 : Meaning(s), "a copy moved on a state that isn't the key's");
            return wrong is not null ? Finish(wrong)
                : !moves ? NowPlace(r)
                : _counts && IsLive(s) ? b.To("count down", r with { X = 0 }) : Copied(r, dropped: true);
        }

        Outcome AlreadyMoved(Registers r) => _change == Change.LeavePlacing ? Copied(r, dropped: false) : NowPlace(r);

        Outcome NowPlace(Registers r) =>
            r.X >> 4 != r.P ? PlaceIn(r, (r.X >> 4) + 1)
            : One ? PlaceIn(r, r.P + 1) : b.To("read generation", new Registers(r.P, r.N & 24, 0, r.Q));

        Outcome PlaceIn(Registers r, int table) => b.To("read place", new Registers(r.P, r.N & 24, table << 4, r.Q));

        Outcome Examine(Registers r, int v) =>
            v == InSlot(r.Q - 1) ? Copied(r, dropped: false)
            : v == Sealed ? One ? Finish("a placement met a sealed slot") : b.To("read later table", r with { N = r.N & 24 })
            : (r.N & Probe) + 1 < _limit ? b.To("read place", r with { N = r.N + 1 })
            : One ? Finish("a placement found no room") : b.To("place at the limit", r with { N = r.N & 24 });
    }

    /// <summary>
    /// Waits until everything older is copied, installs an empty table, and waits until nothing is left. (The code copies
    /// it all itself.) After each table it moves the root on: <c>N</c> is then how many tables past <c>P</c> it has got. The
    /// checker keeps in <c>X</c> which keys have been absent at some instant since the call began.
    /// </summary>
    public HashOperation Clear()
    {
        var b = new ProgramBuilder();
        b.Read("read root", ReadOrder, _ => Root, (r, v) => b.To("read next", r with { P = v }));
        b.Read("read next", ReadOrder, r => Next(r.P), (r, v) =>
            v == 0 ? r.P == _shape.Tables - 1 ? new(OutOfTables, default) : b.To(_weak ? "write fields" : "install", r)
            : _change == Change.ClearWithoutFinishing ? b.To("read next", r with { P = r.P + 1 }) : b.To("wait for older", r));
        b.Read("wait for older", ReadOrder, r => Done(r.P, r.N), (r, v) =>
            v == 0 ? b.To("wait for older", r)
            : r.N + 1 < _shape.Slots ? b.To("wait for older", r with { N = r.N + 1 })
            : One ? b.To("move root on", r with { N = 0 })
            : ClearMovesTheRoot ? b.To("move root", r with { N = 0 }) : Later(r));
        if (One)
        {
            b.CompareAndSwap("move root on", _ => Root, r => r.P, r => r.P + 1, (Registers r, int _, ref Abstract _) => b.To("read root", r with { P = 0 }));
        }

        if (_weak)
        {
            b.Write("write fields", Order.Plain, r => Fields(r.P + 1), _ => 1, r => b.To("install", r));
        }

        b.CompareAndSwap("install", r => Next(r.P), _ => 0, _ => 2, (Registers r, int v, ref Abstract _) => b.To(v == 0 ? "wait for all" : "read root", v == 0 ? r : r with { P = 0 }));
        b.Read("wait for all", ReadOrder, r => Done(r.P, r.N), (Registers r, int v, ref Abstract a) =>
            v == 0 ? b.To("wait for all", r)
            : r.N + 1 < _shape.Slots ? b.To("wait for all", r with { N = r.N + 1 })
            : ClearMovesTheRoot ? b.To("move root last", r with { N = 0 }) : Cleared(r, a));
        if (ClearMovesTheRoot)
        {
            Promote("", (Registers r, in Abstract _) => Later(r));
            Promote(" last", Cleared);
        }

        return Operation("Clear", HashKind.Clear, -1, b, new()
        {
            ["read root"] = Nothing,
            ["read next"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && OlderDone(m, r.P),
            ["wait for older"] = (m, r) => r is { X: 0, Q: 0 } && OlderDone(m, r.P) && m[Next(r.P)] != 0 && r.N < _shape.Slots && DoneBefore(m, r.P, r.N),
            ["move root on"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && m[Next(r.P)] != 0 && DoneBefore(m, r.P, _shape.Slots),
            ["install"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && r.P < _shape.Tables - 1 && OlderDone(m, r.P),
            ["wait for all"] = (m, r) => r is { X: 0, Q: 0 } && r.N < _shape.Slots && m[Next(r.P)] == 2 && DoneBefore(m, r.P, r.N),
            ["move root"] = (m, r) => Older(m, r) && Copied(m, r.P + r.N),
            ["read next root"] = (m, r) => Older(m, r) && Installed(m, r.P + r.N),
            ["read count"] = (m, r) => Older(m, r) && m[Next(r.P + r.N)] != 0,
            ["move root last"] = (m, r) => Last(m, r) && Copied(m, r.P + r.N),
            ["read next root last"] = (m, r) => Last(m, r) && Installed(m, r.P + r.N),
            ["read count last"] = (m, r) => Last(m, r) && m[Next(r.P + r.N)] != 0,
        });

        Outcome Later(Registers r) => b.To("read next", r with { P = r.P + 1, N = 0 });

        Outcome Cleared(Registers r, in Abstract a) => Answer(a, r.X == (1 << _shape.Keys) - 1, "Clear returned, but a key was there all the time");

        void Promote(string which, Then then)
        {
            b.CompareAndSwap("move root" + which, _ => Root, r => r.P + r.N, r => r.P + r.N + 1, (Registers r, int v, ref Abstract a) =>
                v == r.P + r.N ? b.To("read next root" + which, r with { N = r.N + 1 }) : then(r, a));
            b.Read("read next root" + which, ReadOrder, r => Next(r.P + r.N), (Registers r, int v, ref Abstract a) =>
                v == 0 ? then(r, a) : b.To("read count" + which, r));
            b.Read("read count" + which, ReadOrder, r => Counted(r.P + r.N), (Registers r, int v, ref Abstract a) =>
                v == _allDone ? b.To("move root" + which, r) : then(r, a));
        }

        bool Copied(int[] m, int t) => m[Next(t)] != 0 && DoneBefore(m, t, _shape.Slots);

        bool Older(int[] m, Registers r) => r is { X: 0, Q: 0 } && r.P + r.N < _shape.Tables && OlderDone(m, r.P) && Copied(m, r.P);

        bool Last(int[] m, Registers r) => Older(m, r) && m[Next(r.P)] == 2;

        bool OlderDone(int[] m, int t) => Installed(m, t) && Enumerable.Range(0, t).All(u => DoneBefore(m, u, _shape.Slots)) && (!One || m[Root] >= t);
    }

    /// <summary>Installs a next table: at the load trigger, at the reprobe limit, or for no reason at all.</summary>
    public HashOperation Grow()
    {
        var b = new ProgramBuilder();
        b.Read("read root", ReadOrder, _ => Root, (r, v) => b.To("read next", new Registers(v, 0, 0)));
        b.Read("read next", ReadOrder, r => Next(r.P), (r, v) =>
            v != 0 ? One && _change != Change.GrowTooEarly ? Finish(null) : b.To("read next", new Registers(r.P + 1, 0, 0))
            : r.P == _shape.Tables - 1 ? new(OutOfTables, default) : b.To(_weak ? "write fields" : "install", r));
        if (_weak)
        {
            b.Write("write fields", Order.Plain, r => Fields(r.P + 1), _ => 1, r => b.To("install", r));
        }

        b.CompareAndSwap("install", r => Next(r.P), _ => 0, _ => 1, (Registers _, int _, ref Abstract _) => Finish(null));
        return Operation("Grow", HashKind.Grow, -1, b, new()
        {
            ["read root"] = Nothing,
            ["read next"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && Installed(m, r.P) && (!One || r.P <= m[Root]),
            ["install"] = (m, r) => r is { N: 0, X: 0, Q: 0 } && Installed(m, r.P) && r.P < _shape.Tables - 1 && (!One || r.P <= m[Root]),
        });
    }

    // ---- Weaker answers ----

    /// <summary>
    /// Enumeration, as far as one key goes. <c>P</c> is the first table; <c>N</c> the slot, plus the probe times 8 and the
    /// earlier table times 64; <c>Q</c> the table being walked, plus the last table times 8. <c>X</c>: bit 0 if the key was
    /// returned, bit 1 if it was ever absent since the walk began (the checker sets it), and then the entry whose state is read.
    /// </summary>
    private HashOperation Walk(int key)
    {
        var b = new ProgramBuilder();
        b.Read("read root", ReadOrder, _ => Root, (r, v) => b.To("read next", new Registers(v, 0, r.X, v * 9)));
        b.Read("read next", ReadOrder, r => Next(r.Q >> 3), (r, v) =>
            v != 0 ? b.To("read next", r with { Q = r.Q + 8 }) : b.To("walk", r));
        b.Read("walk", ReadOrder, r => Slot(r.Q & 7, r.N), (Registers r, int v, ref Abstract a) =>
            !IsEntry(v) || KeyOf(EntryIn(v)) != key ? On(r, a)
            : (r.Q & 7) > r.P && _change != Change.WalkWithoutLookingBack ? b.To("look in earlier table", r with { N = r.N | (r.P << 6), X = (r.X & 3) | (v << 2) })
            : b.To("read state", r with { X = (r.X & 3) | (v << 2) }));
        b.Read("look in earlier table", ReadOrder, r => Slot(r.N >> 6, Path(r.N >> 6, r.N >> 3 & 7)), (Registers r, int v, ref Abstract a) =>
            IsEntry(v) && KeyOf(EntryIn(v)) == key ? On(r with { N = r.N & 7 }, a)
            : v is Null or Sealed || (r.N >> 3 & 7) + 1 == _limit
                ? (r.N >> 6) + 1 < (r.Q & 7) ? b.To("look in earlier table", r with { N = (r.N & 7) | ((r.N >> 6) + 1 << 6) }) : b.To("read state", r with { N = r.N & 7 })
                : b.To("look in earlier table", r with { N = r.N + 8 }));
        b.Read("read state", ReadOrder, r => State(EntryIn(r.X >> 2)), (Registers r, int v, ref Abstract a) =>
            v == Moved && _change != Change.WalkTakesMovedForRemoved ? b.To("find root", r with { X = r.X & 3 }) : IsLive(v) ? Return(r with { X = r.X & 3 }, a) : On(r, a));

        // The entry is gone, so look the key up. The table is in bits 2 and up of X while it does, and the probe in N.
        b.Read("find root", ReadOrder, _ => Root, (r, v) => b.To("find slot", r with { X = (r.X & 3) | (v << 2) }));
        b.Read("find slot", ReadOrder, r => Slot(r.X >> 2, Path(r.X >> 2, r.N >> 3)), (Registers r, int v, ref Abstract a) =>
            v == Null ? On(r with { N = r.N & 7 }, a)
            : v == Sealed ? b.To("find slot", FindNext(r))
            : IsEntry(v) && KeyOf(EntryIn(v)) == key ? b.To("find state", r with { X = r.X | (v << 5) })
            : (r.N >> 3) + 1 < _limit ? b.To("find slot", r with { N = r.N + 8 }) : b.To("find limit", r));
        b.Read("find limit", ReadOrder, r => Next(r.X >> 2), (Registers r, int v, ref Abstract a) => v == 0 ? On(r with { N = r.N & 7 }, a) : b.To("find slot", FindNext(r)));
        b.Read("find state", ReadOrder, r => State(EntryIn(r.X >> 5)), (Registers r, int v, ref Abstract a) =>
            v == Moved ? b.To("find slot", FindNext(r with { X = r.X & 31 })) : IsLive(v) ? Return(r with { N = r.N & 7, X = r.X & 3 }, a) : On(r with { N = r.N & 7 }, a));

        return new($"Walk({key})", HashKind.Walk, key, b.Build(), []);

        static Registers FindNext(Registers r) => r with { N = r.N & 7, X = r.X + 4 };

        Outcome Return(Registers r, in Abstract a) =>
            (r.X & 1) != 0 ? Finish("a walk returned a key twice") : On(r with { X = r.X | 1 }, a);

        Outcome On(Registers r, in Abstract a) =>
            r.N + 1 < _shape.Slots ? b.To("walk", r with { N = r.N + 1, X = r.X & 3 })
            : (r.Q & 7) < r.Q >> 3 ? b.To("walk", r with { N = 0, X = r.X & 3, Q = r.Q + 1 })
            : Answer(a, (r.X & 3) != 0, "a walk didn't return a key that was there all the time");
    }

    /// <summary><c>IsEmpty</c>, with a counter that is one number.</summary>
    private HashOperation IsEmpty()
    {
        var b = new ProgramBuilder();
        b.Read("read counter", ReadOrder, _ => Counter, (Registers r, int v, ref Abstract a) =>
            Answer(a, v > 0 || a.Map == 0, "\"empty\" when a key was there"));
        return new("IsEmpty", HashKind.IsEmpty, -1, b.Build(), []);
    }

    // ---- The invariant ----

    /// <summary>How far a key's probe gets in a table: the first slot on its path that isn't another key's, or <see cref="Other"/> if they all are.</summary>
    public int Blocked(int[] m, int key, int t)
    {
        for (int probe = 0; probe < _limit; probe++)
        {
            int v = m[Slot(t, Path(t, probe))];
            if (v != Other && !(IsEntry(v) && KeyOf(EntryIn(v)) != key))
            {
                return v;
            }
        }

        return Other;
    }

    /// <summary>Whether no thread will ever put an entry for the key in this table (again).</summary>
    public bool IsShut(int[] m, int key, int t) => Blocked(m, key, t) is var v && v != Null && (v != Other || m[Next(t)] != 0);

    public bool IsIn(int[] m, int e, int t) => Blocked(m, KeyOf(e), t) == InSlot(e);

    /// <summary>
    /// One migration: whether the copy of the root may still have to place an entry for the key in this table, the next
    /// one. The entry is in the root and not here, or there is still a slot in the root that it could be added to.
    /// </summary>
    public bool NeedsRoom(int[] m, int key, int t) =>
        t == m[Root] + 1 && m[Next(t - 1)] == 1 && Blocked(m, key, t - 1) is var v
        && (v == Null || (IsEntry(v) && m[State(EntryIn(v))] != Moved && !IsIn(m, EntryIn(v), t)));

    private bool IsInOrAfter(int[] m, int e, int t)
    {
        for (; t < _shape.Tables; t++)
        {
            if (IsIn(m, e, t))
            {
                return true;
            }
        }

        return false;
    }

    public bool Installed(int[] m, int t) => t == 0 || (t < _shape.Tables && m[Next(t - 1)] != 0);

    private bool DoneBefore(int[] m, int t, int slot)
    {
        for (int i = 0; i < slot; i++)
        {
            if (m[Done(t, i)] == 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A slot is copied: sealed, another key's, or its entry has moved to a later table or is gone.</summary>
    public bool IsCopied(int[] m, int t, int i)
    {
        int v = m[Slot(t, i)];
        return v != Null && (!IsEntry(v) || Settled(m, EntryIn(v), t));
    }

    private bool Settled(int[] m, int e, int t) => m[State(e)] == Moved || (Generation(m[State(e)]) > t && IsInOrAfter(m, e, t + 1));

    private bool Raised(int[] m, int e, int t) => m[State(e)] == Moved || Generation(m[State(e)]) > t;

    /// <summary>
    /// The part of the invariant about shared memory, for one modelled key: what is wrong, or null.
    /// </summary>
    public string? CheckShared(int[] m, in Abstract a)
    {
        int last = 0;
        while (last + 1 < _shape.Tables && m[Next(last)] != 0)
        {
            last++;
        }

        if (m[Root] > last)
        {
            return "S1: the root isn't a table";
        }

        if (One && last > m[Root] + 1)
        {
            return "S1: more than one migration";
        }

        for (int t = 0; t <= last; t++)
        {
            for (int i = 0; i < _shape.Slots; i++)
            {
                int v = m[Slot(t, i)];
                if (v == Sealed && t == last)
                {
                    return "S2: a sealed slot in a table with no next one";
                }

                if (m[Done(t, i)] != 0 && (t == last || !IsCopied(m, t, i)))
                {
                    return "S5: a slot is marked copied but isn't";
                }

                if ((m[Counted(t)] >> i & 1) > m[Done(t, i)])
                {
                    return "S5: a slot is counted but not marked";
                }
            }

            if (t < m[Root] && !DoneBefore(m, t, _shape.Slots))
            {
                return "S5: the root moved past a table that isn't copied";
            }

            if (t < last && m[Next(t)] == 2)
            {
                for (int u = 0; u < t; u++)
                {
                    if (!DoneBefore(m, u, _shape.Slots))
                    {
                        return "S6: Clear installed its table before the older ones were copied";
                    }
                }
            }
        }

        return CheckKeys(m, a);
    }

    /// <summary>S2 to S4 and S7, for each modelled key.</summary>
    public string? CheckKeys(int[] m, in Abstract a)
    {
        int last = 0;
        while (last + 1 < _shape.Tables && m[Next(last)] != 0)
        {
            last++;
        }

        for (int key = 0; key < _shape.Keys; key++)
        {
            if (CheckKey(m, a, key, last) is { } wrong)
            {
                return wrong;
            }
        }

        return null;
    }

    private string? CheckKey(int[] m, in Abstract a, int key, int last)
    {
        int current = -1;
        for (int t = 0; t <= last; t++)
        {
            int found = Blocked(m, key, t);
            for (int i = 0; i < _shape.Slots; i++)
            {
                int v = m[Slot(t, i)];
                if (!IsEntry(v) || KeyOf(EntryIn(v)) != key)
                {
                    continue;
                }

                if (v != found)
                {
                    return "S2: an entry isn't the first thing on its path";
                }

                int e = EntryIn(v);
                if (!_weak && (TableOf(e) > t || (TableOf(e) < t && !IsIn(m, e, TableOf(e)))))
                {
                    return "S2: an entry is in a table before the one it was made for";
                }

                if (One && t > TableOf(e) && !IsIn(m, e, t - 1))
                {
                    return "S3: an entry has skipped a table";
                }

                for (int u = 0; u < t; u++)
                {
                    int earlier = Blocked(m, key, u);
                    if (!IsShut(m, key, u) || (IsEntry(earlier) && earlier != v && m[State(EntryIn(earlier))] != Moved))
                    {
                        return "S3: a key has an entry in a table that a thread needn't look in";
                    }
                }

                int s = m[State(e)];
                if (s == Moved)
                {
                    if (t == last)
                    {
                        return "S4: an entry of the last table has moved";
                    }

                    continue;
                }

                int generation = Generation(s);
                if (generation < t || generation > last)
                {
                    return "S4: an entry's generation isn't that of its table or a later one";
                }

                if (current >= 0 && current != e)
                {
                    return "S4: a key has two entries that haven't moved";
                }

                current = e;
                for (int u = t; u < generation; u++)
                {
                    if (!IsShut(m, key, u) || m[Next(u)] == 2)
                    {
                        return "S4: an entry was raised past a table it had no reason to leave, or into a Clear's";
                    }
                }

                if (One && generation > t && !IsIn(m, e, generation - 1))
                {
                    return "S4: an entry's generation has skipped a table";
                }

                // In the table of its generation, or on its way there.
                int there = Blocked(m, key, generation);
                if (there != v && (IsEntry(there) || !OnItsWay(m, e, generation)))
                {
                    return "S4: an entry isn't in the table its generation names, and nobody has to place it there";
                }
            }
        }

        if (One && last > 0 && NeedsRoom(m, key, last) && Blocked(m, key, last) != Null)
        {
            return "S8: there is no room for an entry that is still to be copied";
        }

        return MapOf(a, key) == (current < 0 ? 0 : Meaning(m[State(current)])) ? null : "S7: the map isn't what the entries say";
    }

    /// <summary>Whether an earlier slot that holds the entry isn't marked copied: whoever copies it will place the entry.</summary>
    private bool OnItsWay(int[] m, int e, int generation)
    {
        for (int t = 0; t < generation; t++)
        {
            for (int i = 0; i < _shape.Slots; i++)
            {
                if (m[Slot(t, i)] == InSlot(e) && m[Done(t, i)] == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The part about two threads: a slot is counted by the one thread that marked it.</summary>
    public static bool CheckPair(HashOperation a, int aStep, Registers x, HashOperation b, int bStep, Registers y) =>
        !(a.Kind == HashKind.Copy && b.Kind == HashKind.Copy && a.Steps[aStep].Name == "count mark" && b.Steps[bStep].Name == "count mark"
            && x.P == y.P && x.N == y.N);

    /// <summary>
    /// What a thread looking for a key knows of the tables it has passed: nobody will put the key in them, and an entry
    /// there that hasn't moved is also in this table or a later one.
    /// </summary>
    private bool At(int[] m, int key, int t)
    {
        if (!Installed(m, t))
        {
            return false;
        }

        for (int u = 0; u < t; u++)
        {
            int v = Blocked(m, key, u);
            if (!IsShut(m, key, u) || (IsEntry(v) && m[State(EntryIn(v))] != Moved && !IsInOrAfter(m, EntryIn(v), t)))
            {
                return false;
            }
        }

        return true;
    }

    private bool TakenBefore(int[] m, int key, int t, int probe)
    {
        for (int j = 0; j < probe; j++)
        {
            int v = m[Slot(t, Path(t, j))];
            if (v != Other && !(IsEntry(v) && KeyOf(EntryIn(v)) != key))
            {
                return false;
            }
        }

        return probe <= _limit;
    }

    private bool Holds(int[] m, int key, Registers r) =>
        r.Q > 0 && KeyOf(r.Q - 1) == key && r.N < _limit && m[Slot(r.P, Path(r.P, r.N))] == InSlot(r.Q - 1) && Blocked(m, key, r.P) == InSlot(r.Q - 1);

    private bool AtSlot(int[] m, Registers r) => (r.N & ~24) == 0 && r.N >> 3 < _shape.Slots && m[Next(r.P)] != 0;

    private bool Copying(int[] m, Registers r) => AtSlot(m, r) && r.Q > 0 && m[Slot(r.P, r.N >> 3)] == InSlot(r.Q - 1);

    /// <summary>Moving an entry on from table <c>X / 16</c>: the one it is in, or a later one where there is no room for it.</summary>
    private bool Moving(int[] m, Registers r)
    {
        int from = r.X >> 4;
        if (from < r.P || from >= _shape.Tables || (r.N & Probe) != 0 || !Copying(m, r with { N = r.N & 24 }) || m[Next(from)] == 0
            || (m[Next(from)] == 2) != ((r.N & Drops) != 0))
        {
            return false;
        }

        return from == r.P || (!One && (r.N & Drops) == 0 && LeftFor(m, r, from) && IsShut(m, KeyOf(r.Q - 1), from) && !IsIn(m, r.Q - 1, from));
    }

    /// <summary>The entry has left every table before <paramref name="t"/>, for good.</summary>
    private bool LeftFor(int[] m, Registers r, int t)
    {
        int e = r.Q - 1;
        for (int u = 0; u < t; u++)
        {
            if (!IsShut(m, KeyOf(e), u))
            {
                return false;
            }
        }

        return t > r.P && Installed(m, t) && Raised(m, e, t - 1);
    }

    /// <summary>
    /// Placing an entry in table <c>X / 16</c>: either its generation still names that table, or it is there already, or
    /// that table has no room for it.
    /// </summary>
    private bool Placing(int[] m, Registers r)
    {
        int t = r.X >> 4;
        int e = r.Q - 1;
        if ((r.X & 15) != 0 || (r.N & Drops) != 0 || (r.N & Probe) >= _limit || t >= _shape.Tables || (One && t != r.P + 1)
            || !Copying(m, r with { N = r.N & 24 }) || !LeftFor(m, r, t) || !TakenBefore(m, KeyOf(e), t, r.N & Probe))
        {
            return false;
        }

        return IsIn(m, e, t)
            || ((!Raised(m, e, t) || (!One && IsShut(m, KeyOf(e), t) && !IsEntry(Blocked(m, KeyOf(e), t)))) && m[Next(t)] != 2);
    }

    private bool AtTheLimit(int[] m, Registers r) =>
        (r.N & Probe) == 0 && Placing(m, r) && Blocked(m, KeyOf(r.Q - 1), r.X >> 4) == Other;

    private bool AllCounted(int[] m, Registers r) => r is { N: 0, X: 0, Q: 0 } && m[Next(r.P)] != 0 && m[Counted(r.P)] == _allDone;

    // ---- Helpers ----

    private Outcome Enter(ProgramBuilder b, int table, string again = "") => b.To((_weak ? "read fields" : "read slot") + again, new Registers(table, 0, 0));

    /// <summary>A sealed slot or an entry that has moved: go on to the next table.</summary>
    private Outcome Leave(ProgramBuilder b, Registers r, string again = "") =>
        _weak ? b.To("read next" + again, new Registers(r.P, 0, 0))
        : r.P == _shape.Tables - 1 ? Finish("a table was left that has no next one") : Enter(b, r.P + 1, again);

    private void FieldsStep(ProgramBuilder b, string again = "") =>
        b.Read("read fields" + again, Order.Plain, r => Fields(r.P), (r, v) => v == 0 ? Finish("a table was read before it was written") : b.To("read slot" + again, r));

    private void NextTableStep(ProgramBuilder b, string again = "") =>
        b.Read("read next" + again, ReadOrder, r => Next(r.P), (r, v) => v == 0 ? Finish("a table was left that has no next one") : Enter(b, r.P + 1, again));

    private void KeyStep(ProgramBuilder b, string again = "") =>
        b.Read("read key" + again, Order.Plain, r => KeyField(r.Q - 1), (r, v) => v == 0 ? Finish("an entry was read before it was written") : b.To("read state" + again, r));

    private static bool Nothing(int[] m, Registers r) => r == default;

    private static Outcome Finish(string? wrong) => new(Outcome.Done, default, wrong);

    private static Outcome Answer(in Abstract a, bool right, string wrong) => Finish(right || !a.Instants ? null : wrong);

    private static HashOperation Operation(string name, HashKind kind, int key, ProgramBuilder b, Dictionary<string, HashReliance> relies)
    {
        Instruction[] steps = b.Build();
        return new(name, kind, key, steps, [.. steps.Select(step => relies.GetValueOrDefault(step.Name)!)]);
    }
}
