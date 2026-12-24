using System.Buffers.Binary;
using System.Security.Cryptography;
using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.QueuePrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that <see cref="LockFreeQueue{T}"/> can reach with a few threads, each starting any operation whenever it is
/// idle, without end. Checks every answer in two ways, the invariant, and what calls wait for.
/// </summary>
/// <remarks>
/// <para>
/// <b>Answers.</b> The programs say at which instant each call takes effect. Besides, <see cref="Explain"/> keeps every
/// order of the calls so far that explains all the answers, and fails when none is left. That is linearizability itself,
/// and rests on nothing the programs say.
/// </para>
/// <para>
/// <b>Without end.</b> Segments that nothing refers to any more are forgotten, as by a garbage collector, and the others and
/// the items are numbered afresh. So there are finitely many states although the calls never end. The chain of segments
/// never gets longer than a limit.
/// </para>
/// </remarks>
public class QueueReachabilityTests(ITestOutputHelper output)
{
    /// <param name="threads">
    /// A word for each thread with a letter for each operation it uses: U enqueue, O dequeue, K peek, E is empty, S snapshot,
    /// N count.
    /// </param>
    /// <param name="chain">The most segments in use at once.</param>
    /// <param name="size">The cells in each.</param>
    /// <param name="clears">Whether items hold references.</param>
    [Theory]
    [InlineData("UO UO E", 2, 2, false)]
    [InlineData("UO UO K", 2, 1, true)]
    [InlineData("UO UO S", 2, 1, true)]
    [InlineData("UO UO UO", 2, 1, false)]
    public void EveryReachableState_IsRight(string threads, int chain, int size, bool clears)
    {
        string? failure = Explore(threads, chain, size, clears, Change.None, checkInvariant: true, out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>
    /// More threads, each making the calls of its word once, in order. In the first two, an enqueue can be handed over to a
    /// waiting dequeue after a later enqueue has finished.
    /// </summary>
    [Theory]
    [InlineData("UUOOU O O U", 2, 3, false)]
    [InlineData("UUOOUO O O U", 2, 3, false)]
    [InlineData("UUOO UOO S", 2, 2, true)]
    [InlineData("UUOO UOO N", 2, 2, false)]
    public void MoreThreads_WithFewerCalls_AreRight(string threads, int chain, int size, bool clears)
    {
        string? failure = Explore(threads, chain, size, clears, Change.None, checkInvariant: true, out string summary, once: true);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>Leaving the tail segment behind when the head moves on would be right too, and then nothing is handed over late.</summary>
    [Theory]
    [InlineData("UO UO E", 2, 2, false)]
    [InlineData("UUOOUO O O U", 2, 3, true)]
    public void MovingTheHeadSegmentAlone_WouldBeRight(string threads, int chain, int size, bool once)
    {
        string? failure = Explore(threads, chain, size, clears: false, Change.MoveHeadOnly, checkInvariant: true, out string summary, once);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
        Assert.Contains(" 0 steps where an enqueue was handed over", summary);
    }

    /// <summary>
    /// A <c>Count</c> that reads the head and the tail once each is wrong either way round. Head first, it counts a cell that a
    /// dequeue closes in between: 1 for a queue that is empty throughout. Tail first, it misses an item that comes in between, as
    /// the last one goes: 0 for a queue that is never empty.
    /// </summary>
    [Theory]
    [InlineData("CountHeadFirst", "UO O N", "Count is more than it may be")]
    [InlineData("CountTailFirst", "UUO N", "Count is 0, but the queue was never empty")]
    public void Count_MustReadTheHeadTwice(string change, string threads, string expected)
    {
        string? failure = Explore(threads, 2, 2, clears: false, Enum.Parse<Change>(change), checkInvariant: false, out _, once: true);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains(expected, failure);
    }

    [Theory]
    [InlineData("ReadyBeforeItem", "UO UO E", 2, false, "before it was written")]
    [InlineData("LeaveOpen", "UO UO E", 2, false, "no order of the calls")]
    [InlineData("CloseBlindly", "UO UO E", 2, false, "")]
    [InlineData("SkipOnlyOwn", "UO O O", 3, false, "nobody is at work")]
    [InlineData("IgnoreNext", "UO UO E", 2, false, "")]
    [InlineData("LoseLinkRace", "UO UO E", 2, false, "no order of the calls")]
    [InlineData("PeekWithoutPreserve", "UO UO K", 1, true, "or cleared")]
    public void APlantedBug_IsFound(string change, string threads, int size, bool clears, string expected)
    {
        string? failure = Explore(threads, 2, size, clears, Enum.Parse<Change>(change), checkInvariant: false, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains(expected, failure);
    }

    private readonly record struct Call(int Operation, int Step, Registers R)
    {
        /// <summary>How many calls the thread made before this one, if that is limited.</summary>
        public int Made { get; init; }

        public static readonly Call Idle = new(-1, 0, default);
    }

    /// <summary>What <c>ToArray</c> and <c>Count</c> are checked against: items as cells, one bit each.</summary>
    /// <param name="Throughout">
    /// The items that have been in the queue since the call began. A snapshot leaves out those not written by then, and those
    /// it has returned.
    /// </param>
    /// <param name="Sometime">For a snapshot, the ones that have been in the queue at some instant since then.</param>
    /// <param name="Number">
    /// For <c>Count</c>, how many those are, even in segments no longer in use.
    /// </param>
    /// <param name="Began">The last segment in use when the call began.</param>
    /// <param name="WasEmpty">For <c>Count</c>, whether the queue has been empty at some instant since then.</param>
    private readonly record struct Watch(int Throughout, int Sometime, int Number, int Began, bool WasEmpty);

    private sealed class State(int locations, int threads)
    {
        public int[] Memory = new int[locations];
        public Abstract Queue = new() { Instants = true };
        public Call[] Calls = new Call[threads];
        public Watch[] Watches = new Watch[threads];

        /// <summary>
        /// Every way to explain the answers so far: the items in the queue in order, four bits each, and above them for
        /// each thread, five bits: 0, or one more than what its call has answered if it has taken effect already.
        /// </summary>
        public ulong[] Explanations = [0];

        public State Copy()
        {
            var copy = (State)MemberwiseClone();
            copy.Memory = [.. Memory];
            copy.Calls = [.. Calls];
            copy.Watches = [.. Watches];
            return copy;
        }
    }

    internal static string? Explore(string threads, int chain, int size, bool clears, Change change, bool checkInvariant, out string summary, bool once = false)
    {
        string[] words = threads.Split(' ');
        var programs = new QueuePrograms(chain + 1 + words.Count(word => word.Contains('U')), size, clears, change);
        QueueOperation[] operations = [programs.Enqueue, programs.Dequeue, programs.Peek, programs.IsEmpty, programs.Snapshot, programs.Count];
        const string Letters = "UOKESN";
        int[][] allowed = [.. words.Select(word => word.Select(letter => Letters.IndexOf(letter)).ToArray())];
        int[] sameAs = [.. words.Select(word => Array.IndexOf(words, word))];
        var first = new State(programs.Locations, words.Length) { Memory = programs.FirstMemory() };
        Array.Fill(first.Calls, Call.Idle);

        // To follow what isn't atomic is work enough: the other runs check the answers of the calls that are.
        bool watches = allowed.Any(word => word.Any(o => !operations[o].IsAtomic));
        var numbers = new Dictionary<UInt128, int>();
        var states = new List<State>();
        var from = new List<(int From, string Step)>();
        var quiet = new List<(int From, int To)>();
        var stepped = new HashSet<Instruction>();
        int handedOver = 0;
        int mostOrders = 0;
        summary = "";
        Visit(-1, first, "start", effect: true);

        for (int at = 0; at < states.Count; at++)
        {
            State state = states[at];
            states[at] = null!;
            mostOrders = Math.Max(mostOrders, state.Explanations.Length);
            if (checkInvariant && Broken(state) is { } broken)
            {
                return broken + Trace(at);
            }

            for (int i = 0; i < words.Length; i++)
            {
                if (state.Calls[i].Operation >= 0)
                {
                    if (Step(state, at, i) is { } wrong)
                    {
                        return wrong;
                    }
                }
                else if (i == 0 || sameAs[i] != sameAs[i - 1] || state.Calls[i - 1] != state.Calls[i])
                {
                    if (Begin(state, at, i) is { } wrong)
                    {
                        return wrong;
                    }
                }
            }
        }

        // Threads can't go on for ever unless operations begin or take effect, or one waits for another call that is in flight.
        (int? stuck, int longest) = Longest(states.Count, quiet);
        if (stuck is { } round)
        {
            return $"calls can go round without waiting or any taking effect{Trace(round)}";
        }

        int[] used = [.. allowed.SelectMany(a => a).Distinct()];
        int steps = used.Sum(o => operations[o].Steps.Length);
        summary = $"{states.Count:N0} states, {stepped.Count} of {steps} steps taken, {handedOver:N0} steps where an enqueue was handed over "
            + $"after a later one, at most {mostOrders} orders at once. "
            + $"At most {longest} steps by all threads together with nothing taking effect or beginning, and no wait.";
        bool closes = size > 1;     // with one cell a dequeue never finds itself past the tail
        return once || stepped.Count == steps - (closes ? 0 : 2) ? null : "some steps weren't taken: " + summary + " "
            + string.Join(", ", used.SelectMany(o => operations[o].Steps.Where(s => !stepped.Contains(s)).Select(s => operations[o].Name + ": " + s.Name)));

        string? Begin(State state, int at, int thread)
        {
            // With "once", a thread that is idle remembers how many calls it has made.
            int made = state.Calls[thread].Step;
            foreach (int o in once ? allowed[thread].Skip(made).Take(1) : allowed[thread])
            {
                State next = state.Copy();
                var r = default(Registers);
                if (operations[o].IsEnqueue)
                {
                    // A segment and an item that nothing refers to.
                    int segment = 1 + Enumerable.Range(1, programs.Segments).Last(s => s <= programs.Linked(state.Memory) || state.Calls.Any(c => Fresh(operations, c) == s));
                    int item = 1 + Items(programs, operations, state).DefaultIfEmpty(0).Max();
                    r = new Registers(0, 0, item, segment, programs.Frontier(state.Queue));
                }
                else if (!operations[o].IsAtomic)
                {
                    int present = programs.Present(state.Queue);
                    next.Watches[thread] = operations[o].Name == "Count"
                        ? new Watch(present, 0, int.PopCount(present), programs.Frontier(state.Queue), present == 0)
                        : new Watch(present & Written(state), present, 0, programs.Frontier(state.Queue), false);
                }

                // A call that begins earlier than its first step only has more excuses. So they are one step here.
                next.Calls[thread] = new Call(o, 0, r) { Made = made };
                if (Step(next, at, thread, begins: true) is { } wrong)
                {
                    return wrong;
                }
            }

            return null;
        }

        // The cells whose item is there to read. A snapshot doesn't wait for one that is still being written; Count counts it.
        int Written(State state)
        {
            int cells = 0;
            for (int cell = 0; cell < programs.Segments * size; cell++)
            {
                cells |= state.Memory[programs.StateOf(1 + (cell / size), cell % size)] == QueuePrograms.Ready ? 1 << cell : 0;
            }

            return cells;
        }

        // One step of a thread, and then those that make no difference to other threads and that they make no difference to.
        string? Step(State state, int at, int i, bool begins = false)
        {
            Call call = state.Calls[i];
            QueueOperation operation = operations[call.Operation];
            return Run(state, call.Step, call.R, begins ? $"thread {i} begins {operation.Name}: " : $"thread {i}, {operation.Name}: ", begins);

            string? Run(State before, int number, Registers r, string label, bool effect)
            {
                Instruction step = operation.Steps[number];
                stepped.Add(step);
                int picks = step.Access == Access.Choose ? step.Value(r) : 1;
                for (int pick = 0; pick < picks; pick++)
                {
                    State next = before.Copy();
                    Outcome outcome = Do(next, step, r, pick, out int found);
                    string so = $"{label}{step.Name}{(step.Access is Access.Write or Access.Choose ? "" : $" = {found}")}";
                    if ((outcome.Wrong ?? Watched(before, next, i, operation, step, r, outcome)) is { } wrong)
                    {
                        return $"{wrong}, at \"{so}\"{Trace(at)}";
                    }

                    bool waits = operation.Name == "TryDequeue" ? step.Name == "read tail again" && found > r.N
                        : operation.IsAtomic && !operation.IsEnqueue && step.Name == "read tail" && found > r.N;
                    if (waits && before.Memory[programs.StateOf(r.P, r.N)] == QueuePrograms.Empty && !InFlight(before, r.P, r.N))
                    {
                        return $"a call waits, but nobody is at work on its cell, at \"{so}\"{Trace(at)}";
                    }

                    bool takesEffect = effect || waits || next.Queue.Cells != before.Queue.Cells || next.Memory[0] != before.Memory[0]
                        || next.Memory[1] != before.Memory[1] || (step.Name is "link empty" or "link" && found == 0);
                    if (outcome.Next == Outcome.Done)
                    {
                        next.Watches[i] = default;
                        if (operation.IsAtomic && !watches)
                        {
                            next.Explanations = Explain(before, i, 1 + (operation.IsEnqueue ? 0 : outcome.Registers.Q));
                            if (next.Explanations.Length == 0)
                            {
                                return $"no order of the calls explains the answers, at \"{so}\"{Trace(at)}";
                            }
                        }

                        next.Calls[i] = Call.Idle with { Step = once ? call.Made + 1 : 0 };
                        Visit(at, next, so, takesEffect);
                    }
                    else
                    {
                        next.Calls[i] = call with { Step = outcome.Next, R = outcome.Registers };
                        if (IsSettled(next, operation, operation.Steps[outcome.Next], outcome.Registers))
                        {
                            if (Run(next, outcome.Next, outcome.Registers, so + ", ", takesEffect) is { } worse)
                            {
                                return worse;
                            }
                        }
                        else
                        {
                            Visit(at, next, so, takesEffect);
                        }
                    }
                }

                return null;
            }
        }

        // Whether nothing that others do can change what a step finds or does, and nobody can tell when it happens. Such a step
        // may as well be taken at once.
        bool IsSettled(State state, QueueOperation operation, Instruction step, Registers r)
        {
            int[] m = state.Memory;
            int location = step.Access is Access.Fence or Access.Choose ? 0 : step.Location(r);
            switch (step.Name)
            {
                case "allocate" or "fence" or "fill item" or "fill state" or "fill tail" or "empty item" or "empty state" or "empty tail":
                    return true;                                // its own alone
                case "write item":
                    return m[programs.StateOf(r.P, r.N)] == QueuePrograms.Empty;     // nobody reads it before it is ready
                case "read item":
                    return !clears || m[programs.Preserved(r.P)] != 0;               // never cleared
                case "read next":
                    return m[location] != 0;
                case "read preserved":
                    return m[location] != 0;
                case "move tail" or "move tail and return" or "move head":
                    return m[location] != step.Expected(r);     // has moved on already
                case "read head":
                    return operation.IsAtomic && m[location] >= size;
                case "read tail":
                    return operation.IsAtomic && m[location] > r.N;
                case "read tail again":
                    return m[location] > r.N;
                case "read state":
                    return m[location] is QueuePrograms.Skipped or QueuePrograms.Consumed
                        || (m[location] == QueuePrograms.Ready && operation.Name == "TryDequeue");
                default:
                    return false;
            }
        }

        // Follows the calls that aren't atomic: what has been in the queue since each began, and what it returned.
        string? Watched(State before, State after, int i, QueueOperation operation, Instruction step, Registers r, Outcome outcome)
        {
            int present = programs.Present(after.Queue);
            int added = 0;
            int segment = 0;
            if (operation.IsEnqueue && after.Queue.Cells != before.Queue.Cells)
            {
                segment = step.Name == "link" ? r.Q : r.P;
                added = 1 << (((segment - 1) * size) + (step.Name == "link" ? 0 : before.Memory[programs.Tail(segment)]));
                if ((present & added) == 0 && present != 0)
                {
                    handedOver++;
                }
            }

            for (int j = 0; j < words.Length; j++)
            {
                if (after.Calls[j].Operation < 0 || operations[after.Calls[j].Operation].IsAtomic)
                {
                    continue;
                }

                Watch watch = after.Watches[j];
                bool counts = operations[after.Calls[j].Operation].Name == "Count";
                watch = watch with { Throughout = watch.Throughout & present, WasEmpty = watch.WasEmpty || (counts && present == 0) };
                if (added != 0 && ((present & added) != 0 || present == 0 || watch.Began <= segment))
                {
                    watch = counts ? watch with { Number = watch.Number + 1 } : watch with { Sometime = watch.Sometime | added };
                }

                after.Watches[j] = watch;
            }

            if (operation.IsAtomic)
            {
                return null;
            }

            Watch own = after.Watches[i];
            if (step.Name == "read item")
            {
                int cell = 1 << (((r.P - 1) * size) + r.N);
                if ((own.Sometime & cell) == 0)
                {
                    return "a snapshot has an item that wasn't in the queue at any time during the call";
                }

                after.Watches[i] = own = own with { Throughout = own.Throughout & ~cell };
            }

            return outcome.Next != Outcome.Done ? null
                : operation.Name == "ToArray" ? (own.Throughout != 0 ? "a snapshot missed an item that was there all the time" : null)
                : outcome.Registers.X < int.PopCount(own.Throughout) ? "Count is less than the items that were there all the time"
                : outcome.Registers.X > own.Number ? "Count is more than it may be"
                : outcome.Registers.X == 0 && !own.WasEmpty ? "Count is 0, but the queue was never empty" : null;
        }

        Outcome Do(State state, Instruction step, Registers r, int pick, out int found)
        {
            found = 0;
            if (step.Access is not (Access.Choose or Access.Fence))
            {
                int location = step.Location(r);
                found = state.Memory[location];
                state.Memory[location] = step.Access switch
                {
                    Access.Write or Access.Mark or Access.Exchange => step.Value(r),
                    Access.Add => found + step.Value(r),
                    Access.CompareAndSwap when found == step.Expected(r) => step.Value(r),
                    _ => found,
                };
            }

            return step.After(r, step.Access == Access.Choose ? pick : found, ref state.Queue);
        }

        bool InFlight(State state, int segment, int position) => state.Calls.Any(c => c.Operation >= 0 && c.R.P == segment
            && ((operations[c.Operation].IsEnqueue && operations[c.Operation].Steps[c.Step].Name is "write item" or "mark ready" && c.R.N == position)
                || (operations[c.Operation].Steps[c.Step].Name == "skip" && c.R.X <= position && position <= c.R.N)));

        // Every explanation with this call added: it, and any others in flight before it, take effect now if they haven't yet.
        ulong[] Explain(State state, int returning, int answer)
        {
            var found = new HashSet<ulong>();
            var tried = new HashSet<ulong>();
            foreach (ulong explanation in state.Explanations)
            {
                Try(explanation);
            }

            ulong[] all = [.. found];
            Array.Sort(all);
            return all;

            void Try(ulong explanation)
            {
                if (!tried.Add(explanation))
                {
                    return;
                }

                int its = (int)(explanation >> (32 + (5 * returning))) & 31;
                if (its != 0)
                {
                    if (its == answer)
                    {
                        found.Add(explanation & ~(31UL << (32 + (5 * returning))));
                    }

                    return;
                }

                for (int j = 0; j < state.Calls.Length; j++)
                {
                    Call call = state.Calls[j];
                    int shift = 32 + (5 * j);
                    if (call.Operation < 0 || !operations[call.Operation].IsAtomic || (explanation >> shift & 31) != 0)
                    {
                        continue;
                    }

                    uint items = (uint)explanation;
                    int front = (int)(items & 15);
                    ulong result = 1;
                    switch (operations[call.Operation].Name)
                    {
                        case "Enqueue":
                            int length = (35 - int.LeadingZeroCount((int)items)) / 4;
                            items |= (uint)call.R.X << (4 * length);
                            break;
                        case "TryDequeue":
                            result += (ulong)front;
                            items >>= 4;
                            break;
                        case "TryPeek":
                            result += (ulong)front;
                            break;
                        default:
                            result += front == 0 ? 0UL : 1;
                            break;
                    }

                    Try((explanation >> 32 << 32) | items | (result << shift));
                }
            }
        }

        string? Broken(State state)
        {
            if (programs.CheckShared(state.Memory, state.Queue) is { } wrong)
            {
                return wrong;
            }

            for (int i = 0; i < state.Calls.Length; i++)
            {
                Call a = state.Calls[i];
                if (a.Operation < 0)
                {
                    continue;
                }

                QueueOperation operation = operations[a.Operation];
                if (!operation.Relies[a.Step](state.Memory, state.Queue, a.R))
                {
                    return $"L: {operation.Name}, \"{operation.Steps[a.Step].Name}\" with {a.R}, memory [{string.Join(" ", state.Memory)}]";
                }

                for (int j = 0; j < i; j++)
                {
                    Call b = state.Calls[j];
                    if (b.Operation >= 0 && programs.CheckPair(operation, a.Step, a.R, operations[b.Operation], b.Step, b.R) is { } clash)
                    {
                        return $"{clash}: {a.R} and {b.R}";
                    }
                }
            }

            return null;
        }

        void Visit(int at, State next, string step, bool effect)
        {
            if (Renumber(programs, operations, next, sameAs, chain) is not { } renumbered)
            {
                return;
            }

            UInt128 key = Key(renumbered);
            if (!numbers.TryGetValue(key, out int to))
            {
                to = states.Count;
                numbers.Add(key, to);
                states.Add(renumbered);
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

    /// <summary>An item that has been dequeued but not cleared. Nobody reads it again, so which one it is doesn't matter.</summary>
    private const int Gone = 15;

    /// <summary>The segment that an enqueue has made and not linked, or 0.</summary>
    private static int Fresh(QueueOperation[] operations, Call call) => call.Operation >= 0 && operations[call.Operation].IsEnqueue ? call.R.Q : 0;

    private static bool HasNextSegment(QueueOperation[] operations, Call call) =>
        call.Operation >= 0 && operations[call.Operation].Steps[call.Step].Name.StartsWith("move", StringComparison.Ordinal);

    /// <summary>The items in cells that nobody has marked taken, and those that calls hold.</summary>
    private static IEnumerable<int> Readable(QueuePrograms programs, QueueOperation[] operations, State state)
    {
        for (int s = 1; s <= programs.Segments; s++)
        {
            for (int p = 0; p < programs.Size; p++)
            {
                if (state.Memory[programs.StateOf(s, p)] != QueuePrograms.Consumed)
                {
                    yield return state.Memory[programs.Item(s, p)];
                }
            }
        }

        foreach (Call call in state.Calls)
        {
            if (call.Operation >= 0)
            {
                yield return operations[call.Operation].IsEnqueue ? call.R.X : call.R.Q;
            }
        }
    }

    private static IEnumerable<int> Items(QueuePrograms programs, QueueOperation[] operations, State state)
    {
        foreach (int item in Readable(programs, operations, state))
        {
            yield return item;
        }

        foreach (ulong explanation in state.Explanations)
        {
            for (uint items = (uint)explanation; items != 0; items >>= 4)
            {
                yield return (int)(items & 15);
            }

            for (int i = 0; i < state.Calls.Length; i++)
            {
                if (state.Calls[i].Operation >= 0 && operations[state.Calls[i].Operation].Name is "TryDequeue" or "TryPeek")
                {
                    yield return Math.Max(0, ((int)(explanation >> (32 + (5 * i))) & 31) - 1);
                }
            }
        }
    }

    /// <summary>
    /// Forgets the segments nothing refers to, and numbers the others along the chain, then the ones not linked. Numbers the
    /// items in the order they are met. Sorts threads that are alike. Returns null if the chain is too long.
    /// </summary>
    private static State? Renumber(QueuePrograms programs, QueueOperation[] operations, State state, int[] sameAs, int chain)
    {
        int[] order = [.. Enumerable.Range(0, sameAs.Length)];
        Array.Sort(order, (a, b) =>
        {
            Call x = state.Calls[a];
            Call y = state.Calls[b];
            int by = sameAs[a].CompareTo(sameAs[b]);
            by = by != 0 ? by : x.Operation.CompareTo(y.Operation);
            by = by != 0 ? by : x.Step.CompareTo(y.Step);
            by = by != 0 ? by : x.Made.CompareTo(y.Made);
            by = by != 0 ? by : x.R.P.CompareTo(y.R.P);
            by = by != 0 ? by : x.R.N.CompareTo(y.R.N);
            by = by != 0 ? by : x.R.R.CompareTo(y.R.R);
            return by != 0 ? by : a.CompareTo(b);
        });

        // The chain from the oldest segment in use.
        Span<int> number = stackalloc int[programs.Segments + 1];
        int m = 0;
        for (int s = 1; s != 0; s = state.Memory[programs.Next(s)])
        {
            bool used = m > 0 || state.Memory[QueuePrograms.HeadSegment] == s || state.Memory[QueuePrograms.TailSegment] == s;
            foreach (Call call in state.Calls)
            {
                used |= call.Operation >= 0 && (call.R.P == s || (call.R.N == s && HasNextSegment(operations, call)));
            }

            if (used)
            {
                number[s] = ++m;
            }
        }

        if (m > chain)
        {
            return null;
        }

        int linked = m;
        var result = new State(state.Memory.Length, state.Calls.Length);
        foreach (int i in order)
        {
            if (Fresh(operations, state.Calls[i]) is > 0 and var s)
            {
                number[s] = ++m;
            }
        }

        // Items that are still to be read, or may be.
        int unread = 0;
        for (int cell = 0; cell < programs.Segments * programs.Size; cell++)
        {
            unread |= state.Memory[programs.StateOf(1 + (cell / programs.Size), cell % programs.Size)] != QueuePrograms.Consumed ? 1 << cell : 0;
        }

        Span<int> itemNumber = stackalloc int[64];
        int items = 0;
        for (int i = 0; i < order.Length; i++)
        {
            Call call = state.Calls[order[i]];
            Watch watch = state.Watches[order[i]];
            result.Watches[i] = watch with
            {
                Throughout = CellNumbers(watch.Throughout, number, programs.Size),
                Sometime = CellNumbers(watch.Sometime & unread, number, programs.Size),
                Began = number[watch.Began],
            };
            if (call.Operation < 0)
            {
                result.Calls[i] = call;
                continue;
            }

            // A count can go on for as long as others add segments. Only two things matter: whether it has reached what was there
            // throughout, and how far it is below what it may be. Neither needs to be known beyond the number of cells.
            Registers r = call.R;
            if (operations[call.Operation].Name == "Count")
            {
                int cells = programs.Segments * programs.Size;
                int spare = Math.Min(cells, watch.Number - r.X);
                r = r with { X = Math.Min(cells, r.X) };
                result.Watches[i] = result.Watches[i] with { Number = r.X + spare };
            }

            bool enqueue = operations[call.Operation].IsEnqueue;
            result.Calls[i] = call with
            {
                R = new Registers(
                    number[r.P],
                    HasNextSegment(operations, call) ? number[r.N] : r.N,
                    enqueue ? ItemNumber(r.X, itemNumber, ref items) : r.X,
                    enqueue ? number[r.Q] : ItemNumber(r.Q, itemNumber, ref items),
                    enqueue ? number[r.R] : r.R),
            };
        }

        for (int s = 1; s <= programs.Segments; s++)
        {
            if (number[s] is 0 and var _)
            {
                continue;
            }

            int to = number[s];
            result.Memory[programs.Head(to)] = Math.Min(programs.Size, state.Memory[programs.Head(s)]);      // past the end is all alike
            result.Memory[programs.Tail(to)] = Math.Min(programs.Size, state.Memory[programs.Tail(s)]);
            result.Memory[programs.Next(to)] = number[state.Memory[programs.Next(s)]];
            result.Memory[programs.Preserved(to)] = state.Memory[programs.Preserved(s)];
        }

        for (int to = 1; to <= m; to++)
        {
            int s = number.IndexOf(to);
            for (int p = 0; p < programs.Size; p++)
            {
                result.Memory[programs.StateOf(to, p)] = state.Memory[programs.StateOf(s, p)];
                int item = state.Memory[programs.Item(s, p)];
                bool gone = item != 0 && state.Memory[programs.StateOf(s, p)] == QueuePrograms.Consumed;
                result.Memory[programs.Item(to, p)] = gone ? Gone : ItemNumber(item, itemNumber, ref items);
                programs.SetGhost(ref result.Queue, to, p, programs.Ghost(state.Queue, s, p));
            }
        }

        result.Memory[QueuePrograms.HeadSegment] = number[state.Memory[QueuePrograms.HeadSegment]];
        result.Memory[QueuePrograms.TailSegment] = number[state.Memory[QueuePrograms.TailSegment]];

        // A call answers with an item that it reads, so an order in which it has answered with one that is gone can't come true.
        var readable = new HashSet<int>(Readable(programs, operations, state));
        var hopeless = new bool[state.Explanations.Length];
        var explanations = new ulong[state.Explanations.Length];
        for (int e = 0; e < explanations.Length; e++)
        {
            ulong old = state.Explanations[e];
            for (int i = 0; i < state.Calls.Length; i++)
            {
                int answer = (int)(old >> (32 + (5 * i))) & 31;
                hopeless[e] |= answer > 1 && operations[state.Calls[i].Operation].Name is "TryDequeue" or "TryPeek" && !readable.Contains(answer - 1);
            }

            if (hopeless[e])
            {
                continue;
            }

            for (int p = 0; p < 8; p++)
            {
                explanations[e] |= (ulong)ItemNumber((int)(old >> (4 * p)) & 15, itemNumber, ref items) << (4 * p);
            }

            for (int i = 0; i < order.Length; i++)
            {
                int answer = (int)(old >> (32 + (5 * order[i]))) & 31;
                bool isItem = answer > 1 && operations[state.Calls[order[i]].Operation].Name is "TryDequeue" or "TryPeek";
                explanations[e] |= (ulong)(isItem ? 1 + ItemNumber(answer - 1, itemNumber, ref items) : answer) << (32 + (5 * i));
            }
        }

        explanations = [.. explanations.Where((_, e) => !hopeless[e]).Distinct()];
        Array.Sort(explanations);
        result.Explanations = explanations;
        return items < Gone ? result : throw new InvalidOperationException("The model needs more items.");

        static int CellNumbers(int cells, Span<int> number, int size)
        {
            int result = 0;
            for (int s = 1; s < number.Length; s++)
            {
                result |= number[s] == 0 ? 0 : (cells >> ((s - 1) * size) & ((1 << size) - 1)) << ((number[s] - 1) * size);
            }

            return result;
        }

        static int ItemNumber(int item, Span<int> number, ref int items) =>
            item == 0 ? 0 : number[item] != 0 ? number[item] : number[item] = ++items;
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

    /// <summary>Half of a SHA-256 of the whole state, which stands for it: two states won't share one.</summary>
    private static UInt128 Key(State state)
    {
        int size = state.Memory.Length + 8 + (state.Calls.Length * 20) + (state.Explanations.Length * 8);
        Span<byte> buffer = size <= 1024 ? stackalloc byte[1024] : new byte[size];
        int at = 0;
        foreach (int value in state.Memory)
        {
            buffer[at++] = (byte)value;
        }

        BinaryPrimitives.WriteUInt64LittleEndian(buffer[at..], state.Queue.Cells);
        at += 8;
        for (int i = 0; i < state.Calls.Length; i++)
        {
            Call call = state.Calls[i];
            Watch watch = state.Watches[i];
            foreach (int value in (ReadOnlySpan<int>)[call.Operation, call.Step, call.Made, call.R.P, call.R.N, call.R.X, call.R.Q, call.R.R, watch.Number, watch.Began, watch.WasEmpty ? 1 : 0])
            {
                buffer[at++] = (byte)value;
            }

            foreach (int value in (ReadOnlySpan<int>)[watch.Throughout, watch.Sometime])
            {
                BinaryPrimitives.WriteUInt16LittleEndian(buffer[at..], (ushort)value);
                at += 2;
            }
        }

        foreach (ulong explanation in state.Explanations)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(buffer[at..], explanation);
            at += 8;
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
/// As for the other types, the invariant is a condition on shared memory, one on each thread and one on each pair. A step
/// changes shared memory and one thread, so checking it beside every other single thread covers any number of them.
/// </remarks>
public class QueueInductionTests(ITestOutputHelper output)
{
    /// <param name="chain">The most segments linked, before a step that links one more.</param>
    /// <param name="size">The cells in each.</param>
    /// <param name="clears">Whether items hold references.</param>
    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(3, 1, false)]
    [InlineData(2, 2, false)]
    public void EveryStep_KeepsTheInvariant_WhateverOtherThreadsDo(int chain, int size, bool clears)
    {
        string? failure = Check(chain, size, clears, Change.None, out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData("ReadyBeforeItem", false, "going to \"mark ready\"")]
    [InlineData("LeaveOpen", false, "S4")]
    [InlineData("CloseBlindly", false, "closed a cell that an enqueue has")]
    [InlineData("IgnoreNext", false, "\"empty\"")]
    [InlineData("PeekWithoutPreserve", true, "clears an item that a peek may read")]
    public void APlantedBug_BreaksTheInduction(string change, bool clears, string expected)
    {
        string? failure = Check(2, 2, clears, Enum.Parse<Change>(change), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains(expected, failure);
    }

    [Fact]
    public void AnEmptyQueue_SatisfiesTheInvariant()
    {
        var programs = new QueuePrograms(3, 2, clears: true);
        Assert.Null(programs.CheckShared(programs.FirstMemory(), new Abstract { Instants = true }));
        Assert.Contains(SharedStates(programs, 1), s => s.Memory.AsSpan().SequenceEqual(programs.FirstMemory()) && s.Queue.Cells == 0);
    }

    private readonly record struct Local(QueueOperation Operation, int Step, Registers R)
    {
        public override string ToString() => $"{Operation.Name}, \"{Operation.Steps[Step].Name}\" with {R}";
    }

    internal static string? Check(int chain, int size, bool clears, Change change, out string summary)
    {
        summary = "";
        var stepped = new HashSet<(string, string)>();
        long states = 0;
        long steps = 0;
        long pairs = 0;
        int kinds = 0;
        for (int linked = 1; linked <= chain; linked++)
        {
            // Two segments more: the ones that the two threads have made and not linked.
            var programs = new QueuePrograms(linked + 2, size, clears, change);
            QueueOperation[] operations = [programs.Enqueue, programs.Dequeue, programs.Peek, programs.IsEmpty, programs.Snapshot, programs.Count];
            kinds = operations.Sum(o => o.Steps.Length);
            Local[] these = [.. Locals(operations, linked, size, linked + 1)];

            Local[] others = [.. Locals(operations, linked, size, linked + 2)];
            int shared = programs.Head(linked + 1);     // what lies beyond is the two threads' own
            var holding = new List<Local>();
            var beside = new List<Local>();
            foreach ((int[] memory, Abstract queue) in SharedStates(programs, linked))
            {
                states++;
                Keep(these, holding);
                Keep(others, beside);

                // Every call begins with its first step's reliance: an enqueue notes the last segment in use.
                if (!holding.Any(t => t.Operation.IsEnqueue && t.Step == 0 && t.R.R == programs.Frontier(queue)))
                {
                    return "an enqueue can't begin";
                }

                foreach (Local t in holding)
                {
                    Instruction step = t.Operation.Steps[t.Step];
                    stepped.Add((t.Operation.Name, step.Name));
                    int picks = step.Access == Access.Choose ? step.Value(t.R) : 1;
                    for (int pick = 0; pick < picks; pick++)
                    {
                        steps++;
                        int[] after = [.. memory];
                        Own(programs, after, t);
                        Abstract next = queue;
                        Outcome outcome = Do(programs, after, ref next, step, t.R, pick);
                        string? wrong = outcome.Wrong
                            ?? (outcome.Next == Outcome.Done || t.Operation.Relies[outcome.Next](after, next, outcome.Registers) ? null
                                : $"the thread's own part broke, going to \"{t.Operation.Steps[outcome.Next].Name}\" with {outcome.Registers}")
                            ?? programs.CheckShared(after, next);
                        if (wrong is not null)
                        {
                            return $"{wrong}: {t}, memory [{string.Join(" ", memory)}]";
                        }

                        // Nobody notices a step that changes nothing, except through what the thread itself now knows.
                        bool changes = next.Cells != queue.Cells || !after.AsSpan(0, shared).SequenceEqual(memory.AsSpan(0, shared));
                        foreach (Local u in beside)
                        {
                            if (programs.CheckPair(t.Operation, t.Step, t.R, u.Operation, u.Step, u.R) is not null)
                            {
                                continue;
                            }

                            pairs++;
                            if (changes)
                            {
                                Own(programs, after, u);
                            }

                            if (changes && !u.Operation.Relies[u.Step](after, next, u.R))
                            {
                                return $"another thread's part broke: {t}, beside {u}, memory [{string.Join(" ", memory)}]";
                            }

                            if (outcome.Next != Outcome.Done
                                && programs.CheckPair(t.Operation, outcome.Next, outcome.Registers, u.Operation, u.Step, u.R) is { } clash)
                            {
                                return $"{clash}: {t}, beside {u}, memory [{string.Join(" ", memory)}]";
                            }
                        }
                    }
                }

                void Keep(Local[] all, List<Local> kept)
                {
                    kept.Clear();
                    foreach (Local t in all)
                    {
                        Own(programs, memory, t);
                        if (t.Operation.Relies[t.Step](memory, queue, t.R))
                        {
                            kept.Add(t);
                        }
                    }

                    foreach (Local t in all.Where(t => t.Operation.IsEnqueue).Take(1))
                    {
                        Own(programs, memory, t);
                    }
                }
            }
        }

        summary = $"{states:N0} shared states, {steps:N0} steps, {pairs:N0} pairs of threads.";
        return stepped.Count == kinds ? null : $"only {stepped.Count} of {kinds} kinds of step were tried";
    }

    private static Outcome Do(QueuePrograms programs, int[] memory, ref Abstract queue, Instruction step, Registers r, int pick)
    {
        int found = pick;
        if (step.Access is not (Access.Choose or Access.Fence))
        {
            int location = step.Location(r);
            found = memory[location];
            memory[location] = step.Access switch
            {
                Access.Write or Access.Mark => step.Value(r),
                Access.Add => Math.Min(programs.Size, found + step.Value(r)),       // past the end is all alike
                Access.CompareAndSwap when found == step.Expected(r) => step.Value(r),
                _ => found,
            };
        }

        return step.After(r, found, ref queue);
    }

    /// <summary>Puts into an enqueue's own segment what it has written there by now. Nobody else can look.</summary>
    private static void Own(QueuePrograms programs, int[] memory, Local t)
    {
        if (!t.Operation.IsEnqueue || t.R.Q == 0)
        {
            return;
        }

        (int item, int state, int tail) = t.Operation.Steps[t.Step].Name switch
        {
            "fill state" => (1, QueuePrograms.Empty, 0),
            "fill tail" => (1, QueuePrograms.Ready, 0),
            "link" or "empty item" => (1, QueuePrograms.Ready, 1),
            "empty state" => (0, QueuePrograms.Ready, 1),
            "empty tail" => (0, QueuePrograms.Empty, 1),
            _ => (0, QueuePrograms.Empty, 0),
        };
        memory[programs.Item(t.R.Q, 0)] = item;
        memory[programs.StateOf(t.R.Q, 0)] = state;
        memory[programs.Tail(t.R.Q)] = tail;
    }

    /// <summary>
    /// Everything a thread could remember, wherever it is. All items are 1 here: that a cell has one writer is among the
    /// things proved, so which item it is needs no more.
    /// </summary>
    private static IEnumerable<Local> Locals(QueueOperation[] operations, int linked, int size, int fresh)
    {
        foreach (QueueOperation operation in operations)
        {
            int[] xs = operation.Name switch
            {
                "Enqueue" => [1],
                "TryDequeue" or "ToArray" or "Count" => [.. Enumerable.Range(0, size + 1)],
                _ => [0],
            };
            int[] qs = operation.IsEnqueue ? [0, fresh] : operation.Name == "TryDequeue" ? [0, 1] : [0];
            int rs = operation.IsEnqueue ? linked : 2;
            for (int step = 0; step < operation.Steps.Length; step++)
            {
                // Every call begins with no segment, and has one from its second step on.
                string name = operation.Steps[step].Name;
                bool hasNext = name.StartsWith("move", StringComparison.Ordinal) || name.StartsWith("empty", StringComparison.Ordinal);
                for (int p = step == 0 ? 0 : 1; p <= (step == 0 ? 0 : linked); p++)
                {
                    for (int n = 0; n <= (hasNext ? linked : size); n++)
                    {
                        foreach (int x in xs)
                        {
                            foreach (int q in qs)
                            {
                                for (int r = 0; r <= rs; r++)
                                {
                                    yield return new Local(operation, step, new Registers(p, n, x, q, r));
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>Every shared state with so many segments linked that satisfies the invariant.</summary>
    private static IEnumerable<(int[] Memory, Abstract Queue)> SharedStates(QueuePrograms programs, int linked)
    {
        int[] memory = new int[programs.Locations];
        for (int s = 1; s < linked; s++)
        {
            memory[programs.Next(s)] = s + 1;
        }

        for (int head = 1; head <= linked; head++)
        {
            for (int tail = head; tail <= linked; tail++)
            {
                memory[QueuePrograms.HeadSegment] = head;
                memory[QueuePrograms.TailSegment] = tail;
                foreach (Abstract queue in Segments(1, new Abstract { Instants = true }))
                {
                    if (programs.CheckShared(memory, queue) is null)
                    {
                        yield return (memory, queue);
                    }
                }
            }
        }

        IEnumerable<Abstract> Segments(int s, Abstract queue)
        {
            if (s > linked)
            {
                yield return queue;
                yield break;
            }

            for (int head = 0; head <= programs.Size; head++)
            {
                for (int tail = 0; tail <= programs.Size; tail++)
                {
                    for (int preserved = 0; preserved <= (programs.Clears ? 1 : 0); preserved++)
                    {
                        // Only the last segment and one that is used up can be followed.
                        if (s < linked && s < memory[QueuePrograms.TailSegment] && head < programs.Size && tail < programs.Size)
                        {
                            continue;
                        }

                        foreach (Abstract with in Cells(s, 0, queue, head, tail))
                        {
                            memory[programs.Head(s)] = head;
                            memory[programs.Tail(s)] = tail;
                            memory[programs.Preserved(s)] = preserved;
                            foreach (Abstract all in Segments(s + 1, with))
                            {
                                yield return all;
                            }
                        }
                    }
                }
            }
        }

        IEnumerable<Abstract> Cells(int s, int p, Abstract queue, int head, int tail)
        {
            if (p == programs.Size)
            {
                yield return queue;
                yield break;
            }

            // The kind, with whether a dequeue took the cell (4) and is still at work (8).
            (int Kind, int State, int Item)[] choices = p >= head
                ? p >= tail ? [(0, QueuePrograms.Empty, 0)] : [(1, QueuePrograms.Empty, 0), (1, QueuePrograms.Empty, 1), (1, QueuePrograms.Ready, 1)]
                : p >= tail ? [(12, QueuePrograms.Empty, 0)]
                : [(13, QueuePrograms.Empty, 0), (13, QueuePrograms.Empty, 1), (13, QueuePrograms.Ready, 0), (13, QueuePrograms.Ready, 1),
                    (5, QueuePrograms.Consumed, 0), (5, QueuePrograms.Consumed, 1), (6, QueuePrograms.Empty, 0), (14, QueuePrograms.Empty, 0),
                    (6, QueuePrograms.Skipped, 0), (14, QueuePrograms.Skipped, 0)];
            foreach ((int kind, int state, int item) in choices)
            {
                Abstract with = queue;
                programs.SetGhost(ref with, s, p, kind);
                foreach (Abstract all in Cells(s, p + 1, with, head, tail))
                {
                    memory[programs.StateOf(s, p)] = state;
                    memory[programs.Item(s, p)] = item;
                    yield return all;
                }
            }
        }
    }
}

/// <summary>
/// A few calls to <see cref="LockFreeQueue{T}"/> on a memory that reorders whatever <see cref="Volatile"/> and
/// <see cref="Interlocked"/> don't forbid (see <see cref="WeakMemory"/>). Checks that every item is whole and the right one,
/// and that some order of the calls, keeping each thread's own and the signals between threads, explains every answer.
/// </summary>
public class QueueWeakMemoryTests(ITestOutputHelper output)
{
    /// <param name="calls">
    /// A word for each thread, a letter for each call: U enqueue, O dequeue, K peek, E is empty, S snapshot. An exclamation mark
    /// signals, and a question mark waits for the signal, so what comes before the one is over before what comes after the other.
    /// </param>
    /// <param name="size">The cells in a segment.</param>
    /// <param name="clears">Whether items hold references.</param>
    [Theory]
    [InlineData("UU OO", 2, false)]
    [InlineData("U U OO", 1, false)]
    [InlineData("UO UO", 1, false)]
    [InlineData("UU! ?OO", 1, false)]
    [InlineData("U U! ?O", 2, false)]
    [InlineData("U! ?E", 1, false)]
    [InlineData("UU O K", 1, true)]
    [InlineData("U O S", 1, true)]
    public void AFewCalls_AreRight(string calls, int size, bool clears)
    {
        string? failure = Run(calls, size, clears, Change.None, out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    /// <summary>
    /// A peek that finds "preserved" set by another peek goes on without a fence. If a dequeue could see that write later than
    /// the second peek did, it would clear the item the peek is about to return. On x64 and ARM64 it can't: a write that
    /// one processor has seen from another, all can see. .NET's memory model doesn't say so. A fence every time would settle it.
    /// </summary>
    [Fact]
    public void TwoPeeks_RelyOnAllProcessorsAgreeing()
    {
        string? failure = Run("U! ?K ?K ?O", 1, clears: true, Change.None, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("cleared", failure);

        failure = Run("U! ?K ?K ?O", 1, clears: true, Change.PreserveAlwaysFences, out int states);
        output.WriteLine($"With a fence every time: {states:N0} states.");
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData("PlainStates", "U O", 1, false)]
    [InlineData("PreserveWithoutFence", "U O K", 1, true)]
    public void APlantedBug_IsFound(string change, string calls, int size, bool clears)
    {
        string? failure = Run(calls, size, clears, Enum.Parse<Change>(change), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    internal static string? Run(string calls, int size, bool clears, Change change, out int states)
    {
        string[] words = calls.Split(' ');
        int enqueues = calls.Count(c => c == 'U');
        var programs = new QueuePrograms(1 + enqueues, size, clears, change);
        int signal = programs.Locations;
        int item = 0;
        int number = 0;
        var threads = new List<Instruction[][]>();
        var history = new List<(char Call, int Number)[]>();
        foreach (string word in words)
        {
            var steps = new List<Instruction[]>();
            var made = new List<(char, int)>();
            foreach (char call in word)
            {
                int id = call is 'O' or 'K' or 'E' ? ++number : call == 'U' ? ++item : 0;
                made.Add((call, id));
                steps.Add(call switch
                {
                    'U' => programs.BuildEnqueue(1 + id, id).Steps,
                    'O' => programs.BuildDequeue(id).Steps,
                    'K' => programs.BuildPeek("TryPeek", id).Steps,
                    'E' => programs.BuildPeek("IsEmpty", id).Steps,
                    'S' => programs.Snapshot.Steps,
                    '!' => Signal(),
                    _ => Await(),
                });
            }

            threads.Add([.. steps]);
            history.Add([.. made]);
        }

        int[] memory = [.. programs.FirstMemory(), 0];
        return WeakMemory.Run(memory, default, [.. threads], out states, a => Explains(history, a.Answers, new int[history.Count], [], signalled: false)
            ? null : "no order of the calls explains the answers");

        Instruction[] Signal()
        {
            var b = new ProgramBuilder();
            b.Write("signal", Order.Release, _ => signal, _ => 1, _ => new Outcome(Outcome.Done, default));
            return b.Build();
        }

        Instruction[] Await()
        {
            var b = new ProgramBuilder();
            b.Read("await", Order.Acquire, _ => signal, (r, v) => v == 0 ? b.To("await", r) : new Outcome(Outcome.Done, default));
            return b.Build();
        }
    }

    /// <summary>Whether the calls left can be put in an order that gives their answers.</summary>
    private static bool Explains(List<(char Call, int Number)[]> history, ulong answers, int[] done, int[] queue, bool signalled)
    {
        bool finished = true;
        for (int i = 0; i < history.Count; i++)
        {
            if (done[i] == history[i].Length)
            {
                continue;
            }

            finished = false;
            (char call, int number) = history[i][done[i]];
            int answer = number == 0 ? 0 : (int)(answers >> (4 * (number - 1)) & 15) - 1;
            int front = queue.Length == 0 ? 0 : queue[0];
            bool fits = call switch
            {
                'O' or 'K' => answer == front,
                'E' => answer == (front == 0 ? 0 : 1),
                '?' => signalled,
                _ => true,
            };
            if (!fits)
            {
                continue;
            }

            int[] next = [.. done];
            next[i]++;
            int[] left = call == 'U' ? [.. queue, number] : call == 'O' && queue.Length > 0 ? queue[1..] : queue;
            if (Explains(history, answers, next, left, signalled || call == '!'))
            {
                return true;
            }
        }

        return finished;
    }
}
