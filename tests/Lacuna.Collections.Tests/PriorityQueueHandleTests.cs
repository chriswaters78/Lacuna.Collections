namespace Lacuna.Collections.Tests;

public class PriorityQueueHandleTests
{
    [Fact]
    public void Default_IsDefaultAndHasNoQueue()
    {
        PriorityQueueHandle handle = default;
        Assert.True(handle.IsDefault);
        Assert.Equal(0, handle.QueueId);
        Assert.Equal("PriorityQueueHandle(default)", handle.ToString());
    }

    [Fact]
    public void Equality_IncludesTheQueueId()
    {
        var a = new PriorityQueueHandle(3, 7, queueId: 1);
        var same = new PriorityQueueHandle(3, 7, queueId: 1);
        var otherQueue = new PriorityQueueHandle(3, 7, queueId: 2);
        var noQueue = new PriorityQueueHandle(3, 7, queueId: 0);

        Assert.True(a == same);
        Assert.Equal(a.GetHashCode(), same.GetHashCode());
        Assert.True(a.Equals((object)same));
        Assert.True(a != otherQueue);
        Assert.NotEqual(a, noQueue);
        Assert.Equal(0, noQueue.QueueId);
        Assert.False(a.Equals("not a handle"));
    }

    [Fact]
    public void ToString_ShowsSlotGenerationAndQueue()
    {
        Assert.Equal("PriorityQueueHandle(3:7, queue 12)", new PriorityQueueHandle(3, 7, 12).ToString());
    }

    [Fact]
    public void NewQueueId_IsUniqueAndNeverZero()
    {
        int[] ids = Enumerable.Range(0, 1000).AsParallel().Select(_ => PriorityQueueHandle.NewQueueId()).ToArray();
        Assert.DoesNotContain(0, ids);
        Assert.Equal(ids.Length, ids.Distinct().Count());
    }
}
