using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Runs a few calls in every order that a weak memory allows, by the usual "views" semantics of release and acquire.
/// </summary>
/// <remarks>
/// <para>
/// <b>Memory</b> keeps every write to each location, in order. A read may return any of them that isn't older than one the
/// thread already knows of, so different threads can see writes to different locations in different orders. What a
/// thread knows of is its <b>view</b>: for each location, the latest write it must see.
/// </para>
/// <para>
/// <b>Orders.</b> A release write carries its thread's view, and an acquire read adds the carried view to its own. A plain
/// write carries only the view the thread had at its last release fence. A plain read notes the carried view, and a
/// later full fence adds it. Full fences also share one view between them. An interlocked operation reads the
/// newest write and has a full fence on each side.
/// </para>
/// <para>
/// This is how C++ defines release, acquire and fences. It assumes two things that .NET's memory model doesn't state:
/// what a thread learned from one thread it passes on to the next (<see cref="WeakMemoryTests"/> shows this as a litmus
/// test); and a plain read is never delayed past a later write of its own thread.
/// </para>
/// <para>
/// <b>Two writes to one location that aren't ordered</b> are reported as a failure, so the order of writes to a location
/// is never in question.
/// </para>
/// </remarks>
internal sealed class WeakMemory
{
    /// <summary>One write: its value, and what a reader learns from it. The arrays are never changed.</summary>
    private sealed record Message(int Value, byte[] View);

    private sealed record Thread(int Call, int Step, Registers Registers, byte[] Current, byte[] Noted, byte[] Released);

    private sealed record State(Message[][] Memory, byte[] Fences, Abstract Queue, Thread[] Threads);

    private readonly record struct Taken(UInt128 From, int Thread, Instruction? Step, int Value);

    private readonly Instruction[][][] _calls;
    private readonly Func<Abstract, string?>? _atTheEnd;
    private readonly Dictionary<UInt128, Taken> _from = [];
    private readonly Stack<(State State, UInt128 Key)> _pending = [];

    /// <param name="calls">For each thread, the calls it makes.</param>
    /// <param name="atTheEnd">What is wrong with the answers once every call has returned, or null.</param>
    private WeakMemory(Instruction[][][] calls, Func<Abstract, string?>? atTheEnd)
    {
        _calls = calls;
        _atTheEnd = atTheEnd;
    }

    /// <summary>Tries everything. Returns what went wrong and how, or null.</summary>
    public static string? Run(int[] memory, Abstract queue, Instruction[][][] calls, out int states, Func<Abstract, string?>? atTheEnd = null)
    {
        var run = new WeakMemory(calls, atTheEnd);
        byte[] nothing = new byte[memory.Length];
        Message[][] initial = [.. memory.Select(value => new[] { new Message(value, nothing) })];
        Thread[] threads = [.. calls.Select(_ => new Thread(0, 0, default, nothing, nothing, nothing))];
        string? failure = run.Explore(new State(initial, nothing, queue, threads));
        states = run._from.Count;
        return failure;
    }

    private string? Explore(State first)
    {
        UInt128 start = Key(first);
        _from[start] = default;
        _pending.Push((first, start));
        while (_pending.TryPop(out (State State, UInt128 Key) at))
        {
            for (int i = 0; i < at.State.Threads.Length; i++)
            {
                if (at.State.Threads[i].Call < _calls[i].Length && Step(at.State, at.Key, i) is { } wrong)
                {
                    return wrong;
                }
            }
        }

        return null;
    }

    private string? Step(State state, UInt128 key, int i)
    {
        Thread t = state.Threads[i];
        Instruction step = _calls[i][t.Call][t.Step];
        int location = step.Location(t.Registers);
        switch (step.Access)
        {
            case Access.Choose:
                for (int pick = 0; pick < step.Value(t.Registers); pick++)
                {
                    if (Finish(state, t, pick) is { } wrong)
                    {
                        return wrong;
                    }
                }

                return null;

            case Access.Fence:
                (Thread fenced, byte[] fences) = step.Order == Order.Full ? FullFence(t, state.Fences)
                    : (t with { Released = t.Current }, state.Fences);
                return Finish(state with { Fences = fences }, fenced, 0);

            case Access.Read:
                Message[] writes = state.Memory[location];
                for (int w = t.Current[location]; w < writes.Length; w++)
                {
                    if (Finish(state, Read(t, location, w, writes[w], step.Order != Order.Plain), writes[w].Value) is { } wrong)
                    {
                        return wrong;
                    }
                }

                return null;

            case Access.Mark:
                return Finish(Written(state, ref t, location, step.Value(t.Registers), step.Order), t, 0);

            case Access.Write:
                return t.Current[location] != state.Memory[location].Length - 1
                    ? Report("two writes to one location that nothing orders", state.Memory[location][^1].Value)
                    : Finish(Written(state, ref t, location, step.Value(t.Registers), step.Order), t, 0);

            default:
                (Thread before, byte[] shared) = FullFence(t, state.Fences);
                writes = state.Memory[location];
                int expected = step.Expected(t.Registers);
                for (int w = before.Current[location]; w < writes.Length; w++)
                {
                    bool swaps = step.Access is Access.Exchange or Access.Add || writes[w].Value == expected;
                    if (swaps && w != writes.Length - 1)
                    {
                        continue;       // it can only swap the newest
                    }

                    Thread done = Read(before, location, w, writes[w], acquire: true);
                    State next = state;
                    if (swaps)
                    {
                        int value = step.Value(t.Registers) + (step.Access == Access.Add ? writes[w].Value : 0);
                        next = Written(state, ref done, location, value, Order.Release);
                    }

                    (done, byte[] after) = FullFence(done, shared);
                    if (Finish(next with { Fences = after }, done, writes[w].Value) is { } wrong)
                    {
                        return wrong;
                    }
                }

                return null;
        }

        string? Finish(State next, Thread after, int value)
        {
            Abstract queue = state.Queue;
            Outcome outcome = step.After(t.Registers, value, ref queue);
            if (outcome.Wrong is not null)
            {
                return Report(outcome.Wrong, value);
            }

            after = outcome.Next == Outcome.Done
                ? after with { Call = t.Call + 1, Step = 0, Registers = default }
                : after with { Step = outcome.Next, Registers = outcome.Registers };
            Thread[] threads = [.. state.Threads];
            threads[i] = after;
            next = next with { Queue = queue, Threads = threads };
            if (_atTheEnd is not null && threads.Select((thread, n) => thread.Call == _calls[n].Length).All(done => done)
                && _atTheEnd(queue) is { } bad)
            {
                return Report(bad, value);
            }

            UInt128 to = Key(next);
            if (_from.TryAdd(to, new Taken(key, i, step, value)))
            {
                _pending.Push((next, to));
            }

            return null;
        }

        string Report(string wrong, int value) => wrong + Trace(new Taken(key, i, step, value));
    }

    private static Thread Read(Thread t, int location, int write, Message message, bool acquire)
    {
        byte[] seen = At(t.Current, location, write);
        return t with
        {
            Current = acquire ? Join(seen, message.View) : seen,
            Noted = Join(At(t.Noted, location, write), message.View),
        };
    }

    private static State Written(State state, ref Thread t, int location, int value, Order order)
    {
        int write = state.Memory[location].Length;
        byte[] current = At(t.Current, location, write);
        t = t with { Current = current, Noted = At(t.Noted, location, write) };
        var message = new Message(value, order == Order.Plain ? At(t.Released, location, write) : current);
        Message[][] memory = [.. state.Memory];
        memory[location] = [.. memory[location], message];
        return state with { Memory = memory };
    }

    private static (Thread Thread, byte[] Fences) FullFence(Thread t, byte[] fences)
    {
        byte[] all = Join(Join(t.Current, t.Noted), fences);
        return (t with { Current = all, Noted = all, Released = all }, all);
    }

    private static byte[] At(byte[] view, int location, int write)
    {
        if (view[location] >= write)
        {
            return view;
        }

        byte[] copy = [.. view];
        copy[location] = (byte)write;
        return copy;
    }

    private static byte[] Join(byte[] a, byte[] b)
    {
        bool same = true;
        for (int i = 0; i < a.Length; i++)
        {
            same &= a[i] >= b[i];
        }

        if (same)
        {
            return a;
        }

        byte[] joined = [.. a];
        for (int i = 0; i < joined.Length; i++)
        {
            joined[i] = Math.Max(a[i], b[i]);
        }

        return joined;
    }

    /// <summary>Half of a SHA-256 of the whole state, which stands for it: two states won't share one.</summary>
    [ThreadStatic]
    private static byte[]? t_buffer;

    private static UInt128 Key(State state)
    {
        byte[] buffer = t_buffer ??= new byte[8192];
        int at = 0;
        foreach (Message[] writes in state.Memory)
        {
            buffer[at++] = (byte)writes.Length;
            foreach (Message message in writes)
            {
                buffer[at++] = (byte)(sbyte)message.Value;
                Add(message.View);
            }
        }

        Add(state.Fences);
        buffer[at++] = (byte)state.Queue.Front;
        buffer[at++] = (byte)state.Queue.Back;
        buffer[at++] = (byte)state.Queue.Top;
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(at), state.Queue.Below);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(at + 8), state.Queue.Pushed);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(at + 12), state.Queue.Map);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(at + 16), state.Queue.Cells);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(at + 24), state.Queue.Answers);
        at += 32;
        foreach (Thread t in state.Threads)
        {
            buffer[at++] = (byte)t.Call;
            buffer[at++] = (byte)t.Step;
            buffer[at++] = (byte)t.Registers.P;
            buffer[at++] = (byte)t.Registers.N;
            buffer[at++] = (byte)t.Registers.X;
            buffer[at++] = (byte)t.Registers.Q;
            buffer[at++] = (byte)t.Registers.R;
            Add(t.Current);
            Add(t.Noted);
            Add(t.Released);
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(buffer.AsSpan(0, at), hash);
        return BinaryPrimitives.ReadUInt128LittleEndian(hash);

        void Add(byte[] view)
        {
            view.CopyTo(buffer, at);
            at += view.Length;
        }
    }

    private string Trace(Taken last)
    {
        var lines = new List<string>();
        for (Taken step = last; step.Step is not null; step = _from[step.From])
        {
            lines.Add($"thread {step.Thread}: {step.Step.Name}{(step.Step.Access is not (Access.Write or Access.Mark or Access.Fence) ? $" = {step.Value}" : "")}");
        }

        lines.Reverse();
        return Environment.NewLine + string.Join(Environment.NewLine, lines);
    }
}
