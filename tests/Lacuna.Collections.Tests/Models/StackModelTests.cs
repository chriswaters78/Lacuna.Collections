using System.Buffers.Binary;
using System.Security.Cryptography;
using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.StackPrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that <see cref="LockFreeStack{T}"/> can reach with a few threads, each starting any operation whenever it is
/// idle, without end. Checks every answer, the invariant, and that the stack is lock-free.
/// </summary>
/// <remarks>
/// <para>
/// A push gets a node that nothing refers to, as from a garbage collector. States that differ only in which node is which
/// count as one, so there are finitely many although the calls never end. The stack never gets deeper than a limit.
/// </para>
/// <para>
/// At most one thread only reads: such a thread can't affect the others, so a second one would show nothing new.
/// </para>
/// </remarks>
public class StackReachabilityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2, 3, 1, 2)]
    [InlineData(2, 3, 2, 2)]
    [InlineData(2, 4, 1, 3)]
    public void EveryReachableState_IsRight_AndLockFree(int writers, int depth, int slots, int rangeLength)
    {
        string? failure = Explore(new StackPrograms(StackPrograms.MaxNodes, slots, rangeLength), writers, depth, checkInvariant: true, out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData("PublishBeforeLink", "")]
    [InlineData("RangeKeepsOldLink", "")]
    [InlineData("WithdrawBlindly", "")]
    [InlineData("TakeBlindly", "")]
    [InlineData("OfferAndLeave", "never pushed")]
    [InlineData("WaitForEver", "not lock-free")]
    public void APlantedBug_IsFound(string change, string expected)
    {
        var programs = new StackPrograms(StackPrograms.MaxNodes, slots: 1, change: Enum.Parse<Change>(change));
        string? failure = Explore(programs, writers: 2, depth: 3, checkInvariant: false, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains(expected, failure);
    }

    /// <summary>
    /// The ABA problem, which a garbage collector rules out: if a popped node could be used again while another thread still
    /// holds it, a pop could put back a node that has gone. Only pushes and pops here, to show that they are enough.
    /// </summary>
    [Fact]
    public void ReusingNodes_WouldBreakIt()
    {
        var programs = new StackPrograms(StackPrograms.MaxNodes, slots: 1, change: Change.ReuseNodes);
        string? failure = Explore(programs, writers: 2, depth: 3, checkInvariant: false, out _, only: [programs.Push, programs.Pop]);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("a pop left something that isn't the rest of the stack", failure);
    }

    /// <summary>What a thread is doing: which operation (or -1), its next step, and what it remembers.</summary>
    private readonly record struct Call(int Operation, int Step, Registers R)
    {
        public static readonly Call Idle = new(-1, 0, default);
    }

    private sealed class State(int locations, int threads)
    {
        public int[] Memory = new int[locations];
        public Abstract Stack = new() { Instants = true };
        public Call[] Calls = new Call[threads];

        public State Copy()
        {
            var copy = (State)MemberwiseClone();
            copy.Memory = [.. Memory];
            copy.Calls = [.. Calls];
            return copy;
        }
    }

    private static string? Explore(StackPrograms programs, int writers, int depth, bool checkInvariant, out string summary, StackOperation[]? only = null)
    {
        StackOperation[] operations = only ?? programs.All;
        int threads = writers + 1;
        var first = new State(programs.Locations, threads);
        Array.Fill(first.Calls, Call.Idle);
        var numbers = new Dictionary<UInt128, int>();
        var states = new List<State>();
        var from = new List<(int From, string Step)>();
        var quiet = new List<(int From, int To)>();        // steps in which no operation took effect
        var stepped = new HashSet<Instruction>();
        int deepest = 0;
        summary = "";
        Visit(-1, first, "start", effect: true);

        for (int at = 0; at < states.Count; at++)
        {
            State state = states[at];
            states[at] = null!;
            deepest = Math.Max(deepest, StackPrograms.Depth(state.Stack));
            if (checkInvariant && Broken(state) is { } broken)
            {
                return broken + Trace(at);
            }

            for (int i = 0; i < threads; i++)
            {
                Call call = state.Calls[i];
                if (i > 0 && call == state.Calls[i - 1])
                {
                    continue;       // the same thread, to the model
                }

                if (call.Operation < 0)
                {
                    Begin(state, at, i);
                    continue;
                }

                StackOperation operation = operations[call.Operation];
                Instruction step = operation.Steps[call.Step];
                stepped.Add(step);
                int location = step.Location(call.R);
                int found = step.Access is Access.Write or Access.Choose ? 0 : state.Memory[location];
                int picks = step.Access == Access.Choose ? step.Value(call.R) : 1;
                for (int pick = 0; pick < picks; pick++)
                {
                    State next = state.Copy();
                    if (step.Access is Access.Write or Access.Exchange || (step.Access == Access.CompareAndSwap && found == step.Expected(call.R)))
                    {
                        next.Memory[location] = step.Value(call.R);
                    }

                    Outcome outcome = step.After(call.R, step.Access == Access.Choose ? pick : found, ref next.Stack);
                    string label = $"thread {i}, {operation.Name}: {step.Name}";
                    if (outcome.Wrong is not null)
                    {
                        return $"{outcome.Wrong}, at \"{label}\"{Trace(at)}";
                    }

                    next.Calls[i] = outcome.Next == Outcome.Done ? Call.Idle : call with { Step = outcome.Next, R = outcome.Registers };
                    Visit(at, next, label, next.Stack.Top != state.Stack.Top || next.Stack.Pushed != state.Stack.Pushed);
                }
            }
        }

        // Lock-free: threads can't go on for ever unless operations go on taking effect or finishing. So with the steps
        // where one takes effect or begins left out, no path comes back to where it was.
        (int? stuck, int longest) = Longest(states.Count, quiet);
        if (stuck is { } round)
        {
            return $"not lock-free: calls can go round without any taking effect{Trace(round)}";
        }

        int steps = operations.Sum(o => o.Steps.Length);
        summary = $"{states.Count:N0} states, {stepped.Count} of {steps} steps taken, at most {deepest} deep. "
            + $"At most {longest} steps by all threads together with no operation taking effect or beginning.";
        return stepped.Count == steps && deepest == depth ? null : "some steps or depths weren't reached: " + summary;

        void Begin(State state, int at, int thread)
        {
            int busyWriters = 0;
            int readers = 0;
            int held = StackPrograms.Depth(state.Stack);
            foreach (Call call in state.Calls)
            {
                if (call.Operation >= 0)
                {
                    StackOperation operation = operations[call.Operation];
                    _ = operation.OnlyReads ? readers++ : busyWriters++;
                    held += operation.NewNodes;
                }
            }

            for (int o = 0; o < operations.Length; o++)
            {
                StackOperation operation = operations[o];
                if ((operation.OnlyReads ? readers > 0 : busyWriters == writers) || (operation.NewNodes > 0 && held + operation.NewNodes > depth))
                {
                    continue;
                }

                // Nodes are numbered from 1 with none left out, so the next numbers are free.
                int used = Used(state);
                if (used + operation.NewNodes > programs.Nodes)
                {
                    throw new InvalidOperationException("The model needs more nodes.");
                }

                var r = new Registers(operation.NewNodes > 0 ? used + 1 : 0, 0, 0, operation.NewNodes > 1 ? used + 2 : 0);
                State next = state.Copy();
                next.Calls[thread] = new Call(o, 0, r);
                Visit(at, next, $"thread {thread} begins {operation.Name}", effect: true);

                if (programs.ReusesNodes && operation.NewNodes == 1)
                {
                    foreach (int node in Popped(state, used))
                    {
                        next = state.Copy();
                        next.Stack.Pushed &= ~(1 << node);
                        next.Calls[thread] = new Call(o, 0, new Registers(node, 0, 0));
                        Visit(at, next, $"thread {thread} begins {operation.Name}, with used node {node}", effect: true);
                    }
                }
            }
        }

        // Nodes that are off the stack, though some thread still holds them, and whose items have been read.
        IEnumerable<int> Popped(State state, int used)
        {
            for (int node = 1; node <= used; node++)
            {
                bool onStack = false;
                for (int below = state.Stack.Top; below != 0; below = StackPrograms.Below(state.Stack, below))
                {
                    onStack |= below == node;
                }

                bool taking = state.Calls.Any(c => c.Operation >= 0 && c.R.P == node
                    && operations[c.Operation] is { OnlyReads: false } o && o.Steps[c.Step].Name is "read item" or "copy item" or "copy next");
                bool pushing = state.Calls.Any(c => c.Operation >= 0 && operations[c.Operation].NewNodes > 0 && (c.R.P == node || c.R.Q == node));
                if (!onStack && !taking && !pushing && StackPrograms.IsPushed(state.Stack, node))
                {
                    yield return node;
                }
            }
        }

        string? Broken(State state)
        {
            if (programs.CheckShared(state.Memory, state.Stack) is { } wrong)
            {
                return wrong;
            }

            for (int i = 0; i < threads; i++)
            {
                Call a = state.Calls[i];
                if (a.Operation < 0)
                {
                    continue;
                }

                StackOperation operation = operations[a.Operation];
                if (!operation.Relies[a.Step](state.Memory, state.Stack, a.R))
                {
                    return $"L: {operation.Name}, \"{operation.Steps[a.Step].Name}\" with {a.R}";
                }

                for (int j = 0; j < i; j++)
                {
                    Call b = state.Calls[j];
                    if (b.Operation >= 0 && !StackPrograms.CheckPair(operation, a.R, operations[b.Operation], b.R))
                    {
                        return $"D: two pushes with one node: {a.R} and {b.R}";
                    }
                }
            }

            return null;
        }

        void Visit(int at, State next, string step, bool effect)
        {
            next = Renumber(programs, next);
            UInt128 key = Key(next);
            if (!numbers.TryGetValue(key, out int to))
            {
                to = states.Count;
                numbers.Add(key, to);
                states.Add(next);
                from.Add((at, step));
            }

            if (!effect)
            {
                quiet.Add((at, to));
            }
        }

        string Trace(int last)
        {
            var lines = new List<string>();
            for (int at = last; at >= 0; at = from[at].From)
            {
                lines.Add(from[at].Step);
            }

            lines.Reverse();
            return Environment.NewLine + string.Join(Environment.NewLine, lines);
        }
    }

    private static int Used(State state)
    {
        int used = Math.Max(state.Stack.Top, state.Memory.Max());
        foreach (Call call in state.Calls)
        {
            used = Math.Max(used, Math.Max(call.R.P, Math.Max(call.R.N, call.R.Q)));
        }

        return used;
    }

    /// <summary>The longest path, or a state on a path that comes back to where it was.</summary>
    private static (int? Round, int Longest) Longest(int states, List<(int From, int To)> edges)
    {
        var start = new int[states + 1];
        var incoming = new int[states];
        foreach ((int from, int to) in edges)
        {
            start[from + 1]++;
            incoming[to]++;
        }

        for (int i = 0; i < states; i++)
        {
            start[i + 1] += start[i];
        }

        var targets = new int[edges.Count];
        var filled = (int[])start.Clone();
        foreach ((int from, int to) in edges)
        {
            targets[filled[from]++] = to;
        }

        var length = new int[states];
        var ready = new Stack<int>(Enumerable.Range(0, states).Where(i => incoming[i] == 0));
        int done = 0;
        while (ready.TryPop(out int at))
        {
            done++;
            for (int e = start[at]; e < start[at + 1]; e++)
            {
                int to = targets[e];
                length[to] = Math.Max(length[to], length[at] + 1);
                if (--incoming[to] == 0)
                {
                    ready.Push(to);
                }
            }
        }

        return (done == states ? null : Array.FindIndex(incoming, n => n > 0), length.Max());
    }

    /// <summary>
    /// Numbers the nodes in the order they are met from the top, the slots and the threads, and forgets the ones nothing
    /// refers to. Threads are alike, so they are sorted.
    /// </summary>
    private static State Renumber(StackPrograms programs, State state)
    {
        Array.Sort(state.Calls, Compare);
        State renumbered = Renumbered(programs, state);
        Array.Sort(renumbered.Calls, Compare);
        return Renumbered(programs, renumbered);

        static int Compare(Call a, Call b)
        {
            int order = a.Operation.CompareTo(b.Operation);
            order = order != 0 ? order : a.Step.CompareTo(b.Step);
            order = order != 0 ? order : a.R.X.CompareTo(b.R.X);
            order = order != 0 ? order : a.R.P.CompareTo(b.R.P);
            order = order != 0 ? order : a.R.N.CompareTo(b.R.N);
            return order != 0 ? order : a.R.Q.CompareTo(b.R.Q);
        }
    }

    private static State Renumbered(StackPrograms programs, State state)
    {
        Span<int> number = stackalloc int[StackPrograms.MaxNodes + 1];
        Span<int> met = stackalloc int[StackPrograms.MaxNodes + 1];
        int count = 0;
        Meet(state.Stack.Top, number, met, ref count);
        for (int i = 0; i <= programs.Slots; i++)
        {
            Meet(state.Memory[i], number, met, ref count);
        }

        foreach (Call call in state.Calls)
        {
            Meet(call.R.P, number, met, ref count);
            Meet(call.R.N, number, met, ref count);
            Meet(call.R.Q, number, met, ref count);
        }

        for (int i = 1; i <= count; i++)
        {
            Meet(state.Memory[programs.NextOf(met[i])], number, met, ref count);
            Meet(StackPrograms.Below(state.Stack, met[i]), number, met, ref count);
        }

        var result = new State(state.Memory.Length, state.Calls.Length);
        result.Stack.Top = number[state.Stack.Top];
        for (int i = 0; i <= programs.Slots; i++)
        {
            result.Memory[i] = number[state.Memory[i]];
        }

        for (int i = 1; i <= count; i++)
        {
            int node = met[i];
            result.Memory[programs.Item(i)] = state.Memory[programs.Item(node)] == node ? i : 0;
            result.Memory[programs.NextOf(i)] = number[state.Memory[programs.NextOf(node)]];
            StackPrograms.SetBelow(ref result.Stack, i, number[StackPrograms.Below(state.Stack, node)]);
            result.Stack.Pushed |= StackPrograms.IsPushed(state.Stack, node) ? 1 << i : 0;
        }

        for (int i = 0; i < state.Calls.Length; i++)
        {
            Call call = state.Calls[i];
            result.Calls[i] = call with { R = new Registers(number[call.R.P], number[call.R.N], call.R.X, number[call.R.Q]) };
        }

        return result;

        static void Meet(int node, Span<int> number, Span<int> met, ref int count)
        {
            if (node != 0 && number[node] == 0)
            {
                number[node] = ++count;
                met[count] = node;
            }
        }
    }

    /// <summary>Half of a SHA-256 of the whole state, which stands for it: two states won't share one.</summary>
    private static UInt128 Key(State state)
    {
        Span<byte> buffer = stackalloc byte[128];
        int at = 0;
        foreach (int value in state.Memory)
        {
            buffer[at++] = (byte)value;
        }

        buffer[at++] = (byte)state.Stack.Top;
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[at..], state.Stack.Below);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(at + 8)..], state.Stack.Pushed);
        at += 12;
        foreach (Call call in state.Calls)
        {
            buffer[at++] = (byte)call.Operation;
            buffer[at++] = (byte)call.Step;
            buffer[at++] = (byte)call.R.P;
            buffer[at++] = (byte)call.R.N;
            buffer[at++] = (byte)call.R.X;
            buffer[at++] = (byte)call.R.Q;
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(buffer[..at], hash);
        return BinaryPrimitives.ReadUInt128LittleEndian(hash);
    }
}

/// <summary>
/// The invariant is inductive: from every state that satisfies it, reachable or not, every step of any thread leads to one
/// that does, with a right answer.
/// </summary>
/// <remarks>
/// As for the queue, the invariant is a condition on shared memory, one on each thread and one on each pair. A step
/// changes shared memory and one thread, so checking it beside every other single thread covers any number of them.
/// </remarks>
public class StackInductionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(3, 1, 2)]
    [InlineData(3, 2, 2)]
    [InlineData(4, 1, 2)]
    public void EveryStep_KeepsTheInvariant_WhateverOtherThreadsDo(int nodes, int slots, int rangeLength)
    {
        string? failure = Check(new StackPrograms(nodes, slots, rangeLength), out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData("PublishBeforeLink")]
    [InlineData("RangeKeepsOldLink")]
    [InlineData("WithdrawBlindly")]
    [InlineData("TakeBlindly")]
    [InlineData("OfferAndLeave")]
    public void APlantedBug_BreaksTheInduction(string change)
    {
        string? failure = Check(new StackPrograms(3, 1, change: Enum.Parse<Change>(change)), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    /// <summary>An empty stack satisfies the invariant, and so does a call that begins with nodes nothing refers to.</summary>
    [Fact]
    public void TheFirstState_AndEveryCallThatBegins_SatisfyTheInvariant()
    {
        var programs = new StackPrograms(3, 2);
        foreach ((int[] memory, Abstract stack) in SharedStates(programs))
        {
            Assert.Null(programs.CheckShared(memory, stack));
            foreach (StackOperation operation in programs.All)
            {
                foreach (int p in operation.NewNodes > 0 ? Unused(memory, stack) : [0])
                {
                    foreach (int q in operation.NewNodes > 1 ? Unused(memory, stack).Where(q => q != p) : [0])
                    {
                        Assert.True(operation.Relies[0](memory, stack, new Registers(p, 0, 0, q)));
                    }
                }
            }
        }

        Assert.Contains(SharedStates(programs), s => s.Memory.All(value => value == 0) && s.Stack.Pushed == 0);

        IEnumerable<int> Unused(int[] memory, Abstract stack) =>
            Enumerable.Range(1, 3).Where(n => !StackPrograms.IsPushed(stack, n) && memory[1] != n && memory[2] != n);
    }

    private readonly record struct Local(StackOperation Operation, int Step, Registers R)
    {
        public override string ToString() => $"{Operation.Name}, \"{Operation.Steps[Step].Name}\" with {R}";
    }

    private static string? Check(StackPrograms programs, out string summary)
    {
        summary = "";
        List<Local> locals = Locals(programs);
        var holding = new List<Local>();
        var stepped = new HashSet<Instruction>();
        long states = 0;
        long steps = 0;
        long pairs = 0;
        foreach ((int[] memory, Abstract stack) in SharedStates(programs))
        {
            states++;
            holding.Clear();
            foreach (Local t in locals)
            {
                if (t.Operation.Relies[t.Step](memory, stack, t.R))
                {
                    holding.Add(t);
                }
            }

            foreach (Local t in holding)
            {
                Instruction step = t.Operation.Steps[t.Step];
                stepped.Add(step);
                int location = step.Location(t.R);
                int found = step.Access is Access.Write or Access.Choose ? 0 : memory[location];
                bool writes = step.Access is Access.Write or Access.Exchange || (step.Access == Access.CompareAndSwap && found == step.Expected(t.R));
                int picks = step.Access == Access.Choose ? step.Value(t.R) : 1;
                for (int pick = 0; pick < picks; pick++)
                {
                    steps++;
                    int[] after = memory;
                    if (writes)
                    {
                        after = [.. memory];
                        after[location] = step.Value(t.R);
                    }

                    Abstract next = stack;
                    Outcome outcome = step.After(t.R, step.Access == Access.Choose ? pick : found, ref next);
                    string? wrong = outcome.Wrong
                        ?? (outcome.Next == Outcome.Done || t.Operation.Relies[outcome.Next](after, next, outcome.Registers) ? null
                            : $"the thread's own part broke, going to {outcome.Registers}")
                        ?? (writes ? programs.CheckShared(after, next) : null);
                    if (wrong is not null)
                    {
                        return $"{wrong}: {t}, memory [{string.Join(" ", memory)}]";
                    }

                    if (!writes)
                    {
                        continue;
                    }

                    foreach (Local u in holding)
                    {
                        if (StackPrograms.CheckPair(t.Operation, t.R, u.Operation, u.R))
                        {
                            pairs++;
                            if (!u.Operation.Relies[u.Step](after, next, u.R))
                            {
                                return $"another thread's part broke: {t}, beside {u}, memory [{string.Join(" ", memory)}]";
                            }
                        }
                    }
                }
            }
        }

        int expected = programs.All.Sum(o => o.Steps.Length);
        summary = $"{states:N0} shared states, {steps:N0} steps, {pairs:N0} pairs of threads.";
        return stepped.Count == expected ? null : $"only {stepped.Count} of {expected} kinds of step were tried";
    }

    /// <summary>
    /// Everything a thread could remember, wherever it is. To save trying the hopeless ones for every state, a smaller
    /// model first shows which registers each step ever uses.
    /// </summary>
    private static List<Local> Locals(StackPrograms programs)
    {
        var small = new StackPrograms(3, programs.Slots, programs.RangeLength, programs.Planted);
        List<Local> tried = [.. Every(small, (_, _) => (true, true, true, true))];
        var used = new Dictionary<(string, int), (bool P, bool N, bool X, bool Q)>();
        foreach ((int[] memory, Abstract stack) in SharedStates(small))
        {
            foreach (Local t in tried)
            {
                if (t.Operation.Relies[t.Step](memory, stack, t.R))
                {
                    (bool p, bool n, bool x, bool q) = used.GetValueOrDefault((t.Operation.Name, t.Step));
                    used[(t.Operation.Name, t.Step)] = (p | t.R.P != 0, n | t.R.N != 0, x | t.R.X != 0, q | t.R.Q != 0);
                }
            }
        }

        return [.. Every(programs, (operation, step) => used.GetValueOrDefault((operation.Name, step)))];

        static IEnumerable<Local> Every(StackPrograms programs, Func<StackOperation, int, (bool P, bool N, bool X, bool Q)> uses)
        {
            int numbers = Math.Max(programs.RangeLength, programs.Slots - 1);
            foreach (StackOperation operation in programs.All)
            {
                for (int step = 0; step < operation.Steps.Length; step++)
                {
                    (bool usesP, bool usesN, bool usesX, bool usesQ) = uses(operation, step);
                    bool slot = operation.Steps[step].Name is "look in slot" or "offer" or "wait" or "withdraw" or "take";
                    for (int p = 0; p <= (usesP ? programs.Nodes : 0); p++)
                    {
                        for (int n = 0; n <= (usesN ? programs.Nodes : 0); n++)
                        {
                            for (int x = 0; x <= (usesX ? (slot ? programs.Slots - 1 : numbers) : 0); x++)
                            {
                                for (int q = 0; q <= (usesQ ? programs.Nodes : 0); q++)
                                {
                                    yield return new Local(operation, step, new Registers(p, n, x, q));
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Every shared state that satisfies the invariant. A node that has been on the stack is numbered above the one below it,
    /// which only names them. One that never was may link to any other.
    /// </summary>
    private static IEnumerable<(int[] Memory, Abstract Stack)> SharedStates(StackPrograms programs) =>
        Nodes(programs, 1, new int[programs.Locations], new Abstract { Instants = true }, 0);

    /// <param name="programs">The model.</param>
    /// <param name="node">The node to choose for next.</param>
    /// <param name="memory">Memory so far: copied before it is returned.</param>
    /// <param name="stack">The abstract stack so far.</param>
    /// <param name="listed">The nodes that are or were on the stack, one bit each.</param>
    private static IEnumerable<(int[] Memory, Abstract Stack)> Nodes(StackPrograms programs, int node, int[] memory, Abstract stack, int listed)
    {
        if (node > programs.Nodes)
        {
            for (int top = 0; top <= programs.Nodes; top++)
            {
                if (top == 0 || (listed >> top & 1) != 0)
                {
                    foreach (int[] filled in Slots(programs, 0, memory, stack))
                    {
                        filled[StackPrograms.Head] = top;
                        yield return (filled, stack with { Top = top });
                    }
                }
            }

            yield break;
        }

        // Is or was on the stack.
        for (int below = 0; below < node; below++)
        {
            if (below == 0 || (listed >> below & 1) != 0)
            {
                Abstract with = stack;
                with.Pushed |= 1 << node;
                StackPrograms.SetBelow(ref with, node, below);
                foreach ((int[], Abstract) state in Nodes(programs, node + 1, With(node, below), with, listed | 1 << node))
                {
                    yield return state;
                }
            }
        }

        // Taken from a slot, or not pushed yet, with or without its item.
        for (int next = 0; next <= programs.Nodes; next++)
        {
            if (next == node)
            {
                continue;
            }

            if (next != 0)
            {
                foreach ((int[], Abstract) state in Nodes(programs, node + 1, With(node, next), stack with { Pushed = stack.Pushed | 1 << node }, listed))
                {
                    yield return state;
                }
            }

            foreach (int item in new[] { 0, node })
            {
                foreach ((int[], Abstract) state in Nodes(programs, node + 1, With(item, next), stack, listed))
                {
                    yield return state;
                }
            }
        }

        int[] With(int item, int next)
        {
            int[] copy = [.. memory];
            copy[programs.Item(node)] = item;
            copy[programs.NextOf(node)] = next;
            return copy;
        }
    }

    private static IEnumerable<int[]> Slots(StackPrograms programs, int slot, int[] memory, Abstract stack)
    {
        if (slot == programs.Slots)
        {
            yield return [.. memory];
            yield break;
        }

        for (int node = 0; node <= programs.Nodes; node++)
        {
            if (node != 0 && (StackPrograms.IsPushed(stack, node) || memory[programs.Item(node)] != node
                || Enumerable.Range(0, slot).Any(i => memory[StackPrograms.Slot(i)] == node)))
            {
                continue;
            }

            int[] copy = [.. memory];
            copy[StackPrograms.Slot(slot)] = node;
            foreach (int[] filled in Slots(programs, slot + 1, copy, stack))
            {
                yield return filled;
            }
        }
    }
}

/// <summary>
/// A few calls to <see cref="LockFreeStack{T}"/> on a memory that reorders whatever <see cref="Volatile"/> and
/// <see cref="Interlocked"/> don't forbid (see <see cref="WeakMemory"/>). Checks that every item is whole and the right
/// one, that nothing is lost or taken twice, and that a snapshot is a list that was on the stack.
/// </summary>
public class StackWeakMemoryTests(ITestOutputHelper output)
{
    /// <param name="calls">
    /// A word for each thread, a letter for each call: U push, V push a range of two, O pop, R pop a range of two, X clear,
    /// K peek, S snapshot.
    /// </param>
    [Theory]
    [InlineData("U U OO")]
    [InlineData("UU OO K")]
    [InlineData("U U U S")]
    [InlineData("V U R")]
    [InlineData("V O S")]
    [InlineData("UU X S")]
    [InlineData("U O O")]
    [InlineData("UO UO")]
    public void AFewCalls_AreRight(string calls)
    {
        string? failure = Run(calls, Change.None, out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    /// <summary>
    /// With plain reads of the top and the slots, an item can be read before it is written. .NET says that a read through a
    /// reference isn't moved before the read of that reference, so there it would be right; the checker doesn't know that
    /// rule, and the stack doesn't rest on it.
    /// </summary>
    [Theory]
    [InlineData("U K")]
    [InlineData("UU O")]
    [InlineData("U S")]
    public void PlainReads_AreFound(string calls)
    {
        string? failure = Run(calls, Change.PlainReads, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    private static string? Run(string calls, Change change, out int states)
    {
        int nodes = calls.Sum(call => call == 'U' ? 1 : call == 'V' ? 2 : 0);
        var programs = new StackPrograms(nodes, slots: 1, change: change);
        int node = 1;
        var threads = new List<Instruction[][]>();
        foreach (string thread in calls.Split(' '))
        {
            var steps = new List<Instruction[]>();
            foreach (char call in thread)
            {
                StackOperation operation = call switch
                {
                    'U' => programs.BuildPush(node),
                    'V' => programs.BuildPushRange(node),
                    'O' => programs.Pop,
                    'R' => programs.PopRange,
                    'X' => programs.Clear,
                    'K' => programs.Peek,
                    _ => programs.Snapshot,
                };
                steps.Add(operation.Steps);
                node += operation.NewNodes;
            }

            threads.Add([.. steps]);
        }

        return WeakMemory.Run(new int[programs.Locations], default, [.. threads], out states);
    }
}
