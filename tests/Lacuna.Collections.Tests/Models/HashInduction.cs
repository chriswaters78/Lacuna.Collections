namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Checks that the hash table's invariant is inductive: from every state that satisfies it, reachable or not, every step of
/// any thread leads to one that does, with a right answer.
/// </summary>
/// <remarks>
/// As for the queue and the stack, the invariant is a condition on shared memory, one on each thread and one on each pair. A
/// step changes shared memory and one thread, so checking it beside every other single thread covers any number of
/// them. One key is modelled, and other keys do whatever they can (see <see cref="HashExplorer.Others"/>).
/// </remarks>
internal sealed class HashInduction
{
    private readonly record struct Local(HashOperation Operation, int Step, Registers R)
    {
        public Instruction Instruction => Operation.Steps[Step];

        public override string ToString() => $"{Operation.Name}, \"{Instruction.Name}\" with {R}";
    }

    /// <summary>One change to memory, whoever makes it.</summary>
    private readonly record struct Written(int Location, int Value);

    private readonly HashPrograms _programs;
    private readonly HashOperation[] _operations;
    private readonly HashSet<Instruction> _stepped = [];
    private readonly List<Local> _holding = [];
    private readonly Dictionary<Written, Local> _changes = [];
    private long _states;
    private long _steps;
    private long _pairs;

    private HashInduction(HashPrograms programs)
    {
        _programs = programs;
        _operations = [.. programs.All().Where(o => o.Kind != HashKind.Grow)];
    }

    public static string? Run(HashPrograms programs, out string summary)
    {
        var check = new HashInduction(programs);
        string? failure = null;
        foreach ((int[] memory, Abstract map) in check.SharedStates())
        {
            failure = check.Check(memory, map);
            if (failure is not null)
            {
                break;
            }
        }

        var never = check._operations.SelectMany(o => o.Steps.Where(s => !check._stepped.Contains(s)).Select(s => $"{o.Name}: {s.Name}")).ToList();
        summary = $"{check._states:N0} shared states, {check._steps:N0} steps, {check._pairs:N0} pairs of a change and a thread. Steps never taken: {(never.Count == 0 ? "none" : string.Join(", ", never))}.";
        return failure;
    }

    /// <summary>
    /// Checks that the states and threads this tries aren't too few: it must try each that <see cref="HashExplorer"/> reaches.
    /// Returns one that it doesn't, or null.
    /// </summary>
    public static string? Missing(HashPrograms programs, int writers)
    {
        var check = new HashInduction(programs);
        HashSet<string> shared = [.. check.SharedStates().Select(state => Name(state.Memory, state.Map))];
        return HashExplorer.Run(programs, writers, out _, HashExplorer.Checks.None, reader: false, also: (memory, map, calls) =>
            !shared.Contains(Name(memory, map)) ? $"a shared state isn't tried: {check.Describe(memory)}"
            : calls.FirstOrDefault(call => !check.Candidates(call.Item1, call.Item2, memory).Contains(call.Item1.Kind == HashKind.Clear ? call.Item3 with { X = 0 } : call.Item3)) is { Item1: { } o } call
                ? $"a thread isn't tried: {new Local(o, call.Item2, call.Item3)}, {check.Describe(memory)}" : null);

        static string Name(int[] memory, Abstract map) => $"{string.Join(' ', memory)} {map.Map}";
    }

    private string? Check(int[] memory, Abstract map)
    {
        _states++;
        _holding.Clear();
        _changes.Clear();
        foreach (HashOperation operation in _operations)
        {
            for (int step = 0; step < operation.Steps.Length; step++)
            {
                foreach (Registers r in Candidates(operation, step, memory))
                {
                    if (operation.Relies[step](memory, r))
                    {
                        _holding.Add(new Local(operation, step, r));
                    }
                }
            }
        }

        int[] after = [.. memory];
        foreach (Local t in _holding)
        {
            Instruction step = t.Instruction;
            _stepped.Add(step);
            int location = step.Access == Access.Choose ? 0 : step.Location(t.R);
            int picks = step.Access == Access.Choose ? step.Value(t.R) : 1;

            // Which keys Clear has seen absent is history, which only the reachability check keeps.
            Registers now = t.Operation.Kind == HashKind.Clear ? t.R with { X = (1 << _programs.Shape.Keys) - 1 } : t.R;
            for (int pick = 0; pick < picks; pick++)
            {
                _steps++;
                Abstract then = map;
                Outcome outcome = HashExplorer.Take(step, now, after, ref then, pick);
                bool writes = after[location] != memory[location];
                Registers next = t.Operation.Kind == HashKind.Clear ? outcome.Registers with { X = 0 } : outcome.Registers;
                string? wrong = outcome.Wrong
                    ?? (outcome.Next < 0 || t.Operation.Relies[outcome.Next](after, next) ? null
                        : $"the thread's own part broke, going to \"{t.Operation.Steps[outcome.Next].Name}\" with {next}");
                if (wrong is null && writes)
                {
                    var written = new Written(location, after[location]);
                    if (_changes.TryAdd(written, t))
                    {
                        wrong = _programs.CheckShared(after, then);
                    }

                    // Only this pair of threads can't be anywhere at once, so check it with this thread and not only its change.
                    if (wrong is null && step.Name == "count mark")
                    {
                        wrong = Others(after, t.ToString(), u => HashPrograms.CheckPair(t.Operation, t.Step, t.R, u.Operation, u.Step, u.R));
                    }
                }

                after[location] = memory[location];
                if (wrong is not null)
                {
                    return $"{wrong}: {t}, {Describe(memory)}";
                }
            }
        }

        foreach ((int location, int value) in HashExplorer.Others(_programs, memory))
        {
            _steps++;
            after[location] = value;
            string? wrong = _programs.CheckShared(after, map) ?? Others(after, $"another key: {location} = {value}", _ => true);
            after[location] = memory[location];
            if (wrong is not null)
            {
                return $"{wrong}: another key wrote {value} to {location}, {Describe(memory)}";
            }
        }

        foreach ((Written written, Local t) in _changes)
        {
            if (t.Instruction.Name == "count mark")
            {
                continue;
            }

            after[written.Location] = written.Value;
            string? wrong = Others(after, t.ToString(), _ => true);
            after[written.Location] = memory[written.Location];
            if (wrong is not null)
            {
                return $"{wrong}, {Describe(memory)}";
            }
        }

        return null;
    }

    /// <summary>Whether every other thread can still rely on what it relied on.</summary>
    private string? Others(int[] after, string who, Func<Local, bool> beside)
    {
        foreach (Local u in _holding)
        {
            if (beside(u))
            {
                _pairs++;
                if (!u.Operation.Relies[u.Step](after, u.R))
                {
                    return $"another thread's part broke: {who}, beside {u}";
                }
            }
        }

        return null;
    }

    private string Describe(int[] memory)
    {
        var tables = new List<string>();
        for (int t = 0; t < _programs.Tables; t++)
        {
            IEnumerable<string> slots = Enumerable.Range(0, _programs.Slots).Select(i =>
                memory[_programs.Slot(t, i)] switch
                {
                    HashPrograms.Null => "null",
                    HashPrograms.Sealed => "sealed",
                    HashPrograms.Other => "other",
                    int v => $"entry {HashPrograms.EntryIn(v)} ({memory[_programs.State(HashPrograms.EntryIn(v))]})",
                } + (memory[_programs.Done(t, i)] != 0 ? " done" : ""));
            tables.Add($"[{string.Join(", ", slots)}] next {memory[_programs.Next(t)]} counted {memory[_programs.Counted(t)]}");
        }

        return $"root {memory[HashPrograms.Root]}, tables {string.Join("; ", tables)}";
    }

    /// <summary>
    /// Everything a thread could remember at a step in this state. Each reliance says that a register it doesn't use is 0,
    /// and that an entry is the one in the slot, so only those are generated.
    /// </summary>
    private IEnumerable<Registers> Candidates(HashOperation operation, int step, int[] memory)
    {
        string name = operation.Steps[step].Name;
        for (int p = 0; p < _programs.Tables; p++)
        {
            if (operation.Kind != HashKind.Copy)
            {
                // Clear also counts the tables it has moved the root past.
                int most = Math.Max(_programs.Slots, _programs.Limit);
                for (int n = 0; n < (operation.Kind == HashKind.Clear ? Math.Max(most, _programs.Tables) : most); n++)
                {
                    yield return new Registers(p, n, 0);
                    int v = memory[_programs.Slot(p, _programs.Path(p, n))];
                    if (HashPrograms.IsEntry(v) && operation.Kind is HashKind.Find or HashKind.Add or HashKind.Set or HashKind.Remove)
                    {
                        if (name != "swap")
                        {
                            yield return new Registers(p, n, 0, HashPrograms.EntryIn(v) + 1);
                            continue;
                        }

                        for (int s = HashPrograms.Moved + 1; s < HashPrograms.Dead(_programs.Tables); s++)
                        {
                            if (HashPrograms.Meaning(s) <= _programs.Shape.Values)
                            {
                                yield return new Registers(p, n, s, HashPrograms.EntryIn(v) + 1);
                            }
                        }
                    }
                }

                continue;
            }

            for (int i = 0; i < _programs.Slots; i++)
            {
                yield return new Registers(p, i * 8, 0);
                if (i > 0)
                {
                    yield return new Registers(p, i, 0);       // the marks are read one by one
                }

                int v = memory[_programs.Slot(p, i)];
                if (!HashPrograms.IsEntry(v))
                {
                    continue;
                }

                int q = HashPrograms.EntryIn(v) + 1;
                yield return new Registers(p, i * 8, 0, q);
                bool places = name is "read place" or "look for next" or "seal place" or "place";
                for (int g = 0; g < _programs.Tables; g++)
                {
                    for (int probe = 0; probe < (places ? _programs.Limit : 1); probe++)
                    {
                        foreach (int drops in new[] { 0, 32 })
                        {
                            if (name != "move on")
                            {
                                if (g != 0 || drops != 0 || probe != 0)
                                {
                                    yield return new Registers(p, (i * 8) + probe + drops, g << 4, q);
                                }

                                continue;
                            }

                            for (int s = HashPrograms.Dead(g); s < HashPrograms.Dead(g) + 1 + _programs.Shape.Values; s++)
                            {
                                yield return new Registers(p, (i * 8) + drops, (g << 4) | s, q);
                            }
                        }
                    }
                }
            }
        }
    }

    // ---- Every shared state that satisfies the invariant ----

    private IEnumerable<(int[] Memory, Abstract Map)> SharedStates()
    {
        for (int last = 0; last < _programs.Tables; last++)
        {
            foreach (int[] slots in Tables(0, last, _programs.InitialMemory()))
            {
                foreach (int[] states in States(0, last, slots))
                {
                    int map = 0;
                    for (int e = 0; e < _programs.Entries; e++)
                    {
                        if (_programs.IsIn(states, e, _programs.TableOf(e)) && states[_programs.State(e)] > HashPrograms.Moved)
                        {
                            map = Math.Max(map, HashPrograms.Meaning(states[_programs.State(e)]));
                        }
                    }

                    var abs = new Abstract { Instants = true, Map = map };
                    // Marks only ever make the part about the key harder to satisfy, so without it there is no need to try them.
                    if (_programs.CheckKeys(states, abs) is not null)
                    {
                        continue;
                    }

                    foreach (int[] memory in Marks(0, last, states))
                    {
                        if (_programs.CheckShared(memory, abs) is null)
                        {
                            yield return (memory, abs);
                        }
                    }
                }
            }
        }
    }

    /// <summary>What each table's slots hold, and what kind of table comes after it.</summary>
    private IEnumerable<int[]> Tables(int t, int last, int[] memory)
    {
        if (t > last)
        {
            yield return memory;
            yield break;
        }

        foreach (int next in t < last ? [1, 2] : new[] { 0 })
        {
            foreach (int[] filled in Slots(t, 0, last, memory))
            {
                int[] with = [.. filled];
                with[_programs.Next(t)] = next;
                foreach (int[] all in Tables(t + 1, last, with))
                {
                    yield return all;
                }
            }
        }
    }

    private IEnumerable<int[]> Slots(int t, int i, int last, int[] memory)
    {
        if (i == _programs.Slots)
        {
            yield return memory;
            yield break;
        }

        for (int v = 0; v < HashPrograms.InSlot(_programs.EntryFor(t + 1, 0, 0)); v++)
        {
            if (v == HashPrograms.Sealed && t == last)
            {
                continue;
            }

            if (HashPrograms.IsEntry(v))
            {
                // One entry in a table at most, and only if the table it was made for has it.
                int e = HashPrograms.EntryIn(v);
                if (Enumerable.Range(0, i).Any(j => HashPrograms.IsEntry(memory[_programs.Slot(t, j)]))
                    || (_programs.TableOf(e) < t && !_programs.IsIn(memory, e, _programs.TableOf(e))))
                {
                    continue;
                }
            }

            int[] copy = [.. memory];
            copy[_programs.Slot(t, i)] = v;
            foreach (int[] filled in Slots(t, i + 1, last, copy))
            {
                yield return filled;
            }
        }
    }

    private IEnumerable<int[]> States(int e, int last, int[] memory)
    {
        if (e == _programs.Entries)
        {
            yield return memory;
            yield break;
        }

        int made = _programs.TableOf(e);
        if (made > last || !_programs.IsIn(memory, e, made))
        {
            foreach (int[] rest in States(e + 1, last, memory))
            {
                yield return rest;
            }

            yield break;
        }

        for (int s = HashPrograms.Moved; s < HashPrograms.Dead(last + 1); s++)
        {
            if (s == HashPrograms.Moved || (HashPrograms.Generation(s) >= made && HashPrograms.Meaning(s) <= _programs.Shape.Values))
            {
                int[] copy = [.. memory];
                copy[_programs.State(e)] = s;
                foreach (int[] rest in States(e + 1, last, copy))
                {
                    yield return rest;
                }
            }
        }
    }

    /// <summary>Which slots are marked, which marks are counted, and where the root is.</summary>
    private IEnumerable<int[]> Marks(int t, int last, int[] memory)
    {
        if (t == last)
        {
            for (int root = 0; root <= last; root++)
            {
                int[] copy = [.. memory];
                copy[HashPrograms.Root] = root;
                yield return copy;
            }

            yield break;
        }

        bool one = _programs.Design == HashDesign.OneMigration;      // which has no count
        int all = 1 << _programs.Slots;
        for (int done = 0; done < all; done++)
        {
            for (int counted = one ? 0 : done; ; counted = (counted - 1) & done)
            {
                int[] copy = [.. memory];
                copy[_programs.Counted(t)] = counted;
                for (int i = 0; i < _programs.Slots; i++)
                {
                    copy[_programs.Done(t, i)] = done >> i & 1;
                }

                if (Enumerable.Range(0, _programs.Slots).Any(i => copy[_programs.Done(t, i)] != 0 && !_programs.IsCopied(copy, t, i)))
                {
                    break;
                }

                foreach (int[] rest in Marks(t + 1, last, copy))
                {
                    yield return rest;
                }

                if (counted == 0)
                {
                    break;
                }
            }
        }
    }
}
