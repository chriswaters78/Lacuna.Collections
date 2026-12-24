using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// A counter that many threads can add to at once without contending on one memory location: a base value, then,
/// once two threads collide on it, padded cells picked by the current processor (Java's <c>LongAdder</c>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Add(long)"/> is lock-free and allocation-free, except that the first collision allocates the cells,
/// once. It never throws: callers count a write that has already taken effect, so if there's no memory for the cells
/// the add goes to the base value, and the next collision tries again. Until then every add goes to one base value, so
/// an uncontended counter costs one compare-and-swap and a few bytes. After a collision an add goes to the cell of
/// <see cref="Thread.GetCurrentProcessorId"/>, masked to the cells in use. An add that collides on a cell doubles the
/// cells in use, up to the processor count rounded up to a power of two; if its compare-and-swap failed, it then adds
/// with <see cref="Interlocked.Add(ref long, long)"/>, which can't fail.
/// </para>
/// <para>
/// All the cells are allocated on the first collision and only the number in use grows, so a value is never
/// copied from one array to another while threads are adding to it.
/// </para>
/// <para>
/// <b>Two totals.</b> The base and each cell keep what was added and what was subtracted apart, side by side on one
/// cache line, so an add is still one atomic step on one line. Both only grow, which is what makes
/// <see cref="UpperBound"/> possible. Two threads collide when either total changes under an add, as they share the line.
/// </para>
/// <para>
/// <b>Two readings.</b> No reading is linearizable, since each reads the base and every cell one after another.
/// <see cref="Sum"/> is the better estimate: while adds are in flight it can miss some and include later ones, so it is
/// off by at most the amounts added and subtracted while it runs, in either direction, and can be negative.
/// <see cref="UpperBound"/> is never less than the value at one instant during the call. Once every add has returned,
/// both are exact.
/// </para>
/// </remarks>
internal sealed class StripedCounter
{
    /// <summary>The number of cells: the processor count rounded up to a power of two.</summary>
    private static readonly int s_maxCells = (int)BitOperations.RoundUpToPowerOf2((uint)Environment.ProcessorCount);

    private Totals _base;

    /// <summary>
    /// <see langword="null"/> until two adds collide on <see cref="_base"/>; then <see cref="s_maxCells"/> + 1
    /// padded cells, of which element 0 is unused (see <see cref="PaddedTotals"/>).
    /// </summary>
    private PaddedTotals[]? _cells;

    /// <summary>The number of cells in use, less one; always a power of two less one.</summary>
    private int _cellMask;

    /// <summary>What <see cref="TryAdd"/> found.</summary>
    private enum Outcome
    {
        /// <summary>Added, and nobody else touched the totals meanwhile.</summary>
        Alone,

        /// <summary>Added, but another thread changed the other total meanwhile.</summary>
        Shared,

        /// <summary>Not added: another thread changed the same total first.</summary>
        Lost,
    }

    /// <summary>The number of cells in use: 0 before the first collision. For tests.</summary>
    internal int CellsInUse => Volatile.Read(ref _cells) is null ? 0 : Volatile.Read(ref _cellMask) + 1;

    /// <summary>The most cells a counter uses on this machine. For tests.</summary>
    internal static int MaxCells => s_maxCells;

    /// <summary>Adds one.</summary>
    public void Increment() => Add(1);

    /// <summary>Subtracts one.</summary>
    public void Decrement() => Add(-1);

    /// <summary>Adds <paramref name="delta"/>, which may be negative. Lock-free; never throws.</summary>
    public void Add(long delta)
    {
        PaddedTotals[]? cells = Volatile.Read(ref _cells);
        if (cells is null)
        {
            Outcome first = TryAdd(ref _base, delta);
            if (first == Outcome.Alone)
            {
                return;
            }

            cells = TryCreateCells();
            if (first == Outcome.Shared)
            {
                return;
            }

            if (cells is null)
            {
                AddAnyway(ref _base, delta);
                return;
            }
        }

        int mask = Volatile.Read(ref _cellMask);
        ref Totals cell = ref cells[(ConcurrencyHooks.CurrentProcessorId() & mask) + 1].Value;
        Outcome outcome = TryAdd(ref cell, delta);
        if (outcome != Outcome.Alone)
        {
            // Two threads share this cell: spread over twice as many, then add without a retry loop.
            if (mask + 1 < s_maxCells)
            {
                Interlocked.CompareExchange(ref _cellMask, (mask << 1) | 1, mask);
            }

            if (outcome == Outcome.Lost)
            {
                AddAnyway(ref cell, delta);
            }
        }
    }

    /// <summary>
    /// The base plus every cell. Exact when no add is in flight; otherwise an estimate (see the remarks).
    /// </summary>
    public long Sum()
    {
        long sum = Volatile.Read(ref _base.Added) - Volatile.Read(ref _base.Subtracted);
        ConcurrencyHooks.Point();
        PaddedTotals[]? cells = Volatile.Read(ref _cells);
        if (cells is not null)
        {
            // Cells beyond the mask in use are zero until they're used, so summing them all is always right.
            for (int i = 1; i < cells.Length; i++)
            {
                ref Totals cell = ref cells[i].Value;
                sum += Volatile.Read(ref cell.Added) - Volatile.Read(ref cell.Subtracted);
                ConcurrencyHooks.Point();
            }
        }

        return sum;
    }

    /// <summary>
    /// A number that is at least the counter's value at one instant during the call, whatever other threads do
    /// meanwhile. Exact when no add is in flight; otherwise above that value by at most the amounts added and
    /// subtracted during the call.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It reads everything subtracted first, and only then everything added. Take the instant between the two passes.
    /// Both totals only grow, so the first pass found no more subtracted than there was then, and the second no less
    /// added.
    /// </para>
    /// <para>
    /// The same holds without appeal to one clock, on a weak memory model. Suppose each subtraction follows the addition
    /// it undoes, by any chain of synchronized steps between threads. The reads are acquiring and the adds are
    /// interlocked, so once the first pass has seen a subtraction, the second sees its addition; and it sees every
    /// addition that happened before the call. So the additions not undone when the call starts, and not undone during
    /// it, are all in the result.
    /// </para>
    /// <para>
    /// The cells are looked up again for the second pass so that the instant is the one between the passes, even if they
    /// were made during the first. With one look, it would be the instant of that look.
    /// </para>
    /// </remarks>
    public long UpperBound()
    {
        long subtracted = Volatile.Read(ref _base.Subtracted);
        ConcurrencyHooks.Point();
        PaddedTotals[]? cells = Volatile.Read(ref _cells);
        for (int i = 1; i < cells?.Length; i++)
        {
            subtracted += Volatile.Read(ref cells[i].Value.Subtracted);
            ConcurrencyHooks.Point();
        }

        long added = Volatile.Read(ref _base.Added);
        ConcurrencyHooks.Point();
        cells = Volatile.Read(ref _cells);
        for (int i = 1; i < cells?.Length; i++)
        {
            added += Volatile.Read(ref cells[i].Value.Added);
            ConcurrencyHooks.Point();
        }

        return added - subtracted;
    }

    /// <summary>
    /// Adds by one compare-and-swap, which fails if another thread adds to the same total first. Also says whether the
    /// other total changed meanwhile: that didn't stop the add, but the two threads fought over the cache line.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Outcome TryAdd(ref Totals totals, long delta)
    {
        ref long mine = ref (delta < 0 ? ref totals.Subtracted : ref totals.Added);
        ref long other = ref (delta < 0 ? ref totals.Added : ref totals.Subtracted);
        long current = Volatile.Read(ref mine);
        long before = Volatile.Read(ref other);
        ConcurrencyHooks.Point();
        if (Interlocked.CompareExchange(ref mine, current + Math.Abs(delta), current) != current)
        {
            return Outcome.Lost;
        }

        return Volatile.Read(ref other) == before ? Outcome.Alone : Outcome.Shared;
    }

    private static void AddAnyway(ref Totals totals, long delta) =>
        Interlocked.Add(ref delta < 0 ? ref totals.Subtracted : ref totals.Added, Math.Abs(delta));

    /// <summary>Makes the cells, or returns those another thread made; <see langword="null"/> if there is no memory.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private PaddedTotals[]? TryCreateCells()
    {
        PaddedTotals[] created;
        try
        {
            ConcurrencyHooks.AllocationPoint();
            created = new PaddedTotals[s_maxCells + 1];
        }
        catch (OutOfMemoryException)
        {
            return null;
        }

        // Start with two cells; a loser of this race drops its array, which held nothing yet.
        Interlocked.CompareExchange(ref _cellMask, Math.Min(1, s_maxCells - 1), 0);
        return Interlocked.CompareExchange(ref _cells, created, null) ?? created;
    }
}
