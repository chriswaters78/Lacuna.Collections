using System.Buffers.Binary;
using System.Security.Cryptography;
using Change = Lacuna.Collections.Tests.Models.HashPrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that the lock-free hash table can reach with a few threads, each starting any operation whenever it is idle,
/// without end, until a given number of tables have been used. Checks every answer and the invariant.
/// </summary>
/// <remarks>
/// <para>
/// With one modelled key, other keys are always at work too: in any state, one may take a free slot of any table, seal
/// one in a table that has a next one, or install a next table.
/// </para>
/// <para>
/// At most one thread only reads: such a thread can't affect the others, so a second one would show nothing new.
/// </para>
/// </remarks>
internal sealed class HashExplorer
{
    /// <summary>What to check besides the answers.</summary>
    [Flags]
    internal enum Checks
    {
        None,

        /// <summary>The invariant, for shared memory and each thread and pair.</summary>
        Invariant = 1,

        /// <summary>That no operation can be kept from finishing for ever while none finishes or takes effect.</summary>
        LockFree = 2,

        /// <summary>That in every state, with every other thread stopped, one thread's writes finish every copy that can be.</summary>
        OneThreadFinishesCopies = 4,

        /// <summary>That in every state, each call finishes if every other thread stops.</summary>
        EachCallFinishesAlone = 8,

        /// <summary>That in every state, with every other thread stopped, a <c>Clear</c> leaves only its own table in use.</summary>
        ClearLeavesOneTable = 16,
    }

    /// <summary>What a thread is doing: which operation (or -1), its next step, and what it remembers.</summary>
    private readonly record struct Call(int Operation, int Step, Registers R) : IComparable<Call>
    {
        public static readonly Call Idle = new(-1, 0, default);

        public int CompareTo(Call other)
        {
            int order = Operation.CompareTo(other.Operation);
            order = order != 0 ? order : Step.CompareTo(other.Step);
            order = order != 0 ? order : R.P.CompareTo(other.R.P);
            order = order != 0 ? order : R.N.CompareTo(other.R.N);
            order = order != 0 ? order : R.X.CompareTo(other.R.X);
            return order != 0 ? order : R.Q.CompareTo(other.R.Q);
        }
    }

    private const int CallSize = 9;

    private readonly HashPrograms _programs;
    private readonly HashOperation[] _operations;
    private readonly int _writers;
    private readonly int _threads;
    private readonly bool _others;
    private readonly bool _counts;
    private readonly Checks _checks;
    private readonly int _size;
    private readonly int _locations;

    private readonly Dictionary<UInt128, int> _numbers = [];
    private readonly List<byte[]> _pages = [];
    private readonly List<(int From, short Thread, short Operation, short Step)> _from = [];
    private readonly List<(int From, int To)> _quiet = [];
    private readonly HashSet<(int, int)> _stepped = [];
    private readonly Func<int[], Abstract, IEnumerable<(HashOperation, int, Registers)>, string?>? _also;
    private int _states;

    private HashExplorer(HashPrograms programs, HashOperation[] operations, int writers, bool reader, bool others, bool counts, Checks checks,
        Func<int[], Abstract, IEnumerable<(HashOperation, int, Registers)>, string?>? also)
    {
        _programs = programs;
        _operations = operations;
        _writers = writers;
        _threads = writers + (reader ? 1 : 0);
        _others = others;
        _counts = counts;
        _checks = checks;
        _also = also;
        _locations = programs.Locations;
        _size = _locations + 1 + (_threads * CallSize);
    }

    /// <summary>Explores. Returns what went wrong and how, or null.</summary>
    /// <param name="programs">The model.</param>
    /// <param name="writers">How many threads may do anything.</param>
    /// <param name="summary">What was covered.</param>
    /// <param name="checks">What to check besides the answers.</param>
    /// <param name="counts">Whether to check the counter too.</param>
    /// <param name="reader">Whether there is a thread that only reads.</param>
    /// <param name="also">Another check of each state: memory, the map, and each call that is under way.</param>
    public static string? Run(
        HashPrograms programs,
        int writers,
        out string summary,
        Checks checks = Checks.Invariant,
        bool counts = false,
        bool reader = true,
        Func<int[], Abstract, IEnumerable<(HashOperation, int, Registers)>, string?>? also = null)
    {
        bool others = programs.Shape.Keys == 1 && programs.Shape.Rooms is null;
        HashOperation[] operations = [.. programs.All(walk: reader, isEmpty: counts).Where(o => reader || !o.OnlyReads)];
        if (others)
        {
            operations = [.. operations.Where(o => o.Kind != HashKind.Grow)];
        }

        var explorer = new HashExplorer(programs, operations, writers, reader, others, counts, checks, also);
        string? failure = explorer.Explore();
        summary = explorer.Summary();
        return failure;
    }

    private string Summary()
    {
        var never = _operations.SelectMany((o, i) => o.Steps.Select((s, j) => (o, i, s, j))).Where(x => !_stepped.Contains((x.i, x.j)))
            .Select(x => $"{x.o.Name}: {x.s.Name}").ToList();
        return $"{_states:N0} states. Steps never taken: {(never.Count == 0 ? "none" : string.Join(", ", never))}.";
    }

    private string? Explore()
    {
        int[] memory = _programs.InitialMemory();
        var map = new Abstract { Instants = true };
        var calls = new Call[_threads];
        Array.Fill(calls, Call.Idle);
        Visit(-1, memory, map, calls, -1, -1, -1, quiet: false);

        int[] next = new int[_locations];
        var after = new Call[_threads];
        for (int at = 0; at < _states; at++)
        {
            Load(at, memory, out map, calls);
            if (Check(memory, map, calls) is { } broken)
            {
                return broken + Trace(at);
            }

            for (int i = 0; i < _threads; i++)
            {
                Call call = calls[i];
                if (i > 0 && call == calls[i - 1])
                {
                    continue;       // the same thread, to the model
                }

                if (call.Operation < 0)
                {
                    Begin(at, memory, map, calls, i, after);
                    continue;
                }

                Instruction step = _operations[call.Operation].Steps[call.Step];
                _stepped.Add((call.Operation, call.Step));
                int picks = step.Access == Access.Choose ? step.Value(call.R) : 1;
                for (int pick = 0; pick < picks; pick++)
                {
                    memory.CopyTo(next, 0);
                    calls.CopyTo(after, 0);
                    Abstract then = map;
                    Outcome outcome = Take(step, call.R, next, ref then, pick);
                    if (outcome.Wrong is not null)
                    {
                        return $"{outcome.Wrong}, at \"{_operations[call.Operation].Name}: {step.Name}\"{Trace(at)}";
                    }

                    if (outcome.Next == HashPrograms.OutOfTables)
                    {
                        continue;
                    }

                    after[i] = outcome.Next == Outcome.Done ? Call.Idle : call with { Step = outcome.Next, R = outcome.Registers };
                    Visit(at, next, then, after, i, call.Operation, call.Step, quiet: outcome.Next != Outcome.Done && then.Map == map.Map);
                }
            }

            if (_others)
            {
                foreach ((int location, int value) in Others(_programs, memory))
                {
                    memory.CopyTo(next, 0);
                    calls.CopyTo(after, 0);
                    next[location] = value;
                    Visit(at, next, map, after, -2, location, value, quiet: true);
                }
            }
        }

        return (_checks & Checks.LockFree) != 0 && Round() is { } round ? $"not lock-free: calls can go round without any finishing{Trace(round)}" : null;
    }

    /// <summary>One step: its access to memory, and what the call makes of it.</summary>
    internal static Outcome Take(Instruction step, Registers r, int[] memory, ref Abstract map, int pick)
    {
        if (step.Access == Access.Choose)
        {
            return step.After(r, pick, ref map);
        }

        int location = step.Location(r);
        int found = memory[location];
        if (step.Access is Access.Write or Access.Exchange || (step.Access == Access.CompareAndSwap && found == step.Expected(r)))
        {
            memory[location] = step.Value(r);
        }
        else if (step.Access == Access.Add)
        {
            memory[location] = found + step.Value(r);
        }

        return step.After(r, found, ref map);
    }

    /// <summary>What other keys can do in a state: take a slot, seal one, or install a next table.</summary>
    internal static IEnumerable<(int Location, int Value)> Others(HashPrograms programs, int[] m)
    {
        bool one = programs.Design == HashDesign.OneMigration;
        int last = 0;
        while (last + 1 < programs.Tables && m[programs.Next(last)] != 0)
        {
            last++;
        }

        for (int t = 0; t <= last; t++)
        {
            int free = Enumerable.Range(0, programs.Slots).Count(i => m[programs.Slot(t, i)] == HashPrograms.Null);
            for (int i = 0; i < programs.Slots; i++)
            {
                if (m[programs.Slot(t, i)] != HashPrograms.Null)
                {
                    continue;
                }

                // One migration: writes leave room for what may still be copied. HashRoomTests show how they can know.
                if (!one || free > 1 || !programs.NeedsRoom(m, 0, t))
                {
                    yield return (programs.Slot(t, i), HashPrograms.Other);
                }

                if (t < last)
                {
                    yield return (programs.Slot(t, i), HashPrograms.Sealed);
                }
            }
        }

        if (last < programs.Tables - 1 && (!one || m[HashPrograms.Root] == last || programs.Planted == Change.GrowTooEarly))
        {
            yield return (programs.Next(last), 1);
        }
    }

    private void Begin(int at, int[] memory, Abstract map, Call[] calls, int thread, Call[] after)
    {
        int writers = 0;
        int readers = 0;
        foreach (Call call in calls)
        {
            if (call.Operation >= 0)
            {
                _ = _operations[call.Operation].OnlyReads ? readers++ : writers++;
            }
        }

        for (int o = 0; o < _operations.Length; o++)
        {
            if (_operations[o].OnlyReads ? readers < _threads - _writers : writers < _writers)
            {
                calls.CopyTo(after, 0);
                after[thread] = new Call(o, 0, default);
                Visit(at, memory, map, after, thread, o, -1, quiet: false);
            }
        }
    }

    private string? Check(int[] memory, in Abstract map, Call[] calls)
    {
        if (_counts)
        {
            int counted = 0;
            for (int key = 0; key < _programs.Shape.Keys; key++)
            {
                counted += HashPrograms.MapOf(map, key) != 0 ? 1 : 0;
            }

            foreach (Call call in calls)
            {
                counted += call.Operation >= 0 && Uncounted(_operations[call.Operation].Steps[call.Step].Name, call.R) ? 1 : 0;
            }

            if (memory[_programs.Counter] != counted)
            {
                return $"C: the counter is {memory[_programs.Counter]}, not {counted}";
            }
        }

        if ((_checks & Checks.Invariant) != 0)
        {
            if (_programs.CheckShared(memory, map) is { } wrong)
            {
                return wrong;
            }

            for (int i = 0; i < calls.Length; i++)
            {
                if (calls[i].Operation < 0)
                {
                    continue;
                }

                HashOperation a = _operations[calls[i].Operation];
                if (a.Relies.Length > 0 && a.Relies[calls[i].Step] is { } relies)
                {
                    Registers r = a.Kind == HashKind.Clear ? calls[i].R with { X = 0 } : calls[i].R;
                    if (!relies(memory, r))
                    {
                        return $"L: {a.Name}, \"{a.Steps[calls[i].Step].Name}\" with {calls[i].R}";
                    }
                }

                for (int j = 0; j < i; j++)
                {
                    if (calls[j].Operation >= 0 && !HashPrograms.CheckPair(a, calls[i].Step, calls[i].R, _operations[calls[j].Operation], calls[j].Step, calls[j].R))
                    {
                        return "D: two threads are to count one slot";
                    }
                }
            }
        }

        if (_also?.Invoke(memory, map, calls.Where(c => c.Operation >= 0).Select(c => (_operations[c.Operation], c.Step, c.R))) is { } other)
        {
            return other;
        }

        if ((_checks & Checks.OneThreadFinishesCopies) != 0 && !FinishCopies([.. memory], map))
        {
            return "with the other threads stopped, writes can't finish a copy: every slot is marked, but nobody else moves the root";
        }

        if ((_checks & Checks.ClearLeavesOneTable) != 0 && !ClearLeavesOneTable([.. memory], map))
        {
            return "with the other threads stopped, Clear leaves older tables in use";
        }

        if ((_checks & Checks.EachCallFinishesAlone) != 0)
        {
            foreach (Call call in calls)
            {
                if (call.Operation >= 0 && !FinishesAlone(call, [.. memory], map))
                {
                    return $"{_operations[call.Operation].Name} doesn't finish alone from \"{_operations[call.Operation].Steps[call.Step].Name}\"";
                }
            }
        }

        return null;
    }

    /// <summary>Whether a call has counted a key that isn't live yet, or is about to stop counting one that no longer is.</summary>
    private static bool Uncounted(string step, Registers r) =>
        step is "claim" or "uncount claim" or "uncount" or "count down" || (step == "swap" && (r.N & 64) != 0);

    /// <summary>
    /// One thread helps as a write does (<c>HelpCopy</c>) until no copy is left: a slot that isn't marked copied, or, if
    /// all are, whatever the design has it do about the root.
    /// </summary>
    private bool FinishCopies(int[] memory, Abstract map)
    {
        int copy = Array.FindIndex(_operations, o => o.Kind == HashKind.Copy);
        Instruction[] steps = _operations[copy].Steps;
        int look = Array.FindIndex(steps, s => s.Name == "look");
        int check = Array.FindIndex(steps, s => s.Name == "check marks");
        while (memory[_programs.Next(memory[HashPrograms.Root])] != 0)
        {
            int root = memory[HashPrograms.Root];
            int slot = Enumerable.Range(0, _programs.Slots).FirstOrDefault(i => memory[_programs.Done(root, i)] == 0, -1);
            if (slot < 0 && check < 0)
            {
                return false;
            }

            var call = new Call(copy, slot < 0 ? check : look, new Registers(root, slot < 0 ? 0 : slot * 8, 0));
            if (!FinishesAlone(call, memory, map, out bool outOfTables))
            {
                return false;
            }

            if (outOfTables)
            {
                return true;
            }
        }

        return true;
    }

    private bool ClearLeavesOneTable(int[] memory, Abstract map)
    {
        int clear = Array.FindIndex(_operations, o => o.Kind == HashKind.Clear);
        return FinishesAlone(new Call(clear, 0, default), memory, map, out bool outOfTables)
            && (outOfTables || memory[_programs.Next(memory[HashPrograms.Root])] == 0);
    }

    private bool FinishesAlone(Call call, int[] memory, Abstract map) => FinishesAlone(call, memory, map, out _);

    /// <summary>Runs one call with no other thread. A step that waits stands for copying, so then the call copies.</summary>
    private bool FinishesAlone(Call call, int[] memory, Abstract map, out bool outOfTables)
    {
        outOfTables = false;
        for (int steps = 0; steps < 200; steps++)
        {
            Instruction step = _operations[call.Operation].Steps[call.Step];
            Outcome outcome = Take(step, call.R, memory, ref map, 0);
            if (outcome.Wrong is not null || outcome.Next == Outcome.Done)
            {
                return true;        // a wrong answer is found where it happens
            }

            if (outcome.Next == HashPrograms.OutOfTables)
            {
                outOfTables = true;
                return true;
            }

            if (outcome.Next == call.Step && outcome.Registers == call.R)
            {
                if (!CopyWhatIsWaitedFor(call, memory, map, out outOfTables))
                {
                    return false;
                }

                if (outOfTables)
                {
                    return true;
                }
            }

            call = call with { Step = outcome.Next, R = outcome.Registers };
        }

        return false;
    }

    private bool CopyWhatIsWaitedFor(Call call, int[] memory, Abstract map, out bool outOfTables)
    {
        if (_operations[call.Operation].Kind != HashKind.Clear)
        {
            outOfTables = false;
            return FinishCopies(memory, map);
        }

        int copy = Array.FindIndex(_operations, o => o.Kind == HashKind.Copy);
        int look = Array.FindIndex(_operations[copy].Steps, s => s.Name == "look");
        return FinishesAlone(new Call(copy, look, new Registers(call.R.P, call.R.N * 8, 0)), memory, map, out outOfTables);
    }

    // ---- States ----

    private const int PageSize = 1 << 14;

    private void Visit(int at, int[] memory, in Abstract map, Call[] calls, int thread, int operation, int step, bool quiet)
    {
        for (int i = 0; i < calls.Length; i++)
        {
            if (calls[i].Operation < 0)
            {
                continue;
            }

            // What was ever absent since the call began.
            HashOperation o = _operations[calls[i].Operation];
            if (o.Kind == HashKind.Walk && HashPrograms.MapOf(map, o.Key) == 0)
            {
                calls[i] = calls[i] with { R = calls[i].R with { X = calls[i].R.X | 2 } };
            }
            else if (o.Kind == HashKind.Clear)
            {
                int absent = 0;
                for (int key = 0; key < _programs.Shape.Keys; key++)
                {
                    absent |= HashPrograms.MapOf(map, key) == 0 ? 1 << key : 0;
                }

                calls[i] = calls[i] with { R = calls[i].R with { X = calls[i].R.X | absent } };
            }
        }

        Array.Sort(calls);
        Span<byte> buffer = stackalloc byte[_size];
        for (int i = 0; i < memory.Length; i++)
        {
            buffer[i] = (byte)(sbyte)memory[i];
        }

        buffer[_locations] = (byte)map.Map;
        for (int i = 0; i < calls.Length; i++)
        {
            Span<byte> to = buffer[(_locations + 1 + (i * CallSize))..];
            to[0] = (byte)(calls[i].Operation + 1);
            to[1] = (byte)calls[i].Step;
            to[2] = (byte)calls[i].R.P;
            BinaryPrimitives.WriteUInt16LittleEndian(to[3..], (ushort)calls[i].R.N);
            BinaryPrimitives.WriteUInt16LittleEndian(to[5..], (ushort)calls[i].R.X);
            BinaryPrimitives.WriteUInt16LittleEndian(to[7..], (ushort)calls[i].R.Q);
        }

        // Half of a SHA-256 of the whole state stands for it: two states won't share one.
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(buffer, hash);
        UInt128 key128 = BinaryPrimitives.ReadUInt128LittleEndian(hash);
        if (!_numbers.TryGetValue(key128, out int number))
        {
            number = _states++;
            _numbers.Add(key128, number);
            if (number / PageSize == _pages.Count)
            {
                _pages.Add(new byte[PageSize * _size]);
            }

            buffer.CopyTo(_pages[number / PageSize].AsSpan(number % PageSize * _size));
            _from.Add((at, (short)thread, (short)operation, (short)step));
        }

        if (quiet && number != at && (_checks & Checks.LockFree) != 0)
        {
            _quiet.Add((at, number));
        }
    }

    private void Load(int number, int[] memory, out Abstract map, Call[] calls)
    {
        ReadOnlySpan<byte> state = _pages[number / PageSize].AsSpan(number % PageSize * _size, _size);
        for (int i = 0; i < memory.Length; i++)
        {
            memory[i] = (sbyte)state[i];
        }

        map = new Abstract { Instants = true, Map = state[_locations] };
        for (int i = 0; i < calls.Length; i++)
        {
            ReadOnlySpan<byte> from = state[(_locations + 1 + (i * CallSize))..];
            calls[i] = new Call(from[0] - 1, from[1], new Registers(from[2],
                BinaryPrimitives.ReadUInt16LittleEndian(from[3..]), BinaryPrimitives.ReadUInt16LittleEndian(from[5..]), BinaryPrimitives.ReadUInt16LittleEndian(from[7..])));
        }
    }

    /// <summary>A state on a path that comes back to where it was with no call finishing or taking effect, or null.</summary>
    private int? Round()
    {
        var start = new int[_states + 1];
        var incoming = new int[_states];
        foreach ((int from, int to) in _quiet)
        {
            start[from + 1]++;
            incoming[to]++;
        }

        for (int i = 0; i < _states; i++)
        {
            start[i + 1] += start[i];
        }

        var targets = new int[_quiet.Count];
        var filled = (int[])start.Clone();
        foreach ((int from, int to) in _quiet)
        {
            targets[filled[from]++] = to;
        }

        var ready = new Stack<int>(Enumerable.Range(0, _states).Where(i => incoming[i] == 0));
        int done = 0;
        while (ready.TryPop(out int at))
        {
            done++;
            for (int e = start[at]; e < start[at + 1]; e++)
            {
                if (--incoming[targets[e]] == 0)
                {
                    ready.Push(targets[e]);
                }
            }
        }

        return done == _states ? null : Array.FindIndex(incoming, n => n > 0);
    }

    /// <summary>
    /// How a state was reached. Threads are sorted, so a thread's number can change; each step says what its call has in
    /// hand instead.
    /// </summary>
    private string Trace(int last)
    {
        var lines = new List<string>();
        int[] memory = new int[_locations];
        var calls = new Call[_threads];
        for (int at = last; at > 0; at = _from[at].From)
        {
            (int from, int thread, int operation, int step) = _from[at];
            Load(from, memory, out _, calls);
            lines.Add(thread == -2 ? $"another key: {LocationName(operation)} = {step}"
                : step < 0 ? $"begin {_operations[operation].Name}"
                : $"{_operations[operation].Name}: {_operations[operation].Steps[step].Name}  {calls[thread].R}{Found(_operations[operation].Steps[step], calls[thread].R)}");
        }

        lines.Reverse();
        Load(last, memory, out Abstract map, calls);
        lines.Add($"map {map.Map}; {string.Join(", ", Enumerable.Range(0, _locations).Where(i => memory[i] != 0).Select(i => $"{LocationName(i)} = {memory[i]}"))}");
        return Environment.NewLine + string.Join(Environment.NewLine, lines);

        string Found(Instruction instruction, Registers r) =>
            instruction.Access == Access.Choose ? "" : $"  {LocationName(instruction.Location(r))} was {memory[instruction.Location(r)]}";
    }

    private string LocationName(int location)
    {
        if (location == HashPrograms.Root)
        {
            return "root";
        }

        for (int t = 0; t < _programs.Tables; t++)
        {
            if (location == _programs.Next(t))
            {
                return $"next[{t}]";
            }

            if (location == _programs.Counted(t))
            {
                return $"counted[{t}]";
            }

            if (location == _programs.Spare(t))
            {
                return $"spare[{t}]";
            }

            for (int i = 0; i < _programs.Slots; i++)
            {
                if (location == _programs.Slot(t, i))
                {
                    return $"slot[{t},{i}]";
                }

                if (location == _programs.Done(t, i))
                {
                    return $"done[{t},{i}]";
                }
            }
        }

        return location == _programs.Counter ? "counter" : $"state[{location - _programs.State(0)}]";
    }
}
