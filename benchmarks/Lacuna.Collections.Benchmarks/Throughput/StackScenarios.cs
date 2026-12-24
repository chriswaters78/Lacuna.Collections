using System.Collections.Concurrent;
using System.Diagnostics;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Multi-threaded scenarios for <see cref="LockFreeStack{T}"/> against <see cref="ConcurrentStack{T}"/> and a
/// <see cref="Stack{T}"/> under a lock, holding <see cref="long"/>s. Every call counts as one operation, including a
/// pop that finds the stack empty. Stacks start with 1,024 items. With <c>--latency</c>, each thread times the first
/// call of every batch.
/// </summary>
internal static class StackScenarios
{
    private const int Prefill = 1024;

    public static IEnumerable<ThroughputScenario> All()
    {
        yield return new("Stack: even push and pop (each call picked at random)", "operations", _ => true, Candidates(Mix.Even));
        yield return new("Stack: every thread pushes then pops", "operations", _ => true, Candidates(Mix.Pairs));
        yield return new("Stack: push-heavy, 2/3 Push and 1/3 TryPopRange of 2", "operations", _ => true, Candidates(Mix.PushHeavy));
        yield return new("Stack: half the threads Push, half TryPopRange of 8 (no pops to pair with)", "items pushed", n => n >= 2 && n % 2 == 0, Candidates(Mix.Drain));
    }

    private enum Mix
    {
        Even,
        Pairs,
        PushHeavy,
        Drain,
    }

    private static ThroughputCandidate[] Candidates(Mix mix) =>
    [
        Candidate("ConcurrentStack (baseline)", () => new ConcurrentStackAdapter(new ConcurrentStack<long>()), mix),
        Candidate("lock + Stack", () => new LockedStackAdapter(new Stack<long>(), new Lock()), mix),
        Candidate("LockFreeStack", () => new LockFreeAdapter(new LockFreeStack<long>()), mix),
    ];

    /// <summary>A candidate for one mix. <typeparamref name="TStack"/> is a struct, so each loop compiles per stack type.</summary>
    private static ThroughputCandidate Candidate<TStack>(string name, Func<TStack> create, Mix mix)
        where TStack : struct, IStackAdapter => new(name, _ =>
    {
        TStack stack = create();
        for (int i = 0; i < Prefill; i++)
        {
            stack.Push(i);
        }

        return (index, stop) => mix switch
        {
            Mix.Even => Even(stack, stop, index),
            Mix.Pairs => Pairs(stack, stop, index),
            Mix.Drain => index % 2 == 0 ? Pushes(stack, stop, index) : Drains(stack, stop),
            _ => PushHeavy(stack, stop, index),
        };
    });

    private static long Even<TStack>(TStack stack, StopFlag stop, int thread)
        where TStack : struct, IStackAdapter
    {
        uint random = (uint)(thread + 1) * 0x9E3779B9u | 1;
        long operations = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                stack.Push(0);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                random ^= random << 13;
                random ^= random >> 17;
                random ^= random << 5;
                if ((random & 1) == 0)
                {
                    stack.Push(i);
                }
                else
                {
                    stack.TryPop(out _);
                }
            }

            operations += ThroughputScenarios.Batch;
        }

        return operations;
    }

    private static long Pairs<TStack>(TStack stack, StopFlag stop, int thread)
        where TStack : struct, IStackAdapter
    {
        long operations = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                stack.Push(0);
                long middle = Stopwatch.GetTimestamp();
                stack.TryPop(out _);
                long end = Stopwatch.GetTimestamp();
                stop.RecordLatency(thread, middle - start);
                stop.RecordLatency(thread, end - middle);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                stack.Push(i);
                stack.TryPop(out _);
            }

            operations += 2 * ThroughputScenarios.Batch;
        }

        return operations;
    }

    private static long PushHeavy<TStack>(TStack stack, StopFlag stop, int thread)
        where TStack : struct, IStackAdapter
    {
        long operations = 0;
        var buffer = new long[2];
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                stack.Push(0);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                if (i % 3 == 2)
                {
                    stack.TryPopRange(buffer);
                }
                else
                {
                    stack.Push(i);
                }
            }

            operations += ThroughputScenarios.Batch;
        }

        return operations;
    }

    private static long Pushes<TStack>(TStack stack, StopFlag stop, int thread)
        where TStack : struct, IStackAdapter
    {
        long operations = 0;
        bool sample = stop.SampleLatency;
        while (!stop.IsSet)
        {
            int first = 0;
            if (sample)
            {
                long start = Stopwatch.GetTimestamp();
                stack.Push(0);
                stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                first = 1;
            }

            for (int i = first; i < ThroughputScenarios.Batch; i++)
            {
                stack.Push(i);
            }

            operations += ThroughputScenarios.Batch;
        }

        return operations;
    }

    private static long Drains<TStack>(TStack stack, StopFlag stop)
        where TStack : struct, IStackAdapter
    {
        var buffer = new long[8];
        while (!stop.IsSet)
        {
            for (int i = 0; i < ThroughputScenarios.Batch; i++)
            {
                stack.TryPopRange(buffer);
            }
        }

        return 0;   // only items pushed count
    }

    private interface IStackAdapter
    {
        void Push(long item);

        bool TryPop(out long item);

        int TryPopRange(long[] items);
    }

    private readonly struct LockFreeAdapter(LockFreeStack<long> stack) : IStackAdapter
    {
        public void Push(long item) => stack.Push(item);

        public bool TryPop(out long item) => stack.TryPop(out item);

        public int TryPopRange(long[] items) => stack.TryPopRange(items);
    }

    private readonly struct ConcurrentStackAdapter(ConcurrentStack<long> stack) : IStackAdapter
    {
        public void Push(long item) => stack.Push(item);

        public bool TryPop(out long item) => stack.TryPop(out item);

        public int TryPopRange(long[] items) => stack.TryPopRange(items);
    }

    private readonly struct LockedStackAdapter(Stack<long> stack, Lock gate) : IStackAdapter
    {
        public void Push(long item)
        {
            lock (gate)
            {
                stack.Push(item);
            }
        }

        public bool TryPop(out long item)
        {
            lock (gate)
            {
                return stack.TryPop(out item);
            }
        }

        public int TryPopRange(long[] items)
        {
            lock (gate)
            {
                int taken = 0;
                while (taken < items.Length && stack.TryPop(out long item))
                {
                    items[taken++] = item;
                }

                return taken;
            }
        }
    }
}
