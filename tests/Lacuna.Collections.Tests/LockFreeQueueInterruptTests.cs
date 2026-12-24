using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// <see cref="Thread.Interrupt"/> on a thread that is waiting in <see cref="LockFreeQueue{T}.TryDequeue"/>. The call has
/// taken its cell by then, and nobody else ever looks at that cell, so an exception there would lose the item.
/// </summary>
public class LockFreeQueueInterruptTests(ITestOutputHelper output)
{
    [Fact]
    public void AnInterruptedDequeue_StillReturnsTheItemItWaitsFor()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("This test holds an enqueue in flight with a hook that only Debug builds have. Here it checks nothing.");
            return;
        }

        using var watchdog = Watchdog.Start("an interrupted dequeue", seed: 0);
        var queue = new LockFreeQueue<string>();
        bool held = false;
        bool release = false;
        bool waiting = false;
        Thread enqueue = watchdog.Worker("enqueue", () =>
        {
            // The hook point is between taking the cell and writing the item.
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                Volatile.Write(ref held, true);
                watchdog.SpinUntil(() => Volatile.Read(ref release), "the enqueue was held in flight");
            });
            queue.Enqueue("item");
        });

        string? item = null;
        bool interruptIsPending = false;
        Thread dequeue = watchdog.Worker("dequeue", () =>
        {
            // The first hook point is before it takes the cell, the second after.
            int points = 0;
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() => Volatile.Write(ref waiting, ++points >= 2));
            queue.TryDequeue(out item);
            interruptIsPending = IsInterruptPending();
        });

        enqueue.Start();
        watchdog.SpinUntil(() => Volatile.Read(ref held), "the enqueue hadn't taken its cell");
        dequeue.Start();
        watchdog.SpinUntil(() => Volatile.Read(ref waiting), "the dequeue hadn't taken its cell");
        dequeue.Interrupt();
        bool returnedEarly = dequeue.Join(TimeSpan.FromMilliseconds(200));
        Volatile.Write(ref release, true);
        watchdog.Join([enqueue, dequeue]);

        Assert.False(returnedEarly);
        Assert.Equal("item", item);
        Assert.True(interruptIsPending, "The interrupt was swallowed.");
        Assert.True(queue.IsEmpty);
    }

    /// <summary>The wait itself, in Release builds too.</summary>
    [Fact]
    public void TheWaitForAClaimedCell_LeavesAnInterruptPending()
    {
        using var watchdog = Watchdog.Start("an interrupted wait", seed: 0);
        bool interruptIsPending = false;
        Thread thread = watchdog.Worker("waiter", () =>
        {
            Thread.CurrentThread.Interrupt();
            var backoff = default(Backoff);
            for (int i = 0; i < 1_000; i++)
            {
                backoff.SnoozeThroughInterrupts();
            }

            interruptIsPending = IsInterruptPending();
        });
        thread.Start();
        watchdog.Join([thread]);
        Assert.True(interruptIsPending, "The interrupt was swallowed.");
    }

    private static bool IsInterruptPending()
    {
        try
        {
            Thread.Sleep(0);
            return false;
        }
        catch (ThreadInterruptedException)
        {
            return true;
        }
    }
}
