using System.Diagnostics;
using System.Reflection;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;

namespace Lacuna.Collections.Tests;

public class LockFreeBoundedQueueTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Constructor_RejectsCapacityBelowOne(int capacity) =>
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new LockFreeBoundedQueue<int>(capacity));

    [Fact]
    public void Constructor_RejectsCapacityAboveTheLargestArray() =>
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new LockFreeBoundedQueue<int>(int.MaxValue));

    [Fact]
    public void NewQueue_IsEmpty_WithTheExactCapacity()
    {
        var queue = new LockFreeBoundedQueue<string>(5);
        Assert.Equal(5, queue.Capacity);
        Assert.Equal(0, queue.Count);
        Assert.True(queue.IsEmpty);
        Assert.False(queue.TryDequeue(out string? item));
        Assert.Null(item);
        Assert.False(queue.TryPeek(out item));
        Assert.Null(item);
        Assert.Equal(0, queue.TryDequeueRange(new string[3]));
        queue.CheckInvariants();
    }

    public static TheoryData<int, QueueMode> FillCases()
    {
        var data = new TheoryData<int, QueueMode>();
        foreach (QueueMode mode in Enum.GetValues<QueueMode>())
        {
            foreach (int capacity in new[] { 1, 2, 3, 4, 7, 100 })
            {
                data.Add(capacity, mode);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(FillCases))]
    public void FillAndDrain_ManyLaps_KeepsOrderAndRefusesWhenFull(int capacity, QueueMode mode)
    {
        LockFreeBoundedQueue<int> queue = mode.Create<int>(capacity);
        int next = 0;
        int expected = 0;
        for (int lap = 0; lap < 10; lap++)
        {
            for (int i = 0; i < capacity; i++)
            {
                Assert.True(queue.TryEnqueue(next++));
            }

            Assert.False(queue.TryEnqueue(-1));
            Assert.Equal(capacity, queue.Count);
            Assert.False(queue.IsEmpty);
            queue.CheckInvariants();

            // Drain part of the way, then top up, so the head and tail cross lap boundaries at different times.
            int drain = (capacity / 2) + 1;
            for (int i = 0; i < drain; i++)
            {
                Assert.True(queue.TryPeek(out int peeked));
                Assert.Equal(expected, peeked);
                Assert.True(queue.TryDequeue(out int item));
                Assert.Equal(expected++, item);
            }

            for (int i = 0; i < drain; i++)
            {
                Assert.True(queue.TryEnqueue(next++));
            }

            while (queue.TryDequeue(out int item))
            {
                Assert.Equal(expected++, item);
            }

            Assert.True(queue.IsEmpty);
            Assert.Equal(0, queue.Count);
            queue.CheckInvariants();
        }

        Assert.Equal(next, expected);
    }

    [Fact]
    public void CapacityOne_AlternatesFullAndEmpty()
    {
        var queue = new LockFreeBoundedQueue<string>(1);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(queue.TryEnqueue($"item {i}"));
            Assert.False(queue.TryEnqueue("extra"));
            Assert.Equal(1, queue.Count);
            Assert.True(queue.TryDequeue(out string? item));
            Assert.Equal($"item {i}", item);
            Assert.False(queue.TryDequeue(out _));
            queue.CheckInvariants();
        }
    }

    [Fact]
    public void TryDequeueRange_TakesUpToTheDestinationLength_AcrossTheLapBoundary()
    {
        var queue = new LockFreeBoundedQueue<int>(5);
        for (int i = 0; i < 4; i++)
        {
            queue.TryEnqueue(i);
        }

        Assert.Equal(3, queue.TryDequeueRange(new int[3]));   // head now at index 3
        for (int i = 4; i < 8; i++)
        {
            Assert.True(queue.TryEnqueue(i));                   // wraps past index 4
        }

        Assert.False(queue.TryEnqueue(99));
        var destination = new int[10];
        Assert.Equal(5, queue.TryDequeueRange(destination));
        Assert.Equal([3, 4, 5, 6, 7], destination[..5]);
        Assert.Equal(0, destination[5]);
        Assert.True(queue.IsEmpty);
        queue.CheckInvariants();

        Assert.Equal(0, queue.TryDequeueRange([]));
        queue.TryEnqueue(8);
        Assert.Equal(0, queue.TryDequeueRange([]));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void TryDequeueRange_WithALargerDestinationThanCapacity_TakesEveryItemOnce()
    {
        var queue = new LockFreeBoundedQueue<int>(3);
        queue.TryEnqueue(1);
        queue.TryEnqueue(2);
        queue.TryEnqueue(3);
        var destination = new int[7];
        Assert.Equal(3, queue.TryDequeueRange(destination));
        Assert.Equal([1, 2, 3, 0, 0, 0, 0], destination);
    }

    [Fact]
    public void Dequeue_ClearsTheSlot_SoTheQueueDoesNotKeepItemsAlive()
    {
        var queue = new LockFreeBoundedQueue<object>(4);
        WeakReference reference = EnqueueAndDequeue(queue);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(reference.IsAlive);
        queue.CheckInvariants();   // also checks that free slots hold no reference

        static WeakReference EnqueueAndDequeue(LockFreeBoundedQueue<object> queue)
        {
            object item = new();
            queue.TryEnqueue(item);
            queue.TryEnqueue("second");
            Assert.True(queue.TryDequeue(out _));
            Span<object> two = new object[2];
            queue.TryEnqueue("third");
            Assert.Equal(2, queue.TryDequeueRange(two));
            return new WeakReference(item);
        }
    }

    [Fact]
    public void DebuggerView_ShowsTheItemsFrontFirst()
    {
        var queue = new LockFreeBoundedQueue<string>(3);
        queue.TryEnqueue("a");
        queue.TryEnqueue("b");
        queue.TryEnqueue("c");
        queue.TryDequeue(out _);
        queue.TryEnqueue("d");

        var view = new LockFreeBoundedQueueDebugView<string>(queue);
        Assert.Equal(["b", "c", "d"], view.Items);
        Assert.Throws<ArgumentNullException>(() => new LockFreeBoundedQueueDebugView<string>(null!));

        var display = typeof(LockFreeBoundedQueue<>).GetCustomAttribute<DebuggerDisplayAttribute>();
        Assert.Equal("Count = {Count}, Capacity = {Capacity}", display?.Value);
        Assert.Equal(typeof(LockFreeBoundedQueueDebugView<>), Type.GetType(typeof(LockFreeBoundedQueue<>).GetCustomAttribute<DebuggerTypeProxyAttribute>()!.ProxyTypeName));
    }

    [Fact]
    public void CheckInvariants_NoticesABrokenStamp()
    {
        var queue = new LockFreeBoundedQueue<int>(4);
        queue.TryEnqueue(1);
        FieldInfo slotsField = typeof(LockFreeBoundedQueue<int>).GetField("_slots", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var slots = (Array)slotsField.GetValue(queue)!;
        object slot = slots.GetValue(0)!;
        FieldInfo stamp = slot.GetType().GetField("Stamp")!;
        stamp.SetValue(slot, 0L);   // the item is there, but the stamp says the slot is free
        slots.SetValue(slot, 0);

        var error = Assert.Throws<InvalidOperationException>(queue.CheckInvariants);
        Assert.Contains("should hold an item", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Structs_WithReferences_AreCleared()
    {
        var queue = new LockFreeBoundedQueue<(int Id, string Name)>(2);
        queue.TryEnqueue((1, "one"));
        Assert.True(queue.TryDequeue(out var item));
        Assert.Equal((1, "one"), item);
        queue.CheckInvariants();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mode_IsReported_AndChecksTheCapacity(bool single)
    {
        var queue = new LockFreeBoundedQueue<int>(4, single);
        Assert.Equal(single, queue.IsSingleProducerSingleConsumer);
        Assert.Equal(4, queue.Capacity);
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new LockFreeBoundedQueue<int>(0, single));
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new LockFreeBoundedQueue<int>(int.MaxValue, single));
        Assert.False(new LockFreeBoundedQueue<int>(4).IsSingleProducerSingleConsumer);
    }

    [Theory]
    [InlineData(QueueMode.Multi)]
    [InlineData(QueueMode.SingleProducerSingleConsumer)]
    public void RangeDequeue_TakesTheBatchInOrder_AcrossTheLapBoundary(QueueMode mode)
    {
        LockFreeBoundedQueue<string> queue = mode.Create<string>(5);
        for (int i = 0; i < 3; i++)
        {
            queue.TryEnqueue($"old {i}");
        }

        string[] first = new string[3];
        Assert.Equal(3, queue.TryDequeueRange(first));
        Assert.Equal(["old 0", "old 1", "old 2"], first);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(queue.TryEnqueue($"item {i}"));   // wraps past the end of the array
        }

        Assert.False(queue.TryEnqueue("extra"));
        string[] batch = new string[4];
        Assert.Equal(4, queue.TryDequeueRange(batch));
        Assert.Equal(["item 0", "item 1", "item 2", "item 3"], batch);
        Assert.True(queue.TryPeek(out string? head));
        Assert.Equal("item 4", head);
        queue.CheckInvariants();   // the freed slots hold no references
        Assert.Equal(1, queue.TryDequeueRange(batch));
        Assert.Equal(0, queue.TryDequeueRange(batch));
        Assert.True(queue.IsEmpty);
        queue.CheckInvariants();
    }
}
