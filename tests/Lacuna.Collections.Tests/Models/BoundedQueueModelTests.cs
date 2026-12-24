using Xunit.Abstractions;
using Local = Lacuna.Collections.Tests.Models.BoundedQueueModel.Local;
using Pc = Lacuna.Collections.Tests.Models.BoundedQueueModel.Pc;
using Phase = Lacuna.Collections.Tests.Models.BoundedQueueModel.Phase;
using Plant = Lacuna.Collections.Tests.Models.BoundedQueueModel.Plant;
using Shared = Lacuna.Collections.Tests.Models.BoundedQueueModel.Shared;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// The invariant of <see cref="BoundedQueueModel"/> is inductive: from every state that satisfies it, reachable or not,
/// every step of any thread leads to one that does, with a right answer.
/// </summary>
/// <remarks>
/// The invariant is a condition on shared memory, one on each thread, and one on each pair of threads. A step changes
/// shared memory and one thread, so it can break only the shared part, that thread's, another thread's, or that thread's
/// pair with another. Two threads show all of those, so checking every pair covers any number of threads. Positions
/// matter only by their differences, so it covers any number of operations too.
/// </remarks>
public class BoundedQueueInductionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, true, 2)]
    [InlineData(1, false, 2)]
    [InlineData(2, true, 1)]
    [InlineData(2, true, 3)]
    [InlineData(2, false, 3)]
    [InlineData(3, true, 2)]
    [InlineData(3, true, 4)]
    [InlineData(3, false, 4)]
    public void EveryStep_KeepsTheInvariant_WhateverOtherThreadsDo(int capacity, bool clears, int rangeLength)
    {
        string? failure = Check(new BoundedQueueModel(capacity, clears, rangeLength), out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>The check has teeth: with a bug planted, some step breaks the invariant or gives a wrong answer.</summary>
    [Theory]
    [InlineData("EmptyWithoutTail", 2)]
    [InlineData("FullWithoutHead", 2)]
    [InlineData("PublishBeforeWrite", 2)]
    [InlineData("FreeBeforeClear", 2)]
    [InlineData("ClaimWithoutStamp", 2)]
    [InlineData("PeekWithoutHead", 2)]
    [InlineData("NoRoomBetweenLaps", 1)]
    public void APlantedBug_BreaksTheInduction(string plant, int capacity)
    {
        string? failure = Check(new BoundedQueueModel(capacity, plant: Enum.Parse<Plant>(plant)), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    private static string? Check(BoundedQueueModel model, out string summary)
    {
        summary = "";
        int capacity = model.Capacity;
        var locals = Locals(model);
        var holding = new List<Local>();
        var after = new Shared(capacity);
        var stepped = new HashSet<Pc>();
        long states = 0;
        long steps = 0;
        long pairs = 0;

        foreach (Shared s in SharedStates(model))
        {
            states++;
            if (model.CheckShared(s) is { } unsound)
            {
                return $"a state that should satisfy the invariant doesn't: {unsound}";
            }

            holding.Clear();
            foreach (Local t in locals)
            {
                if (model.CheckLocal(s, t))
                {
                    holding.Add(t);
                }
            }

            foreach (Local t in holding)
            {
                if (t.Pc == Pc.Idle)
                {
                    continue;
                }

                steps++;
                stepped.Add(t.Pc);
                bool onlyReads = BoundedQueueModel.OnlyReads(s, t);
                after.CopyFrom(s);
                Local next = t;
                string? wrong = model.Step(after, ref next);
                wrong ??= model.CheckLocal(after, next) ? null : "the thread's own part broke";
                if (!onlyReads)     // otherwise shared memory is as it was, and the step claimed nothing
                {
                    wrong ??= model.CheckShared(after);
                }

                if (wrong is not null)
                {
                    return $"{wrong}: {t} -> {next}";
                }

                if (onlyReads)
                {
                    continue;
                }

                foreach (Local u in holding)
                {
                    if (model.CheckPair(t, u))
                    {
                        pairs++;
                        if (!model.CheckLocal(after, u) || !model.CheckPair(next, u))
                        {
                            return $"another thread's part broke: {t} -> {next}, beside {u}";
                        }
                    }
                }
            }
        }

        // Every step but Idle must have been tried, but for clearing when items aren't cleared.
        int expected = Enum.GetValues<Pc>().Length - 1;
        summary = $"{states:N0} shared states, {steps:N0} steps, {pairs:N0} pairs of threads.";
        return stepped.Count == expected ? null : $"only {stepped.Count} of {expected} kinds of step were tried";
    }

    /// <summary>The first state satisfies the invariant, and so does a thread with nothing to do.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheEmptyQueue_SatisfiesTheInvariant(int capacity)
    {
        var model = new BoundedQueueModel(capacity);
        Assert.Null(model.CheckShared(model.Initial()));
        Assert.True(model.CheckLocal(model.Initial(), default));
        Assert.Equal(0, model.Length(model.Initial()));
    }

    /// <summary>Everything a thread could remember, wherever it is: filtered by the invariant for each shared state.</summary>
    private static List<Local> Locals(BoundedQueueModel model)
    {
        var locals = new List<Local>();
        int maxReady = Math.Max(model.RangeLength, model.Capacity);
        foreach (Pc pc in Enum.GetValues<Pc>())
        {
            for (int p = 0; p < 4 * model.Lap; p++)
            {
                if (model.Index(p) >= model.Capacity)
                {
                    continue;
                }

                for (int ready = 0; ready <= maxReady; ready++)
                {
                    // Only a range that hasn't filled its span goes on counting.
                    if (pc == Pc.RangeCount && ready >= model.RangeLength)
                    {
                        continue;
                    }

                    // A thread remembers a count only at these steps, and whether its item is whole only in a peek.
                    bool counts = BoundedQueueModel.IsTaking(pc) || pc is Pc.RangeCount or Pc.RangeClaim or Pc.CountReadTail;
                    if (ready > 0 && !counts)
                    {
                        break;
                    }

                    locals.Add(new Local(pc, p, ready));
                    if (pc is Pc.PeekRead1 or Pc.PeekStampAgain or Pc.PeekHeadAgain)
                    {
                        locals.Add(new Local(pc, p, ready, Good: false));
                    }
                }
            }
        }

        return locals;
    }

    /// <summary>
    /// Every shared state that satisfies the invariant, with the head in lap 2. A half whose value the invariant leaves
    /// open is cleared, this lap's or the last lap's: no step tells any other wrong value from a cleared one.
    /// </summary>
    private static IEnumerable<Shared> SharedStates(BoundedQueueModel model)
    {
        int start = model.Initial().Head;
        for (int h = 0; h < model.Capacity; h++)
        {
            for (int length = 0; length <= model.Capacity; length++)
            {
                var s = new Shared(model.Capacity) { Head = start + h };
                s.Tail = model.Advance(s.Head, length);
                foreach (Shared filled in Fill(model, s, 0, s.Head, length))
                {
                    yield return filled;
                }
            }
        }
    }

    private static IEnumerable<Shared> Fill(BoundedQueueModel model, Shared s, int j, int p, int length)
    {
        if (j == model.Capacity)
        {
            yield return s;
            yield break;
        }

        int i = model.Index(p);
        bool inUse = j < length;
        foreach (Phase phase in inUse ? [Phase.Writing, Phase.Full] : new[] { Phase.Free, Phase.Reading })
        {
            int[] halves = phase == Phase.Full ? [p]
                : phase == Phase.Free && model.Clears ? [0]
                : [0, p, p - model.Lap];
            foreach (int half0 in halves)
            {
                foreach (int half1 in halves)
                {
                    s.Phase[i] = phase;
                    s.Stamp[i] = phase switch { Phase.Full => p + 1, Phase.Reading => p - model.Lap + 1, _ => p };
                    s.Half0[i] = half0;
                    s.Half1[i] = half1;
                    foreach (Shared filled in Fill(model, s, j + 1, model.Next(p), length))
                    {
                        yield return filled;
                    }
                }
            }
        }
    }
}

/// <summary>
/// Every state the model can reach from an empty queue with a few threads, each starting any operation whenever it is
/// idle, without end. It confirms the invariant from the other direction, shows that the invariant isn't satisfied only
/// by impossible states, checks progress, and finds planted bugs.
/// </summary>
/// <remarks>
/// At most one thread only reads: such a thread can't affect the others, so a second one would show nothing new.
/// </remarks>
public class BoundedQueueReachabilityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, true)]
    public void EveryReachableState_IsRight_AndNoCallIsStuck(int capacity, int writers, bool clears)
    {
        var model = new BoundedQueueModel(capacity, clears);
        Result result = Explore(model, writers, checkInvariant: true, checkProgress: true);
        output.WriteLine($"{result.States:N0} states; a call running alone took at most {result.LongestAlone} steps.");
        Assert.True(result.Failure is null, result.Failure);

        // Every step happens, but for clearing when items aren't cleared. A slot can be in any phase.
        Assert.Equal(Enum.GetValues<Pc>().Length - (clears ? 0 : 2), result.Reached.Count);
        Assert.Equal(4, result.Phases.Count);
    }

    [Theory]
    [InlineData("EmptyWithoutTail", 2, "empty")]
    [InlineData("FullWithoutHead", 2, "full")]
    [InlineData("PublishBeforeWrite", 1, "wrong or cleared item")]
    [InlineData("FreeBeforeClear", 1, "wrong or cleared item")]
    [InlineData("ClaimWithoutStamp", 1, "full queue")]
    [InlineData("PeekWithoutHead", 1, "torn or cleared")]
    [InlineData("NoRoomBetweenLaps", 1, "full queue")]
    public void APlantedBug_IsFound(string plant, int capacity, string expected)
    {
        var model = new BoundedQueueModel(capacity, plant: Enum.Parse<Plant>(plant));
        Result result = Explore(model, writers: 2, checkInvariant: false, checkProgress: true);
        Assert.NotNull(result.Failure);
        output.WriteLine(result.Failure);
        Assert.Contains(expected, result.Failure);
    }

    /// <summary>By default the head alone tells a peek its item is whole. Only the one-to-one mode needs the stamp too.</summary>
    [Fact]
    public void APeek_NeedsNoSecondLookAtTheStamp_ByDefault()
    {
        var model = new BoundedQueueModel(2, plant: Plant.PeekWithoutStamp);
        Result result = Explore(model, writers: 2, checkInvariant: true, checkProgress: false);
        Assert.True(result.Failure is null, result.Failure);
    }

    private sealed record Result(int States, HashSet<Pc> Reached, HashSet<Phase> Phases, int LongestAlone, string? Failure);

    private static Result Explore(BoundedQueueModel model, int writers, bool checkInvariant, bool checkProgress)
    {
        int threads = writers + 1;
        var start = new Local[threads];
        UInt128 first = model.Encode(model.Initial(), start);
        var from = new Dictionary<UInt128, UInt128> { [first] = first };
        var queue = new Queue<UInt128>();
        queue.Enqueue(first);
        var reached = new HashSet<Pc>();
        var phases = new HashSet<Phase>();
        int longest = 0;

        var s = new Shared(model.Capacity);
        var locals = new Local[threads];
        var after = new Shared(model.Capacity);
        var next = new Local[threads];
        while (queue.TryDequeue(out UInt128 code))
        {
            model.Decode(code, s, locals);
            int reading = 0;
            foreach (Local t in locals)
            {
                reached.Add(t.Pc);
                reading += t.Pc >= Pc.PeekReadHead ? 1 : 0;
            }

            foreach (Phase phase in s.Phase)
            {
                phases.Add(phase);
            }

            if (checkInvariant && Broken(model, s, locals) is { } broken)
            {
                return Failed(broken);
            }

            for (int i = 0; i < threads; i++)
            {
                if (i > 0 && locals[i] == locals[i - 1])
                {
                    continue;       // the same step as the thread before it, which is the same thread to the model
                }

                if (locals[i].Pc == Pc.Idle)
                {
                    int busyWriters = locals.Count(t => t.Pc is > Pc.Idle and < Pc.PeekReadHead);
                    foreach (Pc operation in busyWriters < writers ? BoundedQueueModel.Writers : [])
                    {
                        Visit(i, new Local(operation));
                    }

                    foreach (Pc operation in reading == 0 ? BoundedQueueModel.Readers : [])
                    {
                        Visit(i, new Local(operation));
                    }

                    continue;
                }

                after.CopyFrom(s);
                Local moved = locals[i];
                if (model.Step(after, ref moved) is { } wrong)
                {
                    return Failed($"{wrong}, at {locals[i]}");
                }

                Visit(i, moved);

                if (checkProgress)
                {
                    int alone = RunAlone(model, s, locals, i);
                    if (alone < 0)
                    {
                        return Failed($"{locals[i]} never finishes alone, and waits for nobody");
                    }

                    longest = Math.Max(longest, alone);
                }
            }

            void Visit(int thread, Local moved)
            {
                if (moved.Pc < Pc.Idle)
                {
                    return;
                }

                if (locals[thread].Pc == Pc.Idle)
                {
                    after.CopyFrom(s);
                }

                locals.CopyTo(next, 0);
                next[thread] = moved;
                model.Normalize(after, next);
                UInt128 to = model.Encode(after, next);
                if (from.TryAdd(to, code))
                {
                    queue.Enqueue(to);
                }
            }

            Result Failed(string message) =>
                new(from.Count, reached, phases, longest, message + Environment.NewLine + Trace(model, from, first, code, threads));
        }

        return new(from.Count, reached, phases, longest, null);
    }

    private static string? Broken(BoundedQueueModel model, Shared s, Local[] locals)
    {
        if (model.CheckShared(s) is { } wrong)
        {
            return wrong;
        }

        int claimed = 0;
        for (int i = 0; i < locals.Length; i++)
        {
            if (!model.CheckLocal(s, locals[i]))
            {
                return $"L: {locals[i]}";
            }

            claimed += BoundedQueueModel.IsWriting(locals[i].Pc) ? 1 : BoundedQueueModel.IsTaking(locals[i].Pc) ? locals[i].Ready : 0;
            for (int j = 0; j < i; j++)
            {
                if (!model.CheckPair(locals[i], locals[j]))
                {
                    return $"D: {locals[i]} and {locals[j]}";
                }
            }
        }

        // Someone is working on every slot that is neither free nor full, so a wait for one always ends.
        int busy = s.Phase.Count(phase => phase is Phase.Writing or Phase.Reading);
        return busy == claimed ? null : $"O: {busy} slots in use by {claimed} claims";
    }

    /// <summary>
    /// Runs one thread with the others stopped: how many steps its call takes, 0 if it waits for a slot another thread
    /// has claimed, or -1 if it never ends though it waits for nobody.
    /// </summary>
    private static int RunAlone(BoundedQueueModel model, Shared s, Local[] locals, int thread)
    {
        var shared = new Shared(model.Capacity);
        shared.CopyFrom(s);
        Local t = locals[thread];
        const int Limit = 60;
        int slot = model.Index(t.Pos);
        for (int steps = 1; steps <= Limit; steps++)
        {
            slot = t.Pos > 0 ? model.Index(t.Pos) : slot;      // a call that starts again forgets its position
            if (model.Step(shared, ref t) is not null)
            {
                return steps;       // a wrong answer: reported where it is reached
            }

            if (t.Pc == Pc.Idle)
            {
                return steps;
            }
        }

        // It is going round. Whatever it reads, it must be the slot at the head or the tail, and claimed by another.
        for (int i = 0; i < locals.Length; i++)
        {
            Local other = locals[i];
            int count = BoundedQueueModel.IsWriting(other.Pc) ? 1 : BoundedQueueModel.IsTaking(other.Pc) ? other.Ready : 0;
            for (int j = 0, p = other.Pos; i != thread && j < count; j++, p = model.Next(p))
            {
                if (model.Index(p) == slot)
                {
                    return 0;
                }
            }
        }

        return -1;
    }

    private static string Trace(BoundedQueueModel model, Dictionary<UInt128, UInt128> from, UInt128 first, UInt128 last, int threads)
    {
        var lines = new List<string>();
        var s = new Shared(model.Capacity);
        var locals = new Local[threads];
        for (UInt128 code = last; ; code = from[code])
        {
            model.Decode(code, s, locals);
            string slots = string.Join(" ", Enumerable.Range(0, model.Capacity).Select(i => $"[{s.Phase[i]} stamp {s.Stamp[i]} item {s.Half0[i]}/{s.Half1[i]}]"));
            lines.Add($"head {s.Head} tail {s.Tail} {slots}  {string.Join(", ", locals.Where(t => t.Pc != Pc.Idle).Select(t => $"{t.Pc}@{t.Pos}"))}");
            if (code == first)
            {
                break;
            }
        }

        lines.Reverse();
        return string.Join(Environment.NewLine, lines);
    }
}
