namespace Lacuna.Collections.Tests.Models;

/// <summary>What a thread may rely on just before a step, whatever other threads have done.</summary>
internal delegate bool Reliance(int[] memory, in Abstract stack, Registers r);

/// <summary>One operation of the stack: its steps, and for each step what the thread relies on there.</summary>
/// <param name="Name">The method.</param>
/// <param name="NewNodes">How many nodes it allocates: a call begins with them in <c>P</c> and <c>Q</c>.</param>
/// <param name="OnlyReads">Whether it writes nothing shared.</param>
/// <param name="Steps">The steps.</param>
/// <param name="Relies">The reliance of each step.</param>
internal sealed record StackOperation(string Name, int NewNodes, bool OnlyReads, Instruction[] Steps, Reliance[] Relies);

/// <summary>
/// The operations of <see cref="LockFreeStack{T}"/> as lists of steps, one for each access to shared memory, with the
/// invariant. <see cref="StackReachabilityTests"/>, <see cref="StackInductionTests"/> and
/// <see cref="StackWeakMemoryTests"/> run them. docs/design/proofs/stack.md gives the argument.
/// </summary>
/// <remarks>
/// <para>
/// A node is a number from 1, and 0 is null. The item in a node is the node's own number, so that an item read before it
/// was written shows. Memory is the top, the slots of the elimination array, then each node's item and next node.
/// </para>
/// <para>
/// The width of the elimination array, how long an offer waits, and whether a call goes to the array first are only hints:
/// they decide where a call looks and when. The programs try every choice instead.
/// </para>
/// </remarks>
internal sealed class StackPrograms
{
    /// <summary>The most nodes there can be at once: a node takes four bits of <see cref="Abstract.Below"/>.</summary>
    public const int MaxNodes = 15;

    internal enum Change
    {
        None,

        /// <summary>A push publishes its node before it links it to the one below.</summary>
        PublishBeforeLink,

        /// <summary>A push of a range that lost a race tries again with its old link.</summary>
        RangeKeepsOldLink,

        /// <summary>A push withdraws its offer without looking whether a pop has taken it.</summary>
        WithdrawBlindly,

        /// <summary>A pop takes an offer without checking that it is still there.</summary>
        TakeBlindly,

        /// <summary>A push that has offered its node returns at once.</summary>
        OfferAndLeave,

        /// <summary>A push waits for a pop for as long as it takes. Every answer is right, but the push isn't lock-free.</summary>
        WaitForEver,

        /// <summary>A popped node is used again while other threads may still hold it, as without a garbage collector.</summary>
        ReuseNodes,

        /// <summary>Weak memory only: the top and the slots are read by plain reads.</summary>
        PlainReads,
    }

    private readonly int _slots;
    private readonly int _rangeLength;
    private readonly Change _change;

    public StackPrograms(int nodes, int slots, int rangeLength = 2, Change change = Change.None)
    {
        Nodes = nodes;
        _slots = slots;
        _rangeLength = rangeLength;
        _change = change;
        Push = BuildPush(0);
        PushRange = BuildPushRange(0);
        Pop = BuildPop();
        PopRange = BuildPopRange();
        Clear = BuildClear();
        Peek = BuildPeek();
        Snapshot = BuildSnapshot();
    }

    public int Nodes { get; }

    public int Slots => _slots;

    public int RangeLength => _rangeLength;

    public Change Planted => _change;

    public bool ReusesNodes => _change == Change.ReuseNodes;

    public StackOperation Push { get; }

    /// <summary><c>PushRange</c> of two items.</summary>
    public StackOperation PushRange { get; }

    public StackOperation Pop { get; }

    public StackOperation PopRange { get; }

    public StackOperation Clear { get; }

    /// <summary><c>TryPeek</c>; <c>IsEmpty</c> is its first step.</summary>
    public StackOperation Peek { get; }

    /// <summary><c>ToArray</c>, <c>CopyTo</c>, <c>Count</c> and enumeration: the top, then every node below it.</summary>
    public StackOperation Snapshot { get; }

    public StackOperation[] All => [Push, PushRange, Pop, PopRange, Clear, Peek, Snapshot];

    // ---- Shared memory ----

    public const int Head = 0;

    public int Locations => 1 + _slots + (2 * Nodes);

    public static int Slot(int i) => 1 + i;

    public int Item(int node) => 1 + _slots + (2 * (node - 1));

    public int NextOf(int node) => Item(node) + 1;

    // ---- The abstract stack ----

    public static int Below(in Abstract stack, int node) => (int)(stack.Below >> (4 * node)) & 15;

    public static void SetBelow(ref Abstract stack, int node, int below) =>
        stack.Below = (stack.Below & ~(15UL << (4 * node))) | ((ulong)below << (4 * node));

    public static bool IsPushed(in Abstract stack, int node) => (stack.Pushed >> node & 1) != 0;

    public static int Depth(in Abstract stack)
    {
        int depth = 0;
        for (int node = stack.Top; node != 0 && depth <= MaxNodes; node = Below(stack, node))
        {
            depth++;
        }

        return depth;
    }

    /// <summary>A push takes effect: the node goes on top of what it is linked to, which must be the whole stack.</summary>
    private static string? Add(ref Abstract stack, int node, int below)
    {
        if (IsPushed(stack, node))
        {
            return "an item pushed twice";
        }

        if (stack.Top != below)
        {
            return "a push put its node on something that isn't the stack";
        }

        stack.Top = node;
        stack.Pushed |= 1 << node;
        SetBelow(ref stack, node, below);
        return null;
    }

    /// <summary>A pop of the first <paramref name="count"/> nodes takes effect, leaving <paramref name="rest"/> as the top.</summary>
    private static string? Remove(ref Abstract stack, int first, int count, int rest)
    {
        if (stack.Top != first)
        {
            return "a pop took a node that isn't on top";
        }

        int node = first;
        for (int i = 0; i < count; i++)
        {
            if (node == 0)
            {
                return "a pop took more than there was";
            }

            node = Below(stack, node);
        }

        stack.Top = node;
        return node == rest ? null : "a pop left something that isn't the rest of the stack";
    }

    // ---- The invariant ----

    /// <summary>
    /// Whether a node stands for a list for good: it has been pushed, holds its item, is linked to what was below it, and
    /// so is every node below.
    /// </summary>
    private bool Listed(int[] m, in Abstract s, int node)
    {
        for (int i = 0; node != 0; i++, node = Below(s, node))
        {
            if (i > MaxNodes || !IsPushed(s, node) || m[Item(node)] != node || m[NextOf(node)] != Below(s, node))
            {
                return false;
            }
        }

        return true;
    }

    private bool InASlot(int[] m, int node)
    {
        for (int i = 0; i < _slots; i++)
        {
            if (m[Slot(i)] == node)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a node is its push's alone: neither pushed nor offered.</summary>
    private bool Private(int[] m, in Abstract s, int node) => node != 0 && !IsPushed(s, node) && !InASlot(m, node);

    /// <summary>Whether the node was read from the top, so that it stands for a list.</summary>
    private bool Published(int[] m, in Abstract s, int node) => node != 0 && Listed(m, s, node);

    private bool Whole(int[] m, int node) => node != 0 && m[Item(node)] == node;

    /// <summary>The part of the invariant about shared memory: what is wrong, or null.</summary>
    public string? CheckShared(int[] m, in Abstract s)
    {
        if (m[Head] != s.Top || !Listed(m, s, s.Top))
        {
            return "S1: the nodes from the top aren't the stack";
        }

        for (int i = 0; i < _slots; i++)
        {
            int offered = m[Slot(i)];
            if (offered == 0)
            {
                continue;
            }

            if (IsPushed(s, offered) || m[Item(offered)] != offered)
            {
                return "S2: a slot holds a node that is pushed already, or has no item";
            }

            for (int j = 0; j < i; j++)
            {
                if (m[Slot(j)] == offered)
                {
                    return "S2: two slots hold one node";
                }
            }
        }

        return null;
    }

    /// <summary>The part about two threads: a node belongs to one push.</summary>
    public static bool CheckPair(StackOperation a, Registers x, StackOperation b, Registers y)
    {
        int other0 = b.NewNodes > 0 ? y.P : -1;
        int other1 = b.NewNodes > 1 ? y.Q : -1;
        return !(a.NewNodes > 0 && (x.P == other0 || x.P == other1))
            && !(a.NewNodes > 1 && (x.Q == other0 || x.Q == other1 || x.P == x.Q));
    }

    // ---- The operations ----

    /// <summary><c>P</c> is the node, <c>N</c> the top it read, <c>X</c> the slot.</summary>
    /// <param name="node">The node to use, or 0 if the call begins with it in <c>P</c>.</param>
    public StackOperation BuildPush(int node)
    {
        var b = new ProgramBuilder();
        bool linksLate = _change == Change.PublishBeforeLink;
        b.Write("write item", Order.Plain, r => Item(Own(r)), Own, r => b.To("choose path", new Registers(Own(r), 0, 0)));
        b.Choose("choose path", 2, (r, v) => b.To(v == 0 ? "read top" : "choose slot", r));

        b.Read("read top", ReadOrder, _ => Head, (r, v) => b.To(linksLate ? "claim" : "link", r with { N = v }));
        b.Write("link", Order.Plain, r => NextOf(r.P), r => r.N, r => linksLate ? Finish(null) : b.To("claim", r));
        b.CompareAndSwap("claim", _ => Head, r => r.N, r => r.P, (Registers r, int v, ref Abstract s) =>
            v != r.N ? b.To("choose slot", new Registers(r.P, 0, 0))
            : Add(ref s, r.P, r.N) is { } wrong ? Finish(wrong)
            : linksLate ? b.To("link", r) : Finish(null));

        b.Choose("choose slot", _slots, (r, v) => b.To("look in slot", r with { X = v }));
        b.Read("look in slot", ReadOrder, r => Slot(r.X), (r, v) => v != 0 ? Top(r) : b.To("offer", r));
        b.CompareAndSwap("offer", r => Slot(r.X), _ => 0, r => r.P, (Registers r, int v, ref Abstract s) =>
            v != 0 ? Top(r) : _change == Change.OfferAndLeave ? Returns(r, s) : b.To("wait", r));
        b.Read("wait", ReadOrder, r => Slot(r.X), (Registers r, int v, ref Abstract s) =>
            v != r.P ? Returns(r, s) : b.To(_change == Change.WaitForEver ? "wait" : "withdraw", r));
        if (_change == Change.WithdrawBlindly)
        {
            b.Write("withdraw", Order.Release, r => Slot(r.X), _ => 0, Top);
        }
        else
        {
            b.CompareAndSwap("withdraw", r => Slot(r.X), r => r.P, _ => 0, (Registers r, int v, ref Abstract s) =>
                v == r.P ? Top(r) : Returns(r, s));
        }

        return Operation("Push", newNodes: 1, onlyReads: false, b, new()
        {
            ["write item"] = (int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Private(m, s, r.P),
            ["choose path"] = Ready,
            ["read top"] = Ready,
            ["link"] = (int[] m, in Abstract s, Registers r) => r is { X: 0, Q: 0 } && Private(m, s, r.P) && Whole(m, r.P) && Listed(m, s, r.N),
            ["claim"] = (int[] m, in Abstract s, Registers r) =>
                r is { X: 0, Q: 0 } && Private(m, s, r.P) && Whole(m, r.P) && Listed(m, s, r.N) && m[NextOf(r.P)] == r.N,
            ["choose slot"] = Ready,
            ["look in slot"] = AtASlot,
            ["offer"] = AtASlot,
            ["wait"] = Offered,
            ["withdraw"] = Offered,
        });

        int Own(Registers r) => r.P != 0 ? r.P : node;

        Outcome Top(Registers r) => b.To("read top", new Registers(r.P, 0, 0));

        // A pop took the node, or so the push believes. Then its push must have taken effect.
        static Outcome Returns(Registers r, in Abstract s) => Finish(IsPushed(s, r.P) ? null : "a push returned, but its item was never pushed");

        bool Ready(int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Private(m, s, r.P) && Whole(m, r.P);

        bool AtASlot(int[] m, in Abstract s, Registers r) => r is { N: 0, Q: 0 } && Private(m, s, r.P) && Whole(m, r.P);

        // Still on offer, or taken for good.
        bool Offered(int[] m, in Abstract s, Registers r) =>
            r is { N: 0, Q: 0 } && Whole(m, r.P) && (IsPushed(s, r.P) ? !InASlot(m, r.P) : m[Slot(r.X)] == r.P);
    }

    /// <summary><c>P</c> is the bottom node, <c>Q</c> the top one, <c>N</c> the top it read.</summary>
    /// <param name="node">The bottom node, with the next number on top of it; or 0 if the call begins with both.</param>
    public StackOperation BuildPushRange(int node)
    {
        var b = new ProgramBuilder();
        b.Write("write item", Order.Plain, r => Item(Bottom(r)), Bottom, r => b.To("write top item", new Registers(Bottom(r), 0, 0, Upper(r))));
        b.Write("write top item", Order.Plain, r => Item(r.Q), r => r.Q, r => b.To("link top", r));
        b.Write("link top", Order.Plain, r => NextOf(r.Q), r => r.P, r => b.To("read top", r));
        b.Read("read top", ReadOrder, _ => Head, (r, v) => b.To(r.X == 0 ? "link" : "claim", r with { N = v }));
        b.Write("link", Order.Plain, r => NextOf(r.P), r => r.N, r => b.To("claim", r));
        b.CompareAndSwap("claim", _ => Head, r => r.N, r => r.Q, (Registers r, int v, ref Abstract s) =>
            v != r.N ? b.To("read top", r with { N = 0, X = _change == Change.RangeKeepsOldLink ? 1 : 0 })
            : Finish(Add(ref s, r.P, r.N) ?? Add(ref s, r.Q, r.P)));

        return Operation("PushRange", newNodes: 2, onlyReads: false, b, new()
        {
            ["write item"] = (int[] m, in Abstract s, Registers r) => r.N == 0 && Mine(m, s, r),
            ["write top item"] = (int[] m, in Abstract s, Registers r) => r.N == 0 && Mine(m, s, r) && Whole(m, r.P),
            ["link top"] = (int[] m, in Abstract s, Registers r) => r.N == 0 && Mine(m, s, r) && Whole(m, r.P) && Whole(m, r.Q),
            ["read top"] = (int[] m, in Abstract s, Registers r) => r.N == 0 && Linked(m, s, r),
            ["link"] = (int[] m, in Abstract s, Registers r) => Linked(m, s, r) && Listed(m, s, r.N),
            ["claim"] = (int[] m, in Abstract s, Registers r) => Linked(m, s, r) && Listed(m, s, r.N) && m[NextOf(r.P)] == r.N,
        });

        int Bottom(Registers r) => r.P != 0 ? r.P : node;

        int Upper(Registers r) => r.P != 0 ? r.Q : node + 1;

        bool Mine(int[] m, in Abstract s, Registers r) => r.X == 0 && r.P != r.Q && Private(m, s, r.P) && Private(m, s, r.Q);

        bool Linked(int[] m, in Abstract s, Registers r) => Mine(m, s, r) && Whole(m, r.P) && Whole(m, r.Q) && m[NextOf(r.Q)] == r.P;
    }

    /// <summary><c>P</c> is the node it is popping, <c>N</c> the one below, <c>X</c> the slot.</summary>
    /// <remarks>
    /// A pop looks in up to four slots. One that finds nothing, or loses the race for what it finds, learns nothing and
    /// changes nothing, so one look at any slot covers them all.
    /// </remarks>
    private StackOperation BuildPop()
    {
        var b = new ProgramBuilder();
        b.Choose("choose path", 2, (r, v) => b.To(v == 0 ? "read top" : "choose slot", r));
        b.Read("read top", ReadOrder, _ => Head, (Registers r, int v, ref Abstract s) =>
            v == 0 ? Answer(s, s.Top == 0, "\"empty\" when it wasn't") : b.To("read next", new Registers(v, 0, 0)));
        b.Read("read next", Order.Plain, r => NextOf(r.P), (r, v) => b.To("claim", r with { N = v }));
        b.CompareAndSwap("claim", _ => Head, r => r.P, r => r.N, (Registers r, int v, ref Abstract s) =>
            v != r.P ? b.To("choose slot", default)
            : Remove(ref s, r.P, 1, r.N) is { } wrong ? Finish(wrong) : b.To("read item", new Registers(r.P, 0, 0)));
        b.Read("read item", Order.Plain, r => Item(r.P), (r, v) => Finish(v == r.P ? null : "a pop returned an item before it was written"));

        b.Choose("choose slot", _slots, (r, v) => b.To("look in slot", r with { X = v }));
        b.Read("look in slot", ReadOrder, r => Slot(r.X), (r, v) => v == 0 ? b.To("read top", default) : b.To("take", r with { P = v }));
        if (_change == Change.TakeBlindly)
        {
            b.Write("take", Order.Release, r => Slot(r.X), _ => 0, (Registers r, int _, ref Abstract s) => Took(r, ref s));
        }
        else
        {
            b.CompareAndSwap("take", r => Slot(r.X), r => r.P, _ => 0, (Registers r, int v, ref Abstract s) =>
                v == r.P ? Took(r, ref s) : b.To("read top", default));
        }

        return Operation("TryPop", newNodes: 0, onlyReads: false, b, new()
        {
            ["choose path"] = Nothing,
            ["read top"] = Nothing,
            ["read next"] = (int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Published(m, s, r.P),
            ["claim"] = (int[] m, in Abstract s, Registers r) => r is { X: 0, Q: 0 } && Published(m, s, r.P) && r.N == Below(s, r.P),
            ["read item"] = (int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Whole(m, r.P),
            ["choose slot"] = Nothing,
            ["look in slot"] = (int[] m, in Abstract s, Registers r) => r is { P: 0, N: 0, Q: 0 },
            ["take"] = (int[] m, in Abstract s, Registers r) => r is { N: 0, Q: 0 } && Whole(m, r.P),
        });

        // The push takes effect and then the pop does, so the stack is as it was.
        Outcome Took(Registers r, ref Abstract s)
        {
            string? wrong = IsPushed(s, r.P) ? "an item popped twice, or popped and pushed" : null;
            s.Pushed |= 1 << r.P;
            return wrong is not null ? Finish(wrong) : b.To("read item", new Registers(r.P, 0, 0));
        }
    }

    /// <summary>
    /// <c>P</c> is the first node, <c>N</c> the last one counted, <c>X</c> how many, <c>Q</c> the node after them. Once
    /// they are popped, <c>P</c> is the one it is copying and <c>X</c> how many are left.
    /// </summary>
    private StackOperation BuildPopRange()
    {
        var b = new ProgramBuilder();
        string counted = _rangeLength > 1 ? "count" : "read next";
        b.Read("read top", ReadOrder, _ => Head, (Registers r, int v, ref Abstract s) =>
            v == 0 ? Answer(s, s.Top == 0, "\"empty\" when it wasn't") : b.To(counted, new Registers(v, v, 1)));
        if (_rangeLength > 1)
        {
            b.Read("count", Order.Plain, r => NextOf(r.N), (r, v) =>
                v == 0 ? b.To("read next", r) : b.To(r.X + 1 < _rangeLength ? "count" : "read next", r with { N = v, X = r.X + 1 }));
        }

        b.Read("read next", Order.Plain, r => NextOf(r.N), (r, v) => b.To("claim", r with { Q = v }));
        b.CompareAndSwap("claim", _ => Head, r => r.P, r => r.Q, (Registers r, int v, ref Abstract s) =>
            v != r.P ? b.To("read top", default)
            : Remove(ref s, r.P, r.X, r.Q) is { } wrong ? Finish(wrong) : b.To("copy item", new Registers(r.P, 0, r.X)));
        b.Read("copy item", Order.Plain, r => Item(r.P), (r, v) => v == r.P ? b.To("copy next", r) : Finish("a pop returned an item before it was written"));
        b.Read("copy next", Order.Plain, r => NextOf(r.P), (Registers r, int v, ref Abstract s) =>
            v != Below(s, r.P) ? Finish("a pop returned items that weren't next to each other")
            : r.X > 1 ? b.To("copy item", new Registers(v, 0, r.X - 1)) : Finish(null));

        var relies = new Dictionary<string, Reliance>
        {
            ["read top"] = Nothing,
            ["read next"] = (int[] m, in Abstract s, Registers r) => r.Q == 0 && Counted(m, s, r),
            ["claim"] = (int[] m, in Abstract s, Registers r) => Counted(m, s, r) && r.Q == Below(s, r.N),
            ["copy item"] = Copying,
            ["copy next"] = Copying,
        };
        if (_rangeLength > 1)
        {
            relies["count"] = (int[] m, in Abstract s, Registers r) => r.Q == 0 && r.X < _rangeLength && Counted(m, s, r);
        }

        return Operation("TryPopRange", newNodes: 0, onlyReads: false, b, relies);

        bool Counted(int[] m, in Abstract s, Registers r) =>
            r.X >= 1 && r.X <= _rangeLength && r.N != 0 && Published(m, s, r.P) && Down(s, r.P, r.X - 1) == r.N;

        bool Copying(int[] m, in Abstract s, Registers r) =>
            r is { N: 0, Q: 0, X: >= 1 } && r.X <= _rangeLength && Published(m, s, r.P) && Down(s, r.P, r.X - 1) != 0;

        static int Down(in Abstract s, int node, int by)
        {
            for (int i = 0; i < by && node != 0; i++)
            {
                node = Below(s, node);
            }

            return node;
        }
    }

    private StackOperation BuildClear()
    {
        var b = new ProgramBuilder();
        b.Exchange("clear", _ => Head, _ => 0, (Registers r, int v, ref Abstract s) =>
        {
            s.Top = 0;
            return Finish(null);
        });
        return Operation("Clear", newNodes: 0, onlyReads: false, b, new() { ["clear"] = Nothing });
    }

    private StackOperation BuildPeek()
    {
        var b = new ProgramBuilder();
        b.Read("read top", ReadOrder, _ => Head, (Registers r, int v, ref Abstract s) =>
            v == 0 || (s.Instants && v != s.Top) ? Answer(s, v == s.Top, "a peek saw something that isn't the top") : b.To("read item", new Registers(v, 0, 0)));
        b.Read("read item", Order.Plain, r => Item(r.P), (r, v) => Finish(v == r.P ? null : "a peek returned an item before it was written"));
        return Operation("TryPeek", newNodes: 0, onlyReads: true, b, new()
        {
            ["read top"] = Nothing,
            ["read item"] = (int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Whole(m, r.P),
        });
    }

    private StackOperation BuildSnapshot()
    {
        var b = new ProgramBuilder();
        b.Read("read top", ReadOrder, _ => Head, (Registers r, int v, ref Abstract s) =>
            v == 0 || (s.Instants && v != s.Top) ? Answer(s, v == s.Top, "a snapshot started from something that isn't the top") : b.To("read item", new Registers(v, 0, 0)));
        b.Read("read item", Order.Plain, r => Item(r.P), (r, v) =>
            v == r.P ? b.To("read next", r) : Finish("a snapshot has an item before it was written"));
        b.Read("read next", Order.Plain, r => NextOf(r.P), (Registers r, int v, ref Abstract s) =>
            v != Below(s, r.P) ? Finish("a snapshot isn't the stack as it was at one instant")
            : v == 0 ? Finish(null) : b.To("read item", new Registers(v, 0, 0)));
        return Operation("ToArray", newNodes: 0, onlyReads: true, b, new()
        {
            ["read top"] = Nothing,
            ["read item"] = AtANode,
            ["read next"] = AtANode,
        });

        bool AtANode(int[] m, in Abstract s, Registers r) => r is { N: 0, X: 0, Q: 0 } && Published(m, s, r.P);
    }

    // ---- Helpers ----

    private Order ReadOrder => _change == Change.PlainReads ? Order.Plain : Order.Acquire;

    private static bool Nothing(int[] m, in Abstract s, Registers r) => r == default;

    private static Outcome Finish(string? wrong) => new(Outcome.Done, default, wrong);

    private static Outcome Answer(in Abstract stack, bool right, string wrong) => Finish(right || !stack.Instants ? null : wrong);

    private static StackOperation Operation(string name, int newNodes, bool onlyReads, ProgramBuilder b, Dictionary<string, Reliance> relies)
    {
        Instruction[] steps = b.Build();
        return new(name, newNodes, onlyReads, steps, [.. steps.Select(step => relies[step.Name])]);
    }
}
