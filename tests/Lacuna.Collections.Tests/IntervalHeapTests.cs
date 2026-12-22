using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class IntervalHeapTests
{
    private const string EmptyQueueMessage = "Queue empty.";

    #region Construction and arguments

    [Fact]
    public void Constructors_ValidateArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new IntervalHeap<int, int>(-1));
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new IntervalHeap<int, int>(-1, Comparer<int>.Default));
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new IntervalHeap<int, int>(-1, stable: true));
        Assert.Throws<ArgumentNullException>("items", () => new IntervalHeap<int, int>((IEnumerable<(int, int)>)null!));
        Assert.Throws<ArgumentNullException>("items", () => new IntervalHeap<int, int>(items: null!, maxCount: 3));
        Assert.Throws<ArgumentOutOfRangeException>("maxCount", () => new IntervalHeap<int, int>(maxCount: 0));
        Assert.Throws<ArgumentOutOfRangeException>("maxCount", () => new IntervalHeap<int, int>([], maxCount: -1));
    }

    [Fact]
    public void Constructors_SetProperties()
    {
        var plain = new IntervalHeap<string, int>();
        Assert.Same(Comparer<int>.Default, plain.Comparer);
        Assert.Equal(0, plain.Count);
        Assert.Equal(0, plain.Capacity);
        Assert.Null(plain.MaxCount);
        Assert.False(plain.IsStable);

        var comparer = Comparer<int>.Create((a, b) => b.CompareTo(a));
        Assert.True(new IntervalHeap<string, int>(comparer, stable: true).IsStable);
        var sized = new IntervalHeap<string, int>(10, comparer, stable: true);
        Assert.Same(comparer, sized.Comparer);
        Assert.Equal(10, sized.Capacity);
        Assert.True(sized.IsStable);

        var bounded = new IntervalHeap<string, int>(maxCount: 5);
        Assert.Equal(5, bounded.MaxCount);
        Assert.Equal(0, bounded.Capacity);
    }

    [Fact]
    public void Constructors_TakeStableAndMaxCountByName()
    {
        var stable = new IntervalHeap<string, int>(stable: true);
        Assert.True(stable.IsStable);
        Assert.Null(stable.MaxCount);
        Assert.Same(Comparer<int>.Default, stable.Comparer);

        var bounded = new IntervalHeap<string, int>(maxCount: 3);
        Assert.False(bounded.IsStable);
        Assert.Equal(3, bounded.MaxCount);

        var unbounded = new IntervalHeap<string, int>(maxCount: null);
        Assert.Null(unbounded.MaxCount);

        var comparer = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var both = new IntervalHeap<string, int>(comparer, stable: true, maxCount: 2);
        Assert.Same(comparer, both.Comparer);
        Assert.True(both.IsStable);
        Assert.Equal(2, both.MaxCount);

        var fromItems = new IntervalHeap<string, int>([("a", 3), ("b", 1), ("c", 2)], maxCount: 2);
        Assert.Equal(["b", "c"], fromItems.ToOrderedArray().Select(x => x.Element));
        Assert.True(new IntervalHeap<string, int>([("a", 1)], stable: true).IsStable);

        Assert.Throws<ArgumentOutOfRangeException>("maxCount", () => new IntervalHeap<int, int>(maxCount: 0));
        Assert.Throws<ArgumentOutOfRangeException>("maxCount", () => new IntervalHeap<int, int>([], maxCount: -1));
    }

    [Fact]
    public void CollectionConstructor_BuildsHeap()
    {
        var items = Enumerable.Range(0, 1001).Select(i => ($"e{i}", (i * 7919) % 1001)).ToList();
        var queue = new IntervalHeap<string, int>(items);
        queue.CheckInvariants();
        Assert.Equal(1001, queue.Count);
        Assert.Equal(0, queue.UnorderedItems.Min(item => item.Priority));

        var ascending = new List<int>();
        while (queue.TryDequeueMin(out _, out int priority))
        {
            ascending.Add(priority);
        }

        Assert.Equal(Enumerable.Range(0, 1001), ascending);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(17)]
    public void CollectionConstructor_SmallSizes(int size)
    {
        var random = new Random(size);
        var items = Enumerable.Range(0, size).Select(i => (i, random.Next(5))).ToArray();
        var queue = new IntervalHeap<int, int>(items);
        queue.CheckInvariants();
        var descending = new List<int>();
        while (queue.TryDequeueMax(out _, out int priority))
        {
            descending.Add(priority);
        }

        Assert.Equal(items.Select(i => i.Item2).OrderDescending(), descending);
    }

    #endregion

    #region Both ends

    [Fact]
    public void EmptyQueue_PeekAndDequeueThrowOrReturnFalse()
    {
        var queue = new IntervalHeap<string, int>();
        Assert.Equal(EmptyQueueMessage, Assert.Throws<InvalidOperationException>(() => queue.PeekMin()).Message);
        Assert.Equal(EmptyQueueMessage, Assert.Throws<InvalidOperationException>(() => queue.PeekMax()).Message);
        Assert.Equal(EmptyQueueMessage, Assert.Throws<InvalidOperationException>(() => queue.DequeueMin()).Message);
        Assert.Equal(EmptyQueueMessage, Assert.Throws<InvalidOperationException>(() => queue.DequeueMax()).Message);
        Assert.False(queue.TryPeekMin(out string? element, out int priority));
        Assert.Null(element);
        Assert.Equal(0, priority);
        Assert.False(queue.TryPeekMax(out _, out _));
        Assert.False(queue.TryDequeueMin(out _, out _));
        Assert.False(queue.TryDequeueMax(out _, out _));
    }

    [Fact]
    public void SingleEntry_IsBothMinAndMax()
    {
        var queue = new IntervalHeap<string, int>();
        queue.Enqueue("only", 5);
        Assert.Equal("only", queue.PeekMin());
        Assert.Equal("only", queue.PeekMax());
        Assert.True(queue.TryPeekMax(out string? element, out int priority));
        Assert.Equal(("only", 5), (element, priority));
        Assert.Equal("only", queue.DequeueMax());
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void DequeueFromBothEnds_ReturnsExtremes()
    {
        var queue = new IntervalHeap<string, int>();
        foreach (int p in new[] { 5, 1, 9, 3, 7, 2, 8 })
        {
            queue.Enqueue($"p{p}", p);
        }

        Assert.Equal("p1", queue.PeekMin());
        Assert.Equal("p9", queue.PeekMax());
        Assert.Equal("p1", queue.DequeueMin());
        Assert.Equal("p9", queue.DequeueMax());
        Assert.True(queue.TryDequeueMin(out string? min, out int minPriority));
        Assert.Equal(("p2", 2), (min, minPriority));
        Assert.True(queue.TryDequeueMax(out string? max, out int maxPriority));
        Assert.Equal(("p8", 8), (max, maxPriority));
        Assert.Equal(3, queue.Count);
        queue.CheckInvariants();
    }

    [Fact]
    public void InterfaceMembers_ActOnTheMinEnd()
    {
        IPriorityQueue<string, int> queue = new IntervalHeap<string, int>();
        queue.Enqueue("b", 2);
        queue.Enqueue("a", 1);
        queue.Enqueue("c", 3);
        Assert.Equal("a", queue.Peek());
        Assert.True(queue.TryPeek(out string? element, out int priority));
        Assert.Equal(("a", 1), (element, priority));
        Assert.Equal("a", queue.Dequeue());
        Assert.True(queue.TryDequeue(out element, out priority));
        Assert.Equal(("b", 2), (element, priority));
        queue.Clear();
        Assert.False(queue.TryDequeue(out _, out _));
    }

    [Fact]
    public void CustomComparer_IsUsed()
    {
        var queue = new IntervalHeap<string, string>(StringComparer.OrdinalIgnoreCase);
        queue.Enqueue("x", "b");
        queue.Enqueue("y", "A");
        queue.Enqueue("z", "C");
        Assert.Equal("y", queue.PeekMin());
        Assert.Equal("z", queue.PeekMax());
    }

    [Fact]
    public void ReferenceTypes_AreReleasedWhenEntriesLeave()
    {
        var queue = new IntervalHeap<string, string>();
        for (int i = 0; i < 50; i++)
        {
            queue.Enqueue($"e{i}", $"p{i:D2}");
        }

        for (int i = 0; i < 25; i++)
        {
            queue.DequeueMin();
            queue.DequeueMax();
        }

        queue.CheckInvariants();
        Assert.Equal(0, queue.Count);
    }

    #endregion

    #region Handles

    [Fact]
    public void Handles_IdentifyEntries()
    {
        var queue = new IntervalHeap<string, int>();
        PriorityQueueHandle a = queue.Enqueue("a", 10);
        PriorityQueueHandle b = queue.Enqueue("b", 20);
        Assert.NotEqual(a, b);
        Assert.False(a.IsDefault);
        Assert.True(queue.Contains(a));
        Assert.Equal("b", queue.GetElement(b));
        Assert.Equal(20, queue.GetPriority(b));
        Assert.True(queue.TryGetPriority(a, out int priority));
        Assert.Equal(10, priority);
    }

    [Fact]
    public void StaleHandles_FollowTheInterfaceContract()
    {
        var queue = new IntervalHeap<string, int>();
        PriorityQueueHandle a = queue.Enqueue("a", 1);
        Assert.Equal("a", queue.DequeueMin());

        // The slot is reused, but the old handle stays stale.
        PriorityQueueHandle b = queue.Enqueue("b", 1);
        Assert.NotEqual(a, b);
        Assert.False(queue.Contains(a));
        Assert.True(queue.Contains(b));
        Assert.False(queue.TryGetPriority(a, out int priority));
        Assert.Equal(0, priority);
        Assert.False(queue.Remove(a));
        Assert.False(queue.Remove(a, out string? element, out priority));
        Assert.Null(element);

        var exception = Assert.Throws<ArgumentException>("handle", () => queue.GetElement(a));
        Assert.StartsWith("The handle does not identify an entry in this queue.", exception.Message);
        Assert.Throws<ArgumentException>("handle", () => queue.GetPriority(a));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(a, 5));
        Assert.Throws<ArgumentException>("handle", () => queue.TryDecreasePriority(a, 0));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void DefaultAndForeignHandles_AreNotInTheQueue()
    {
        var queue = new IntervalHeap<string, int>();
        var other = new IntervalHeap<string, int>();
        PriorityQueueHandle own = queue.Enqueue("a", 1);
        PriorityQueueHandle foreign = other.Enqueue("x", 1);

        // Both queues put their first entry in slot 0 with the same generation; only the queue id differs.
        Assert.Equal((own.Slot, own.Generation), (foreign.Slot, foreign.Generation));
        Assert.NotEqual(own.QueueId, foreign.QueueId);
        Assert.NotEqual(own, foreign);

        Assert.False(queue.Contains(foreign));
        Assert.False(queue.TryGetPriority(foreign, out _));
        Assert.False(queue.Remove(foreign));
        Assert.Throws<ArgumentException>("handle", () => queue.GetElement(foreign));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(foreign, 0));
        Assert.True(other.Contains(foreign));

        // A handle that records no queue is foreign too.
        Assert.False(queue.Contains(new PriorityQueueHandle(own.Slot, own.Generation, queueId: 0)));
        Assert.True(queue.Contains(new PriorityQueueHandle(own.Slot, own.Generation, own.QueueId)));

        Assert.False(queue.Contains(default));
        Assert.False(queue.Remove(default));
        Assert.Throws<ArgumentException>("handle", () => queue.GetElement(default));
        Assert.False(queue.Contains(new PriorityQueueHandle(1000, 1, own.QueueId)));
        Assert.False(queue.Contains(new PriorityQueueHandle(-1, 1, own.QueueId)));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void UpdatePriority_MovesEntryToEitherEnd()
    {
        var queue = new IntervalHeap<string, int>();
        var handles = Enumerable.Range(0, 20).Select(i => queue.Enqueue($"e{i}", i * 10)).ToArray();

        queue.UpdatePriority(handles[10], -1);
        Assert.Equal("e10", queue.PeekMin());
        queue.UpdatePriority(handles[3], 1000);
        Assert.Equal("e3", queue.PeekMax());
        queue.UpdatePriority(handles[0], 55);
        queue.CheckInvariants();

        Assert.Equal(55, queue.GetPriority(handles[0]));
        Assert.Equal("e10", queue.DequeueMin());
        Assert.Equal("e3", queue.DequeueMax());
    }

    [Fact]
    public void TryDecreasePriority_OnlyLowers()
    {
        var queue = new IntervalHeap<string, int>();
        PriorityQueueHandle a = queue.Enqueue("a", 10);
        queue.Enqueue("b", 5);

        Assert.False(queue.TryDecreasePriority(a, 10));
        Assert.False(queue.TryDecreasePriority(a, 11));
        Assert.Equal("b", queue.PeekMin());
        Assert.True(queue.TryDecreasePriority(a, 1));
        Assert.Equal("a", queue.PeekMin());
        Assert.Equal(1, queue.GetPriority(a));
    }

    [Fact]
    public void Remove_RemovesArbitraryEntries()
    {
        var queue = new IntervalHeap<string, int>();
        var handles = Enumerable.Range(0, 30).Select(i => queue.Enqueue($"e{i}", (i * 17) % 30)).ToArray();

        Assert.True(queue.Remove(handles[7], out string? element, out int priority));
        Assert.Equal(("e7", (7 * 17) % 30), (element, priority));
        Assert.True(queue.Remove(handles[0]));
        Assert.False(queue.Remove(handles[0]));
        Assert.Equal(28, queue.Count);
        queue.CheckInvariants();

        foreach (PriorityQueueHandle handle in handles.Skip(1).Where((_, i) => i % 2 == 0))
        {
            queue.Remove(handle);
            queue.CheckInvariants();
        }

        Assert.Equal(14, queue.Count);
    }

    [Fact]
    public void Clear_MakesEveryHandleStale()
    {
        var queue = new IntervalHeap<string, int>();
        var handles = Enumerable.Range(0, 10).Select(i => queue.Enqueue($"e{i}", i)).ToArray();
        queue.Clear();
        Assert.Equal(0, queue.Count);
        Assert.All(handles, h => Assert.False(queue.Contains(h)));

        PriorityQueueHandle again = queue.Enqueue("new", 1);
        Assert.DoesNotContain(again, handles);
        Assert.All(handles, h => Assert.False(queue.Contains(h)));
        queue.CheckInvariants();
    }

    [Fact]
    public void PeekHandles_NameTheEnds()
    {
        var queue = new IntervalHeap<string, int>();
        Assert.Throws<InvalidOperationException>(() => queue.PeekMinHandle());
        Assert.Throws<InvalidOperationException>(() => queue.PeekMaxHandle());
        Assert.False(queue.TryPeekMinHandle(out PriorityQueueHandle none));
        Assert.True(none.IsDefault);
        Assert.False(queue.TryPeekMaxHandle(out _));

        PriorityQueueHandle only = queue.Enqueue("only", 2);
        Assert.Equal(only, queue.PeekMinHandle());
        Assert.Equal(only, queue.PeekMaxHandle());

        PriorityQueueHandle low = queue.Enqueue("low", 1);
        PriorityQueueHandle high = queue.Enqueue("high", 3);
        Assert.True(queue.TryPeekMinHandle(out PriorityQueueHandle min));
        Assert.True(queue.TryPeekMaxHandle(out PriorityQueueHandle max));
        Assert.Equal((low, high), (min, max));
        queue.UpdatePriority(max, 0);
        Assert.Equal(high, queue.PeekMinHandle());
        Assert.Equal(only, queue.PeekMaxHandle());
    }

    [Fact]
    public void RemoveAll_RemovesMatchesAndRebuilds()
    {
        var queue = new IntervalHeap<int, int>(stable: true);
        var handles = Enumerable.Range(0, 100).Select(i => queue.Enqueue(i, i % 10)).ToArray();

        Assert.Throws<ArgumentNullException>("match", () => queue.RemoveAll(null!));
        Assert.Equal(0, queue.RemoveAll((_, _) => false));
        Assert.Equal(50, queue.RemoveAll((element, _) => element % 2 == 0));
        queue.CheckInvariants();
        Assert.Equal(50, queue.Count);
        for (int i = 0; i < handles.Length; i++)
        {
            Assert.Equal(i % 2 != 0, queue.Contains(handles[i]));
        }

        Assert.Equal(Enumerable.Range(0, 100).Where(i => i % 2 != 0).OrderBy(i => i % 10).ThenBy(i => i), Drain(queue, min: true));
    }

    [Fact]
    public void RemoveAll_ThrowingPredicateLeavesQueueUnchanged()
    {
        var queue = new IntervalHeap<int, int>(Enumerable.Range(0, 20).Select(i => (i, i)));
        var before = queue.ToOrderedArray();
        Assert.Throws<FormatException>(() => queue.RemoveAll((element, _) => element == 15 ? throw new FormatException() : element < 10));
        Assert.Equal(before, queue.ToOrderedArray());
        queue.CheckInvariants();

        Assert.Throws<InvalidOperationException>(() => queue.RemoveAll((element, _) => queue.Remove(default) || queue.EnsureCapacity(1000) > 0));
    }

    [Fact]
    public void ToOrderedArray_ListsLowestFirst()
    {
        var queue = new IntervalHeap<string, int>(stable: true);
        Assert.Empty(queue.ToOrderedArray());
        queue.Enqueue("b1", 2);
        queue.Enqueue("a", 1);
        queue.Enqueue("b2", 2);
        queue.Enqueue("c", 3);
        Assert.Equal([("a", 1), ("b1", 2), ("b2", 2), ("c", 3)], queue.ToOrderedArray());
        Assert.Equal(4, queue.Count);
    }

    #endregion

    #region Bounded mode

    [Fact]
    public void Bounded_KeepsTheLowestEntries()
    {
        var queue = new IntervalHeap<int, int>(maxCount: 3);
        foreach (int p in new[] { 50, 10, 40, 30, 20, 60 })
        {
            queue.Enqueue(p, p);
        }

        Assert.Equal(3, queue.Count);
        Assert.Equal([10, 20, 30], queue.UnorderedItems.Select(i => i.Priority).Order());
        Assert.Equal(30, queue.PeekMax());
        queue.CheckInvariants();
    }

    [Fact]
    public void Bounded_EnqueueAndEvict_ReportsWhatLeft()
    {
        var queue = new IntervalHeap<string, int>(maxCount: 2);
        Assert.Equal(EnqueueResult.Added, queue.EnqueueAndEvict("a", 5, out PriorityQueueHandle a, out string? evicted, out int evictedPriority));
        Assert.Equal((null, 0), (evicted, evictedPriority));
        Assert.Equal(EnqueueResult.Added, queue.EnqueueAndEvict("b", 3, out _, out _, out _));

        // Lower than the highest: the highest is evicted and its handle goes stale.
        Assert.Equal(EnqueueResult.Replaced, queue.EnqueueAndEvict("c", 1, out PriorityQueueHandle c, out evicted, out evictedPriority));
        Assert.Equal(("a", 5), (evicted, evictedPriority));
        Assert.False(queue.Contains(a));
        Assert.True(queue.Contains(c));

        // Not lower than the highest (equal counts as not lower): turned away, and nothing is reported as evicted.
        Assert.Equal(EnqueueResult.Rejected, queue.EnqueueAndEvict("d", 3, out PriorityQueueHandle d, out evicted, out evictedPriority));
        Assert.True(d.IsDefault);
        Assert.Equal((null, 0), (evicted, evictedPriority));
        Assert.Equal(["b", "c"], queue.UnorderedItems.Select(i => i.Element).Order());
    }

    [Fact]
    public void Bounded_RejectedEnqueue_ReturnsDefaultHandle()
    {
        var queue = new IntervalHeap<string, int>(maxCount: 1);
        PriorityQueueHandle kept = queue.Enqueue("kept", 1);
        PriorityQueueHandle rejected = queue.Enqueue("rejected", 2);
        Assert.True(rejected.IsDefault);
        Assert.False(queue.Contains(rejected));
        Assert.True(queue.Contains(kept));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void Bounded_UnboundedQueueNeverEvicts()
    {
        var queue = new IntervalHeap<string, int>();
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(EnqueueResult.Added, queue.EnqueueAndEvict($"e{i}", -i, out PriorityQueueHandle handle, out _, out _));
            Assert.False(handle.IsDefault);
        }
    }

    [Fact]
    public void Bounded_CollectionConstructorKeepsTheLowest()
    {
        var items = Enumerable.Range(0, 100).Reverse().Select(i => (i, i)).ToList();
        var queue = new IntervalHeap<int, int>(items, maxCount: 10);
        queue.CheckInvariants();
        Assert.Equal(Enumerable.Range(0, 10), queue.UnorderedItems.Select(i => i.Element).Order());
        Assert.True(queue.Capacity <= 10);
    }

    [Fact]
    public void Bounded_TopKStream()
    {
        var random = new Random(7);
        int[] values = Enumerable.Range(0, 5000).Select(_ => random.Next()).ToArray();
        var queue = new IntervalHeap<int, int>(maxCount: 25);
        foreach (int value in values)
        {
            queue.Enqueue(value, value);
        }

        var smallest = new List<int>();
        while (queue.Count > 0)
        {
            smallest.Add(queue.DequeueMin());
        }

        Assert.Equal(values.Order().Take(25), smallest);
    }

    #endregion

    #region Stable mode

    [Fact]
    public void Stable_MinEndIsFifoAndMaxEndIsLifo()
    {
        var queue = new IntervalHeap<string, int>(stable: true);
        foreach (string name in new[] { "a", "b", "c", "d" })
        {
            queue.Enqueue(name, 1);
        }

        queue.Enqueue("low", 0);
        queue.Enqueue("high", 2);

        Assert.Equal("low", queue.DequeueMin());
        Assert.Equal("high", queue.DequeueMax());
        Assert.Equal("a", queue.DequeueMin());
        Assert.Equal("d", queue.DequeueMax());
        Assert.Equal("b", queue.DequeueMin());
        Assert.Equal("c", queue.DequeueMax());
    }

    [Fact]
    public void Stable_UpdateKeepsEnqueueOrder()
    {
        var queue = new IntervalHeap<string, int>(stable: true);
        PriorityQueueHandle first = queue.Enqueue("first", 5);
        queue.Enqueue("second", 1);
        queue.Enqueue("third", 1);

        queue.UpdatePriority(first, 1);
        Assert.Equal(["first", "second", "third"], Drain(queue, min: true));
    }

    [Fact]
    public void Stable_CollectionOrderIsEnqueueOrder()
    {
        var items = Enumerable.Range(0, 200).Select(i => (i, i % 3)).ToList();
        var queue = new IntervalHeap<int, int>(items, stable: true);
        queue.CheckInvariants();
        Assert.Equal(items.OrderBy(i => i.Item2).Select(i => i.Item1), Drain(queue, min: true));

        queue.EnqueueRange(items.Select(i => i.Item1), 4);
        Assert.Equal(items.Select(i => i.Item1).Reverse(), Drain(queue, min: false));
    }

    [Fact]
    public void Stable_BoundedKeepsTheEarliestOfTies()
    {
        var queue = new IntervalHeap<string, int>(stable: true, maxCount: 3);
        foreach (string name in new[] { "a", "b", "c", "d", "e" })
        {
            queue.Enqueue(name, 1);
        }

        Assert.Equal(["a", "b", "c"], Drain(queue, min: true));
    }

    #endregion

    #region Bulk add, capacity

    [Fact]
    public void EnqueueRange_ValidatesArguments()
    {
        var queue = new IntervalHeap<string, int>();
        Assert.Throws<ArgumentNullException>("items", () => queue.EnqueueRange(null!));
        Assert.Throws<ArgumentNullException>("elements", () => queue.EnqueueRange(null!, 1));
    }

    [Fact]
    public void EnqueueRange_IntoEmptyAndNonEmptyQueues()
    {
        var queue = new IntervalHeap<int, int>();
        queue.EnqueueRange([(1, 10), (2, 5), (3, 20)]);
        queue.CheckInvariants();
        queue.EnqueueRange(new[] { 4, 5 }, 1);
        queue.EnqueueRange(Enumerable.Range(6, 3).Select(i => (i, i * 10)));
        queue.CheckInvariants();
        Assert.Equal(8, queue.Count);
        Assert.Equal(1, queue.TryPeekMin(out _, out int min) ? min : -1);
        Assert.Equal(8, queue.PeekMax());
    }

    [Fact]
    public void EnsureCapacityAndTrimExcess()
    {
        var queue = new IntervalHeap<string, int>();
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => queue.EnsureCapacity(-1));
        Assert.True(queue.EnsureCapacity(100) >= 100);

        var handles = Enumerable.Range(0, 100).Select(i => queue.Enqueue($"e{i}", i)).ToArray();
        for (int i = 0; i < 90; i++)
        {
            queue.Remove(handles[i]);
        }

        queue.TrimExcess();
        Assert.Equal(10, queue.Capacity);
        queue.CheckInvariants();

        // Live handles survive the trim; stale ones stay stale even when slots are used again.
        Assert.All(handles.Skip(90), h => Assert.True(queue.Contains(h)));
        var fresh = Enumerable.Range(0, 100).Select(i => queue.Enqueue($"f{i}", i)).ToArray();
        Assert.All(handles.Take(90), h => Assert.False(queue.Contains(h)));
        Assert.All(fresh, h => Assert.True(queue.Contains(h)));
        queue.CheckInvariants();
    }

    [Fact]
    public void TrimExcess_OnEmptyQueue()
    {
        var queue = new IntervalHeap<string, int>(16);
        PriorityQueueHandle handle = queue.Enqueue("a", 1);
        queue.Clear();
        queue.TrimExcess();
        Assert.Equal(0, queue.Capacity);
        Assert.False(queue.Contains(handle));
        PriorityQueueHandle again = queue.Enqueue("b", 1);
        Assert.NotEqual(handle, again);
        Assert.False(queue.Contains(handle));
    }

    #endregion

    #region UnorderedItems and diagnostics

    [Fact]
    public void UnorderedItems_EnumeratesEveryEntry()
    {
        var queue = new IntervalHeap<string, int>();
        queue.Enqueue("a", 3);
        queue.Enqueue("b", 1);
        queue.Enqueue("c", 2);

        Assert.Same(queue.UnorderedItems, queue.UnorderedItems);
        Assert.Equal(3, queue.UnorderedItems.Count);
        Assert.Equal([("a", 3), ("b", 1), ("c", 2)], queue.UnorderedItems.OrderBy(i => i.Element).ToList());

        IEnumerator enumerator = ((IEnumerable)queue.UnorderedItems).GetEnumerator();
        Assert.True(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
    }

    [Fact]
    public void UnorderedItems_EnumeratorIsInvalidatedByChanges()
    {
        var queue = new IntervalHeap<string, int>();
        PriorityQueueHandle handle = queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);

        var enumerator = queue.UnorderedItems.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        queue.UpdatePriority(handle, 5);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
    }

    [Fact]
    public void UnorderedItems_CopyTo()
    {
        var queue = new IntervalHeap<string, int>();
        queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);
        ICollection collection = queue.UnorderedItems;
        Assert.False(collection.IsSynchronized);
        Assert.Same(collection, collection.SyncRoot);

        var typed = new (string, int)[3];
        collection.CopyTo(typed, 1);
        Assert.Equal([("a", 1), ("b", 2)], typed.Skip(1).Order());

        var objects = new object[2];
        collection.CopyTo(objects, 0);
        Assert.Contains(("a", 1), objects.Cast<(string, int)>());

        Assert.Throws<ArgumentNullException>("array", () => collection.CopyTo(null!, 0));
        Assert.Throws<ArgumentException>("array", () => collection.CopyTo(new int[2], 0));
        Assert.Throws<ArgumentException>("array", () => collection.CopyTo(new object[2, 2], 0));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => collection.CopyTo(new object[2], -1));
        Assert.Throws<ArgumentException>(() => collection.CopyTo(new object[2], 1));
    }

    [Fact]
    public void DebugView_ShowsEntriesInPriorityOrder()
    {
        var queue = new IntervalHeap<string, int>([("c", 3), ("a", 1), ("b", 2)]);
        var view = new PriorityQueueDebugView<string, int>(queue);
        Assert.Equal([("a", 1), ("b", 2), ("c", 3)], view.Items);
    }

    #endregion

    private static List<T> Drain<T>(IntervalHeap<T, int> queue, bool min)
    {
        var result = new List<T>();
        while (queue.Count > 0)
        {
            result.Add(min ? queue.DequeueMin() : queue.DequeueMax());
        }

        return result;
    }

    [Fact]
    public void EnqueueRange_IntoEmptyQueue_KeepsHeapOrderWhenTheSourceThrows()
    {
        static IEnumerable<(string, int)> Throwing()
        {
            yield return ("c", 3);
            yield return ("a", 1);
            yield return ("e", 5);
            yield return ("b", 2);
            throw new InvalidOperationException("source failed");
        }

        static IEnumerable<string> ThrowingElements()
        {
            yield return "x";
            yield return "y";
            throw new InvalidOperationException("source failed");
        }

        var queue = new IntervalHeap<string, int>();
        Assert.Throws<InvalidOperationException>(() => queue.EnqueueRange(Throwing()));
        queue.CheckInvariants();
        Assert.Equal(4, queue.Count);
        Assert.Equal("a", queue.PeekMin());
        Assert.Equal("e", queue.PeekMax());

        var same = new IntervalHeap<string, int>();
        Assert.Throws<InvalidOperationException>(() => same.EnqueueRange(ThrowingElements(), 7));
        same.CheckInvariants();
        Assert.Equal(2, same.Count);
    }
}
