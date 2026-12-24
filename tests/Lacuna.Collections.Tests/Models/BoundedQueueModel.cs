using System.Numerics;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// An abstract model of <see cref="LockFreeBoundedQueue{T}"/> in its default mode: the same reads, writes and
/// compare-and-swaps, one per step, on a few threads and a small ring. It is data, not threads, so every interleaving
/// can be tried. docs/design/proofs/bounded-queue.md maps each step to its line of the queue and gives the argument.
/// </summary>
/// <remarks>
/// <para>
/// <b>The abstract queue</b> is the positions from the head to the tail. The item enqueued at position <c>p</c> is <c>p</c>
/// itself, in two halves, so a torn, cleared, stale or misplaced item is always seen. No step looks at an item's value, so
/// nothing is lost by choosing it.
/// </para>
/// <para>
/// <b>Memory</b> is sequentially consistent: steps interleave, and are never reordered. Ordering is argued separately.
/// </para>
/// <para>
/// <b>Any number of operations.</b> Only the differences between positions matter, so the ring is shifted down a lap
/// whenever the head passes one (<see cref="Normalize"/>). The states are then finite though the threads never stop.
/// </para>
/// </remarks>
internal sealed class BoundedQueueModel
{
    /// <summary>The lap the head is kept in. Two laps lie below it: the last one, and one for all older positions.</summary>
    private const int HeadLap = 2;

    public BoundedQueueModel(int capacity, bool clears = true, int rangeLength = 2, Plant plant = Plant.None)
    {
        Capacity = capacity;
        Clears = clears;
        RangeLength = rangeLength;
        Planted = plant;
        Lap = plant == Plant.NoRoomBetweenLaps ? capacity : (int)BitOperations.RoundUpToPowerOf2((uint)capacity + 1);
    }

    public int Capacity { get; }

    /// <summary>The distance between laps: the queue's <c>_lapSize</c>.</summary>
    public int Lap { get; }

    /// <summary>Whether a dequeue clears its slot, as it does when the item type holds references.</summary>
    public bool Clears { get; }

    /// <summary>The length of the span given to <c>TryDequeueRange</c>.</summary>
    public int RangeLength { get; }

    public Plant Planted { get; }

    /// <summary>A bug planted in the model, to show that the checks find it.</summary>
    internal enum Plant
    {
        None,

        /// <summary>A dequeue that finds its slot unwritten answers "empty" without looking at the tail.</summary>
        EmptyWithoutTail,

        /// <summary>An enqueue that finds the last lap's item answers "full" without looking at the head.</summary>
        FullWithoutHead,

        /// <summary>An enqueue stamps the slot before it writes the item.</summary>
        PublishBeforeWrite,

        /// <summary>A dequeue frees the slot before it clears it.</summary>
        FreeBeforeClear,

        /// <summary>An enqueue claims the tail without looking at the stamp.</summary>
        ClaimWithoutStamp,

        /// <summary>A peek returns without looking at the head again.</summary>
        PeekWithoutHead,

        /// <summary>Laps are one capacity apart, as in Vyukov's original, with a capacity of 1.</summary>
        NoRoomBetweenLaps,

        /// <summary>Not a bug by default: a peek returns without looking at the stamp again.</summary>
        PeekWithoutStamp,
    }

    /// <summary>What a slot is being used for. A ghost: the queue doesn't store it, and no step reads it.</summary>
    internal enum Phase : byte
    {
        Free,
        Writing,
        Full,
        Reading,
    }

    /// <summary>The next step of a thread. Each does at most one access to shared memory.</summary>
    internal enum Pc : byte
    {
        Idle,
        EnqReadTail, EnqReadStamp, EnqClaim, EnqReadHead, EnqWrite0, EnqWrite1, EnqPublish,
        DeqReadHead, DeqReadStamp, DeqClaim, DeqReadTail,
        Take0, Take1, Clear0, Clear1, Release,
        RangeReadHead, RangeCount, RangeClaim, RangeReadStamp, RangeReadTail,
        PeekReadHead, PeekReadStamp, PeekRead0, PeekRead1, PeekStampAgain, PeekHeadAgain, PeekReadTail,
        EmptyReadHead, EmptyReadStamp, EmptyHeadAgain, EmptyReadTail,
        CountReadHead, CountReadTail,
    }

    /// <summary>The operations that change the queue.</summary>
    public static readonly Pc[] Writers = [Pc.EnqReadTail, Pc.DeqReadHead, Pc.RangeReadHead];

    /// <summary>The operations that only read it. None writes shared memory, so one can't affect another thread.</summary>
    public static readonly Pc[] Readers = [Pc.PeekReadHead, Pc.EmptyReadHead, Pc.CountReadHead];

    /// <summary>One thread: its next step, and what it remembers.</summary>
    /// <param name="Pc">The next step.</param>
    /// <param name="Pos">The head or tail it read, or the position it has claimed.</param>
    /// <param name="Ready">A range's items counted or still to take; for Count, the queue's length when it read the head.</param>
    /// <param name="Good">Whether every half a peek has read is the item of <paramref name="Pos"/>.</param>
    internal readonly record struct Local(Pc Pc, int Pos = 0, int Ready = 0, bool Good = true);

    /// <summary>Shared memory, and the ghost phases.</summary>
    internal sealed class Shared
    {
        public int Head;
        public int Tail;
        public readonly int[] Stamp;
        public readonly int[] Half0;
        public readonly int[] Half1;
        public readonly Phase[] Phase;

        public Shared(int capacity)
        {
            Stamp = new int[capacity];
            Half0 = new int[capacity];
            Half1 = new int[capacity];
            Phase = new Phase[capacity];
        }

        public void CopyFrom(Shared other)
        {
            Head = other.Head;
            Tail = other.Tail;
            other.Stamp.CopyTo(Stamp, 0);
            other.Half0.CopyTo(Half0, 0);
            other.Half1.CopyTo(Half1, 0);
            other.Phase.CopyTo(Phase, 0);
        }
    }

    public Shared Initial()
    {
        var shared = new Shared(Capacity) { Head = HeadLap * Lap, Tail = HeadLap * Lap };
        for (int i = 0; i < Capacity; i++)
        {
            shared.Stamp[i] = (HeadLap * Lap) + i;
        }

        return shared;
    }

    // ---- Positions ----

    public int Index(int position) => position % Lap;

    public int Next(int position) => Index(position) + 1 < Capacity ? position + 1 : position - Index(position) + Lap;

    public int Advance(int position, int by)
    {
        for (int i = 0; i < by; i++)
        {
            position = Next(position);
        }

        return position;
    }

    /// <summary>The queue's <c>Sequence</c>: how many positions come before this one.</summary>
    public int Sequence(int position) => (position / Lap * Capacity) + Index(position);

    public int Length(Shared s) => Sequence(s.Tail) - Sequence(s.Head);

    // ---- Steps ----

    /// <summary>Takes a thread's next step. Returns what is wrong with an answer or an item it took, or null.</summary>
    public string? Step(Shared s, ref Local t)
    {
        int p = t.Pos;
        int i = Index(p);
        switch (t.Pc)
        {
            // TryEnqueue. A lost race and a wait both come back to reading the tail.
            case Pc.EnqReadTail:
                t = new Local(Pc.EnqReadStamp, s.Tail);
                return null;

            case Pc.EnqReadStamp:
                int stamp = s.Stamp[i];
                t = stamp == p || Planted == Plant.ClaimWithoutStamp ? t with { Pc = Pc.EnqClaim }
                    : stamp + Lap == p + 1 ? t with { Pc = Pc.EnqReadHead }
                    : new Local(Pc.EnqReadTail);
                if (t.Pc == Pc.EnqReadHead && Planted == Plant.FullWithoutHead)
                {
                    t = default;
                    return Length(s) == Capacity ? null : "\"full\" when it wasn't";
                }

                return null;

            case Pc.EnqClaim:
                if (s.Tail != p)
                {
                    t = new Local(Pc.EnqReadStamp, s.Tail);
                    return null;
                }

                if (Length(s) >= Capacity)
                {
                    return "an item added to a full queue";
                }

                s.Tail = Next(p);       // commit: p joins the abstract queue
                s.Phase[i] = Phase.Writing;
                t = t with { Pc = Planted == Plant.PublishBeforeWrite ? Pc.EnqPublish : Pc.EnqWrite0 };
                return null;

            case Pc.EnqReadHead:
                if (s.Head + Lap != p)
                {
                    t = new Local(Pc.EnqReadTail);
                    return null;
                }

                t = default;
                return Length(s) == Capacity ? null : "\"full\" when it wasn't";

            case Pc.EnqWrite0:
                s.Half0[i] = p;
                t = t with { Pc = Pc.EnqWrite1 };
                return null;

            case Pc.EnqWrite1:
                s.Half1[i] = p;
                t = Planted == Plant.PublishBeforeWrite ? default : t with { Pc = Pc.EnqPublish };
                return null;

            case Pc.EnqPublish:
                s.Stamp[i] = p + 1;
                s.Phase[i] = Phase.Full;
                t = Planted == Plant.PublishBeforeWrite ? t with { Pc = Pc.EnqWrite0 } : default;
                return null;

            // TryDequeue.
            case Pc.DeqReadHead:
                t = new Local(Pc.DeqReadStamp, s.Head);
                return null;

            case Pc.DeqReadStamp:
                stamp = s.Stamp[i];
                t = stamp == p + 1 ? t with { Pc = Pc.DeqClaim }
                    : stamp == p ? t with { Pc = Pc.DeqReadTail }
                    : new Local(Pc.DeqReadHead);
                if (t.Pc == Pc.DeqReadTail && Planted == Plant.EmptyWithoutTail)
                {
                    t = default;
                    return Length(s) == 0 ? null : "\"empty\" when it wasn't";
                }

                return null;

            case Pc.DeqClaim:
                if (s.Head != p)
                {
                    t = new Local(Pc.DeqReadStamp, s.Head);
                    return null;
                }

                return Claim(s, ref t, 1);

            case Pc.DeqReadTail:
            case Pc.RangeReadTail:
            case Pc.PeekReadTail:
            case Pc.EmptyReadTail:
                if (s.Tail != p)
                {
                    t = new Local(Restart(t.Pc));
                    return null;
                }

                t = default;
                return Length(s) == 0 ? null : "\"empty\" when it wasn't";

            // Release: read the item, clear the slot, free it; then the next item of a range.
            case Pc.Take0:
                t = t with { Pc = Pc.Take1 };
                return s.Half0[i] == p ? null : "a dequeue took a wrong or cleared item";

            case Pc.Take1:
                t = t with { Pc = Planted == Plant.FreeBeforeClear ? Pc.Release : Clears ? Pc.Clear0 : Pc.Release };
                return s.Half1[i] == p ? null : "a dequeue took a wrong or cleared item";

            case Pc.Clear0:
                s.Half0[i] = 0;
                t = t with { Pc = Pc.Clear1 };
                return null;

            case Pc.Clear1:
                s.Half1[i] = 0;
                t = Planted == Plant.FreeBeforeClear ? NextItem(t) : t with { Pc = Pc.Release };
                return null;

            case Pc.Release:
                s.Stamp[i] = p + Lap;
                s.Phase[i] = Phase.Free;
                t = Planted == Plant.FreeBeforeClear ? t with { Pc = Pc.Clear0 } : NextItem(t);
                return null;

            // TryDequeueRange.
            case Pc.RangeReadHead:
                t = new Local(Pc.RangeCount, s.Head);
                return null;

            case Pc.RangeCount:
                int end = Advance(p, t.Ready);
                if (s.Stamp[Index(end)] == end + 1)
                {
                    t = t with { Ready = t.Ready + 1, Pc = t.Ready + 1 == RangeLength ? Pc.RangeClaim : Pc.RangeCount };
                }
                else
                {
                    t = t with { Pc = t.Ready > 0 ? Pc.RangeClaim : Pc.RangeReadStamp };
                }

                return null;

            case Pc.RangeClaim:
                if (s.Head != p)
                {
                    t = new Local(Pc.RangeCount, s.Head);
                    return null;
                }

                return Claim(s, ref t, t.Ready);

            case Pc.RangeReadStamp:
                t = s.Stamp[i] == p ? t with { Pc = Pc.RangeReadTail } : new Local(Pc.RangeReadHead);
                return null;

            // TryPeek.
            case Pc.PeekReadHead:
                t = new Local(Pc.PeekReadStamp, s.Head);
                return null;

            case Pc.PeekReadStamp:
                stamp = s.Stamp[i];
                t = stamp == p + 1 ? t with { Pc = Pc.PeekRead0 }
                    : stamp == p ? t with { Pc = Pc.PeekReadTail }
                    : new Local(Pc.PeekReadHead);
                return null;

            case Pc.PeekRead0:
                t = t with { Pc = Pc.PeekRead1, Good = s.Half0[i] == p };
                return null;

            case Pc.PeekRead1:
                t = t with
                {
                    Pc = Planted == Plant.PeekWithoutStamp ? Pc.PeekHeadAgain : Pc.PeekStampAgain,
                    Good = t.Good && s.Half1[i] == p,
                };
                return null;

            case Pc.PeekStampAgain:
                if (s.Stamp[i] != p + 1)
                {
                    t = new Local(Pc.PeekReadHead);
                    return null;
                }

                if (Planted == Plant.PeekWithoutHead)
                {
                    bool whole = t.Good;
                    t = default;
                    return whole ? null : "a peek returned a torn or cleared item";
                }

                t = t with { Pc = Pc.PeekHeadAgain };
                return null;

            case Pc.PeekHeadAgain:
                if (s.Head != p)
                {
                    t = new Local(Pc.PeekReadHead);
                    return null;
                }

                bool good = t.Good;
                t = default;
                return !good ? "a peek returned a torn or cleared item"
                    : Length(s) == 0 ? "a peek found an item in an empty queue"
                    : null;

            // IsEmpty.
            case Pc.EmptyReadHead:
                t = new Local(Pc.EmptyReadStamp, s.Head);
                return null;

            case Pc.EmptyReadStamp:
                stamp = s.Stamp[i];
                t = stamp == p + 1 ? t with { Pc = Pc.EmptyHeadAgain }
                    : stamp == p ? t with { Pc = Pc.EmptyReadTail }
                    : new Local(Pc.EmptyReadHead);
                return null;

            case Pc.EmptyHeadAgain:
                if (s.Head != p)
                {
                    t = new Local(Pc.EmptyReadHead);
                    return null;
                }

                t = default;
                return Length(s) > 0 ? null : "\"not empty\" when it was";

            // Count.
            case Pc.CountReadHead:
                t = new Local(Pc.CountReadTail, s.Head, Length(s));
                return null;

            case Pc.CountReadTail:
                int raw = Sequence(s.Tail) - Sequence(p);
                int before = t.Ready;
                t = default;
                return raw < 0 ? "Count needed its lower clamp"
                    : Math.Min(raw, Capacity) < Math.Max(before, Length(s)) ? "Count was below the length at one of its reads"
                    : null;

            default:
                throw new InvalidOperationException($"No step {t.Pc}.");
        }
    }

    private string? Claim(Shared s, ref Local t, int count)
    {
        if (Length(s) < count)
        {
            return "more items removed than the queue held";
        }

        for (int j = 0, q = t.Pos; j < count; j++, q = Next(q))
        {
            s.Phase[Index(q)] = Phase.Reading;
        }

        s.Head = Advance(t.Pos, count);     // commit: the first count items leave the abstract queue
        t = t with { Pc = Pc.Take0, Ready = count };
        return null;
    }

    private Local NextItem(Local t) => t.Ready > 1 ? new Local(Pc.Take0, Next(t.Pos), t.Ready - 1) : default;

    private static Pc Restart(Pc pc) => pc switch
    {
        Pc.DeqReadTail => Pc.DeqReadHead,
        Pc.RangeReadTail => Pc.RangeReadHead,
        Pc.PeekReadTail => Pc.PeekReadHead,
        _ => Pc.EmptyReadHead,
    };

    /// <summary>Whether the step only reads shared memory. A failed compare-and-swap does too.</summary>
    public static bool OnlyReads(Shared s, Local t) => t.Pc switch
    {
        Pc.EnqClaim => s.Tail != t.Pos,
        Pc.DeqClaim or Pc.RangeClaim => s.Head != t.Pos,
        Pc.EnqWrite0 or Pc.EnqWrite1 or Pc.EnqPublish or Pc.Clear0 or Pc.Clear1 or Pc.Release => false,
        _ => true,
    };

    // ---- The invariant ----

    public static bool IsWriting(Pc pc) => pc is Pc.EnqWrite0 or Pc.EnqWrite1 or Pc.EnqPublish;

    public static bool IsTaking(Pc pc) => pc is Pc.Take0 or Pc.Take1 or Pc.Clear0 or Pc.Clear1 or Pc.Release;

    /// <summary>The shared part (G1 to G3 in the document): what is wrong, or null.</summary>
    public string? CheckShared(Shared s)
    {
        int length = Length(s);
        if (length < 0 || length > Capacity)
        {
            return $"G1: the queue's length is {length}";
        }

        int p = s.Head;
        for (int j = 0; j < Capacity; j++, p = Next(p))
        {
            int i = Index(p);
            bool ok = j < length
                ? s.Phase[i] switch
                {
                    Phase.Writing => s.Stamp[i] == p,
                    Phase.Full => s.Stamp[i] == p + 1 && s.Half0[i] == p && s.Half1[i] == p,
                    _ => false,
                }
                : s.Phase[i] switch
                {
                    Phase.Free => s.Stamp[i] == p && (!Clears || (s.Half0[i] == 0 && s.Half1[i] == 0)),
                    Phase.Reading => s.Stamp[i] == p - Lap + 1,
                    _ => false,
                };
            if (!ok)
            {
                return $"{(j < length ? "G2" : "G3")}: the slot of position {p} is {s.Phase[i]} with stamp {s.Stamp[i]}";
            }
        }

        return null;
    }

    /// <summary>One thread's part (L in the document): what it may rely on at its next step.</summary>
    public bool CheckLocal(Shared s, in Local t)
    {
        int p = t.Pos;
        int i = Index(p);
        switch (t.Pc)
        {
            case Pc.Idle or Pc.EnqReadTail or Pc.DeqReadHead or Pc.RangeReadHead or Pc.PeekReadHead or Pc.EmptyReadHead or Pc.CountReadHead:
                return true;

            // A position read from the tail or the head is never ahead of it.
            case Pc.EnqReadStamp or Pc.EnqReadHead:
                return p <= s.Tail;
            case Pc.DeqReadStamp or Pc.DeqReadTail or Pc.RangeReadStamp or Pc.RangeReadTail
                or Pc.PeekReadStamp or Pc.PeekReadTail or Pc.EmptyReadStamp or Pc.EmptyReadTail:
                return p <= s.Head;

            // What the stamp said still holds, if the tail or the head hasn't moved.
            case Pc.EnqClaim:
                return p < s.Tail || (p == s.Tail && s.Stamp[i] == p);
            case Pc.DeqClaim or Pc.EmptyHeadAgain:
                return p < s.Head || (p == s.Head && FullFrom(s, p, 1));
            case Pc.RangeCount or Pc.RangeClaim:
                return (t.Pc == Pc.RangeCount || t.Ready > 0) && (p < s.Head || (p == s.Head && FullFrom(s, p, t.Ready)));
            case Pc.PeekRead0 or Pc.PeekRead1 or Pc.PeekStampAgain or Pc.PeekHeadAgain:
                return p < s.Head || (p == s.Head && FullFrom(s, p, 1) && t.Good);

            // What it has claimed is its own.
            case Pc.EnqWrite0 or Pc.EnqWrite1 or Pc.EnqPublish:
                return s.Head <= p && p < s.Tail && s.Phase[i] == Phase.Writing
                    && (t.Pc == Pc.EnqWrite0 || s.Half0[i] == p)
                    && (t.Pc != Pc.EnqPublish || s.Half1[i] == p);
            case Pc.Take0 or Pc.Take1 or Pc.Clear0 or Pc.Clear1 or Pc.Release:
                for (int j = 0, q = p; j < t.Ready; j++, q = Next(q))
                {
                    int k = Index(q);
                    if (q >= s.Head || q + Lap < s.Tail || s.Phase[k] != Phase.Reading || s.Stamp[k] != q + 1
                        || (j > 0 && (s.Half0[k] != q || s.Half1[k] != q)))
                    {
                        return false;
                    }
                }

                return t.Ready > 0 && t.Pc switch
                {
                    Pc.Take0 => s.Half0[i] == p && s.Half1[i] == p,
                    Pc.Take1 => s.Half1[i] == p,
                    Pc.Clear1 => s.Half0[i] == 0,
                    Pc.Release => !Clears || (s.Half0[i] == 0 && s.Half1[i] == 0),
                    _ => true,
                };

            case Pc.CountReadTail:
                return p <= s.Head && t.Ready <= Capacity && Sequence(s.Tail) - Sequence(p) >= t.Ready;

            default:
                return false;
        }
    }

    private bool FullFrom(Shared s, int position, int count)
    {
        if (Length(s) < count)
        {
            return false;
        }

        for (int j = 0; j < count; j++, position = Next(position))
        {
            if (s.Phase[Index(position)] != Phase.Full)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The part between two threads (D in the document): no position is claimed by both.</summary>
    public bool CheckPair(in Local t, in Local u)
    {
        int ofT = IsWriting(t.Pc) ? 1 : IsTaking(t.Pc) ? t.Ready : 0;
        int ofU = IsWriting(u.Pc) ? 1 : IsTaking(u.Pc) ? u.Ready : 0;
        for (int j = 0, p = t.Pos; j < ofT; j++, p = Next(p))
        {
            for (int k = 0, q = u.Pos; k < ofU; k++, q = Next(q))
            {
                if (p == q)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // ---- A finite set of states ----

    /// <summary>
    /// Shifts every position down a lap while the head is above <see cref="HeadLap"/>. A position a thread read so long
    /// ago that it would fall below lap 0 stays in lap 0: it equals no stamp, head or tail either way, and is only
    /// ever compared.
    /// </summary>
    public void Normalize(Shared s, Local[] threads)
    {
        while (s.Head / Lap > HeadLap)
        {
            s.Head -= Lap;
            s.Tail -= Lap;
            for (int i = 0; i < Capacity; i++)
            {
                s.Stamp[i] -= Lap;
                s.Half0[i] = Math.Max(0, s.Half0[i] - Lap);
                s.Half1[i] = Math.Max(0, s.Half1[i] - Lap);
            }

            for (int i = 0; i < threads.Length; i++)
            {
                if (threads[i].Pos >= Lap)
                {
                    threads[i] = threads[i] with { Pos = threads[i].Pos - Lap };
                }
            }
        }
    }

    /// <summary>One number per state. Threads are sorted: which one is which makes no difference.</summary>
    public UInt128 Encode(Shared s, Local[] threads)
    {
        Span<uint> codes = stackalloc uint[threads.Length];
        for (int i = 0; i < threads.Length; i++)
        {
            Local t = threads[i];
            codes[i] = ((uint)t.Pc << 9) | (Bits(t.Pos) << 4) | ((uint)t.Ready << 1) | (t.Good ? 1u : 0u);
        }

        codes.Sort();
        UInt128 code = 0;
        foreach (uint c in codes)
        {
            code = (code << 15) | c;
        }

        code = (code << 10) | (Bits(s.Head) << 5) | Bits(s.Tail);
        for (int i = 0; i < Capacity; i++)
        {
            code = (code << 17) | (Bits(s.Stamp[i]) << 12) | (Bits(s.Half0[i]) << 7) | (Bits(s.Half1[i]) << 2) | (uint)s.Phase[i];
        }

        return code;
    }

    public void Decode(UInt128 code, Shared s, Local[] threads)
    {
        for (int i = Capacity - 1; i >= 0; i--)
        {
            uint slot = (uint)(code & 0x1FFFF);
            code >>= 17;
            s.Phase[i] = (Phase)(slot & 3);
            s.Half1[i] = (int)((slot >> 2) & 31);
            s.Half0[i] = (int)((slot >> 7) & 31);
            s.Stamp[i] = (int)(slot >> 12);
        }

        s.Tail = (int)(code & 31);
        s.Head = (int)((code >> 5) & 31);
        code >>= 10;
        for (int i = threads.Length - 1; i >= 0; i--)
        {
            uint c = (uint)(code & 0x7FFF);
            code >>= 15;
            threads[i] = new Local((Pc)(c >> 9), (int)((c >> 4) & 31), (int)((c >> 1) & 7), (c & 1) != 0);
        }
    }

    private static uint Bits(int position) =>
        position is >= 0 and < 32 ? (uint)position : throw new InvalidOperationException($"Position {position} doesn't fit.");
}
