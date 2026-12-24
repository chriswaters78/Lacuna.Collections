using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>A queue or stack behind one interface, so that every candidate runs the same workload.</summary>
internal abstract class Bag
{
    public abstract object Subject { get; }

    /// <summary>Whether <see cref="Clear"/> and <see cref="Enumerate"/> exist.</summary>
    public virtual bool Unbounded => true;

    public abstract bool TryAdd(Payload item);

    public abstract bool TryTake(out Payload? item);

    public abstract bool IsEmpty { get; }

    public abstract bool TryPeek();

    public abstract int Count { get; }

    public virtual int Enumerate() => throw new NotSupportedException();

    public virtual void Clear() => throw new NotSupportedException();
}

/// <summary>The mixed workload for queues and stacks, and the candidates it runs on.</summary>
internal static class MixedBags
{
    private const int Live = 10_000;
    private const int Burst = 100_000;
    private const int Capacity = 16_384;
    private const int PairsPerRound = 2_000_000;
    private const int PairsBetweenPolls = 400_000;

    public static readonly IReadOnlyList<(string Name, int Threads, Func<Bag> Create)> Candidates =
    [
        ("LockFreeQueue", 8, static () => new LockFreeQueueBag()),
        ("ConcurrentQueue", 8, static () => new ConcurrentQueueBag()),
        ("LockFreeStack", 8, static () => new LockFreeStackBag()),
        ("ConcurrentStack", 8, static () => new ConcurrentStackBag()),
        ("LockFreeBoundedQueue", 8, static () => new BoundedBag(single: false)),
        ("Channel.CreateBounded", 8, static () => new ChannelBag(single: false)),
        ("LockFreeBoundedQueue, one producer", 2, static () => new BoundedBag(single: true)),
        ("Channel.CreateBounded, one producer", 2, static () => new ChannelBag(single: true)),
    ];

    private enum Poll
    {
        None,
        IsEmpty,
        TryPeek,
        Count,
        Enumerate,
    }

    /// <summary>
    /// Fills to a steady size, keeps adding and taking at that size with and without polling, bursts, drains and
    /// clears, stopping after each phase. Items carry their own "removed" mark, set by the thread that takes them.
    /// </summary>
    public static void Run(string name)
    {
        (_, int threads, Func<Bag> create) = Candidates.Single(c => c.Name == name);
        using var child = new MemoryChild(threads);
        Bag bag = create();
        child.Probe.Subject = bag.Subject;
        child.Stop("new, empty", 0);

        Fill(child, bag, Live);
        child.Stop("filled", Live);

        for (int round = 1; round <= 4; round++)
        {
            WorkCost cost = Churn(child, bag, Poll.None);
            if (round is 1 or 4)
            {
                child.Stop($"churned, round {round}, no collection", Live, collect: false, cost);
            }

            child.Stop($"churned, round {round}", Live, work: round is 1 or 4 ? null : cost);
        }

        foreach (Poll poll in Enum.GetValues<Poll>())
        {
            if (poll == Poll.None || (poll == Poll.Enumerate && !bag.Unbounded))
            {
                continue;
            }

            WorkCost cost = Churn(child, bag, poll);
            child.Stop($"churned, polling {poll}, no collection", Live, collect: false, cost);
            child.Stop($"churned, polling {poll}", Live);
            Churn(child, bag, Poll.None, PairsBetweenPolls);   // so that one kind of polling doesn't colour the next
        }

        if (bag.Unbounded)
        {
            Fill(child, bag, Burst - Live);
            child.Stop("burst to 100,000", Burst);
            Take(child, bag, Burst - Live, static _ => true);
            Thread.Sleep(200);
            child.Stop("idle after the burst, no collection", Live, collect: false);
            child.Stop("idle after the burst", Live);
        }

        Take(child, bag, int.MaxValue, static _ => true);
        child.Stop("drained", 0);

        Fill(child, bag, Live);
        Take(child, bag, int.MaxValue, static b => !b.IsEmpty);
        child.Stop("drained by an IsEmpty loop", 0);

        Fill(child, bag, Live);
        if (bag.Unbounded)
        {
            bag.Clear();
            child.Probe.Emptied = true;
            child.Stop("cleared", 0);
        }
    }

    /// <summary>Adds from one thread at a time, so that a one-producer queue's promise holds.</summary>
    private static void Fill(MemoryChild child, Bag bag, int count) =>
        child.Run(count, 0, t =>
        {
            for (int i = 0; t == 0 && i < count; i++)
            {
                if (!bag.TryAdd(new Payload(Payload.Marked, i)))
                {
                    throw new InvalidOperationException("The collection is full.");
                }
            }
        });

    private static void Take(MemoryChild child, Bag bag, int count, Func<Bag, bool> goOn) =>
        child.Run(count, 0, t =>
        {
            for (int i = 0; t == 0 && i < count && goOn(bag) && bag.TryTake(out Payload? item); i++)
            {
                item!.Removed = 1;
                child.Sample(item);
            }
        });

    private static WorkCost Churn(MemoryChild child, Bag bag, Poll poll, int pairs = PairsPerRound)
    {
        int threads = child.Threads;
        WorkCost cost = child.Run(2L * pairs, (long)pairs * Payload.Bytes, t =>
        {
            if (threads == 2)
            {
                OneSide(bag, t, pairs, poll);
            }
            else
            {
                BothSides(bag, (uint)(t + 1), pairs / threads, poll);
            }
        });
        int left = bag.Count;
        return left == Live ? cost : throw new InvalidOperationException($"The collection holds {left} items, not {Live}.");
    }

    /// <summary>One thread's share of a round: bursts of 1 to 32 adds, then as many takes.</summary>
    private static void BothSides(Bag bag, uint random, int pairs, Poll poll)
    {
        int sincePoll = 0;
        while (pairs > 0)
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            int burst = Math.Min(pairs, 1 + (int)(random % 32));
            for (int i = 0; i < burst; i++)
            {
                while (!bag.TryAdd(new Payload(Payload.Marked, i)))
                {
                    Thread.SpinWait(20);
                }
            }

            for (int i = 0; i < burst; i++)
            {
                Payload? item;
                while (!bag.TryTake(out item))
                {
                    Thread.SpinWait(20);
                }

                item!.Removed = 1;
            }

            pairs -= burst;
            sincePoll += burst;
            if (Ask(bag, poll, sincePoll))
            {
                sincePoll = 0;
            }
        }
    }

    /// <summary>Thread 0 adds and thread 1 takes.</summary>
    private static void OneSide(Bag bag, int side, int pairs, Poll poll)
    {
        int sincePoll = 0;
        for (int i = 0; i < pairs; i++)
        {
            if (side == 0)
            {
                var item = new Payload(Payload.Marked, i);
                while (!bag.TryAdd(item))
                {
                    Thread.SpinWait(20);
                }
            }
            else
            {
                Payload? item;
                while (!bag.TryTake(out item))
                {
                    Thread.SpinWait(20);
                }

                item!.Removed = 1;
                if (Ask(bag, poll, ++sincePoll))
                {
                    sincePoll = 0;
                }
            }
        }
    }

    /// <summary>Polls if enough pairs have passed: often for the cheap questions, seldom for those that walk the items.</summary>
    private static bool Ask(Bag bag, Poll poll, int sincePoll)
    {
        switch (poll)
        {
            case Poll.IsEmpty when sincePoll >= 32:
                _ = bag.IsEmpty;
                return true;
            case Poll.TryPeek when sincePoll >= 32:
                bag.TryPeek();
                return true;
            case Poll.Count when sincePoll >= 1024:
                _ = bag.Count;
                return true;
            case Poll.Enumerate when sincePoll >= 20_000:
                bag.Enumerate();
                return true;
            default:
                return false;
        }
    }

    private sealed class LockFreeQueueBag : Bag
    {
        private readonly LockFreeQueue<Payload> _queue = new();

        public override object Subject => _queue;

        public override bool TryAdd(Payload item)
        {
            _queue.Enqueue(item);
            return true;
        }

        public override bool TryTake(out Payload? item) => _queue.TryDequeue(out item);

        public override bool IsEmpty => _queue.IsEmpty;

        public override bool TryPeek() => _queue.TryPeek(out _);

        public override int Count => _queue.Count;

        public override int Enumerate() => _queue.Count(static i => i is not null);

        public override void Clear() => _queue.Clear();
    }

    private sealed class ConcurrentQueueBag : Bag
    {
        private readonly ConcurrentQueue<Payload> _queue = new();

        public override object Subject => _queue;

        public override bool TryAdd(Payload item)
        {
            _queue.Enqueue(item);
            return true;
        }

        public override bool TryTake(out Payload? item) => _queue.TryDequeue(out item);

        public override bool IsEmpty => _queue.IsEmpty;

        public override bool TryPeek() => _queue.TryPeek(out _);

        public override int Count => _queue.Count;

        public override int Enumerate() => _queue.Count(static i => i is not null);

        public override void Clear() => _queue.Clear();
    }

    private sealed class LockFreeStackBag : Bag
    {
        private readonly LockFreeStack<Payload> _stack = new();

        public override object Subject => _stack;

        public override bool TryAdd(Payload item)
        {
            _stack.Push(item);
            return true;
        }

        public override bool TryTake(out Payload? item) => _stack.TryPop(out item);

        public override bool IsEmpty => _stack.IsEmpty;

        public override bool TryPeek() => _stack.TryPeek(out _);

        public override int Count => _stack.Count;

        public override int Enumerate() => _stack.Count(static i => i is not null);

        public override void Clear() => _stack.Clear();
    }

    private sealed class ConcurrentStackBag : Bag
    {
        private readonly ConcurrentStack<Payload> _stack = new();

        public override object Subject => _stack;

        public override bool TryAdd(Payload item)
        {
            _stack.Push(item);
            return true;
        }

        public override bool TryTake(out Payload? item) => _stack.TryPop(out item);

        public override bool IsEmpty => _stack.IsEmpty;

        public override bool TryPeek() => _stack.TryPeek(out _);

        public override int Count => _stack.Count;

        public override int Enumerate() => _stack.Count(static i => i is not null);

        public override void Clear() => _stack.Clear();
    }

    private sealed class BoundedBag(bool single) : Bag
    {
        private readonly LockFreeBoundedQueue<Payload> _queue = new(Capacity, single);

        public override object Subject => _queue;

        public override bool Unbounded => false;

        public override bool TryAdd(Payload item) => _queue.TryEnqueue(item);

        public override bool TryTake(out Payload? item) => _queue.TryDequeue(out item);

        public override bool IsEmpty => _queue.IsEmpty;

        public override bool TryPeek() => _queue.TryPeek(out _);

        public override int Count => _queue.Count;
    }

    private sealed class ChannelBag(bool single) : Bag
    {
        private readonly Channel<Payload> _channel = Channel.CreateBounded<Payload>(
            new BoundedChannelOptions(Capacity) { SingleReader = single, SingleWriter = single });

        public override object Subject => _channel;

        public override bool Unbounded => false;

        public override bool TryAdd(Payload item) => _channel.Writer.TryWrite(item);

        public override bool TryTake(out Payload? item) => _channel.Reader.TryRead(out item);

        public override bool IsEmpty => _channel.Reader.Count == 0;

        public override bool TryPeek() => _channel.Reader.TryPeek(out _);

        public override int Count => _channel.Reader.Count;
    }
}
