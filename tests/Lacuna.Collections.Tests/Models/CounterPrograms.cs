using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// The operations of <see cref="StripedCounter"/> as lists of steps, one for each access to shared memory.
/// <see cref="CounterReachabilityTests"/>, <see cref="CounterInductionTests"/> and <see cref="CounterWeakMemoryTests"/>
/// run them. docs/design/proofs/striped-counter.md gives the argument.
/// </summary>
/// <remarks>
/// <para>
/// <b>Memory</b> is the base's two totals, the array of cells in use (0 is null), the mask, then for each array its cells'
/// totals. A thread that makes an array has a number of its own for it.
/// </para>
/// <para>
/// <b>Registers.</b> In an add, <c>P</c> is the array (0 for the base), <c>N</c> the mask with the cell in the bits from
/// <see cref="CellShift"/> up, <c>X</c> what its own total was, <c>Q</c> what the other was, and <c>R</c> is 1 if its
/// compare-and-swap failed. In a reading, <c>P</c> is the array, <c>N</c> the cell and <c>X</c> the sum so far.
/// </para>
/// <para>
/// The processor a thread runs on can change at any moment, so an add picks any cell in use. An array can always fail to be
/// allocated.
/// </para>
/// </remarks>
internal sealed class CounterPrograms(int cells, int arrays, CounterPrograms.Change change = CounterPrograms.Change.None)
{
    internal enum Change
    {
        None,

        /// <summary>A thread that loses the race to install its array uses it all the same.</summary>
        LoserKeepsItsArray,

        /// <summary>An add whose compare-and-swap failed returns once it has spread the cells.</summary>
        ForgetTheLost,

        /// <summary>An add that worked, but found the other total changed, adds again.</summary>
        AddTwiceIfShared,

        /// <summary>The cells in use double without a check for the end of the array.</summary>
        DoublePastTheEnd,

        /// <summary><c>UpperBound</c> reads what was added first.</summary>
        AddedFirst,

        /// <summary><c>UpperBound</c> looks for the cells once, before its first pass. Not a bug: see the proof.</summary>
        LookOnce,

        /// <summary>The cells are installed before the mask is set. Not a bug.</summary>
        MaskLast,
    }

    public const int Added = 0;
    public const int Subtracted = 1;

    /// <summary>Where the array in use is.</summary>
    public const int Array = 2;

    public const int Mask = 3;

    public const int CellShift = 4;

    /// <summary>The number of cells in an array: a power of two.</summary>
    public int Cells => cells;

    public int Arrays => arrays;

    /// <summary>The mask that the first cells are used with.</summary>
    public int FirstMask => Math.Min(1, cells - 1);

    public int Locations => 4 + (2 * cells * arrays);

    /// <summary>A total of the base (array 0) or of a cell, from 1.</summary>
    public int Total(int array, int cell, int kind) => array == 0 ? kind : 4 + (2 * (((array - 1) * cells) + cell - 1)) + kind;

    /// <summary>What was added, or subtracted, in all.</summary>
    public int Sum(int[] m, int kind)
    {
        int sum = m[kind];
        for (int cell = 1; m[Array] != 0 && cell <= cells; cell++)
        {
            sum += m[Total(m[Array], cell, kind)];
        }

        return sum;
    }

    /// <summary>What is wrong with shared memory, or null.</summary>
    public string? Broken(int[] m)
    {
        if (m[Array] < 0 || m[Array] > arrays)
        {
            return "there is no such array";
        }

        if (!IsMask(m[Mask]) || (m[Array] != 0 && change != Change.MaskLast && m[Mask] < FirstMask))
        {
            return "the mask is wrong";
        }

        for (int array = 1; array <= arrays; array++)
        {
            for (int cell = 1; array != m[Array] && cell <= cells; cell++)
            {
                if (m[Total(array, cell, Added)] != 0 || m[Total(array, cell, Subtracted)] != 0)
                {
                    return "something was counted in an array that isn't in use";
                }
            }
        }

        return null;
    }

    public bool IsMask(int mask) => mask >= 0 && mask < cells && (mask & (mask + 1)) == 0;

    /// <summary><c>Add</c>, of an amount that is added or subtracted.</summary>
    /// <param name="kind"><see cref="Added"/> or <see cref="Subtracted"/>.</param>
    /// <param name="amount">The amount, above 0.</param>
    /// <param name="own">The number of the array the thread would make.</param>
    public Instruction[] Add(int kind, int amount, int own)
    {
        var b = new ProgramBuilder();
        Add(b, kind, amount, own, r => new(Outcome.Done, r));
        return b.Build();
    }

    /// <summary>The steps of an <c>Add</c> as part of a longer call, which starts it at "read cells".</summary>
    public void Add(ProgramBuilder b, int kind, int amount, int own, Func<Registers, Outcome> done)
    {
        int Mine(Registers r) => Total(r.P, r.N >> CellShift, kind);
        int Other(Registers r) => Total(r.P, r.N >> CellShift, 1 - kind);

        b.Read("read cells", Order.Acquire, _ => Array, (r, v) => v == 0 ? b.To("read total", default) : b.To("read mask", new(v, 0, 0)));

        // TryAdd, on the base or on a cell.
        b.Read("read total", Order.Acquire, Mine, (r, v) => b.To("read other", r with { X = v }));
        b.Read("read other", Order.Acquire, Other, (r, v) => b.To("add", r with { Q = v }));
        b.CompareAndSwap("add", Mine, r => r.X, r => r.X + amount, (Registers r, int v, ref Abstract _) =>
            v == r.X ? b.To("look again", r) : Collided(r with { R = 1 }));
        b.Read("look again", Order.Acquire, Other, (r, v) =>
            v == r.Q ? done(r) : Collided(r with { R = change == Change.AddTwiceIfShared ? 1 : 0 }));

        // TryCreateCells.
        b.Choose("allocate", 2, (r, memory) =>
            memory == 0 ? Finish(r) : b.To(change == Change.MaskLast ? "install" : "set mask", r));
        b.CompareAndSwap("set mask", _ => Mask, _ => 0, _ => FirstMask, (Registers r, int _, ref Abstract _) =>
            change == Change.MaskLast ? Installed(r) : b.To("install", r));
        b.CompareAndSwap("install", _ => Array, _ => 0, _ => own, (Registers r, int v, ref Abstract _) =>
        {
            r = r with { P = v == 0 || change == Change.LoserKeepsItsArray ? own : v };
            return change == Change.MaskLast ? b.To("set mask", r) : Installed(r);
        });

        // On a cell.
        b.Read("read mask", Order.Acquire, _ => Mask, (r, v) => b.To("pick a cell", r with { N = v }));
        b.Choose("pick a cell", r => r.N + 1, (r, pick) =>
            b.To("read total", r with { N = r.N | ((pick + 1) << CellShift) }));
        b.CompareAndSwap("double", _ => Mask, r => r.N & 15, r => ((r.N & 15) << 1) | 1, (Registers r, int _, ref Abstract _) => Finish(r));
        b.Increase("add anyway", Mine, _ => amount, (Registers r, int _, ref Abstract _) => done(r));

        Outcome Collided(Registers r) => r.P == 0 ? b.To("allocate", r)
            : (r.N & 15) + 1 < cells || (change == Change.DoublePastTheEnd && (r.N & 15) < 7) ? b.To("double", r) : Finish(r);

        Outcome Installed(Registers r) => r.R == 1 ? b.To("read mask", new(r.P, 0, 0)) : done(r);

        Outcome Finish(Registers r) => r.R == 1 && change != Change.ForgetTheLost ? b.To("add anyway", r) : done(r);
    }

    /// <summary>Whether an add that is about to take a step has taken effect.</summary>
    public static bool HasTakenEffect(string step, Registers r) =>
        step == "look again" || (step is "allocate" or "set mask" or "install" or "double" && r.R == 0);

    /// <summary><c>Sum</c>. The result is in <c>X</c>.</summary>
    public Instruction[] Sum()
    {
        var b = new ProgramBuilder();
        b.Read("read base added", Order.Acquire, _ => Added, (r, v) => b.To("read base subtracted", r with { X = v }));
        b.Read("read base subtracted", Order.Acquire, _ => Subtracted, (r, v) => b.To("look for cells", r with { X = r.X - v }));
        b.Read("look for cells", Order.Acquire, _ => Array, (r, v) => v == 0 ? new(Outcome.Done, r) : b.To("read added", r with { P = v, N = 1 }));
        b.Read("read added", Order.Acquire, r => Total(r.P, r.N, Added), (r, v) => b.To("read subtracted", r with { X = r.X + v }));
        b.Read("read subtracted", Order.Acquire, r => Total(r.P, r.N, Subtracted), (r, v) =>
            r.N == cells ? new(Outcome.Done, r with { X = r.X - v }) : b.To("read added", r with { N = r.N + 1, X = r.X - v }));
        return b.Build();
    }

    /// <summary><c>UpperBound</c>. The result is in <c>X</c>.</summary>
    public Instruction[] UpperBound()
    {
        var b = new ProgramBuilder();
        UpperBound(b, r => new(Outcome.Done, r));
        return b.Build();
    }

    /// <summary>The steps of an <c>UpperBound</c> as part of a longer call, which starts it at "pass 1: base".</summary>
    public void UpperBound(ProgramBuilder b, Func<Registers, Outcome> done)
    {
        int first = change == Change.AddedFirst ? Added : Subtracted;
        Pass(1, first, () => b.To("pass 2: base", default), done);
        Pass(2, 1 - first, null, done);

        void Pass(int pass, int kind, Func<Outcome>? next, Func<Registers, Outcome> end)
        {
            int sign = kind == Added ? 1 : -1;
            bool looks = pass == 1 || change != Change.LookOnce;
            b.Read($"pass {pass}: base", Order.Acquire, _ => kind, (r, v) =>
            {
                r = r with { X = r.X + (sign * v) };
                return looks ? b.To($"pass {pass}: look for cells", r) : r.P == 0 ? end(r) : b.To($"pass {pass}: cell", r with { N = 1 });
            });
            b.Read($"pass {pass}: look for cells", Order.Acquire, _ => Array, (r, v) =>
                v == 0 ? After(r with { P = 0 }) : b.To($"pass {pass}: cell", r with { P = v, N = 1 }));
            b.Read($"pass {pass}: cell", Order.Acquire, r => Total(r.P, r.N, kind), (r, v) =>
            {
                r = r with { X = r.X + (sign * v) };
                return r.N == cells ? After(r with { N = 0 }) : b.To($"pass {pass}: cell", r with { N = r.N + 1 });
            });

            Outcome After(Registers r) => next is null ? end(r) : next() with { Registers = r };
        }
    }
}
