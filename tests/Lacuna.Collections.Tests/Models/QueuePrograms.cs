namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// One operation of the unbounded queue: its steps, and for each step what the thread relies on there.
/// </summary>
/// <param name="Name">The method.</param>
/// <param name="Steps">The steps.</param>
/// <param name="Relies">The reliance of each step.</param>
internal sealed record QueueOperation(string Name, Instruction[] Steps, Reliance[] Relies)
{
    public bool IsEnqueue => Name == "Enqueue";

    /// <summary>Whether the call answers with an item or "empty", at one instant.</summary>
    public bool IsAtomic => Name is not ("ToArray" or "Count");
}

/// <summary>
/// The operations of <see cref="LockFreeQueue{T}"/> as lists of steps, one for each access to shared memory, with the
/// invariant. <see cref="QueueReachabilityTests"/>, <see cref="QueueInductionTests"/> and
/// <see cref="QueueWeakMemoryTests"/> run them. docs/design/proofs/queue.md gives the argument.
/// </summary>
/// <remarks>
/// <para>
/// <b>Memory</b> is the head segment, the tail segment, then for each segment its head, tail, next segment and "preserved"
/// flag, and each cell's state and item. A segment is a number from 1, and 0 is null. A linked segment is numbered above
/// the ones before it (except on a weak memory). An item is a number from 1; 0 is one not written yet, or cleared.
/// </para>
/// <para>
/// <b>Registers.</b> <c>P</c> is the segment and <c>N</c> a position in it, or the next segment in a step whose name starts
/// with "move". An enqueue begins with a segment of its own in <c>Q</c>, for when it needs one, its item in <c>X</c>, and
/// in <c>R</c> the last segment that anybody had enqueued to by then (0 if that is no longer in use). In a dequeue <c>X</c>
/// is a tail and <c>Q</c> the item. In a dequeue or peek, <c>R</c> is what was true when it read or took its position:
/// <see cref="WasEmpty"/> or <see cref="WasFront"/>. Every call that answers returns the item, or 0, in <c>Q</c>.
/// </para>
/// <para>
/// <b>Ghost.</b> <see cref="Abstract.Cells"/> says for each cell whether an enqueue took it or a dequeue closed it,
/// whether a dequeue took it, and whether that one is still at work. The abstract queue is the cells that an enqueue has taken and no dequeue has, in order.
/// </para>
/// </remarks>
internal sealed class QueuePrograms
{
    /// <summary>The most cells: each takes four bits of <see cref="Abstract.Cells"/>.</summary>
    public const int MaxCells = 16;

    public const int Empty = 0;
    public const int Ready = 1;
    public const int Consumed = 2;
    public const int Skipped = 3;

    /// <summary>In <c>R</c>: the queue was empty at the instant the call read or took its position.</summary>
    public const int WasEmpty = 1;

    /// <summary>In <c>R</c>: the item at the position was the first in the queue at that instant.</summary>
    public const int WasFront = 2;

    internal enum Change
    {
        None,

        /// <summary>An enqueue marks its cell ready before it writes the item.</summary>
        ReadyBeforeItem,

        /// <summary>A dequeue past the tail answers "empty" without closing its position to enqueues.</summary>
        LeaveOpen,

        /// <summary>A dequeue past the tail closes its position without checking that the tail hasn't moved.</summary>
        CloseBlindly,

        /// <summary>A dequeue closes only its own position's cell, and forgets the ones before it.</summary>
        SkipOnlyOwn,

        /// <summary>A dequeue that finds its segment used up answers "empty" without looking for a next one.</summary>
        IgnoreNext,

        /// <summary>An enqueue that finds its segment full moves the tail on after linking, but forgets to add its item.</summary>
        LoseLinkRace,

        /// <summary>A peek doesn't ask dequeues to leave the items.</summary>
        PeekWithoutPreserve,

        /// <summary>A dequeue moves the head to the next segment only, not the tail. Not a bug: see the proof.</summary>
        MoveHeadOnly,

        /// <summary><c>Count</c> reads a segment's head, then its tail, as it did until 2026-12-24.</summary>
        CountHeadFirst,

        /// <summary><c>Count</c> reads a segment's tail, then its head.</summary>
        CountTailFirst,

        /// <summary>Weak memory only: "preserved" is set with no fence after it.</summary>
        PreserveWithoutFence,

        /// <summary>Weak memory only: a fence after "preserved" even if it was set already.</summary>
        PreserveAlwaysFences,

        /// <summary>Weak memory only: a cell's state is written and read by plain accesses.</summary>
        PlainStates,
    }

    private readonly Change _change;

    /// <param name="segments">How many segments there can be, linked or not.</param>
    /// <param name="size">The cells in each. (The real ones double in size, which nothing depends on.)</param>
    /// <param name="clears">Whether items hold references, so that dequeues clear them and peeks preserve them.</param>
    /// <param name="change">A change to the code.</param>
    public QueuePrograms(int segments, int size, bool clears, Change change = Change.None)
    {
        Segments = segments;
        Size = size;
        Clears = clears;
        _change = change;
        if (segments * size > MaxCells)
        {
            throw new ArgumentException("Too many cells.");
        }

        Enqueue = BuildEnqueue(0, 0);
        Dequeue = BuildDequeue(0);
        Peek = BuildPeek("TryPeek", 0);
        IsEmpty = BuildPeek("IsEmpty", 0);
        Snapshot = BuildSnapshot();
        Count = BuildCount();
    }

    public int Segments { get; }

    public int Size { get; }

    public bool Clears { get; }

    public QueueOperation Enqueue { get; }

    public QueueOperation Dequeue { get; }

    public QueueOperation Peek { get; }

    public QueueOperation IsEmpty { get; }

    /// <summary><c>ToArray</c>, <c>CopyTo</c> and enumeration.</summary>
    public QueueOperation Snapshot { get; }

    public QueueOperation Count { get; }

    // ---- Shared memory ----

    public const int HeadSegment = 0;
    public const int TailSegment = 1;

    public int PerSegment => 4 + (2 * Size);

    public int Locations => 2 + (Segments * PerSegment);

    public int Head(int segment) => 2 + ((segment - 1) * PerSegment);

    public int Tail(int segment) => Head(segment) + 1;

    public int Next(int segment) => Head(segment) + 2;

    public int Preserved(int segment) => Head(segment) + 3;

    public int StateOf(int segment, int position) => Head(segment) + 4 + (2 * position);

    public int Item(int segment, int position) => StateOf(segment, position) + 1;

    public int[] FirstMemory()
    {
        int[] memory = new int[Locations];
        memory[HeadSegment] = memory[TailSegment] = 1;
        return memory;
    }

    // ---- The abstract queue ----

    private const int Enqueued = 1;
    private const int Closed = 2;
    private const int KindMask = 3;
    private const int Claimed = 4;

    /// <summary>The dequeue that took the cell hasn't returned.</summary>
    private const int Held = 8;

    private int Cell(int segment, int position) => ((segment - 1) * Size) + position;

    public int Ghost(in Abstract a, int segment, int position) => (int)(a.Cells >> (4 * Cell(segment, position))) & 15;

    public void SetGhost(ref Abstract a, int segment, int position, int ghost)
    {
        int shift = 4 * Cell(segment, position);
        a.Cells = (a.Cells & ~(15UL << shift)) | ((ulong)ghost << shift);
    }

    /// <summary>The first item of the queue, as a cell; or -1.</summary>
    private int Front(in Abstract a)
    {
        for (int cell = 0; cell < Segments * Size; cell++)
        {
            if ((a.Cells >> (4 * cell) & 15) == Enqueued)
            {
                return cell;
            }
        }

        return -1;
    }

    /// <summary>The items of the queue as cells, one bit each.</summary>
    public int Present(in Abstract a)
    {
        int cells = 0;
        for (int cell = 0; cell < Segments * Size; cell++)
        {
            cells |= (a.Cells >> (4 * cell) & 15) == Enqueued ? 1 << cell : 0;
        }

        return cells;
    }

    private bool HasStarted(in Abstract a, int segment) => segment <= Segments && Ghost(a, segment, 0) != 0;

    /// <summary>The last segment that anybody has enqueued to, or the first.</summary>
    public int Frontier(in Abstract a)
    {
        int last = 1;
        for (int segment = 2; segment <= Segments; segment++)
        {
            last = HasStarted(a, segment) ? segment : last;
        }

        return last;
    }

    /// <summary>
    /// An enqueue took a cell. It joins the end of the queue; unless a dequeue has the cell already, which then gets the item
    /// at once.
    /// </summary>
    private string? Add(ref Abstract a, int before, int segment, int position, int began)
    {
        int ghost = Ghost(a, segment, position);
        if ((ghost & KindMask) != 0)
        {
            return "two calls took one cell";
        }

        SetGhost(ref a, segment, position, ghost | Enqueued);
        if (!a.Instants)
        {
            return null;
        }

        if (before > 0 && position == 0 && (Ghost(a, before, Size - 1) & KindMask) == 0)
        {
            // The first item in a segment, and the one before still has room. Then dequeues must have taken all of it, so that
            // whoever fills it now had an instant to do so with the queue empty.
            for (int p = 0; p < Size; p++)
            {
                if ((Ghost(a, before, p) & Claimed) == 0)
                {
                    return "an enqueue went on to the next segment while this one had room";
                }
            }
        }

        if ((ghost & Claimed) == 0)
        {
            return HasStarted(a, segment + 1) ? "an enqueue put its item before a later one" : null;
        }

        // Handed over: enqueued and dequeued at one instant when the queue was empty. That is now, unless there are items in
        // later segments. Then it is just before the first of those, and the enqueue must have begun by then.
        return Front(a) >= 0 && began > segment ? "an enqueue was handed over, but had no instant to take effect" : null;
    }

    /// <summary>A dequeue took a cell. Returns whether the queue was empty just before.</summary>
    private string? Take(ref Abstract a, int segment, int position, out bool wasEmpty)
    {
        int front = Front(a);
        int ghost = Ghost(a, segment, position);
        SetGhost(ref a, segment, position, ghost | Claimed | Held);
        wasEmpty = front < 0;
        return (ghost & Claimed) != 0 ? "two dequeues took one cell"
            : a.Instants && ghost == Enqueued && front != Cell(segment, position) ? "a dequeue took an item that isn't the first" : null;
    }

    private string? Close(ref Abstract a, int segment, int from, int to)
    {
        for (int position = from; position <= to; position++)
        {
            int ghost = Ghost(a, segment, position);
            if ((ghost & KindMask) != 0)
            {
                return "a dequeue closed a cell that an enqueue has";
            }

            SetGhost(ref a, segment, position, ghost | Closed);
        }

        return null;
    }

    // ---- The invariant ----

    /// <summary>How many segments are linked.</summary>
    public int Linked(int[] m)
    {
        int last = 1;
        while (last < Segments && m[Next(last)] != 0)
        {
            last++;
        }

        return last;
    }

    private bool IsLinked(int[] m, int segment) => segment >= 1 && segment <= Linked(m);

    private bool Full(int[] m, int segment) => m[Tail(segment)] >= Size;

    private bool UsedUp(int[] m, int segment) => m[Head(segment)] >= Size;

    /// <summary>Whether dequeues have taken every cell of the segments before one.</summary>
    private bool AllTakenBefore(int[] m, int segment)
    {
        for (int s = 1; s < segment; s++)
        {
            if (!UsedUp(m, s))
            {
                return false;
            }
        }

        return IsLinked(m, segment);
    }

    /// <summary>Whether no enqueue that begins now can get a cell of a segment, and none can join the queue there.</summary>
    private bool Over(int[] m, int segment) => Full(m, segment) || (UsedUp(m, segment) && m[TailSegment] > segment);

    /// <summary>
    /// Whether an enqueue may be at a segment: the ones before are over; and each from there on that has room had none after it
    /// in use when the enqueue began.
    /// </summary>
    private bool InTime(int[] m, int segment, int began)
    {
        for (int s = 1; s < segment; s++)
        {
            if (!Over(m, s))
            {
                return false;
            }
        }

        for (int s = segment; s <= Linked(m); s++)
        {
            if (began > s && !Full(m, s))
            {
                return false;
            }
        }

        return IsLinked(m, segment);
    }

    /// <summary>The part of the invariant about shared memory: what is wrong, or null.</summary>
    public string? CheckShared(int[] m, in Abstract a)
    {
        int last = Linked(m);
        int head = m[HeadSegment];
        int tail = m[TailSegment];
        if (head < 1 || tail > last)
        {
            return "S1: the head or tail segment isn't in the chain";
        }

        if (head > tail && _change != Change.MoveHeadOnly)
        {
            return "S1: the head segment is past the tail segment";
        }

        for (int s = 1; s <= last; s++)
        {
            if (m[Next(s)] != (s < last ? s + 1 : 0))
            {
                return "S1: the segments aren't in order";
            }

            if (s < head && !UsedUp(m, s))
            {
                return "S2: the head segment is past one that isn't used up";
            }

            if (s < tail && !UsedUp(m, s) && !Full(m, s))
            {
                return "S2: the tail segment is past one that has room and isn't used up";
            }

            if (s < last && m[Tail(s + 1)] > 0 && !Over(m, s))
            {
                return "S3: a segment is in use, but enqueues can still find room in the one before";
            }

            if (m[Head(s)] > 0 && m[Tail(s)] == 0)
            {
                return "S3: a dequeue took a cell of a segment not in use";
            }

            for (int p = 0; p < Size; p++)
            {
                int ghost = Ghost(a, s, p);
                bool claimed = p < m[Head(s)];
                int state = m[StateOf(s, p)];
                int item = m[Item(s, p)];
                bool held = (ghost & Held) != 0;
                bool right = claimed == ((ghost & Claimed) != 0) && (claimed || !held) && (ghost & KindMask) switch
                {
                    0 => p >= m[Tail(s)] && state == Empty && item == 0 && held == claimed,
                    Enqueued when claimed && held != (state != Consumed) => false,
                    Enqueued when item == 0 && !Clears && state != Empty => false,
                    Enqueued => p < m[Tail(s)] && (state == Empty || (state == Ready && (item != 0 || claimed)) || (state == Consumed && claimed)),
                    _ => p < m[Tail(s)] && claimed && state is Empty or Skipped && item == 0,
                };
                if (!right)
                {
                    return $"S4: cell {p} of segment {s} is {state} with item {item}, but {ghost}";
                }
            }
        }

        return null;
    }

    /// <summary>The part about two threads: what can't both be so, or null.</summary>
    public string? CheckPair(QueueOperation a, int stepA, Registers x, QueueOperation b, int stepB, Registers y)
    {
        if (x.P != y.P && !(a.IsEnqueue && b.IsEnqueue))
        {
            return null;
        }

        string here = a.Steps[stepA].Name;
        string there = b.Steps[stepB].Name;
        if (a.IsEnqueue && b.IsEnqueue)
        {
            return x.Q == y.Q && x.Q != 0 ? "D: two enqueues have one new segment"
                : x.P == y.P && x.N == y.N && x.P != 0 && Fills(here) && Fills(there) ? "D: two enqueues have one cell" : null;
        }

        if (a.Name == "TryDequeue" && b.Name == "TryDequeue")
        {
            return Holds(here) && Holds(there) && x.N == y.N ? "D: two dequeues have one cell"
                : here == "skip" && there == "skip" && x.X <= y.N && y.X <= x.N ? "D: two dequeues closed one cell" : null;
        }

        return Clashes(a, here, x, there, y) || Clashes(b, there, y, here, x) ? "D: a dequeue clears an item that a peek may read" : null;

        static bool Fills(string step) => step is "write item" or "mark ready";

        static bool Holds(string step) =>
            step is "read state" or "read item" or "read preserved" or "clear" or "mark taken" or "read tail again" or "close" or "skip";

        // A reader that preserves reads the head after it has set the flag. So a dequeue of any position from there on comes
        // later, sees the flag and doesn't clear.
        static bool Clashes(QueueOperation reader, string step, Registers r, string clear, Registers d) =>
            clear == "clear" && reader.Name switch
            {
                "TryPeek" => step is "read state" or "read tail" or "read item" && d.N == r.N,
                "ToArray" => step is "read state" or "read item" && d.N >= r.N && d.N < r.X,
                _ => false,
            };
    }

    // ---- The operations ----

    /// <param name="segment">The new segment to use, or 0 if the call begins with its registers set.</param>
    /// <param name="item">The item, likewise.</param>
    public QueueOperation BuildEnqueue(int segment, int item)
    {
        var b = new ProgramBuilder();
        b.Read("read tail segment", Order.Acquire, _ => TailSegment, (r, v) =>
            b.To("take position", new Registers(v, 0, r.X != 0 ? r.X : item, r.Q != 0 ? r.Q : segment, r.R)));

        b.Increase("take position", r => Tail(r.P), _ => 1, (Registers r, int v, ref Abstract a) =>
            v >= Size ? b.To("read next", r)
            : Add(ref a, r.P - 1, r.P, v, r.R) is { } wrong ? Finish(wrong)
            : b.To(_change == Change.ReadyBeforeItem ? "mark ready" : "write item", r with { N = v }));
        b.Write("write item", Order.Plain, r => Item(r.P, r.N), r => r.X, r => _change == Change.ReadyBeforeItem ? Finish(null) : b.To("mark ready", r));
        b.Write("mark ready", StateWrite, r => StateOf(r.P, r.N), _ => Ready, r =>
            _change == Change.ReadyBeforeItem ? b.To("write item", r)
            : r.N == Size >> 1 ? b.To("allocate", r with { N = 0 }) : Finish(null));

        // There may be no memory for a next segment; then a later enqueue links one.
        b.Choose("allocate", 2, (r, v) => v == 0 ? Finish(null) : b.To("link empty", r));
        b.CompareAndSwap("link empty", r => Next(r.P), _ => 0, r => r.Q, (Registers r, int v, ref Abstract a) => Finish(null));

        b.Read("read next", Order.Acquire, r => Next(r.P), (r, v) => v == 0 ? b.To("fill item", r) : b.To("move tail", r with { N = v }));
        b.Write("fill item", Order.Plain, r => Item(r.Q, 0), r => r.X, r => b.To("fill state", r));
        b.Write("fill state", Order.Plain, r => StateOf(r.Q, 0), _ => Ready, r => b.To("fill tail", r));
        b.Write("fill tail", Order.Plain, r => Tail(r.Q), _ => 1, r => b.To("link", r));
        b.CompareAndSwap("link", r => Next(r.P), _ => 0, r => r.Q, (Registers r, int v, ref Abstract a) =>
            v != 0 ? (_change == Change.LoseLinkRace ? Finish(null) : b.To("empty item", r with { N = v }))
            : Add(ref a, r.P, r.Q, 0, r.R) is { } wrong ? Finish(wrong) : b.To("move tail and return", r with { N = r.Q, Q = 0 }));
        b.CompareAndSwap("move tail and return", _ => TailSegment, r => r.P, r => r.N, (Registers r, int v, ref Abstract a) => Finish(null));

        // Lost the race. The code keeps its segment for the next attempt, and makes another if it has to link an empty one.
        // Nobody else can see it, so emptying it does as well.
        b.Write("empty item", Order.Plain, r => Item(r.Q, 0), _ => 0, r => b.To("empty state", r));
        b.Write("empty state", Order.Plain, r => StateOf(r.Q, 0), _ => Empty, r => b.To("empty tail", r));
        b.Write("empty tail", Order.Plain, r => Tail(r.Q), _ => 0, r => b.To("move tail", r));
        b.CompareAndSwap("move tail", _ => TailSegment, r => r.P, r => r.N, (Registers r, int v, ref Abstract a) =>
            b.To("take position", r with { P = r.N, N = 0 }));

        return Operation("Enqueue", b, new()
        {
            ["read tail segment"] = (int[] m, in Abstract a, Registers r) =>
                r is { P: 0, N: 0 } && r.X != 0 && r.R <= Frontier(a) && New(m, r.Q, 0, 0, 0),
            ["take position"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && InTime(m, r.P, r.R) && Mine(m, a, r, 0, 0, 0),
            ["write item"] = (int[] m, in Abstract a, Registers r) => Filling(m, a, r) && m[Item(r.P, r.N)] == 0,
            ["mark ready"] = (int[] m, in Abstract a, Registers r) => Filling(m, a, r) && m[Item(r.P, r.N)] == r.X,
            ["allocate"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && IsLinked(m, r.P) && Mine(m, a, r, 0, 0, 0),
            ["link empty"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && IsLinked(m, r.P) && Mine(m, a, r, 0, 0, 0),
            ["read next"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && Slow(m, r) && Mine(m, a, r, 0, 0, 0),
            ["fill item"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && Slow(m, r) && Mine(m, a, r, 0, 0, 0),
            ["fill state"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && Slow(m, r) && Mine(m, a, r, r.X, 0, 0),
            ["fill tail"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && Slow(m, r) && Mine(m, a, r, r.X, Ready, 0),
            ["link"] = (int[] m, in Abstract a, Registers r) => r.N == 0 && Slow(m, r) && Mine(m, a, r, r.X, Ready, 1),
            ["move tail and return"] = (int[] m, in Abstract a, Registers r) => r.Q == 0 && r.X != 0 && Slow(m, r) && Follows(m, r),
            ["empty item"] = (int[] m, in Abstract a, Registers r) => Slow(m, r) && Follows(m, r) && Mine(m, a, r, r.X, Ready, 1),
            ["empty state"] = (int[] m, in Abstract a, Registers r) => Slow(m, r) && Follows(m, r) && Mine(m, a, r, 0, Ready, 1),
            ["empty tail"] = (int[] m, in Abstract a, Registers r) => Slow(m, r) && Follows(m, r) && Mine(m, a, r, 0, 0, 1),
            ["move tail"] = (int[] m, in Abstract a, Registers r) => Slow(m, r) && Follows(m, r) && Mine(m, a, r, 0, 0, 0),
        });

        bool Slow(int[] m, Registers r) => InTime(m, r.P, r.R) && Full(m, r.P);

        bool Filling(int[] m, in Abstract a, Registers r) =>
            IsLinked(m, r.P) && r.N < Size && (Ghost(a, r.P, r.N) & KindMask) == Enqueued && m[StateOf(r.P, r.N)] == Empty && Mine(m, a, r, 0, 0, 0);

        bool Mine(int[] m, in Abstract a, Registers r, int item, int state, int tail) => r.X != 0 && r.R <= Frontier(a) && New(m, r.Q, item, state, tail);

        // The call's own segment: not linked, and as the call has left it.
        bool New(int[] m, int segment, int item, int state, int tail)
        {
            if (segment <= Linked(m) || segment > Segments || m[Item(segment, 0)] != item || m[StateOf(segment, 0)] != state || m[Tail(segment)] != tail
                || m[Head(segment)] != 0 || m[Next(segment)] != 0 || m[Preserved(segment)] != 0)
            {
                return false;
            }

            for (int p = 1; p < Size; p++)
            {
                if (m[StateOf(segment, p)] != Empty || m[Item(segment, p)] != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <param name="call">On a weak memory, which call this is, from 1; otherwise 0.</param>
    public QueueOperation BuildDequeue(int call)
    {
        var b = new ProgramBuilder();
        b.Read("read head segment", Order.Acquire, _ => HeadSegment, (r, v) => b.To("read head", new Registers(v, 0, 0)));
        b.Read("read head", Order.Acquire, r => Head(r.P), (Registers r, int v, ref Abstract a) =>
            v >= Size ? b.To("read next", new Registers(r.P, 0, 0)) : b.To("read tail", new Registers(r.P, v, 0, 0, Front(a) < 0 ? WasEmpty : 0)));
        b.Read("read tail", Order.Acquire, r => Tail(r.P), (Registers r, int v, ref Abstract a) =>
            v <= r.N ? AnswerEmpty(ref a, r.R == WasEmpty) : b.To("take position", new Registers(r.P, 0, 0)));

        b.Increase("take position", r => Head(r.P), _ => 1, (Registers r, int v, ref Abstract a) =>
            v >= Size ? b.To("read next", r)
            : Take(ref a, r.P, v, out bool wasEmpty) is { } wrong ? Finish(wrong)
            : b.To("read state", new Registers(r.P, v, 0, 0, wasEmpty && (Ghost(a, r.P, v) & KindMask) == 0 ? WasEmpty : 0)));
        b.Read("read state", StateRead, r => StateOf(r.P, r.N), (Registers r, int v, ref Abstract a) =>
            v == Ready ? b.To("read item", r with { R = 0 })
            : v == Skipped ? LeaveEmpty(ref a, r) : b.To("read tail again", r));
        b.Read("read item", Order.Plain, r => Item(r.P, r.N), (r, v) =>
            v == 0 ? Finish("a dequeue returned an item before it was written") : b.To(Clears ? "read preserved" : "mark taken", r with { Q = v }));
        if (Clears)
        {
            b.Read("read preserved", Order.Acquire, r => Preserved(r.P), (r, v) => b.To(v == 0 ? "clear" : "mark taken", r));
            b.Write("clear", Order.Plain, r => Item(r.P, r.N), _ => 0, r => b.To("mark taken", r));
        }

        b.Write("mark taken", StateWrite, r => StateOf(r.P, r.N), _ => Consumed, (Registers r, int _, ref Abstract a) =>
        {
            Release(ref a, r);
            Record(ref a, call, r.Q);
            return Finish(null, r.Q);
        });

        // Past the tail, or the cell is being filled or skipped.
        b.Read("read tail again", Order.Acquire, r => Tail(r.P), (Registers r, int v, ref Abstract a) =>
            v > r.N ? b.To("read state", r)
            : _change == Change.LeaveOpen ? LeaveEmpty(ref a, r) : b.To("close", r with { X = v }));
        string first = "skip";
        if (_change == Change.CloseBlindly)
        {
            b.Write("close", Order.Release, r => Tail(r.P), r => r.N + 1, (Registers r, int _, ref Abstract a) =>
                Close(ref a, r.P, r.X, r.N) is { } wrong ? Finish(wrong) : b.To(first, r));
        }
        else
        {
            b.CompareAndSwap("close", r => Tail(r.P), r => r.X, r => r.N + 1, (Registers r, int v, ref Abstract a) =>
                v != r.X ? b.To("read state", r with { X = 0 })
                : Close(ref a, r.P, r.X, r.N) is { } wrong ? Finish(wrong) : b.To(first, _change == Change.SkipOnlyOwn ? r with { X = r.N } : r));
        }

        b.Write("skip", Order.Release, r => StateOf(r.P, r.X), _ => Skipped, (Registers r, int _, ref Abstract a) =>
            r.X < r.N ? b.To("skip", r with { X = r.X + 1 }) : LeaveEmpty(ref a, r));

        b.Read("read next", Order.Acquire, r => Next(r.P), (Registers r, int v, ref Abstract a) =>
            v == 0 || _change == Change.IgnoreNext ? AnswerEmpty(ref a, Front(a) < 0)
            : b.To(_change == Change.MoveHeadOnly ? "move head" : "move tail", r with { N = v }));
        if (_change != Change.MoveHeadOnly)
        {
            b.CompareAndSwap("move tail", _ => TailSegment, r => r.P, r => r.N, (Registers r, int v, ref Abstract a) => b.To("move head", r));
        }

        b.CompareAndSwap("move head", _ => HeadSegment, r => r.P, r => r.N, (Registers r, int v, ref Abstract a) => b.To("read head segment", default));

        return Operation("TryDequeue", b, new()
        {
            ["read head segment"] = Nothing,
            ["read head"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AtTheHead(m, r),
            ["read tail"] = (int[] m, in Abstract a, Registers r) =>
                r is { X: 0, Q: 0 } && AtTheHead(m, r) && r.N < Size && r.N <= m[Head(r.P)] && (m[Tail(r.P)] > r.N ? r.R is 0 or WasEmpty : r.R == WasEmpty),
            ["take position"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AtTheHead(m, r) && m[Tail(r.P)] > 0,
            ["read state"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, Q: 0 } && Waiting(m, a, r),
            ["read item"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, Q: 0, R: 0 } && Holding(m, a, r) && m[Item(r.P, r.N)] != 0,
            ["read preserved"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, R: 0 } && Holding(m, a, r) && r.Q != 0 && m[Item(r.P, r.N)] == r.Q,
            ["clear"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, R: 0 } && Holding(m, a, r) && r.Q != 0 && m[Item(r.P, r.N)] == r.Q,
            ["mark taken"] = (int[] m, in Abstract a, Registers r) =>
                r is { X: 0, R: 0 } && Holding(m, a, r) && r.Q != 0 && (m[Item(r.P, r.N)] == r.Q || (Clears && m[Item(r.P, r.N)] == 0)),
            ["read tail again"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, Q: 0 } && Waiting(m, a, r),
            ["close"] = (int[] m, in Abstract a, Registers r) => r.Q == 0 && r.X <= r.N && Waiting(m, a, r),
            ["skip"] = (int[] m, in Abstract a, Registers r) => r is { Q: 0, R: WasEmpty } && Skipping(m, a, r),
            ["read next"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && Passing(m, r),
            ["move tail"] = (int[] m, in Abstract a, Registers r) => r is { X: 0, Q: 0, R: 0 } && Passing(m, r) && Follows(m, r),
            ["move head"] = (int[] m, in Abstract a, Registers r) =>
                r is { X: 0, Q: 0, R: 0 } && Passing(m, r) && Follows(m, r) && (m[TailSegment] > r.P || _change == Change.MoveHeadOnly),
        });

        void Release(ref Abstract a, Registers r) => SetGhost(ref a, r.P, r.N, Ghost(a, r.P, r.N) & ~Held);

        Outcome LeaveEmpty(ref Abstract a, Registers r)
        {
            Release(ref a, r);
            return AnswerEmpty(ref a, r.R == WasEmpty);
        }

        Outcome AnswerEmpty(ref Abstract a, bool wasEmpty)
        {
            Record(ref a, call, 0);
            return Finish(wasEmpty || !a.Instants ? null : "\"empty\", but there was no instant when it was");
        }

        // The cell is this call's, so if it is ready its item is still there. If no enqueue had it when this call took it, the
        // queue was empty then.
        bool Waiting(int[] m, in Abstract a, Registers r) =>
            AllTakenBefore(m, r.P) && (Ghost(a, r.P, r.N) & Held) != 0 && r.N < m[Head(r.P)] && r.N < Size && r.R is 0 or WasEmpty
            && m[StateOf(r.P, r.N)] != Consumed && (m[StateOf(r.P, r.N)] != Ready || m[Item(r.P, r.N)] != 0)
            && ((Ghost(a, r.P, r.N) & KindMask) == Enqueued || r.R == WasEmpty);

        bool Holding(int[] m, in Abstract a, Registers r) =>
            IsLinked(m, r.P) && (Ghost(a, r.P, r.N) & Held) != 0 && r.N < Size && r.N < m[Head(r.P)] && (Ghost(a, r.P, r.N) & KindMask) == Enqueued && m[StateOf(r.P, r.N)] == Ready;

        bool Skipping(int[] m, in Abstract a, Registers r)
        {
            bool all = IsLinked(m, r.P) && r.X <= r.N && r.N < Size && (Ghost(a, r.P, r.N) & Held) != 0;
            for (int p = r.X; all && p <= r.N; p++)
            {
                all = (Ghost(a, r.P, p) & KindMask) == Closed && m[StateOf(r.P, p)] == Empty;
            }

            return all;
        }

        bool Passing(int[] m, Registers r) => AtTheHead(m, r) && UsedUp(m, r.P);

        // Dequeues have taken all of the segments before, and the tail segment isn't one of those.
        bool AtTheHead(int[] m, Registers r) => AllTakenBefore(m, r.P) && (m[TailSegment] >= r.P || _change == Change.MoveHeadOnly);
    }

    /// <summary><c>TryPeek</c>, or <c>IsEmpty</c>: the same, but it neither preserves nor reads the item.</summary>
    public QueueOperation BuildPeek(string name, int call)
    {
        var b = new ProgramBuilder();
        bool reads = name == "TryPeek";
        bool preserves = reads && Clears && _change != Change.PeekWithoutPreserve;
        string start = preserves ? "read preserved" : "read head";
        b.Read("read head segment", Order.Acquire, _ => HeadSegment, (r, v) => b.To(start, new Registers(v, 0, 0)));
        if (preserves)
        {
            Preserve(b, "read head");
        }

        b.Read("read head", Order.Acquire, r => Head(r.P), (Registers r, int v, ref Abstract a) =>
        {
            int position = Math.Max(v, r.N);
            int front = Front(a);
            return position >= Size ? b.To("read next", new Registers(r.P, 0, 0))
                : b.To("read state", new Registers(r.P, position, 0, 0, front < 0 ? WasEmpty : front == Cell(r.P, position) ? WasFront : 0));
        });
        b.Read("read state", StateRead, r => StateOf(r.P, r.N), (Registers r, int v, ref Abstract a) =>
            v == Empty ? b.To("read tail", r)
            : v != Ready ? b.To("read head", new Registers(r.P, r.N + 1, 0))
            : a.Instants && r.R == 0 ? Finish("an item found that was never the first")
            : reads ? b.To("read item", r) : Answer(ref a, 1));
        b.Read("read tail", Order.Acquire, r => Tail(r.P), (Registers r, int v, ref Abstract a) =>
            v <= r.N ? AnswerEmpty(ref a, r.R == WasEmpty) : b.To("read head", new Registers(r.P, r.N, 0)));
        if (reads)
        {
            b.Read("read item", Order.Plain, r => Item(r.P, r.N), (Registers r, int v, ref Abstract a) =>
                v == 0 ? Finish("a peek returned an item not written yet, or cleared") : Answer(ref a, v));
        }

        b.Read("read next", Order.Acquire, r => Next(r.P), (Registers r, int v, ref Abstract a) =>
            v == 0 ? AnswerEmpty(ref a, Front(a) < 0) : b.To(start, new Registers(v, 0, 0)));

        return Operation(name, b, new()
        {
            ["read head segment"] = Nothing,
            ["read preserved"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AllTakenBefore(m, r.P),
            ["preserve"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AllTakenBefore(m, r.P),
            ["fence"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AllTakenBefore(m, r.P) && Kept(m, r),
            ["read head"] = (int[] m, in Abstract a, Registers r) =>
                r is { X: 0, Q: 0, R: 0 } && AllTakenBefore(m, r.P) && Kept(m, r) && r.N <= m[Head(r.P)] && r.N <= Size,
            ["read state"] = Looking,
            ["read tail"] = Looking,
            ["read item"] = (int[] m, in Abstract a, Registers r) => Looking(m, a, r) && m[StateOf(r.P, r.N)] is Ready or Consumed,
            ["read next"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && AllTakenBefore(m, r.P) && UsedUp(m, r.P),
        });

        Outcome Answer(ref Abstract a, int item)
        {
            Record(ref a, call, item);
            return Finish(null, item);
        }

        Outcome AnswerEmpty(ref Abstract a, bool wasEmpty)
        {
            Record(ref a, call, 0);
            return Finish(wasEmpty || !a.Instants ? null : "\"empty\", but there was no instant when it was");
        }

        bool Kept(int[] m, Registers r) => !preserves || m[Preserved(r.P)] != 0;

        // The position was the head: its item was the first, or there was none.
        bool Looking(int[] m, in Abstract a, Registers r) =>
            r is { X: 0, Q: 0 } && AllTakenBefore(m, r.P) && Kept(m, r) && r.N < Size && r.N <= m[Head(r.P)]
            && (r.R == WasFront ? (Ghost(a, r.P, r.N) & KindMask) == Enqueued : r.R == WasEmpty)
            && (!reads || m[StateOf(r.P, r.N)] is not (Ready or Consumed) || m[Item(r.P, r.N)] != 0);
    }

    /// <summary><c>X</c> is where the segment's items ended when it looked.</summary>
    private QueueOperation BuildSnapshot()
    {
        var b = new ProgramBuilder();
        string start = Clears ? "read preserved" : "read tail";
        b.Read("read head segment", Order.Acquire, _ => HeadSegment, (r, v) => b.To(start, new Registers(v, 0, 0)));
        if (Clears)
        {
            Preserve(b, "read tail");
        }

        b.Read("read tail", Order.Acquire, r => Tail(r.P), (r, v) => b.To("read head", new Registers(r.P, 0, Math.Min(v, Size))));
        b.Read("read head", Order.Acquire, r => Head(r.P), (r, v) => On(r with { N = v }));
        b.Read("read state", StateRead, r => StateOf(r.P, r.N), (r, v) => v == Ready ? b.To("read item", r) : On(r with { N = r.N + 1 }));
        b.Read("read item", Order.Plain, r => Item(r.P, r.N), (r, v) =>
            v == 0 ? Finish("a snapshot has an item not written yet, or cleared") : On(r with { N = r.N + 1 }));
        b.Read("read next", Order.Acquire, r => Next(r.P), (r, v) => v == 0 ? Finish(null) : b.To(start, new Registers(v, 0, 0)));

        return Operation("ToArray", b, new()
        {
            ["read head segment"] = Nothing,
            ["read preserved"] = AtASegment,
            ["preserve"] = AtASegment,
            ["fence"] = (int[] m, in Abstract a, Registers r) => AtASegment(m, a, r) && Kept(m, r),
            ["read tail"] = (int[] m, in Abstract a, Registers r) => AtASegment(m, a, r) && Kept(m, r),
            ["read head"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, Q: 0, R: 0 } && IsLinked(m, r.P) && Kept(m, r) && r.X <= Math.Min(Size, m[Tail(r.P)]),
            ["read state"] = Walking,
            ["read item"] = (int[] m, in Abstract a, Registers r) => Walking(m, a, r) && m[StateOf(r.P, r.N)] is Ready or Consumed,
            ["read next"] = AtASegment,
        });

        Outcome On(Registers r) => r.N < r.X ? b.To("read state", r) : b.To("read next", new Registers(r.P, 0, 0));

        bool Kept(int[] m, Registers r) => !Clears || m[Preserved(r.P)] != 0;

        bool AtASegment(int[] m, in Abstract a, Registers r) => r is { N: 0, X: 0, Q: 0, R: 0 } && IsLinked(m, r.P);

        bool Walking(int[] m, in Abstract a, Registers r)
        {
            bool all = r is { Q: 0, R: 0 } && IsLinked(m, r.P) && Kept(m, r) && r.N < r.X && r.X <= Math.Min(Size, m[Tail(r.P)]);
            for (int p = r.N; all && p < r.X; p++)
            {
                all = m[StateOf(r.P, p)] is not (Ready or Consumed) || m[Item(r.P, p)] != 0;
            }

            return all;
        }
    }

    /// <summary>
    /// <c>N</c> is a segment's head (or tail, if that comes first), <c>R</c> its tail, <c>X</c> the count so far. Returns it in
    /// <c>X</c>.
    /// </summary>
    private QueueOperation BuildCount()
    {
        var b = new ProgramBuilder();
        if (_change is Change.CountHeadFirst or Change.CountTailFirst)
        {
            return BuildSimpleCount(b, _change == Change.CountTailFirst);
        }

        b.Read("read head segment", Order.Acquire, _ => HeadSegment, (r, v) => b.To("read head", new Registers(v, 0, 0)));
        b.Read("read head", Order.Acquire, r => Head(r.P), (r, v) =>
            v >= Size ? b.To("read next", r) : b.To("read tail", r with { N = v }));
        b.Read("read tail", Order.Acquire, r => Tail(r.P), (r, v) => b.To("read head again", r with { R = Math.Min(v, Size) }));
        b.Read("read head again", Order.Acquire, r => Head(r.P), (r, v) =>
            v < r.R ? b.To("read next", new Registers(r.P, 0, r.X + r.R - v))
            : v == r.N || v >= Size ? b.To("read next", new Registers(r.P, 0, r.X))
            : b.To("read tail", new Registers(r.P, v, r.X)));
        b.Read("read next", Order.Acquire, r => Next(r.P), (r, v) =>
            v == 0 ? new Outcome(Outcome.Done, r) : b.To("read head", new Registers(v, 0, r.X)));
        return Operation("Count", b, new()
        {
            ["read head segment"] = Nothing,
            ["read head"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, Q: 0, R: 0 } && IsLinked(m, r.P),
            ["read tail"] = (int[] m, in Abstract a, Registers r) => r is { Q: 0, R: 0 } && IsLinked(m, r.P) && r.N < Size && r.N <= m[Head(r.P)],
            ["read head again"] = (int[] m, in Abstract a, Registers r) =>
                r.Q == 0 && IsLinked(m, r.P) && r.N < Size && r.N <= m[Head(r.P)] && r.R <= Math.Min(Size, m[Tail(r.P)]),
            ["read next"] = (int[] m, in Abstract a, Registers r) => r is { N: 0, Q: 0, R: 0 } && IsLinked(m, r.P),
        });
    }

    /// <summary>Two ways to count that are wrong: each reads the head and the tail once.</summary>
    private QueueOperation BuildSimpleCount(ProgramBuilder b, bool tailFirst)
    {
        string first = tailFirst ? "read tail" : "read head";
        string second = tailFirst ? "read head" : "read tail";
        b.Read("read head segment", Order.Acquire, _ => HeadSegment, (r, v) => b.To(first, new Registers(v, 0, 0)));
        b.Read(first, Order.Acquire, r => tailFirst ? Tail(r.P) : Head(r.P), (r, v) => b.To(second, r with { N = Math.Min(v, Size) }));
        b.Read(second, Order.Acquire, r => tailFirst ? Head(r.P) : Tail(r.P), (r, v) =>
            b.To("read next", new Registers(r.P, 0, r.X + Math.Max(0, tailFirst ? r.N - Math.Min(v, Size) : Math.Min(v, Size) - r.N))));
        b.Read("read next", Order.Acquire, r => Next(r.P), (r, v) =>
            v == 0 ? new Outcome(Outcome.Done, r) : b.To(first, new Registers(v, 0, r.X)));
        return Operation("Count", b, new()
        {
            ["read head segment"] = Nothing,
            [first] = (int[] m, in Abstract a, Registers r) => IsLinked(m, r.P),
            [second] = (int[] m, in Abstract a, Registers r) => IsLinked(m, r.P),
            ["read next"] = (int[] m, in Abstract a, Registers r) => IsLinked(m, r.P),
        });
    }

    // ---- Helpers ----

    private void Preserve(ProgramBuilder b, string then)
    {
        bool always = _change == Change.PreserveAlwaysFences;
        b.Read("read preserved", Order.Acquire, r => Preserved(r.P), (r, v) => b.To(v == 0 ? "preserve" : always ? "fence" : then, r));
        b.Mark("preserve", r => Preserved(r.P), r => b.To(_change == Change.PreserveWithoutFence ? then : "fence", r));
        b.Fence("fence", Order.Full, r => b.To(then, r));
    }

    private Order StateRead => _change == Change.PlainStates ? Order.Plain : Order.Acquire;

    private Order StateWrite => _change == Change.PlainStates ? Order.Plain : Order.Release;

    private bool Follows(int[] m, Registers r) => IsLinked(m, r.N) && r.N == r.P + 1;

    private static bool Nothing(int[] m, in Abstract a, Registers r) => r == default;

    private static Outcome Finish(string? wrong, int item = 0) => new(Outcome.Done, new Registers(0, 0, 0, item), wrong);

    private static void Record(ref Abstract a, int call, int item)
    {
        if (call > 0)
        {
            a.Answers |= (ulong)(item + 1) << (4 * (call - 1));
        }
    }

    private static QueueOperation Operation(string name, ProgramBuilder b, Dictionary<string, Reliance> relies)
    {
        Instruction[] steps = b.Build();
        return new(name, steps, [.. steps.Select(step => relies[step.Name])]);
    }
}
