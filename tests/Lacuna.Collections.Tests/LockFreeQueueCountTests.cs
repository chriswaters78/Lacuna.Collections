using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// <see cref="LockFreeQueue{T}.Count"/> while other calls run between its reads: it isn't 0 for a queue that is never empty,
/// and it is 0 for one that is empty throughout.
/// </summary>
public class LockFreeQueueCountTests(ITestOutputHelper output)
{
    /// <summary>
    /// A dequeue that saw the last item, but lost it to another, takes a cell past the tail and moves the tail past it. That
    /// cell never had an item, so it mustn't be counted.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(1_024)]
    public void Count_IsZero_WhileADequeueClosesACellOfAnEmptyQueue(int maxSegmentSize)
    {
        if (HooksAreMissing())
        {
            return;
        }

        using var watchdog = Watchdog.Start($"segments of {maxSegmentSize}", seed: 0);
        var queue = new LockFreeQueue<string>(maxSegmentSize);
        queue.Enqueue("item");
        bool held = false;
        bool release = false;
        bool late = true;
        Thread dequeue = watchdog.Worker("late dequeue", () =>
        {
            // Its first hook point is after it has seen the item and before it takes a cell.
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                Volatile.Write(ref held, true);
                watchdog.SpinUntil(() => Volatile.Read(ref release), "the dequeue was held in flight");
            });
            late = queue.TryDequeue(out _);
        });
        dequeue.Start();
        watchdog.SpinUntil(() => Volatile.Read(ref held), "the dequeue hadn't seen the item");
        Assert.True(queue.TryDequeue(out _));

        // The queue is empty from here on.
        int count = CountWhile(queue, times: 1, () =>
        {
            Volatile.Write(ref release, true);
            watchdog.Join([dequeue]);
        });
        Assert.False(late);
        Assert.Equal(0, count);
    }

    /// <summary>At each step of the count an item comes and then the oldest goes, so there is always one, or two.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 1)]
    [InlineData(2, 5)]
    [InlineData(1_024, 1)]
    [InlineData(1_024, 2)]
    [InlineData(1_024, 5)]
    public void Count_IsNotZero_WhileItemsReplaceEachOther(int maxSegmentSize, int times)
    {
        if (HooksAreMissing())
        {
            return;
        }

        for (int before = 0; before < 4; before++)
        {
            var queue = new LockFreeQueue<int>(maxSegmentSize);
            queue.Enqueue(0);
            void Replace()
            {
                queue.Enqueue(0);
                Assert.True(queue.TryDequeue(out _));
            }

            for (int i = 0; i < before; i++)
            {
                Replace();      // so that the count begins at different places in a segment
            }

            Assert.NotEqual(0, CountWhile(queue, times, Replace));
            int rest = queue.Count;
            Assert.Equal(1, rest);
        }
    }

    /// <summary>Counts, with <paramref name="meanwhile"/> at each of the first hook points it passes.</summary>
    private static int CountWhile<T>(LockFreeQueue<T> queue, int times, Action meanwhile)
    {
        bool inside = false;
        int left = times;
        ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
        {
            if (!inside && left > 0)
            {
                inside = true;      // the other calls have hook points too
                left--;
                meanwhile();
                inside = false;
            }
        });
        try
        {
            return queue.Count;
        }
        finally
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            Assert.True(left < times, "The count was never interrupted.");
        }
    }

    private bool HooksAreMissing()
    {
        if (ConcurrencyHooks.IsCompiledIn)
        {
            return false;
        }

        output.WriteLine("This test runs other calls between a count's reads with a hook that only Debug builds have. Here it checks nothing.");
        return true;
    }
}
