using System.Security.Cryptography;
using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.CounterPrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that a few calls to the striped counter can reach, in every order. Each add has an amount of its own, a power
/// of two, so a total says which adds it has.
/// </summary>
public class CounterReachabilityTests(ITestOutputHelper output)
{
    /// <param name="calls">
    /// A word for each thread, a letter for each call: A add, S subtract, T total (<c>Sum</c>), U upper bound.
    /// </param>
    /// <param name="cells">The cells in an array: the processors, rounded up to a power of two.</param>
    [Theory]
    [InlineData("AS AS U", 1)]
    [InlineData("AS AS T", 1)]
    [InlineData("AS AS U", 2)]
    [InlineData("AS AS T", 2)]
    [InlineData("AS SA TU", 2)]
    [InlineData("A A S U", 2)]
    [InlineData("AA AA T", 2)]
    [InlineData("A A A A", 2)]
    [InlineData("AS A U", 4)]
    [InlineData("A A A", 4)]
    public void EveryReachableState_IsRight(string calls, int cells)
    {
        string? failure = Explore(calls, cells, Change.None, out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData(nameof(Change.LoserKeepsItsArray), "A A A", 2, "isn't in use")]
    [InlineData(nameof(Change.ForgetTheLost), "A A", 2, "returned without adding")]
    [InlineData(nameof(Change.AddTwiceIfShared), "A S", 2, "added more than once")]
    [InlineData(nameof(Change.DoublePastTheEnd), "AA AA", 2, "the mask is wrong")]
    [InlineData(nameof(Change.AddedFirst), "AS U", 2, "below every value")]
    public void APlantedBug_IsFound(string change, string calls, int cells, string expected)
    {
        string? failure = Explore(calls, cells, Enum.Parse<Change>(change), out _);
        output.WriteLine(failure ?? "Nothing was found.");
        Assert.Contains(expected, failure);
    }

    /// <summary>Things that look needed, but that no answer depends on.</summary>
    [Theory]
    [InlineData(nameof(Change.LookOnce), "AS AS U", 2)]
    [InlineData(nameof(Change.LookOnce), "A A S U", 2)]
    [InlineData(nameof(Change.MaskLast), "AS AS U", 2)]
    public void AHarmlessChange_IsNotReported(string change, string calls, int cells)
    {
        string? failure = Explore(calls, cells, Enum.Parse<Change>(change), out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    /// <summary>Where a thread is. A reading remembers what it began with, and the least value there has been since.</summary>
    private readonly record struct Place(int Call, int Step, Registers R, bool Begun, int Added, int Subtracted, int Least);

    private sealed record State(int[] Memory, Place[] Threads);

    private sealed record Operation(char Letter, int Amount, Instruction[] Steps);

    internal static string? Explore(string calls, int cells, Change change, out int states)
    {
        string[] words = calls.Split(' ');
        var programs = new CounterPrograms(cells, words.Length, change);
        int amount = 1;
        Operation[][] threads = [.. words.Select((word, i) => word.Select(letter => letter switch
        {
            'A' or 'S' => Adding(letter, i + 1),
            'T' => new Operation(letter, 0, programs.Sum()),
            _ => new Operation(letter, 0, programs.UpperBound()),
        }).ToArray())];

        var from = new Dictionary<UInt128, (UInt128 From, string Step)>();
        var pending = new Stack<(State State, UInt128 Key)>();
        var first = new State(new int[programs.Locations], new Place[threads.Length]);
        UInt128 start = Key(first);
        from.Add(start, default);
        pending.Push((first, start));
        string? failure = null;
        while (failure is null && pending.TryPop(out (State State, UInt128 Key) at))
        {
            for (int i = 0; i < threads.Length && failure is null; i++)
            {
                Place place = at.State.Threads[i];
                if (place.Call == threads[i].Length)
                {
                    continue;
                }

                Instruction step = threads[i][place.Call].Steps[place.Step];
                int picks = step.Access == Access.Choose ? step.Value(place.R) : 1;
                for (int pick = 0; pick < picks && failure is null; pick++)
                {
                    failure = Take(at.State, i, step, pick, out State next, out int seen);
                    string line = $"thread {i} {threads[i][place.Call].Letter}: {step.Name} = {seen}";
                    UInt128 key = Key(next);
                    if (failure is not null)
                    {
                        failure += Trace(at.Key) + Environment.NewLine + line;
                    }
                    else if (from.TryAdd(key, (at.Key, line)))
                    {
                        pending.Push((next, key));
                    }
                }
            }
        }

        states = from.Count;
        return failure;

        Operation Adding(char letter, int own)
        {
            var operation = new Operation(letter, amount, programs.Add(letter == 'A' ? CounterPrograms.Added : CounterPrograms.Subtracted, amount, own));
            amount *= 2;
            return operation;
        }

        string? Take(State state, int i, Instruction step, int pick, out State next, out int seen)
        {
            int[] memory = [.. state.Memory];
            Place[] places = [.. state.Threads];
            next = new State(memory, places);
            Place place = places[i];
            Operation operation = threads[i][place.Call];
            bool reads = operation.Amount == 0;
            if (reads && !place.Begun)
            {
                int added = programs.Sum(memory, CounterPrograms.Added);
                int subtracted = programs.Sum(memory, CounterPrograms.Subtracted);
                place = place with { Begun = true, Added = added, Subtracted = subtracted, Least = added - subtracted };
            }

            Outcome outcome = CounterModel.Do(step, place.R, memory, pick, out seen);
            bool done = outcome.Next == Outcome.Done;
            places[i] = done ? new Place(place.Call + 1, 0, default, false, 0, 0, 0) : place with { Step = outcome.Next, R = outcome.Registers };
            if ((outcome.Wrong ?? programs.Broken(memory) ?? WrongTotals(memory, places)) is { } wrong)
            {
                return wrong;
            }

            int nowAdded = programs.Sum(memory, CounterPrograms.Added);
            int nowSubtracted = programs.Sum(memory, CounterPrograms.Subtracted);
            for (int t = 0; t < places.Length; t++)
            {
                if (places[t].Begun)
                {
                    places[t] = places[t] with { Least = Math.Min(places[t].Least, nowAdded - nowSubtracted) };
                }
            }

            if (!done || !reads)
            {
                return null;
            }

            int result = outcome.Registers.X;
            return result > nowAdded - place.Subtracted ? $"the answer, {result}, is too high by more than was changed meanwhile"
                : operation.Letter == 'T' && result < place.Added - nowSubtracted ? $"the sum, {result}, is too low by more than was changed meanwhile"
                : operation.Letter == 'U' && result < Math.Min(place.Least, nowAdded - nowSubtracted) ? $"the bound, {result}, is below every value during the call"
                : null;
        }

        // Every add that has returned is in the totals once, and nothing is that hasn't begun.
        string? WrongTotals(int[] memory, Place[] places)
        {
            foreach ((char letter, int kind) in new[] { ('A', CounterPrograms.Added), ('S', CounterPrograms.Subtracted) })
            {
                int total = programs.Sum(memory, kind);
                int must = 0;
                int may = 0;
                for (int t = 0; t < places.Length; t++)
                {
                    for (int c = 0; c < threads[t].Length; c++)
                    {
                        Operation operation = threads[t][c];
                        if (operation.Letter != letter || c > places[t].Call)
                        {
                            continue;
                        }

                        may |= operation.Amount;
                        must |= c < places[t].Call || CounterPrograms.HasTakenEffect(operation.Steps[places[t].Step].Name, places[t].R) ? operation.Amount : 0;
                    }
                }

                if ((total & must) != must)
                {
                    return "an add returned without adding";
                }

                if ((total & ~may) != 0 || total != must)
                {
                    return "something was added more than once, or before its step";
                }
            }

            return null;
        }

        string Trace(UInt128 last)
        {
            var lines = new List<string>();
            for (UInt128 key = last; key != start; key = from[key].From)
            {
                lines.Add(from[key].Step);
            }

            lines.Reverse();
            return Environment.NewLine + string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>Half of a SHA-256 of the whole state, which stands for it.</summary>
    private static UInt128 Key(State state)
    {
        Span<byte> buffer = stackalloc byte[512];
        int at = 0;
        foreach (int value in state.Memory)
        {
            buffer[at++] = checked((byte)value);
        }

        foreach (Place p in state.Threads)
        {
            foreach (int value in (ReadOnlySpan<int>)[p.Call, p.Step, p.R.P, p.R.N, p.R.X, p.R.Q, p.R.R, p.Begun ? 1 : 0, p.Added, p.Subtracted, p.Least])
            {
                buffer[at++] = (byte)checked((sbyte)value);
            }
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(buffer[..at], hash);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(hash);
    }
}

/// <summary>
/// The counter's invariant, from every state that satisfies it, whether it can be reached or not. Every step of an add or
/// a reading keeps what that thread relies on, and every step of an add keeps what any other thread relies on. That covers
/// any number of threads and calls.
/// </summary>
/// <remarks>
/// The totals before a step are at most <c>limit</c>. Only two things are done with them, comparing one with what it was and
/// adding, so larger ones behave the same.
/// </remarks>
public class CounterInductionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, true)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, false)]
    [InlineData(4, 1, false)]
    public void EveryStep_KeepsTheInvariant_WhateverOtherThreadsDo(int cells, int limit, bool readings)
    {
        string? failure = Check(cells, limit, readings, Change.None, out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData(nameof(Change.LoserKeepsItsArray), 2, "an add at \"install\"")]
    [InlineData(nameof(Change.ForgetTheLost), 2, "an add at \"allocate\"")]
    [InlineData(nameof(Change.AddTwiceIfShared), 2, "an add at \"look again\"")]
    [InlineData(nameof(Change.DoublePastTheEnd), 2, "what \"double\" needs")]
    [InlineData(nameof(Change.AddedFirst), 1, "\"pass 1: ")]
    public void APlantedBug_BreaksTheInduction(string change, int cells, string expected)
    {
        string? failure = Check(cells, 1, true, Enum.Parse<Change>(change), out _);
        output.WriteLine(failure ?? "Nothing was found.");
        Assert.Contains(expected, failure);
    }

    [Fact]
    public void AFreshCounter_SatisfiesTheInvariant()
    {
        var programs = new CounterPrograms(2, 2);
        Assert.Null(programs.Broken(new int[programs.Locations]));
        Assert.True(Relies(programs, programs.Add(CounterPrograms.Added, 1, 1)[0].Name, default, CounterPrograms.Added, 1, new int[programs.Locations]));
    }

    /// <summary>What an add relies on before a step.</summary>
    /// <param name="own">The array it would make.</param>
    private static bool Relies(CounterPrograms programs, string step, Registers r, int kind, int own, int[] m)
    {
        int mask = r.N & 15;
        int cell = r.N >> CounterPrograms.CellShift;
        bool onBase = r.P == 0 && r.N == 0 && m[CounterPrograms.Array] != own;      // nobody else installs its array
        bool onCell = r.P != 0 && r.P == m[CounterPrograms.Array] && programs.IsMask(mask) && cell >= 1 && cell <= mask + 1;
        bool somewhere = onBase || onCell;
        return step switch
        {
            "read cells" => r == default,
            "read mask" => r.P != 0 && r.P == m[CounterPrograms.Array] && r is { N: 0, X: 0, Q: 0, R: 0 },
            "pick a cell" => r.P != 0 && r.P == m[CounterPrograms.Array] && programs.IsMask(r.N) && r is { X: 0, Q: 0, R: 0 },
            "read total" => somewhere && r is { X: 0, Q: 0, R: 0 },
            "read other" => somewhere && r is { Q: 0, R: 0 } && r.X <= Mine(),
            "add" => somewhere && r.R == 0 && r.X <= Mine() && r.Q <= Other(),
            "look again" => somewhere && r.R == 0 && r.X < Mine() && r.Q <= Other(),
            "allocate" or "set mask" => onBase && Collided(),
            "install" => onBase && Collided() && m[CounterPrograms.Mask] >= programs.FirstMask,
            "double" => onCell && Collided() && mask + 1 < programs.Cells,
            "add anyway" => somewhere && r.R == 1 && r.X < Mine() && r.Q <= Other(),
            _ => throw new ArgumentException(step),
        };

        // Another add changed its total (it lost), or its own did (it shared).
        bool Collided() => r.R is 0 or 1 && r.X < Mine() && r.Q <= Other();

        int Mine() => m[programs.Total(r.P, cell, kind)];

        int Other() => m[programs.Total(r.P, cell, 1 - kind)];
    }

    /// <summary>
    /// What a reading has seen. For each total, what it was when the call began, what the call read (0 if it found no cells), and, in
    /// <c>UpperBound</c>, what it was between the passes. -1 is "not yet".
    /// </summary>
    private sealed record Seen(int[] Start, int[] Read, int[] Middle);

    private sealed record Reading(int Step, Registers R, Seen Seen);

    internal static string? Check(int cells, int limit, bool readings, Change change, out string summary)
    {
        // Array 1 is the thread's own, 2 another thread's, and 3 anybody else's.
        var programs = new CounterPrograms(cells, 3, change);
        var adds = new[] { CounterPrograms.Added, CounterPrograms.Subtracted }
            .SelectMany(kind => new[] { 1, 2 }.Select(own => (Kind: kind, Own: own, Steps: programs.Add(kind, 1, own)))).ToArray();
        long shared = 0;
        long steps = 0;
        long pairs = 0;
        string? failure = null;
        foreach (int[] m in SharedStates(programs, limit))
        {
            shared++;
            var after = new Dictionary<string, int[]>();
            foreach ((int kind, int own, Instruction[] program) in adds.Where(a => a.Own == 1))
            {
                foreach ((int step, Registers r) in Adds(programs, program, kind, own, limit, m))
                {
                    string name = program[step].Name;
                    int picks = program[step].Access == Access.Choose ? program[step].Value(r) : 1;
                    for (int pick = 0; pick < picks; pick++)
                    {
                        steps++;
                        int[] memory = [.. m];
                        Outcome outcome = CounterModel.Do(program[step], r, memory, pick, out _);
                        bool before = CounterPrograms.HasTakenEffect(name, r);
                        bool now = outcome.Next == Outcome.Done || CounterPrograms.HasTakenEffect(program[outcome.Next].Name, outcome.Registers);
                        int expected = programs.Sum(m, kind) + (now ? 1 : 0) - (before ? 1 : 0);
                        failure = outcome.Wrong ?? programs.Broken(memory)
                            ?? (programs.Sum(memory, kind) != expected || programs.Sum(memory, 1 - kind) != programs.Sum(m, 1 - kind) ? "the totals don't change just when the add takes effect" : null)
                            ?? (outcome.Next != Outcome.Done && !Relies(programs, program[outcome.Next].Name, outcome.Registers, kind, own, memory) ? $"it can't rely on what \"{program[outcome.Next].Name}\" needs" : null);
                        if (failure is not null)
                        {
                            failure += $": an add at \"{name}\" with {r}, memory {string.Join(" ", m)}";
                            summary = failure;
                            return failure;
                        }

                        after.TryAdd(string.Join(" ", memory), memory);
                    }
                }
            }

            foreach ((int kind, int own, Instruction[] program) in adds.Where(a => a.Own == 2))
            {
                foreach ((int step, Registers r) in Adds(programs, program, kind, own, limit, m))
                {
                    foreach (int[] memory in after.Values)
                    {
                        pairs++;
                        if (!Relies(programs, program[step].Name, r, kind, own, memory))
                        {
                            failure = summary = $"another thread's step breaks what \"{program[step].Name}\" relies on, with {r}, memory {string.Join(" ", m)} then {string.Join(" ", memory)}";
                            return failure;
                        }
                    }
                }
            }

            if (!readings)
            {
                continue;
            }

            foreach (bool bound in new[] { false, true })
            {
                Instruction[] program = bound ? programs.UpperBound() : programs.Sum();
                int[] nothing = [.. Enumerable.Repeat(-1, 2 + (2 * cells))];
                if (!Holds(programs, program, bound, new Reading(0, default, new Seen(Totals(programs, m), nothing, nothing)), m))
                {
                    return failure = summary = $"a reading can't begin with memory {string.Join(" ", m)}";
                }

                foreach (Reading reading in Readings(programs, program, bound, m))
                {
                    steps++;
                    failure = Read(programs, program, bound, reading, m);
                    foreach (int[] memory in after.Values)
                    {
                        pairs++;
                        failure ??= Holds(programs, program, bound, reading, memory) ? null : "another thread's step breaks what a reading relies on";
                    }

                    if (failure is not null)
                    {
                        failure = summary = $"{failure}: \"{program[reading.Step].Name}\" with {reading.R}, memory {string.Join(" ", m)}";
                        return failure;
                    }
                }
            }
        }

        summary = $"{shared:N0} shared states, {steps:N0} steps, {pairs:N0} pairs.";
        return null;
    }

    /// <summary>The totals that count: the base's, then those of the cells in use, or zeros. Even ones were added.</summary>
    private static int[] Totals(CounterPrograms programs, int[] m)
    {
        int[] totals = new int[2 + (2 * programs.Cells)];
        for (int i = 0; i < totals.Length; i++)
        {
            totals[i] = i < 2 ? m[i] : m[CounterPrograms.Array] == 0 ? 0 : m[programs.Total(m[CounterPrograms.Array], i / 2, i % 2)];
        }

        return totals;
    }

    /// <summary>
    /// For each total, whether a reading at a step has read it; and whether an upper bound has made its first pass.
    /// </summary>
    private static (Func<int, bool> HasRead, bool InSecond) Progress(CounterPrograms programs, string step, Registers r, bool bound)
    {
        if (!bound)
        {
            return step switch
            {
                "read base added" => (_ => false, false),
                "read base subtracted" => (i => i == 0, false),
                "look for cells" => (i => i < 2, false),
                "read added" => (i => i < 2 * r.N, false),
                _ => (i => i <= 2 * r.N, false),
            };
        }

        bool second = step.StartsWith("pass 2", StringComparison.Ordinal);
        bool addedFirst = programs.UpperBound()[0].Location(default) == CounterPrograms.Added;
        int first = addedFirst ? CounterPrograms.Added : CounterPrograms.Subtracted;
        int upTo = step.EndsWith("base", StringComparison.Ordinal) ? 0 : step.EndsWith("look for cells", StringComparison.Ordinal) ? 1 : r.N;
        return (i => i % 2 == first ? second || i / 2 < upTo : second && i / 2 < upTo, second);
    }

    /// <summary>What a reading relies on before a step.</summary>
    private static bool Holds(CounterPrograms programs, Instruction[] program, bool bound, Reading reading, int[] m)
    {
        string step = program[reading.Step].Name;
        Registers r = reading.R;
        int[] totals = Totals(programs, m);
        (Func<int, bool> hasRead, bool second) = Progress(programs, step, r, bound);
        bool onCell = step is "read added" or "read subtracted" || step.EndsWith(": cell", StringComparison.Ordinal);
        if (onCell ? r.P == 0 || r.P != m[CounterPrograms.Array] || r.N < 1 || r.N > programs.Cells : r.N != 0 || (r.P != 0 && r.P != m[CounterPrograms.Array]))
        {
            return false;
        }

        int sum = 0;
        for (int i = 0; i < totals.Length; i++)
        {
            (int start, int read, int middle) = (reading.Seen.Start[i], reading.Seen.Read[i], reading.Seen.Middle[i]);
            if (read >= 0 != hasRead(i) || middle >= 0 != second)
            {
                return false;
            }

            if (!Grows(i, reading.Seen) || Math.Max(start, Math.Max(read, middle)) > totals[i])
            {
                return false;
            }

            sum += read < 0 ? 0 : i % 2 == 0 ? read : -read;
        }

        return sum == r.X;
    }

    /// <summary>
    /// Whether a total only grew: from the start of the call, to the first pass, which reads what was subtracted, the middle,
    /// and the second pass, which reads what was added.
    /// </summary>
    private static bool Grows(int i, Seen seen)
    {
        (int start, int read, int middle) = (seen.Start[i], seen.Read[i], seen.Middle[i]);
        (int then, int later) = i % 2 == CounterPrograms.Subtracted ? (read, middle) : (middle, read);
        return (then < 0 || then >= start) && (later < 0 || later >= Math.Max(start, then));
    }

    /// <summary>One step of a reading. Returns what is wrong, or null.</summary>
    private static string? Read(CounterPrograms programs, Instruction[] program, bool bound, Reading reading, int[] m)
    {
        int[] totals = Totals(programs, m);
        Outcome outcome = CounterModel.Do(program[reading.Step], reading.R, [.. m], 0, out _);
        Registers r = outcome.Registers;
        bool done = outcome.Next == Outcome.Done;
        Func<int, bool> hasRead = done ? _ => true : Progress(programs, program[outcome.Next].Name, r, bound).HasRead;
        bool second = bound && (done || Progress(programs, program[outcome.Next].Name, r, bound).InSecond);
        int[] read = [.. reading.Seen.Read.Select((then, i) => then >= 0 || !hasRead(i) ? then : totals[i])];
        int[] middle = [.. reading.Seen.Middle.Select((then, i) => then >= 0 || !second ? then : totals[i])];
        var seen = new Seen(reading.Seen.Start, read, middle);
        if (!done)
        {
            return Holds(programs, program, bound, new Reading(outcome.Next, r, seen), m) ? null : $"it can't rely on what \"{program[outcome.Next].Name}\" needs";
        }

        int least = bound ? Net(middle, middle) : Net(seen.Start, totals);
        int most = Net(totals, seen.Start);
        return r.X < least ? $"the answer, {r.X}, is less than {least}" : r.X > most ? $"the answer, {r.X}, is more than {most}" : null;

        // What was added by one reckoning, less what was subtracted by another.
        static int Net(int[] added, int[] subtracted) =>
            added.Where((_, i) => i % 2 == CounterPrograms.Added).Sum() - subtracted.Where((_, i) => i % 2 == CounterPrograms.Subtracted).Sum();
    }

    private static IEnumerable<int[]> SharedStates(CounterPrograms programs, int limit)
    {
        for (int array = 0; array <= programs.Arrays; array++)
        {
            for (int mask = 0; mask < programs.Cells; mask = (mask << 1) | 1)
            {
                int used = array == 0 ? 2 : 2 + (2 * programs.Cells);
                foreach (int[] totals in Numbers(used, limit))
                {
                    int[] m = new int[programs.Locations];
                    m[CounterPrograms.Array] = array;
                    m[CounterPrograms.Mask] = mask;
                    for (int i = 0; i < used; i++)
                    {
                        m[i < 2 ? i : programs.Total(array, i / 2, i % 2)] = totals[i];
                    }

                    if (programs.Broken(m) is null)
                    {
                        yield return m;
                    }
                }
            }
        }
    }

    /// <summary>Every list of numbers from 0 to a limit.</summary>
    private static IEnumerable<int[]> Numbers(int count, int limit)
    {
        int[] numbers = new int[count];
        while (true)
        {
            yield return [.. numbers];
            int i = 0;
            while (i < count && numbers[i] == limit)
            {
                numbers[i++] = 0;
            }

            if (i == count)
            {
                yield break;
            }

            numbers[i]++;
        }
    }

    /// <summary>Every place an add can be, with what it relies on true.</summary>
    private static IEnumerable<(int Step, Registers R)> Adds(CounterPrograms programs, Instruction[] program, int kind, int own, int limit, int[] m)
    {
        for (int step = 0; step < program.Length; step++)
        {
            foreach (int array in new[] { 0, m[CounterPrograms.Array] }.Distinct())
            {
                for (int mask = 0; mask < programs.Cells; mask = (mask << 1) | 1)
                {
                    for (int cell = 0; cell <= programs.Cells; cell++)
                    {
                        for (int x = 0; x <= limit; x++)
                        {
                            for (int q = 0; q <= limit; q++)
                            {
                                for (int lost = 0; lost < 2; lost++)
                                {
                                    var r = new Registers(array, mask | (cell << CounterPrograms.CellShift), x, q, lost);
                                    if (Relies(programs, program[step].Name, r, kind, own, m))
                                    {
                                        yield return (step, r);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>Every place a reading can be, with what it relies on true.</summary>
    private static IEnumerable<Reading> Readings(CounterPrograms programs, Instruction[] program, bool bound, int[] m)
    {
        int[] totals = Totals(programs, m);
        for (int step = 0; step < program.Length; step++)
        {
            foreach (int array in new[] { 0, m[CounterPrograms.Array] }.Distinct())
            {
                for (int cell = 0; cell <= programs.Cells; cell++)
                {
                    (Func<int, bool> hasRead, bool second) = Progress(programs, program[step].Name, new Registers(array, cell, 0), bound);
                    foreach (Seen seen in Histories(totals, 0, hasRead, second, new Seen(new int[totals.Length], new int[totals.Length], new int[totals.Length])))
                    {
                        int sum = 0;
                        for (int i = 0; i < totals.Length; i++)
                        {
                            sum += seen.Read[i] < 0 ? 0 : i % 2 == 0 ? seen.Read[i] : -seen.Read[i];
                        }

                        var reading = new Reading(step, new Registers(array, cell, sum), seen);
                        if (Holds(programs, program, bound, reading, m))
                        {
                            yield return reading;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Every history of the totals from one on. The arrays are filled in place, so take what is needed before going on.</summary>
    private static IEnumerable<Seen> Histories(int[] totals, int i, Func<int, bool> hasRead, bool second, Seen seen)
    {
        if (i == totals.Length)
        {
            yield return new Seen([.. seen.Start], [.. seen.Read], [.. seen.Middle]);
            yield break;
        }

        for (seen.Start[i] = 0; seen.Start[i] <= totals[i]; seen.Start[i]++)
        {
            for (seen.Read[i] = hasRead(i) ? 0 : -1; seen.Read[i] <= (hasRead(i) ? totals[i] : -1); seen.Read[i]++)
            {
                for (seen.Middle[i] = second ? 0 : -1; seen.Middle[i] <= (second ? totals[i] : -1); seen.Middle[i]++)
                {
                    if (!Grows(i, seen))
                    {
                        continue;
                    }

                    foreach (Seen all in Histories(totals, i + 1, hasRead, second, seen))
                    {
                        yield return all;
                    }
                }
            }
        }
    }
}

/// <summary>
/// The whole counter under the hash table's calls, on a memory that reorders whatever <see cref="Volatile"/> and
/// <see cref="Interlocked"/> don't forbid (see <see cref="WeakMemory"/>). A key is counted before it is there, and counted down after
/// it has gone. One other key is there all the time, so <c>IsEmpty</c> may never be true.
/// </summary>
public class CounterWeakMemoryTests(ITestOutputHelper output)
{
    /// <param name="calls">
    /// A word for each thread, a letter for each call: A add the key, R remove it, B and C add another key each, E <c>IsEmpty</c>.
    /// In lower case, e is <c>IsEmpty</c> with no other key there: it may not be true if the thread finds the key first, and nobody
    /// removes it.
    /// </param>
    /// <param name="cells">The cells in an array.</param>
    /// <param name="change">Nothing, or a change that does no harm.</param>
    [Theory]
    [InlineData("A R E", 2)]
    [InlineData("A B e", 2)]
    [InlineData("Ae B", 2)]
    [InlineData("AR B E", 1)]
    [InlineData("AR B E", 2)]
    [InlineData("AR B E", 4)]
    [InlineData("AR BC E", 2)]
    [InlineData("A B R E", 2)]
    [InlineData("A B e", 2, nameof(Change.LookOnce))]
    [InlineData("AR B E", 2, nameof(Change.LookOnce))]
    [InlineData("A B R E", 2, nameof(Change.LookOnce))]
    public void IsEmpty_IsNeverWrong(string calls, int cells, string change = nameof(Change.None))
    {
        string? failure = Run(calls, cells, Enum.Parse<Change>(change), out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    [Fact]
    public void ReadingWhatWasAddedFirst_IsFound()
    {
        string? failure = Run("A R E", 2, Change.AddedFirst, out _);
        output.WriteLine(failure ?? "Nothing was found.");
        Assert.NotNull(failure);
    }

    internal static string? Run(string calls, int cells, Change change, out int states)
    {
        const int Keys = 3;
        string[] words = calls.Split(' ');
        var programs = new CounterPrograms(cells, words.Length, change);
        int[] memory = new int[programs.Locations + Keys];
        memory[CounterPrograms.Added] = calls.Contains('e') ? 0 : 1;
        Instruction[][][] threads = [.. words.Select((word, i) => word.Select(letter => letter switch
        {
            'A' => AddKey(0, i + 1),
            'B' => AddKey(1, i + 1),
            'C' => AddKey(2, i + 1),
            'R' => RemoveKey(i + 1),
            _ => IsEmpty(letter == 'e'),
        }).ToArray())];
        return WeakMemory.Run(memory, default, threads, out states);

        Instruction[] AddKey(int key, int own)
        {
            var b = new ProgramBuilder();
            programs.Add(b, CounterPrograms.Added, 1, own, _ => b.To("make it live", default));
            b.CompareAndSwap("make it live", _ => programs.Locations + key, _ => 0, _ => 1, (Registers _, int _, ref Abstract _) => new(Outcome.Done, default));
            return b.Build();
        }

        Instruction[] RemoveKey(int own)
        {
            var b = new ProgramBuilder();
            b.CompareAndSwap("remove it", _ => programs.Locations, _ => 1, _ => 2, (Registers _, int v, ref Abstract _) =>
                v == 1 ? b.To("read cells", default) : new(Outcome.Done, default));
            programs.Add(b, CounterPrograms.Subtracted, 1, own, _ => new(Outcome.Done, default));
            return b.Build();
        }

        Instruction[] IsEmpty(bool afterFinding)
        {
            var b = new ProgramBuilder();
            if (afterFinding)
            {
                b.Read("find the key", Order.Acquire, _ => programs.Locations, (_, v) => v == 1 ? b.To("pass 1: base", default) : new(Outcome.Done, default));
            }

            programs.UpperBound(b, r => new(Outcome.Done, default, r.X <= 0 ? "\"empty\" while a key was there" : null));
            return b.Build();
        }
    }
}

/// <summary>What the counter's two explorers share.</summary>
internal static class CounterModel
{
    /// <summary>Takes a step, on a memory where every step is seen at once by all.</summary>
    /// <param name="step">The step.</param>
    /// <param name="r">The call's registers.</param>
    /// <param name="memory">Shared memory, which it changes.</param>
    /// <param name="pick">The number it picks, if it does.</param>
    /// <param name="seen">What it read or found, or picked.</param>
    public static Outcome Do(Instruction step, Registers r, int[] memory, int pick, out int seen)
    {
        Abstract nothing = default;
        if (step.Access == Access.Choose)
        {
            seen = pick;
            return step.After(r, pick, ref nothing);
        }

        int location = step.Location(r);
        seen = memory[location];
        switch (step.Access)
        {
            case Access.CompareAndSwap when seen == step.Expected(r):
            case Access.Write:
                memory[location] = step.Value(r);
                break;
            case Access.Add:
                memory[location] += step.Value(r);
                break;
        }

        return step.After(r, seen, ref nothing);
    }
}
