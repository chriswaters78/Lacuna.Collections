using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.BoundedQueuePrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Both modes of <see cref="LockFreeBoundedQueue{T}"/> on a memory that reorders whatever <see cref="Volatile"/> and
/// <see cref="Interlocked"/> don't forbid, for a few calls. Checks that every item taken or peeked is whole and the right
/// one, that nothing is lost or added out of turn, and that no two writes to one location are unordered.
/// </summary>
public class WeakMemoryTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, true, "EE DD P")]
    [InlineData(1, false, "EE DD P")]
    [InlineData(1, true, "EEE DDD PP")]
    [InlineData(1, true, "EEE DDD CC")]
    [InlineData(2, true, "EEE RD C")]
    [InlineData(2, true, "EEE DR P")]
    [InlineData(2, false, "EEEE RR P")]
    [InlineData(3, true, "EEEE RD P")]
    public void OneToOne_IsRight(int capacity, bool clears, string calls) =>
        AssertRight(capacity, clears, single: true, calls, Change.None);

    [Theory]
    [InlineData(1, true, "EE DD P")]
    [InlineData(1, false, "EE DD P")]
    [InlineData(1, true, "EEE DDD P")]
    [InlineData(1, true, "EE EE DD D")]
    [InlineData(1, true, "E E DD P")]
    [InlineData(2, true, "EE DD P")]
    [InlineData(2, true, "EEE RR")]
    [InlineData(1, true, "EE DD C")]
    public void Default_IsRight(int capacity, bool clears, string calls) =>
        AssertRight(capacity, clears, single: false, calls, Change.None);

    [Theory]
    [InlineData(true, "PlainPublish", "EE DD")]
    [InlineData(true, "PlainFree", "EE DD")]
    [InlineData(true, "NoPeekFence", "EE DD P")]
    [InlineData(true, "NoClearBarrier", "EE DD P")]
    [InlineData(true, "TailAfterPublish", "E D C")]
    [InlineData(false, "PlainPublish", "EE DD")]
    [InlineData(false, "PlainFree", "EE DD")]
    [InlineData(false, "NoPeekFence", "EE DD P")]
    public void AMissingOrder_IsFound(bool single, string change, string calls)
    {
        string? failure = Run(1, clears: true, single, calls, Enum.Parse<Change>(change), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    /// <summary>
    /// Why <c>TryEnqueueSingle</c> has a barrier between reading the stamp that frees the slot and writing the item. Without
    /// it, release and acquire alone let a peek see the new item and still see the old stamp. Without a peek there is
    /// nothing to go wrong.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneToOne_WithoutTheBarrier_RestsOnMoreThanReleaseAndAcquire(bool clears)
    {
        string? failure = Run(1, clears, single: true, "EE D P", Change.NoItemBarrier, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("a peek returned a torn, cleared or later item", failure);
        AssertRight(1, clears, single: true, "EEE DDD", Change.NoItemBarrier);
    }

    /// <summary>
    /// The checker itself, on the standard small examples: that it allows the reorderings it should, and no others.
    /// </summary>
    [Theory]
    [InlineData("message passing", false, false, true)]
    [InlineData("message passing", true, false, false)]
    [InlineData("message passing", false, true, false)]
    [InlineData("store buffering", true, false, true)]
    [InlineData("store buffering", true, true, false)]
    [InlineData("three threads", false, false, true)]
    [InlineData("three threads", true, false, false)]
    public void TheChecker_AllowsWhatItShould(string example, bool isVolatile, bool fence, bool allowed)
    {
        const int X = 0;
        const int Y = 1;
        Order write = isVolatile ? Order.Release : Order.Plain;
        Order read = isVolatile || fence ? Order.Acquire : Order.Plain;
        Order fenceOrder = example == "store buffering" ? Order.Full : Order.Release;
        Instruction[] Fence() => fence ? [new("fence", Access.Fence, fenceOrder, _ => 0, _ => 0, _ => 0, Next)] : [];

        Instruction[][] threads = example switch
        {
            // One thread writes X then Y. Can another see Y and not X?
            "message passing" =>
            [
                [Write(X, Order.Plain), .. Fence(), Write(Y, write)],
                [Read(Y, read, SeesIt), Read(X, Order.Plain, MissesIt)],
            ],

            // Each of two threads writes one and reads the other. Can both miss the other's write?
            "store buffering" =>
            [
                [Write(X, write), .. Fence(), Read(Y, read, BothMiss)],
                [Write(Y, write), .. Fence(), Read(X, read, BothMiss)],
            ],

            // One writes X, a second sees it and writes Y. Can a third see Y and not X?
            _ =>
            [
                [Write(X, write)],
                [Read(X, read, SeesIt), Write(Y, write)],
                [Read(Y, read, SeesIt), Read(X, Order.Plain, MissesIt)],
            ],
        };

        // Each step goes to the next one; the last ends the call.
        Instruction[][][] calls = [.. threads.Select(steps => new[]
        {
            steps.Select((step, i) => step with
            {
                After = (Registers r, int value, ref Abstract seen) =>
                {
                    Outcome outcome = step.After(r, value, ref seen);
                    return outcome.Next == Outcome.Done || i + 1 == steps.Length ? outcome with { Next = Outcome.Done } : outcome with { Next = i + 1 };
                },
            }).ToArray(),
        })];
        string? found = WeakMemory.Run([0, 0], default, calls, out _);
        Assert.Equal(allowed, found is not null);

        static Outcome Next(Registers r, int value, ref Abstract seen) => new(0, r);
        static Outcome SeesIt(Registers r, int value, ref Abstract seen) => new(value == 1 ? 0 : Outcome.Done, r);
        static Outcome MissesIt(Registers r, int value, ref Abstract seen) => new(0, r, value == 0 ? "allowed" : null);
        static Outcome BothMiss(Registers r, int value, ref Abstract seen)
        {
            seen.Front += value == 0 ? 1 : 0;       // a count of the threads that missed
            return new(0, r, seen.Front == 2 ? "allowed" : null);
        }

        static Instruction Write(int location, Order order) => new("write", Access.Write, order, _ => location, _ => 1, _ => 0, Next);
        static Instruction Read(int location, Order order, After after) => new("read", Access.Read, order, _ => location, _ => 0, _ => 0, after);
    }

    private void AssertRight(int capacity, bool clears, bool single, string calls, Change change)
    {
        string? failure = Run(capacity, clears, single, calls, change, out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    /// <summary>Runs one thread for each word of <paramref name="calls"/>, making the calls its letters stand for.</summary>
    private static string? Run(int capacity, bool clears, bool single, string calls, Change change, out int states)
    {
        var programs = new BoundedQueuePrograms(capacity, clears, rangeLength: 2, change);
        int start = BoundedQueuePrograms.HeadLap * programs.Lap;
        Instruction[][][] threads = [.. calls.Split(' ').Select(thread => thread.Select(call => call switch
        {
            'E' => single ? programs.SingleEnqueue : programs.Enqueue,
            'D' => single ? programs.SingleDequeue : programs.Dequeue,
            'R' => single ? programs.SingleRange : programs.Range,
            'C' => programs.Count,
            _ => single ? programs.SinglePeek : programs.Peek,
        }).ToArray())];
        return WeakMemory.Run(programs.InitialMemory(), new Abstract { Front = start, Back = start }, threads, out states);
    }
}
