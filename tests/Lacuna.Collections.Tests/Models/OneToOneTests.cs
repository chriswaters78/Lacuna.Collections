using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.BoundedQueuePrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that <see cref="LockFreeBoundedQueue{T}"/> with one producer and one consumer can reach, with one more
/// thread that peeks, reads <c>IsEmpty</c> and reads <c>Count</c>, all without end. Steps interleave and are not reordered.
/// </summary>
/// <remarks>
/// That thread writes nothing, so it can't affect the others, and any number of them would each see what one can. So
/// for each capacity this is every case, not a sample.
/// </remarks>
public class OneToOneTests(ITestOutputHelper output)
{
    /// <summary>What one of the three threads is doing: which call, its next step (or idle), and what it remembers.</summary>
    private readonly record struct Call(int Operation, int Step, Registers Registers)
    {
        public static readonly Call Idle = new(0, Outcome.Done, default);
    }

    private sealed record State(int[] Memory, Abstract Queue, Call[] Calls);

    private const int Producer = 0;
    private const int Consumer = 1;
    private const int Observer = 2;

    [Theory]
    [InlineData(1, true, 2)]
    [InlineData(1, false, 2)]
    [InlineData(2, true, 3)]
    [InlineData(2, false, 3)]
    [InlineData(3, true, 2)]
    [InlineData(3, true, 4)]
    [InlineData(3, false, 4)]
    [InlineData(4, true, 3)]
    public void EveryReachableState_IsRight(int capacity, bool clears, int rangeLength)
    {
        string? failure = Explore(new BoundedQueuePrograms(capacity, clears, rangeLength), clears, out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData("NoClearingMark", 1, "a peek returned a torn, cleared")]
    [InlineData("HeadBeforeFree", 2, "\"empty\" when it wasn't")]
    [InlineData("RangeFreesHeadFirst", 2, "")]
    [InlineData("PeekWithoutStamp", 1, "a peek returned a torn, cleared")]
    [InlineData("TailAfterPublish", 1, "Count ")]
    public void APlantedBug_IsFound(string change, int capacity, string expected)
    {
        string? failure = Explore(new BoundedQueuePrograms(capacity, clears: true, change: Enum.Parse<Change>(change)), clears: null, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains(expected, failure);
    }

    /// <summary>
    /// A change that makes no answer wrong: the stamp alone tells a peek its item is whole (the default mode needs the head
    /// instead).
    /// </summary>
    [Fact]
    public void AHarmlessChange_IsNotReported()
    {
        string? failure = Explore(new BoundedQueuePrograms(2, clears: true, change: Change.PeekWithoutHead), clears: null, out _);
        Assert.True(failure is null, failure);
    }

    /// <param name="programs">The queue.</param>
    /// <param name="clears">Whether it clears items; <see langword="null"/> to check only answers, not the invariant.</param>
    /// <param name="summary">What was covered.</param>
    private static string? Explore(BoundedQueuePrograms programs, bool? clears, out string summary)
    {
        Instruction[][][] operations =
        [
            [programs.SingleEnqueue],
            [programs.SingleDequeue, programs.SingleRange],
            [programs.SinglePeek, programs.SingleIsEmpty, programs.Count],
        ];
        int start = BoundedQueuePrograms.HeadLap * programs.Lap;
        var first = new State(
            programs.InitialMemory(),
            new Abstract { Front = start, Back = start, Instants = true },
            [Call.Idle, Call.Idle, Call.Idle]);
        var from = new Dictionary<string, (State? From, string Step)> { [Key(first)] = (null, "start") };
        var queue = new Queue<State>();
        queue.Enqueue(first);
        var stepped = new HashSet<Instruction>();
        int waiting = 0;
        summary = "";

        while (queue.TryDequeue(out State? state))
        {
            if (clears is { } clearing && Broken(programs, state, clearing, operations) is { } broken)
            {
                return broken + Trace(from, state);
            }

            for (int thread = 0; thread < 3; thread++)
            {
                Call call = state.Calls[thread];
                if (call.Step == Outcome.Done)
                {
                    for (int operation = 0; operation < operations[thread].Length; operation++)
                    {
                        Visit(state, state with { Calls = With(state.Calls, thread, new Call(operation, 0, default)) }, "a call begins");
                    }

                    continue;
                }

                Instruction step = operations[thread][call.Operation][call.Step];
                stepped.Add(step);
                (State next, string? wrong) = Take(state, thread, step);
                if (wrong is not null)
                {
                    return $"{wrong}, at \"{step.Name}\"{Trace(from, state)}";
                }

                Call after = next.Calls[thread];
                if (thread != Observer && after.Step != Outcome.Done && after.Step <= call.Step
                    && after.Registers.N <= call.Registers.N && after.Registers.X <= call.Registers.X)
                {
                    return $"\"{step.Name}\" goes back, so the call may never end{Trace(from, state)}";
                }

                if (thread == Observer && !FinishesAlone(state))
                {
                    // Only the consumer can hold it up, while it is between marking the slot and moving the head.
                    waiting++;
                    Call consumer = state.Calls[Consumer];
                    if (consumer.Step == Outcome.Done
                        || operations[Consumer][consumer.Operation][consumer.Step].Name is not ("clear barrier" or "clear half 0" or "clear half 1" or "free" or "move head"))
                    {
                        return $"\"{step.Name}\" waits, but not for the consumer{Trace(from, state)}";
                    }
                }

                Visit(state, next, $"{(thread == Producer ? "producer" : thread == Consumer ? "consumer" : "observer")}: {step.Name}");
            }
        }

        int steps = operations.Sum(role => role.Sum(operation => operation.Length));
        summary = $"{from.Count:N0} states, {stepped.Count} of {steps} steps taken, an observer waiting in {waiting:N0}.";
        return null;

        void Visit(State before, State after, string step)
        {
            after = Normalize(programs, after);
            if (from.TryAdd(Key(after), (before, step)))
            {
                queue.Enqueue(after);
            }
        }

        (State Next, string? Wrong) Take(State state, int thread, Instruction step)
        {
            Call call = state.Calls[thread];
            int[] memory = state.Memory;
            int value = 0;
            if (step.Access == Access.Read)
            {
                value = memory[step.Location(call.Registers)];
            }
            else if (step.Access == Access.Write)
            {
                memory = [.. memory];
                memory[step.Location(call.Registers)] = step.Value(call.Registers);
            }

            Abstract abstractQueue = state.Queue;
            Outcome outcome = step.After(call.Registers, value, ref abstractQueue);
            Call next = outcome.Next == Outcome.Done ? Call.Idle : call with { Step = outcome.Next, Registers = outcome.Registers };
            return (new State(memory, abstractQueue, With(state.Calls, thread, next)), outcome.Wrong);
        }

        bool FinishesAlone(State state)
        {
            for (int i = 0; i < 24 && state.Calls[Observer].Step != Outcome.Done; i++)
            {
                Call call = state.Calls[Observer];
                (state, _) = Take(state, Observer, operations[Observer][call.Operation][call.Step]);
            }

            return state.Calls[Observer].Step == Outcome.Done;
        }
    }

    /// <summary>The invariant (see the document): what is wrong, or null.</summary>
    private static string? Broken(BoundedQueuePrograms programs, State state, bool clears, Instruction[][][] operations)
    {
        int length = programs.Length(state.Queue);
        if (length < 0 || length > programs.Capacity)
        {
            return $"I1: the length is {length}";
        }

        Call producer = state.Calls[Producer];
        Call consumer = state.Calls[Consumer];
        string producing = producer.Step == Outcome.Done ? "" : operations[Producer][producer.Operation][producer.Step].Name;
        string consuming = consumer.Step == Outcome.Done ? "" : operations[Consumer][consumer.Operation][consumer.Step].Name;
        int tail = state.Memory[BoundedQueuePrograms.Tail];
        int head = state.Memory[BoundedQueuePrograms.Head];
        bool adding = producing is "barrier" or "write half 0" or "write half 1" or "publish";
        if (tail != (adding ? programs.Next(state.Queue.Back) : state.Queue.Back))
        {
            return "I2: the tail isn't the back, or one past it during an enqueue";
        }

        if (state.Queue.Front != (consuming == "move head" ? programs.Advance(head, consumer.Registers.N) : head))
        {
            return "I3: the head isn't the front";
        }

        bool taking = consuming is "mark" or "clear barrier" or "clear half 0" or "clear half 1" or "free"
            || consuming.StartsWith("take", StringComparison.Ordinal) || consuming.Contains("later", StringComparison.Ordinal);
        int p = state.Queue.Front;
        for (int j = 0; j < programs.Capacity; j++, p = programs.Next(p))
        {
            int stamp = state.Memory[programs.Stamp(p)];
            (int half0, int half1) = (state.Memory[programs.Stamp(p) + 1], state.Memory[programs.Stamp(p) + 2]);
            bool batch = taking && j < consumer.Registers.N;
            bool ok = j >= length
                ? stamp == p && (!clears || (half0 == 0 && half1 == 0) || (producing is "write half 1" or "publish" && p == state.Queue.Back))
                : (stamp == p + 1 && ((half0 == p && half1 == p) || (batch && j > 0)))
                    || (batch && j == 0 && stamp == BoundedQueuePrograms.Clearing(p))
                    || (batch && j > 0 && stamp == p + programs.Lap);
            if (!ok)
            {
                return $"I4: position {p} has stamp {stamp} and item {half0}/{half1}";
            }
        }

        return null;
    }

    private static Call[] With(Call[] calls, int thread, Call call)
    {
        Call[] copy = [.. calls];
        copy[thread] = call;
        return copy;
    }

    /// <summary>As <see cref="BoundedQueueModel.Normalize"/>: shifts positions down so that the states are finite.</summary>
    private static State Normalize(BoundedQueuePrograms programs, State state)
    {
        int lap = programs.Lap;
        if (state.Memory[BoundedQueuePrograms.Head] / lap <= BoundedQueuePrograms.HeadLap)
        {
            return state;
        }

        // A stamp that marks a slot being cleared is a position made negative.
        int[] memory = [.. state.Memory.Select(value => value > 0 ? Math.Max(0, value - lap) : Math.Min(0, value + lap))];
        Call[] calls = [.. state.Calls.Select(call =>
            call.Registers.P >= lap ? call with { Registers = call.Registers with { P = call.Registers.P - lap } } : call)];
        return new State(memory, state.Queue with { Front = state.Queue.Front - lap, Back = state.Queue.Back - lap }, calls);
    }

    private static string Key(State state)
    {
        var key = new System.Text.StringBuilder();
        foreach (int value in state.Memory)
        {
            key.Append((char)(value + 1000));
        }

        key.Append((char)state.Queue.Front).Append((char)state.Queue.Back);
        foreach (Call call in state.Calls)
        {
            key.Append((char)call.Operation).Append((char)(call.Step + 1)).Append((char)call.Registers.P)
                .Append((char)call.Registers.N).Append((char)call.Registers.X);
        }

        return key.ToString();
    }

    private static string Trace(Dictionary<string, (State? From, string Step)> from, State last)
    {
        var lines = new List<string>();
        for (State? state = last; state is not null;)
        {
            (State? before, string step) = from[Key(state)];
            lines.Add($"{step,-32} [{string.Join(" ", state.Memory)}]");
            state = before;
        }

        lines.Reverse();
        return Environment.NewLine + string.Join(Environment.NewLine, lines);
    }
}
