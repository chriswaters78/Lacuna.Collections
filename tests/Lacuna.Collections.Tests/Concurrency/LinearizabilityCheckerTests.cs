using System.Collections.Concurrent;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// Shows that the checker accepts linearizable histories and rejects the others: hand-written histories with known
/// answers, then recorded runs of deliberately broken objects (which it must catch) and correct ones (which it
/// must pass).
/// </summary>
public class LinearizabilityCheckerTests(ITestOutputHelper output)
{
    private static Operation<T> Op<T>(int thread, long invoke, long response, T op) => new(thread, invoke, response, op);

    // ---- Hand-written histories ----

    [Fact]
    public void SequentialQueueHistory_IsLinearizable()
    {
        Operation<QueueOp>[] history =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(1, 5, 6, QueueOp.Dequeue(true, 1)),
            Op(1, 7, 8, QueueOp.Dequeue(true, 2)),
            Op(1, 9, 10, QueueOp.Dequeue(false, 0)),
        ];

        Assert.True(LinearizabilityChecker.Check(history, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void SequentialHistoryOutOfOrder_IsNotLinearizable()
    {
        Operation<QueueOp>[] history =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(1, 5, 6, QueueOp.Dequeue(true, 2)),
        ];

        Assert.False(LinearizabilityChecker.Check(history, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void OverlappingEnqueues_MayBeDequeuedInEitherOrder()
    {
        // Both enqueues overlap, so either order is a valid linearization; the dequeues then fix it.
        Operation<QueueOp>[] history =
        [
            Op(0, 1, 4, QueueOp.Enqueue(1, true)),
            Op(1, 2, 3, QueueOp.Enqueue(2, true)),
            Op(0, 5, 6, QueueOp.Dequeue(true, 2)),
            Op(1, 7, 8, QueueOp.Dequeue(true, 1)),
        ];

        Assert.True(LinearizabilityChecker.Check(history, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void EmptyDequeueAfterACompletedEnqueue_IsNotLinearizable()
    {
        // The dequeue starts after the enqueue returned, and nothing else dequeues, so "empty" is impossible.
        // This is the answer Vyukov's original ring can give while an earlier enqueue is still in flight.
        Operation<QueueOp>[] history =
        [
            Op(0, 1, 10, QueueOp.Enqueue(1, true)),
            Op(1, 2, 3, QueueOp.Enqueue(2, true)),
            Op(2, 4, 5, QueueOp.Dequeue(false, 0)),
        ];

        Assert.False(LinearizabilityChecker.Check(history, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void DuplicateDequeue_IsNotLinearizable()
    {
        Operation<QueueOp>[] history =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(1, 5, 8, QueueOp.Dequeue(true, 1)),
            Op(2, 6, 7, QueueOp.Dequeue(true, 1)),
        ];

        Assert.False(LinearizabilityChecker.Check(history, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void FullQueue_RefusesOnlyWhenFull()
    {
        Operation<QueueOp>[] refusedWhenFull =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(1, 5, 6, QueueOp.Enqueue(3, false)),
        ];
        Operation<QueueOp>[] refusedWithRoom =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(1, 3, 4, QueueOp.Enqueue(3, false)),
        ];

        Assert.True(LinearizabilityChecker.Check(refusedWhenFull, new BoundedQueueSpec(2)));
        Assert.False(LinearizabilityChecker.Check(refusedWithRoom, new BoundedQueueSpec(2)));
    }

    [Fact]
    public void RangeDequeue_TakesAPrefix()
    {
        Operation<QueueOp>[] prefix =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(0, 5, 6, QueueOp.Enqueue(3, true)),
            Op(1, 7, 8, QueueOp.DequeueRange(2, [1, 2])),
            Op(1, 9, 10, QueueOp.DequeueRange(5, [3])),
        ];
        Operation<QueueOp>[] notAPrefix =
        [
            Op(0, 1, 2, QueueOp.Enqueue(1, true)),
            Op(0, 3, 4, QueueOp.Enqueue(2, true)),
            Op(1, 5, 6, QueueOp.DequeueRange(2, [2])),
        ];

        Assert.True(LinearizabilityChecker.Check(prefix, new BoundedQueueSpec(4)));
        Assert.False(LinearizabilityChecker.Check(notAPrefix, new BoundedQueueSpec(4)));
    }

    [Fact]
    public void LostUpdate_IsNotLinearizable()
    {
        Operation<CounterOp>[] history =
        [
            Op(0, 1, 4, new CounterOp(true, 1)),
            Op(1, 2, 3, new CounterOp(true, 1)),
        ];

        Assert.False(LinearizabilityChecker.Check(history, new CounterSpec()));
    }

    [Fact]
    public void StaleRead_IsNotLinearizable_ButAnOverlappingOneIs()
    {
        Operation<CounterOp>[] stale =
        [
            Op(0, 1, 2, new CounterOp(true, 1)),
            Op(1, 3, 4, new CounterOp(false, 0)),
        ];
        Operation<CounterOp>[] overlapping =
        [
            Op(0, 1, 4, new CounterOp(true, 1)),
            Op(1, 2, 3, new CounterOp(false, 0)),
        ];

        Assert.False(LinearizabilityChecker.Check(stale, new CounterSpec()));
        Assert.True(LinearizabilityChecker.Check(overlapping, new CounterSpec()));
    }

    [Fact]
    public void Partitioned_ChecksEachKeyAlone()
    {
        // Key 1 is fine; key 2 was added twice with no remove between.
        Operation<SetOp>[] history =
        [
            Op(0, 1, 2, new SetOp(SetOpKind.Add, 1, true)),
            Op(0, 3, 4, new SetOp(SetOpKind.Add, 2, true)),
            Op(1, 5, 6, new SetOp(SetOpKind.Contains, 1, true)),
            Op(1, 7, 8, new SetOp(SetOpKind.Add, 2, true)),
        ];

        Assert.Equal(2, LinearizabilityChecker.CheckPartitioned(history, o => o.Key, new SetKeySpec()));
        Assert.Null(LinearizabilityChecker.CheckPartitioned(history[..3], o => o.Key, new SetKeySpec()));
    }

    [Fact]
    public void SixtyFourOverlappingOperations_AreChecked_AndSixtyFiveAreRefused()
    {
        // 64 overlapping increments whose results are a permutation of 1 to 64: only one order fits.
        var history = new List<Operation<CounterOp>>();
        for (int i = 0; i < 64; i++)
        {
            history.Add(Op(i, i, 100 + i, new CounterOp(true, ((i * 37) % 64) + 1)));
        }

        Assert.True(LinearizabilityChecker.Check(history, new CounterSpec()));
        history[5] = history[5] with { Op = history[6].Op };
        Assert.False(LinearizabilityChecker.Check(history, new CounterSpec()));
        history.Add(Op(0, 300, 301, new CounterOp(false, 64)));
        Assert.Throws<ArgumentException>(() => LinearizabilityChecker.Check(history, new CounterSpec()));
    }

    // ---- Recorded runs: broken objects must be caught, correct ones must pass ----

    [Fact]
    public void BrokenQueue_IsCaught()
    {
        LinearizabilityReport report = RunQueue("Broken queue", () => new BrokenQueue(), runs: 300);
        Assert.True(report.Violations > 0, $"The checker missed the broken queue in {report.Runs} runs (seed {report.Seed}).");
    }

    [Fact]
    public void ConcurrentQueue_Passes() =>
        RunQueue("ConcurrentQueue", () => new CorrectQueue(), runs: 300).AssertLinearizable("ConcurrentQueue");

    [Fact]
    public void BrokenCounter_IsCaught()
    {
        LinearizabilityReport report = RunCounter("Broken counter", () => new BrokenCounter(), runs: 300);
        Assert.True(report.Violations > 0, $"The checker missed the broken counter in {report.Runs} runs (seed {report.Seed}).");
    }

    [Fact]
    public void InterlockedCounter_Passes() =>
        RunCounter("Interlocked counter", () => new CorrectCounter(), runs: 300).AssertLinearizable("Interlocked counter");

    [Fact]
    public void BrokenSet_IsCaughtPerKey()
    {
        LinearizabilityReport report = RunSet("Broken set", () => new BrokenSet(), runs: 300);
        Assert.True(report.Violations > 0, $"The checker missed the broken set in {report.Runs} runs (seed {report.Seed}).");
    }

    [Fact]
    public void ConcurrentDictionarySet_PassesPerKey() =>
        RunSet("ConcurrentDictionary set", () => new CorrectSet(), runs: 300).AssertLinearizable("ConcurrentDictionary set");

    private LinearizabilityReport RunQueue(string name, Func<ITestQueue> create, int runs) =>
        LinearizabilityRunner.Run(
            output,
            name,
            threads: 3,
            opsPerThread: 8,
            runs,
            _ => create(),
            (queue, random, thread) =>
            {
                if (random.Next(2) == 0)
                {
                    int value = (thread * 1000) + random.Next(1000);
                    queue.Enqueue(value);
                    return QueueOp.Enqueue(value, true);
                }

                bool success = queue.TryDequeue(out int item);
                return QueueOp.Dequeue(success, item);
            },
            (_, history) => LinearizabilityChecker.Check(history, new BoundedQueueSpec(int.MaxValue)));

    private LinearizabilityReport RunCounter(string name, Func<ITestCounter> create, int runs) =>
        LinearizabilityRunner.Run(
            output,
            name,
            threads: 3,
            opsPerThread: 8,
            runs,
            _ => create(),
            (counter, random, _) => random.Next(3) == 0 ? new CounterOp(false, counter.Read()) : new CounterOp(true, counter.Increment()),
            (_, history) => LinearizabilityChecker.Check(history, new CounterSpec()));

    private LinearizabilityReport RunSet(string name, Func<ITestSet> create, int runs) =>
        LinearizabilityRunner.Run(
            output,
            name,
            threads: 4,
            opsPerThread: 10,
            runs,
            _ => create(),
            (set, random, _) =>
            {
                int key = random.Next(3);
                return random.Next(3) switch
                {
                    0 => new SetOp(SetOpKind.Add, key, set.Add(key)),
                    1 => new SetOp(SetOpKind.Remove, key, set.Remove(key)),
                    _ => new SetOp(SetOpKind.Contains, key, set.Contains(key)),
                };
            },
            (_, history) => LinearizabilityChecker.CheckPartitioned(history, o => o.Key, new SetKeySpec()) is null);

    /// <summary>A pause in a broken object's racy window, so the race happens in a few hundred runs.</summary>
    private static void Widen() => Thread.Yield();

    private interface ITestQueue
    {
        void Enqueue(int item);

        bool TryDequeue(out int item);
    }

    /// <summary>Dequeues by peeking, then removing whatever is at the front: two threads can return the same item.</summary>
    private sealed class BrokenQueue : ITestQueue
    {
        private readonly ConcurrentQueue<int> _queue = new();

        public void Enqueue(int item) => _queue.Enqueue(item);

        public bool TryDequeue(out int item)
        {
            if (!_queue.TryPeek(out item))
            {
                return false;
            }

            Widen();
            _queue.TryDequeue(out _);
            return true;
        }
    }

    private sealed class CorrectQueue : ITestQueue
    {
        private readonly ConcurrentQueue<int> _queue = new();

        public void Enqueue(int item) => _queue.Enqueue(item);

        public bool TryDequeue(out int item) => _queue.TryDequeue(out item);
    }

    private interface ITestCounter
    {
        long Increment();

        long Read();
    }

    /// <summary>Reads, then writes back one more: increments that overlap are lost.</summary>
    private sealed class BrokenCounter : ITestCounter
    {
        private long _value;

        public long Increment()
        {
            long value = Volatile.Read(ref _value) + 1;
            Widen();
            Volatile.Write(ref _value, value);
            return value;
        }

        public long Read() => Volatile.Read(ref _value);
    }

    private sealed class CorrectCounter : ITestCounter
    {
        private long _value;

        public long Increment() => Interlocked.Increment(ref _value);

        public long Read() => Volatile.Read(ref _value);
    }

    private interface ITestSet
    {
        bool Add(int key);

        bool Remove(int key);

        bool Contains(int key);
    }

    /// <summary>Checks, then acts: two adds of a missing key can both report that they added it.</summary>
    private sealed class BrokenSet : ITestSet
    {
        private readonly ConcurrentDictionary<int, byte> _items = new();

        public bool Add(int key)
        {
            if (_items.ContainsKey(key))
            {
                return false;
            }

            Widen();
            _items[key] = 0;
            return true;
        }

        public bool Remove(int key) => _items.TryRemove(key, out _);

        public bool Contains(int key) => _items.ContainsKey(key);
    }

    private sealed class CorrectSet : ITestSet
    {
        private readonly ConcurrentDictionary<int, byte> _items = new();

        public bool Add(int key) => _items.TryAdd(key, 0);

        public bool Remove(int key) => _items.TryRemove(key, out _);

        public bool Contains(int key) => _items.ContainsKey(key);
    }
}
