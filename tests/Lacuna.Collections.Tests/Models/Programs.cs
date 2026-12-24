namespace Lacuna.Collections.Tests.Models;

/// <summary>What a step does to shared memory.</summary>
internal enum Access : byte
{
    Read,
    Write,
    CompareAndSwap,

    /// <summary><c>Interlocked.Exchange</c>: writes whatever is there.</summary>
    Exchange,

    /// <summary><c>Interlocked.Add</c>: adds the value to whatever is there. A step sees what was there before.</summary>
    Add,

    /// <summary>A release write of the only value that anybody ever writes there, so the order of such writes doesn't matter.</summary>
    Mark,

    Fence,

    /// <summary>Not an access: the call picks a number below the step's value, and every pick is tried.</summary>
    Choose,
}

/// <summary>How a step is ordered: a plain access, or one of <see cref="Volatile"/>'s, or a full fence.</summary>
internal enum Order : byte
{
    /// <summary>An ordinary read or write.</summary>
    Plain,

    /// <summary><c>Volatile.Read</c>.</summary>
    Acquire,

    /// <summary><c>Volatile.Write</c>, or as a fence <c>Volatile.WriteBarrier</c>.</summary>
    Release,

    /// <summary><c>Interlocked</c>, including <c>Interlocked.MemoryBarrier</c>.</summary>
    Full,
}

/// <summary>
/// What a call remembers between steps. In the queue: a position, a count, and one more number. In the stack: <c>P</c>,
/// <c>N</c> and <c>Q</c> are nodes and <c>X</c> is a number. In the unbounded queue, <see cref="QueuePrograms"/> says.
/// </summary>
internal readonly record struct Registers(int P, int N, int X, int Q = 0, int R = 0);

/// <summary>Where a call goes next, and what is wrong with what it did, if anything.</summary>
internal readonly record struct Outcome(int Next, Registers Registers, string? Wrong = null)
{
    public const int Done = -1;
}

/// <summary>
/// What the shared memory stands for. Steps change it where they take effect. The queue is the positions from
/// <see cref="Front"/> to <see cref="Back"/>; the stack is <see cref="Top"/> and the nodes below it.
/// </summary>
internal struct Abstract
{
    public int Front;
    public int Back;

    /// <summary>The node on top of the stack, or 0.</summary>
    public int Top;

    /// <summary>For each node, what was below it when it was pushed: four bits each. Set once, by its push.</summary>
    public ulong Below;

    /// <summary>The nodes whose push has taken effect, one bit each.</summary>
    public int Pushed;

    /// <summary>The hash table's map: for each key two bits, 0 if absent and otherwise one more than its value.</summary>
    public int Map;

    /// <summary>The unbounded queue's cells, four bits each: see <see cref="QueuePrograms"/>.</summary>
    public ulong Cells;

    /// <summary>What each call answered, four bits each, for a check of all the answers together at the end.</summary>
    public ulong Answers;

    /// <summary>
    /// Whether an answer must be true at the very instant of the step that justifies it. On a weak memory there is no
    /// such instant to ask about, so there only the items and the changes to the queue are checked.
    /// </summary>
    public bool Instants;
}

/// <summary>What a step does after its access: sees the value read (or found), and may change the abstract queue.</summary>
internal delegate Outcome After(Registers r, int value, ref Abstract queue);

/// <summary>One step of a call: one access to shared memory.</summary>
internal sealed record Instruction(
    string Name,
    Access Access,
    Order Order,
    Func<Registers, int> Location,
    Func<Registers, int> Value,
    Func<Registers, int> Expected,
    After After);

/// <summary>Collects a call's steps, which name each other.</summary>
internal sealed class ProgramBuilder
{
    private readonly List<Instruction> _steps = [];
    private readonly Dictionary<string, int> _index = [];

    /// <summary>Goes to a step. Names are looked up when the step runs, so a call can go forwards.</summary>
    public Outcome To(string name, Registers r) => new(_index[name], r);

    public void Read(string name, Order order, Func<Registers, int> location, Func<Registers, int, Outcome> after) =>
        Read(name, order, location, (Registers r, int v, ref Abstract _) => after(r, v));

    public void Read(string name, Order order, Func<Registers, int> location, After after) =>
        Add(new(name, Access.Read, order, location, _ => 0, _ => 0, after));

    public void Write(string name, Order order, Func<Registers, int> location, Func<Registers, int> value, Func<Registers, Outcome> after) =>
        Write(name, order, location, value, (Registers r, int _, ref Abstract _) => after(r));

    public void Write(string name, Order order, Func<Registers, int> location, Func<Registers, int> value, After after) =>
        Add(new(name, Access.Write, order, location, value, _ => 0, after));

    public void CompareAndSwap(string name, Func<Registers, int> location, Func<Registers, int> expected, Func<Registers, int> value, After after) =>
        Add(new(name, Access.CompareAndSwap, Order.Full, location, value, expected, after));

    public void Increase(string name, Func<Registers, int> location, Func<Registers, int> by, After after) =>
        Add(new(name, Access.Add, Order.Full, location, by, _ => 0, after));

    public void Exchange(string name, Func<Registers, int> location, Func<Registers, int> value, After after) =>
        Add(new(name, Access.Exchange, Order.Full, location, value, _ => 0, after));

    public void Mark(string name, Func<Registers, int> location, Func<Registers, Outcome> after) =>
        Add(new(name, Access.Mark, Order.Release, location, _ => 1, _ => 0, (Registers r, int _, ref Abstract _) => after(r)));

    /// <summary>Picks a number below <paramref name="choices"/>, and tries each.</summary>
    public void Choose(string name, int choices, Func<Registers, int, Outcome> after) => Choose(name, _ => choices, after);

    /// <summary>The same, where what the call has read decides how many choices there are.</summary>
    public void Choose(string name, Func<Registers, int> choices, Func<Registers, int, Outcome> after) =>
        Add(new(name, Access.Choose, Order.Plain, _ => 0, choices, _ => 0, (Registers r, int v, ref Abstract _) => after(r, v)));

    public void Fence(string name, Order order, Func<Registers, Outcome> after) =>
        Add(new(name, Access.Fence, order, _ => 0, _ => 0, _ => 0, (Registers r, int _, ref Abstract _) => after(r)));

    public Instruction[] Build() => [.. _steps];

    private void Add(Instruction step)
    {
        _index.Add(step.Name, _steps.Count);
        _steps.Add(step);
    }
}
