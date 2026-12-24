namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the queue and a <see cref="Queue{T}"/> through the same random single-threaded operations, comparing every
/// result and checking the invariants as it goes. Small segments make the queue cross segments often.
/// </summary>
public class LockFreeQueueModelTests
{
    public static TheoryData<int, int> Cases() => new()
    {
        // seed, largest segment
        { 1, 1 },
        { 2, 2 },
        { 42, 3 },
        { 1234, 8 },
        { 99_999, 1024 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomOperations_MatchModel(int seed, int maxSegmentSize)
    {
        var random = new Random(seed);
        var queue = new LockFreeQueue<int>(maxSegmentSize);
        var model = new Queue<int>();
        int next = 0;

        for (int step = 0; step < 20_000; step++)
        {
            // Lean towards enqueues or dequeues in long stretches, so the queue spends time empty and long.
            bool grow = (step / 700) % 2 == 0;
            switch (random.Next(20))
            {
                case < 7:
                case < 10 when grow:
                    queue.Enqueue(next);
                    model.Enqueue(next++);
                    break;

                case < 15:
                    Assert.Equal(model.TryDequeue(out int expected), queue.TryDequeue(out int actual));
                    Assert.Equal(expected, actual);
                    break;

                case 15:
                    Assert.Equal(model.TryPeek(out int head), queue.TryPeek(out int peeked));
                    Assert.Equal(head, peeked);
                    break;

                case 16:
                    Assert.Equal(model.Count, queue.Count);
                    Assert.Equal(model.Count == 0, queue.IsEmpty);
                    Assert.Equal(model.ToArray(), queue.ToArray());
                    Assert.Equal(model, queue);
                    break;

                default:
                    if (random.Next(50) == 0)
                    {
                        queue.Clear();
                        model.Clear();
                    }

                    break;
            }

            if (step % 997 == 0)
            {
                queue.CheckInvariants();
            }
        }

        Assert.Equal(model.ToArray(), queue.ToArray());
        queue.CheckInvariants();
    }

    [Fact]
    public void ReferenceItems_AreCleared_UnlessAPeekOrSnapshotIsReadingTheSegment()
    {
        // A dequeued item mustn't be kept alive by its cell, except in a segment a reader has looked at.
        static WeakReference DequeueOne(LockFreeQueue<object> queue, bool peekFirst)
        {
            var item = new object();
            queue.Enqueue(item);
            queue.Enqueue(new object());
            if (peekFirst)
            {
                Assert.True(queue.TryPeek(out _));
            }

            Assert.True(queue.TryDequeue(out object? taken));
            Assert.Same(item, taken);
            return new WeakReference(item);
        }

        var plain = new LockFreeQueue<object>();
        WeakReference cleared = DequeueOne(plain, peekFirst: false);
        var peeked = new LockFreeQueue<object>();
        WeakReference kept = DequeueOne(peeked, peekFirst: true);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(cleared.IsAlive);
        Assert.True(kept.IsAlive);
        GC.KeepAlive(plain);
        GC.KeepAlive(peeked);
    }
}
