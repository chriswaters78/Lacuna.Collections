using System.Runtime.CompilerServices;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// <see cref="LockFreeQueue{T}.IsEmpty"/> reads no item, so dequeues go on clearing their cells: it keeps no dequeued
/// item in memory, and is right although the items it passes are cleared under it.
/// </summary>
public class LockFreeQueueIsEmptyConcurrencyTests(ITestOutputHelper output)
{
    [Fact]
    public void Queue_DrainedByAnIsEmptyLoop_KeepsNoItem()
    {
        var queue = new LockFreeQueue<object>();
        List<WeakReference> items = Fill(queue, 500);
        Assert.Equal(500, DrainWhileNotEmpty(queue));
        AssertAllCollected(items, "dequeued items");
        Assert.True(queue.IsEmpty);
        queue.CheckInvariants();
    }

    /// <summary>In steady use the items in the head segment go too, not only those in the segments before it.</summary>
    [Fact]
    public void Queue_PolledWithIsEmpty_KeepsOnlyTheItemsInIt()
    {
        var queue = new LockFreeQueue<object>();
        var dequeued = new List<WeakReference>();
        for (int i = 0; i < 40; i++)
        {
            dequeued.AddRange(Fill(queue, 100));
            Assert.False(queue.IsEmpty);
            Assert.Equal(100, DrainWhileNotEmpty(queue));
        }

        List<WeakReference> present = Fill(queue, 10);
        Assert.False(queue.IsEmpty);
        AssertAllCollected(dequeued, "dequeued items");
        Assert.All(present, item => Assert.True(item.IsAlive));
        GC.KeepAlive(queue);
    }

    /// <summary>
    /// The queue always holds at least one item, so <see cref="LockFreeQueue{T}.IsEmpty"/> must never say it is empty,
    /// although the items it passes are cleared under it. Nothing peeks, so no segment is preserved.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(1_024, false)]
    [InlineData(1_024, true)]
    public void QueueIsEmpty_IsNeverTrue_WhileAnItemIsAlwaysPresent(int maxSegmentSize, bool hooks)
    {
        var queue = new LockFreeQueue<object>(maxSegmentSize);
        queue.Enqueue(-1L);
        long polls = 0;
        StressRunner.Run(
            output,
            $"IsEmpty, segments up to {maxSegmentSize}",
            threads: 6,
            worker =>
            {
                long mine = 0;
                while (worker.KeepRunning)
                {
                    if (worker.Index >= 3)
                    {
                        Assert.False(queue.IsEmpty, "IsEmpty was true, but the queue always holds an item.");
                        mine++;
                        continue;
                    }

                    // Every dequeue follows an enqueue on the same thread, so the first item is always extra.
                    queue.Enqueue(mine++);
                    Assert.True(queue.TryDequeue(out object? item), "The queue always holds an item, but a dequeue found none.");
                    Assert.IsType<long>(item);
                }

                if (worker.Index >= 3)
                {
                    Interlocked.Add(ref polls, mine);
                }
            },
            () =>
            {
                Assert.Single(queue);
                queue.CheckInvariants();
                output.WriteLine($"{polls:N0} calls of IsEmpty.");
            },
            hooks: hooks);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> Fill(LockFreeQueue<object> queue, int count)
    {
        var items = new List<WeakReference>(count);
        for (int i = 0; i < count; i++)
        {
            var item = new object();
            queue.Enqueue(item);
            items.Add(new WeakReference(item));
        }

        return items;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DrainWhileNotEmpty(LockFreeQueue<object> queue)
    {
        int taken = 0;
        while (!queue.IsEmpty)
        {
            Assert.True(queue.TryDequeue(out object? _));
            taken++;
        }

        return taken;
    }

    private static void AssertAllCollected(List<WeakReference> references, string what)
    {
        for (int i = 0; i < 3 && references.Exists(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        int alive = references.Count(r => r.IsAlive);
        Assert.True(alive == 0, $"{alive:N0} of {references.Count:N0} {what} are still in memory.");
    }
}
