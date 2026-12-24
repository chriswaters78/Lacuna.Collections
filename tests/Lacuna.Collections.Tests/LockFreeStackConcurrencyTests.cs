using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Stress tests (no item lost or duplicated, every snapshot a real stack, the elimination array used and left clean)
/// and linearizability runs with the concurrency hooks on, many of them through the elimination array.
/// </summary>
public class LockFreeStackConcurrencyTests(ITestOutputHelper output)
{
    // ---- Stress ----

    public static TheoryData<int, bool> StressCases() => new()
    {
        // threads, hooks
        { 2, false },
        { 4, false },
        { 8, false },
        { 16, false },
        { 4, true },
        { 8, true },
    };

    /// <summary>
    /// Every thread pushes tagged items (one at a time and in ranges) and pops (one at a time and in ranges), so pushes
    /// and pops collide on the top and pair up in the elimination array. Every item pushed comes out exactly once.
    /// </summary>
    [Theory]
    [MemberData(nameof(StressCases))]
    public void PushersAndPoppers_LoseNothing_DuplicateNothing(int threads, bool hooks)
    {
        var stack = new LockFreeStack<long>();
        var pushed = new long[threads];
        var popped = new List<long>[threads];
        long badSnapshots = 0;

        StressRunner.Run(
            output,
            $"Stack, {threads} threads",
            threads + 1,
            worker =>
            {
                int index = worker.Index;
                if (index == threads)
                {
                    // A monitor: every snapshot holds each item at most once, and Count is never negative.
                    var seen = new HashSet<long>();
                    while (worker.KeepRunning)
                    {
                        seen.Clear();
                        foreach (long item in stack)
                        {
                            if (!seen.Add(item))
                            {
                                Interlocked.Increment(ref badSnapshots);
                            }
                        }

                        if (stack.Count < 0)
                        {
                            Interlocked.Increment(ref badSnapshots);
                        }
                    }

                    return;
                }

                // Items are (thread << 32) | sequence, with sequences from 1.
                var mine = new List<long>();
                popped[index] = mine;
                long sequence = 1;
                var batch = new long[4];
                while (worker.KeepRunning)
                {
                    switch (worker.Random.Next(10))
                    {
                        case < 4:
                            stack.Push(((long)index << 32) | sequence++);
                            break;
                        case 4:
                        {
                            int n = worker.Random.Next(1, batch.Length + 1);
                            for (int i = 0; i < n; i++)
                            {
                                batch[i] = ((long)index << 32) | sequence++;
                            }

                            stack.PushRange(batch.AsSpan(0, n));
                            break;
                        }

                        case 5:
                        {
                            int taken = stack.TryPopRange(batch.AsSpan(0, worker.Random.Next(1, batch.Length + 1)));
                            mine.AddRange(batch.AsSpan(0, taken));
                            break;
                        }

                        default:
                            if (stack.TryPop(out long item))
                            {
                                mine.Add(item);
                            }

                            break;
                    }
                }

                pushed[index] = sequence - 1;
            },
            () =>
            {
                Assert.Equal(0, badSnapshots);
                stack.CheckInvariants();
                long[] rest = stack.ToArray();
                Assert.Equal(rest.Length, stack.Count);
                AssertEachItemOnce(pushed, popped.Append([.. rest]));
                output.WriteLine($"Pushed {pushed.Sum():N0} items; {rest.Length} left; elimination width {stack.EliminationWidth()}.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// One thread pushes increasing numbers while others pop. A stack's contents then always decrease from the top,
    /// so every snapshot (enumeration, <c>ToArray</c>) must decrease too, and <c>Count</c> must match some real length.
    /// </summary>
    [Fact]
    public void Snapshots_AreRealStates_WhileThreadsPushAndPop()
    {
        var stack = new LockFreeStack<long>();
        long badSnapshots = 0;
        long snapshots = 0;

        StressRunner.Run(
            output,
            "Stack snapshots",
            5,
            worker =>
            {
                switch (worker.Index)
                {
                    case 0:
                        for (long value = 1; worker.KeepRunning; value++)
                        {
                            stack.Push(value);
                        }

                        break;

                    case 1:
                        while (worker.KeepRunning)
                        {
                            long[] items = stack.ToArray();
                            if (!IsDecreasing(items))
                            {
                                Interlocked.Increment(ref badSnapshots);
                            }

                            long previous = long.MaxValue;
                            foreach (long item in stack)
                            {
                                if (item >= previous)
                                {
                                    Interlocked.Increment(ref badSnapshots);
                                }

                                previous = item;
                            }

                            Interlocked.Increment(ref snapshots);
                        }

                        break;

                    default:
                        var buffer = new long[3];
                        while (worker.KeepRunning)
                        {
                            if (worker.Random.Next(4) == 0)
                            {
                                int taken = stack.TryPopRange(buffer);
                                if (!IsDecreasing(buffer.AsSpan(0, taken)))
                                {
                                    Interlocked.Increment(ref badSnapshots);
                                }
                            }
                            else
                            {
                                stack.TryPop(out _);
                            }
                        }

                        break;
                }
            },
            () =>
            {
                Assert.Equal(0, badSnapshots);
                Assert.True(snapshots > 0);
                stack.CheckInvariants();
            },
            until: () => Volatile.Read(ref snapshots) > 0);
    }

    /// <summary>
    /// Two threads that only push and pop through the elimination array, as contended calls do, so most items change
    /// hands there. Every item still comes out exactly once, and offers that time out leave no node behind in a slot.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EliminatedPairs_LoseNothing_DuplicateNothing(bool hooks)
    {
        const int Threads = 4;
        var stack = new LockFreeStack<long>();
        var pushed = new long[Threads];
        var popped = new List<long>[Threads];
        long handedOver = 0;

        StressRunner.Run(
            output,
            "Stack elimination",
            Threads,
            worker =>
            {
                int index = worker.Index;
                var mine = new List<long>();
                popped[index] = mine;
                long sequence = 1;
                while (worker.KeepRunning)
                {
                    if (index % 2 == 0)
                    {
                        if (stack.PushViaElimination(((long)index << 32) | sequence++))
                        {
                            Interlocked.Increment(ref handedOver);
                        }
                    }
                    else if (stack.TryPopViaElimination(out long item, out _))
                    {
                        mine.Add(item);
                    }
                }

                pushed[index] = sequence - 1;
            },
            () =>
            {
                stack.CheckInvariants();
                AssertEachItemOnce(pushed, popped.Append([.. stack.ToArray()]));
                Assert.True(handedOver > 0, "No item changed hands in the elimination array.");
                output.WriteLine($"{handedOver:N0} of {pushed.Sum():N0} items changed hands in the elimination array.");
            },
            hooks: hooks,
            until: () => Volatile.Read(ref handedOver) > 0);
    }

    // ---- Linearizability ----

    public static TheoryData<int, int, bool> LinearizabilityCases() => new()
    {
        // threads, operations per thread, through the elimination array
        { 3, 8, false },
        { 4, 6, false },
        { 3, 8, true },
        { 4, 6, true },
    };

    /// <summary>
    /// Short histories of every operation. With <c>elimination</c>, half the pushes and pops go through the
    /// elimination array as contended calls do, so pushes and pops that overlap often pair up there.
    /// </summary>
    [Theory]
    [MemberData(nameof(LinearizabilityCases))]
    public void EveryOperation_IsLinearizable(int threads, int opsPerThread, bool elimination)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.");
        }

        LinearizabilityReport report = LinearizabilityRunner.Run(
            output,
            $"Stack, {threads} threads{(elimination ? ", through the elimination array" : "")}",
            threads,
            opsPerThread,
            runs: 2000,
            random =>
            {
                int prefill = random.Next(3);
                int[] initial = [.. Enumerable.Range(1, prefill).Select(i => -i)];
                var stack = new LockFreeStack<int>();
                foreach (int item in initial)
                {
                    stack.Push(item);
                }

                return (Stack: stack, Initial: initial.Reverse().ToArray(), Next: new int[threads]);
            },
            (state, random, thread) =>
            {
                LockFreeStack<int> stack = state.Stack;
                bool viaArray = elimination && random.Next(2) == 0;
                switch (random.Next(20))
                {
                    case < 7:
                    {
                        int value = (thread * 1000) + ++state.Next[thread];
                        if (viaArray)
                        {
                            stack.PushViaElimination(value);
                        }
                        else
                        {
                            stack.Push(value);
                        }

                        return new StackOp(StackOpKind.Push, true, value);
                    }

                    case < 14:
                    {
                        int item;
                        bool success = viaArray ? stack.TryPopViaElimination(out item, out _) : stack.TryPop(out item);
                        return new StackOp(StackOpKind.Pop, success, success ? item : 0);
                    }

                    case 14:
                    {
                        int[] items = [(thread * 1000) + ++state.Next[thread], (thread * 1000) + ++state.Next[thread]];
                        stack.PushRange(items);
                        return new StackOp(StackOpKind.PushRange, true, Items: items);
                    }

                    case 15:
                    {
                        var destination = new int[random.Next(1, 4)];
                        int taken = stack.TryPopRange(destination);
                        return new StackOp(StackOpKind.PopRange, taken > 0, Requested: destination.Length, Items: destination[..taken]);
                    }

                    case 16:
                    {
                        bool success = stack.TryPeek(out int item);
                        return new StackOp(StackOpKind.Peek, success, success ? item : 0);
                    }

                    case 17:
                        return new StackOp(StackOpKind.IsEmpty, stack.IsEmpty);

                    case 18:
                        return new StackOp(StackOpKind.Count, true, stack.Count);

                    default:
                        if (random.Next(3) == 0)
                        {
                            stack.Clear();
                            return new StackOp(StackOpKind.Clear, true);
                        }

                        return new StackOp(StackOpKind.Count, true, stack.ToArray().Length);
                }
            },
            (state, history) => LinearizabilityChecker.Check(history, new StackSpec(state.Initial)));

        report.AssertLinearizable("Stack");
    }

    private static bool IsDecreasing(ReadOnlySpan<long> items)
    {
        for (int i = 1; i < items.Length; i++)
        {
            if (items[i] >= items[i - 1])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Thread <c>t</c> pushed items 1 to <c>pushed[t]</c>; together the lists must hold each exactly once.</summary>
    private static void AssertEachItemOnce(long[] pushed, IEnumerable<List<long>> lists)
    {
        var seen = new HashSet<long>();
        long total = 0;
        foreach (long item in lists.SelectMany(list => list))
        {
            int thread = (int)(item >> 32);
            long sequence = item & uint.MaxValue;
            Assert.InRange(thread, 0, pushed.Length - 1);
            Assert.InRange(sequence, 1, pushed[thread]);
            Assert.True(seen.Add(item), $"Thread {thread}'s item {sequence} came out twice.");
            total++;
        }

        Assert.Equal(pushed.Sum(), total);
    }
}
