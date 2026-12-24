using System.Numerics;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// The operations of <see cref="LockFreeBoundedQueue{T}"/> as lists of steps, so that one description can run both on an
/// interleaving memory (<see cref="OneToOneTests"/>) and on a weak one (<see cref="WeakMemoryTests"/>).
/// docs/design/proofs/bounded-queue-one-to-one.md gives the argument.
/// </summary>
/// <remarks>As in <see cref="BoundedQueueModel"/>, the item enqueued at a position is that position, in two halves.</remarks>
internal sealed class BoundedQueuePrograms
{
    /// <summary>The lap the head starts in, so that every position, even of the last lap's items, is above 0.</summary>
    public const int HeadLap = 2;

    [Flags]
    internal enum Change
    {
        None = 0,

        // Wrong on any memory.

        /// <summary>
        /// The single producer moves the tail after it publishes the item, as it used to: then <c>Count</c> can be too low.
        /// </summary>
        TailAfterPublish = 1,

        /// <summary>The bug fixed in c3a6f24: the single consumer clears the slot without marking it first.</summary>
        NoClearingMark = 2,

        /// <summary>The single consumer moves the head before it frees the slot.</summary>
        HeadBeforeFree = 4,

        /// <summary>A range frees the head's slot first instead of last.</summary>
        RangeFreesHeadFirst = 16,

        /// <summary>A peek doesn't look at the stamp again.</summary>
        PeekWithoutStamp = 32,

        /// <summary>Not a bug in the one-to-one mode: a peek doesn't look at the head again.</summary>
        PeekWithoutHead = 64,

        // Wrong only on a weak memory.

        /// <summary>The stamp that publishes an item is a plain write.</summary>
        PlainPublish = 128,

        /// <summary>The stamp that frees a slot is a plain write.</summary>
        PlainFree = 256,

        /// <summary>A peek has no fence between reading the item and checking it.</summary>
        NoPeekFence = 512,

        /// <summary>The single consumer has no write barrier between marking the slot and clearing it.</summary>
        NoClearBarrier = 1024,

        /// <summary>The single producer has no write barrier between reading the stamp and writing the item.</summary>
        NoItemBarrier = 2048,
    }

    private readonly bool _clears;
    private readonly int _rangeLength;
    private readonly Change _change;

    public BoundedQueuePrograms(int capacity, bool clears, int rangeLength = 2, Change change = Change.None)
    {
        Capacity = capacity;
        _clears = clears;
        _rangeLength = rangeLength;
        _change = change;
        Lap = (int)BitOperations.RoundUpToPowerOf2((uint)capacity + 1);
        SingleEnqueue = BuildSingleEnqueue();
        SingleDequeue = BuildSingleDequeue(range: false);
        SingleRange = BuildSingleDequeue(range: true);
        SinglePeek = BuildPeek(single: true);
        SingleIsEmpty = BuildSingleIsEmpty();
        Count = BuildCount();
        Enqueue = BuildEnqueue();
        Dequeue = BuildDequeue();
        Range = BuildRange();
        Peek = BuildPeek(single: false);
    }

    public int Capacity { get; }

    public int Lap { get; }

    public Instruction[] SingleEnqueue { get; }

    public Instruction[] SingleDequeue { get; }

    public Instruction[] SingleRange { get; }

    public Instruction[] SinglePeek { get; }

    public Instruction[] SingleIsEmpty { get; }

    public Instruction[] Enqueue { get; }

    public Instruction[] Dequeue { get; }

    public Instruction[] Range { get; }

    public Instruction[] Peek { get; }

    /// <summary><c>Count</c>, which is the same in both modes.</summary>
    public Instruction[] Count { get; }

    // ---- Shared memory: head, tail, then each slot's stamp and item ----

    public const int Head = 0;
    public const int Tail = 1;

    public int Locations => 2 + (3 * Capacity);

    public int Stamp(int position) => 2 + (3 * (position % Lap));

    private int Half0(int position) => Stamp(position) + 1;

    private int Half1(int position) => Stamp(position) + 2;

    /// <summary>The stamp of a slot being cleared: negative, as in the queue.</summary>
    public static int Clearing(int position) => -position;

    public int[] InitialMemory()
    {
        var memory = new int[Locations];
        memory[Head] = memory[Tail] = HeadLap * Lap;
        for (int i = 0; i < Capacity; i++)
        {
            memory[Stamp(i)] = (HeadLap * Lap) + i;
        }

        return memory;
    }

    public int Next(int p) => (p % Lap) + 1 < Capacity ? p + 1 : p - (p % Lap) + Lap;

    public int Advance(int p, int by)
    {
        for (int i = 0; i < by; i++)
        {
            p = Next(p);
        }

        return p;
    }

    public int Sequence(int p) => (p / Lap * Capacity) + (p % Lap);

    public int Length(in Abstract queue) => Sequence(queue.Back) - Sequence(queue.Front);

    // ---- One producer, one consumer ----

    private Instruction[] BuildSingleEnqueue()
    {
        var b = new ProgramBuilder();
        bool tailLast = Has(Change.TailAfterPublish);
        string afterTail = Has(Change.NoItemBarrier) ? "write half 0" : "barrier";
        b.Read("read tail", Order.Acquire, _ => Tail, (r, v) => b.To("read stamp", r with { P = v }));
        b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (Registers r, int v, ref Abstract q) =>
            v == r.P ? b.To(tailLast ? afterTail : "move tail", r)
            : v == r.P - Lap + 1 || v == Clearing(r.P - Lap) ? Answer(q, Length(q) == Capacity, "\"full\" when it wasn't")
            : Throws(r, v));
        if (!tailLast)
        {
            b.Write("move tail", Order.Release, _ => Tail, r => Next(r.P), r => b.To(afterTail, r));
        }

        b.Fence("barrier", Order.Release, r => b.To("write half 0", r));
        b.Write("write half 0", Order.Plain, r => Half0(r.P), r => r.P, r => b.To("write half 1", r));
        b.Write("write half 1", Order.Plain, r => Half1(r.P), r => r.P, r => b.To("publish", r));
        b.Write("publish", Has(Change.PlainPublish) ? Order.Plain : Order.Release, r => Stamp(r.P), r => r.P + 1, (Registers r, int _, ref Abstract q) =>
        {
            string? wrong = Append(ref q, r.P);
            return wrong is not null || !tailLast ? Finish(wrong) : b.To("move tail", r);
        });
        if (tailLast)
        {
            b.Write("move tail", Order.Release, _ => Tail, r => Next(r.P), _ => Finish(null));
        }

        return b.Build();
    }

    /// <summary>
    /// The head's slot is freed last. <c>N</c> is the number of items taken, <c>X</c> which one a range is on. The queue's
    /// two methods differ only in how they count.
    /// </summary>
    private Instruction[] BuildSingleDequeue(bool range)
    {
        var b = new ProgramBuilder();
        bool headFirst = Has(Change.HeadBeforeFree);
        bool headSlotFirst = Has(Change.RangeFreesHeadFirst);
        b.Read("read head", Order.Acquire, _ => Head, (r, v) => b.To(range ? "count" : "read stamp", new Registers(v, 0, 0)));
        if (range)
        {
            b.Read("count", Order.Acquire, r => Stamp(Advance(r.P, r.N)), (Registers r, int v, ref Abstract q) =>
            {
                if (v == Advance(r.P, r.N) + 1)
                {
                    r = r with { N = r.N + 1 };
                    return r.N < _rangeLength ? b.To("count", r) : Begin(r);
                }

                // Nothing ready: the queue is empty now, whatever the next read finds.
                return r.N > 0 ? Begin(r)
                    : q.Instants && Length(q) != 0 ? Finish("a range found nothing in a queue that wasn't empty")
                    : b.To("read stamp again", r);
            });
            b.Read("read stamp again", Order.Acquire, r => Stamp(r.P), (r, v) => v == r.P || v == r.P + 1 ? Finish(null) : Throws(r, v));

            // The items after the first.
            b.Read("take later half 0", Order.Plain, r => Half0(Later(r)), (r, v) => Taken(v == Later(r), b.To("take later half 1", r)));
            b.Read("take later half 1", Order.Plain, r => Half1(Later(r)), (r, v) => Taken(v == Later(r), b.To(_clears ? "clear later half 0" : "free later", r)));
            b.Write("clear later half 0", Order.Plain, r => Half0(Later(r)), _ => 0, r => b.To("clear later half 1", r));
            b.Write("clear later half 1", Order.Plain, r => Half1(Later(r)), _ => 0, r => b.To("free later", r));
            b.Write("free later", FreeOrder, r => Stamp(Later(r)), r => Later(r) + Lap, r =>
                r.X + 1 < r.N ? b.To("take later half 0", r with { X = r.X + 1 }) : b.To(headSlotFirst ? "move head" : "take half 0", r));
        }
        else
        {
            b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (Registers r, int v, ref Abstract q) =>
                v == r.P + 1 ? b.To("take half 0", r with { N = 1 })
                : v == r.P ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't")
                : Throws(r, v));
        }

        // The first item, whose slot the head still points at.
        b.Read("take half 0", Order.Plain, r => Half0(r.P), (r, v) => Taken(v == r.P, b.To("take half 1", r)));
        b.Read("take half 1", Order.Plain, r => Half1(r.P), (r, v) => Taken(v == r.P, b.To(AfterTaking, r)));
        if (headFirst)
        {
            b.Write("move head", Order.Release, _ => Head, r => Advance(r.P, r.N), r => b.To(_clears ? Mark : "free", r));
        }

        b.Write("mark", Order.Release, r => Stamp(r.P), r => Clearing(r.P), r => b.To(Has(Change.NoClearBarrier) ? "clear half 0" : "clear barrier", r));
        b.Fence("clear barrier", Order.Release, r => b.To("clear half 0", r));
        b.Write("clear half 0", Order.Plain, r => Half0(r.P), _ => 0, r => b.To("clear half 1", r));
        b.Write("clear half 1", Order.Plain, r => Half1(r.P), _ => 0, r => b.To("free", r));
        b.Write("free", FreeOrder, r => Stamp(r.P), r => r.P + Lap, (Registers r, int _, ref Abstract q) =>
        {
            string? wrong = Remove(ref q, r.P, r.N);
            return wrong is not null || headFirst ? Finish(wrong)
                : headSlotFirst && r.N > 1 ? b.To("take later half 0", r with { X = 1 })
                : b.To("move head", r);
        });
        if (!headFirst)
        {
            b.Write("move head", Order.Release, _ => Head, r => Advance(r.P, r.N), _ => Finish(null));
        }

        return b.Build();

        Outcome Begin(Registers r) => r.N > 1 && !headSlotFirst ? b.To("take later half 0", r with { X = 1 }) : b.To("take half 0", r);

        int Later(Registers r) => Advance(r.P, r.X);
    }

    private string Mark => Has(Change.NoClearingMark) ? "clear half 0" : "mark";

    private string AfterTaking => Has(Change.HeadBeforeFree) ? "move head" : _clears ? Mark : "free";

    private Order FreeOrder => Has(Change.PlainFree) ? Order.Plain : Order.Release;

    private Instruction[] BuildSingleIsEmpty()
    {
        var b = new ProgramBuilder();
        b.Read("read head", Order.Acquire, _ => Head, (r, v) => b.To("read stamp", new Registers(v, 0, 0)));
        b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (Registers r, int v, ref Abstract q) =>
            v == r.P + 1 ? b.To("read head again", r with { X = Length(q) > 0 ? 1 : 0 })
            : v == r.P ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't")
            : b.To("read head", default));
        b.Read("read head again", Order.Acquire, _ => Head, (Registers r, int v, ref Abstract q) =>
            v == r.P ? Answer(q, r.X == 1, "\"not empty\" when it was") : b.To("read head", default));
        return b.Build();
    }

    // ---- Both modes ----

    /// <summary>
    /// <c>Count</c> is never below the length at either read. On a weak memory there is no length to compare it with, but
    /// the tail it reads is never behind the head: every item whose dequeue it has seen, it has also seen counted.
    /// </summary>
    private Instruction[] BuildCount()
    {
        var b = new ProgramBuilder();
        b.Read("read head", Order.Acquire, _ => Head, (Registers r, int v, ref Abstract q) => b.To("read tail", new Registers(v, Length(q), 0)));
        b.Read("read tail", Order.Acquire, _ => Tail, (Registers r, int v, ref Abstract q) =>
        {
            int count = Sequence(v) - Sequence(r.P);
            return count < 0 ? Finish("Count found the tail behind the head")
                : Answer(q, Math.Min(count, Capacity) >= Math.Max(r.N, Length(q)), "Count was below the length");
        });
        return b.Build();
    }

    /// <summary>A peek. With one producer and one consumer, a slot not yet written means "empty" without a look at the tail.</summary>
    private Instruction[] BuildPeek(bool single)
    {
        var b = new ProgramBuilder();
        b.Read("read head", Order.Acquire, _ => Head, (r, v) => b.To("read stamp", new Registers(v, 1, 0)));
        b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (Registers r, int v, ref Abstract q) =>
            v == r.P + 1 ? b.To("read half 0", r)
            : v != r.P ? b.To("read head", default)
            : single ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't")
            : b.To("read tail", r));
        b.Read("read half 0", Order.Plain, r => Half0(r.P), (r, v) => b.To("read half 1", r with { N = v == r.P ? r.N : 0 }));
        b.Read("read half 1", Order.Plain, r => Half1(r.P), (r, v) =>
            b.To(!Has(Change.NoPeekFence) ? "fence" : "read stamp again", r with { N = v == r.P ? r.N : 0 }));
        b.Fence("fence", Order.Full, r => b.To(Has(Change.PeekWithoutStamp) ? "read head again" : "read stamp again", r));
        b.Read("read stamp again", Order.Acquire, r => Stamp(r.P), (Registers r, int v, ref Abstract q) =>
        {
            // With one consumer this is the instant that counts: it may free the slot before it moves the head.
            r = r with { X = q.Front == r.P && Length(q) > 0 ? 1 : 0 };
            return v != r.P + 1 ? b.To("read head", default) : Has(Change.PeekWithoutHead) ? Return(r, q) : b.To("read head again", r);
        });
        b.Read("read head again", Order.Acquire, _ => Head, (Registers r, int v, ref Abstract q) =>
            v == r.P ? Return(r, q) : b.To("read head", default));
        if (!single)
        {
            b.Read("read tail", Order.Acquire, _ => Tail, (Registers r, int v, ref Abstract q) =>
                v == r.P ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't") : b.To("read head", default));
        }

        return b.Build();

        Outcome Return(Registers r, in Abstract q) =>
            r.N == 0 ? Finish("a peek returned a torn, cleared or later item")
            : Has(Change.PeekWithoutStamp) ? Finish(null)
            : Answer(q, r.X == 1, "a peek returned an item that wasn't at the front");
    }

    // ---- The default mode ----

    private Instruction[] BuildEnqueue()
    {
        var b = new ProgramBuilder();
        b.Read("read tail", Order.Acquire, _ => Tail, (r, v) => b.To("read stamp", new Registers(v, 0, 0)));
        b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (r, v) =>
            v == r.P ? b.To("claim", r) : v == r.P - Lap + 1 ? b.To("read head", r) : b.To("read tail", default));
        b.CompareAndSwap("claim", _ => Tail, r => r.P, r => Next(r.P), (Registers r, int v, ref Abstract q) =>
            v != r.P ? b.To("read stamp", new Registers(v, 0, 0)) : Append(ref q, r.P) is { } wrong ? Finish(wrong) : b.To("write half 0", r));
        b.Write("write half 0", Order.Plain, r => Half0(r.P), r => r.P, r => b.To("write half 1", r));
        b.Write("write half 1", Order.Plain, r => Half1(r.P), r => r.P, r => b.To("publish", r));
        b.Write("publish", Has(Change.PlainPublish) ? Order.Plain : Order.Release, r => Stamp(r.P), r => r.P + 1, _ => Finish(null));
        b.Read("read head", Order.Acquire, _ => Head, (Registers r, int v, ref Abstract q) =>
            v == r.P - Lap ? Answer(q, Length(q) == Capacity, "\"full\" when it wasn't") : b.To("read tail", default));
        return b.Build();
    }

    private Instruction[] BuildDequeue()
    {
        var b = new ProgramBuilder();
        b.Read("read head", Order.Acquire, _ => Head, (r, v) => b.To("read stamp", new Registers(v, 0, 0)));
        b.Read("read stamp", Order.Acquire, r => Stamp(r.P), (r, v) =>
            v == r.P + 1 ? b.To("claim", r) : v == r.P ? b.To("read tail", r) : b.To("read head", default));
        b.CompareAndSwap("claim", _ => Head, r => r.P, r => Next(r.P), (Registers r, int v, ref Abstract q) =>
            v != r.P ? b.To("read stamp", new Registers(v, 0, 0)) : Remove(ref q, r.P, 1) is { } wrong ? Finish(wrong) : b.To("take half 0", r));
        b.Read("take half 0", Order.Plain, r => Half0(r.P), (r, v) => Taken(v == r.P, b.To("take half 1", r)));
        b.Read("take half 1", Order.Plain, r => Half1(r.P), (r, v) => Taken(v == r.P, b.To(_clears ? "clear half 0" : "free", r)));
        b.Write("clear half 0", Order.Plain, r => Half0(r.P), _ => 0, r => b.To("clear half 1", r));
        b.Write("clear half 1", Order.Plain, r => Half1(r.P), _ => 0, r => b.To("free", r));
        b.Write("free", FreeOrder, r => Stamp(r.P), r => r.P + Lap, _ => Finish(null));
        b.Read("read tail", Order.Acquire, _ => Tail, (Registers r, int v, ref Abstract q) =>
            v == r.P ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't") : b.To("read head", default));
        return b.Build();
    }

    private Instruction[] BuildRange()
    {
        var b = new ProgramBuilder();
        b.Read("read head", Order.Acquire, _ => Head, (r, v) => b.To("count", new Registers(v, 0, 0)));
        b.Read("count", Order.Acquire, r => Stamp(Advance(r.P, r.N)), (r, v) =>
            v == Advance(r.P, r.N) + 1
                ? b.To(r.N + 1 < _rangeLength ? "count" : "claim", r with { N = r.N + 1 })
                : b.To(r.N > 0 ? "claim" : "read stamp again", r));
        b.CompareAndSwap("claim", _ => Head, r => r.P, r => Advance(r.P, r.N), (Registers r, int v, ref Abstract q) =>
            v != r.P ? b.To("count", new Registers(v, 0, 0)) : Remove(ref q, r.P, r.N) is { } wrong ? Finish(wrong) : b.To("take half 0", r));
        b.Read("take half 0", Order.Plain, r => Half0(Item(r)), (r, v) => Taken(v == Item(r), b.To("take half 1", r)));
        b.Read("take half 1", Order.Plain, r => Half1(Item(r)), (r, v) => Taken(v == Item(r), b.To(_clears ? "clear half 0" : "free", r)));
        b.Write("clear half 0", Order.Plain, r => Half0(Item(r)), _ => 0, r => b.To("clear half 1", r));
        b.Write("clear half 1", Order.Plain, r => Half1(Item(r)), _ => 0, r => b.To("free", r));
        b.Write("free", FreeOrder, r => Stamp(Item(r)), r => Item(r) + Lap, r =>
            r.X + 1 < r.N ? b.To("take half 0", r with { X = r.X + 1 }) : Finish(null));
        b.Read("read stamp again", Order.Acquire, r => Stamp(r.P), (r, v) => v == r.P ? b.To("read tail", r) : b.To("read head", default));
        b.Read("read tail", Order.Acquire, _ => Tail, (Registers r, int v, ref Abstract q) =>
            v == r.P ? Answer(q, Length(q) == 0, "\"empty\" when it wasn't") : b.To("read head", default));
        return b.Build();

        int Item(Registers r) => Advance(r.P, r.X);
    }

    // ---- What a step can say ----

    private bool Has(Change change) => (_change & change) != 0;

    private static Outcome Finish(string? wrong) => new(Outcome.Done, default, wrong);

    private static Outcome Answer(in Abstract queue, bool right, string wrong) => Finish(right || !queue.Instants ? null : wrong);

    private static Outcome Taken(bool right, Outcome next) => right ? next : Finish("a dequeue took a torn, cleared or later item");

    private static Outcome Throws(Registers r, int stamp) => Finish($"the queue throws though the promise was kept: stamp {stamp} at position {r.P}");

    private string? Append(ref Abstract queue, int position)
    {
        if (position != queue.Back || Length(queue) >= Capacity)
        {
            return "an item added to a full queue, or out of order";
        }

        queue.Back = Next(position);
        return null;
    }

    private string? Remove(ref Abstract queue, int position, int count)
    {
        if (position != queue.Front || Length(queue) < count)
        {
            return "items removed that weren't at the front";
        }

        queue.Front = Advance(position, count);
        return null;
    }
}
