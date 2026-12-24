using Lacuna.Collections.Tests.Concurrency;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the queue and a <see cref="Queue{T}"/> with a capacity check through the same random single-threaded
/// operations, comparing every result and checking the invariants as it goes, in each mode: on one thread every
/// promise is kept, so the single-producer and single-consumer paths must give exactly the same answers.
/// </summary>
public class LockFreeBoundedQueueModelTests
{
    public static TheoryData<int, int, QueueMode> Cases()
    {
        var data = new TheoryData<int, int, QueueMode>();
        foreach (QueueMode mode in Enum.GetValues<QueueMode>())
        {
            foreach (int capacity in new[] { 1, 2, 3, 5, 8, 16, 100 })
            {
                foreach (int seed in new[] { 1, 2, 42, 1234 })
                {
                    data.Add(capacity, seed, mode);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomOperations_MatchModel(int capacity, int seed, QueueMode mode)
    {
        var random = new Random(seed);
        LockFreeBoundedQueue<int> queue = mode.Create<int>(capacity);
        var model = new Queue<int>();
        int next = 0;

        for (int step = 0; step < 20_000; step++)
        {
            // Lean towards enqueues or dequeues in long stretches, so the queue spends time full and empty.
            bool fill = (step / 500) % 2 == 0;
            switch (random.Next(10))
            {
                case 0 or 1 or 2:
                case 3 when fill:
                {
                    int item = next++;
                    bool room = model.Count < capacity;
                    Assert.Equal(room, queue.TryEnqueue(item));
                    if (room)
                    {
                        model.Enqueue(item);
                    }

                    break;
                }

                case 3 or 4 or 5:
                {
                    Assert.Equal(model.TryDequeue(out int expected), queue.TryDequeue(out int actual));
                    Assert.Equal(expected, actual);
                    break;
                }

                case 6:
                {
                    Assert.Equal(model.TryPeek(out int expected), queue.TryPeek(out int actual));
                    Assert.Equal(expected, actual);
                    break;
                }

                case 7:
                {
                    var destination = new int[random.Next(0, capacity + 3)];
                    int taken = queue.TryDequeueRange(destination);
                    Assert.Equal(Math.Min(destination.Length, model.Count), taken);
                    for (int i = 0; i < taken; i++)
                    {
                        Assert.Equal(model.Dequeue(), destination[i]);
                    }

                    break;
                }

                case 8:
                    Assert.Equal(model.Count == 0, queue.IsEmpty);
                    break;

                default:
                    Assert.Equal(model.Count, queue.Count);
                    break;
            }

            if (step % 250 == 0)
            {
                queue.CheckInvariants();
            }
        }

        queue.CheckInvariants();
        Assert.Equal(model.Count, queue.Count);
    }
}
