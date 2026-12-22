namespace Lacuna.Collections.Tests;

public class IndexedPriorityQueueTests
{
    [Fact]
    public void Dequeue_ReturnsLowestPriorityFirst()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        queue.Enqueue("c", 3);
        queue.Enqueue("a", 1);
        queue.Enqueue("d", 4);
        queue.Enqueue("b", 2);

        Assert.Equal("a", queue.Peek());
        Assert.Equal(["a", "b", "c", "d"], DrainElements(queue));
    }

    [Fact]
    public void EmptyQueue_ThrowsLikePriorityQueue()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        var bcl = new PriorityQueue<string, int>();

        var ours = Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
        var theirs = Assert.Throws<InvalidOperationException>(() => bcl.Dequeue());
        Assert.Equal(theirs.Message, ours.Message);
        Assert.Throws<InvalidOperationException>(() => queue.Peek());
        Assert.Throws<InvalidOperationException>(() => queue.PeekHandle());
        Assert.Throws<InvalidOperationException>(() => queue.DequeueEnqueue("x", 1));
        Assert.False(queue.TryDequeue(out _, out _));
        Assert.False(queue.TryPeek(out _, out _));
        Assert.False(queue.TryPeekHandle(out _));
    }

    [Fact]
    public void Constructors_ValidateArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new IndexedPriorityQueue<int, int>(-1));
        Assert.Throws<ArgumentNullException>("items", () => new IndexedPriorityQueue<int, int>((IEnumerable<(int, int)>)null!));
        Assert.Throws<ArgumentNullException>("items", () => new IndexedPriorityQueue<int, int>().EnqueueRange(null!));
        Assert.Throws<ArgumentNullException>("elements", () => new IndexedPriorityQueue<int, int>().EnqueueRange(null!, 1));
        Assert.Throws<ArgumentNullException>("match", () => new IndexedPriorityQueue<int, int>().RemoveAll(null!));
    }

    [Fact]
    public void Constructors_TakeStableByName()
    {
        var stable = new IndexedPriorityQueue<string, int>(stable: true);
        Assert.True(stable.IsStable);
        Assert.Same(Comparer<int>.Default, stable.Comparer);
        Assert.False(new IndexedPriorityQueue<string, int>(Comparer<int>.Default).IsStable);
        Assert.True(new IndexedPriorityQueue<string, int>(4, stable: true).IsStable);

        var fromItems = new IndexedPriorityQueue<string, int>([("a", 1), ("b", 1), ("c", 1)], stable: true);
        Assert.True(fromItems.IsStable);
        Assert.Equal(["a", "b", "c"], fromItems.ToOrderedArray().Select(x => x.Element));
    }

    [Fact]
    public void UpdatePriority_MovesEntryBothWays()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        PriorityQueueHandle a = queue.Enqueue("a", 10);
        PriorityQueueHandle b = queue.Enqueue("b", 20);
        PriorityQueueHandle c = queue.Enqueue("c", 30);

        queue.UpdatePriority(c, 5);
        Assert.Equal("c", queue.Peek());

        queue.UpdatePriority(a, 40);
        queue.UpdatePriority(b, 1);
        Assert.Equal(40, queue.GetPriority(a));
        Assert.Equal(["b", "c", "a"], DrainElements(queue));
    }

    [Fact]
    public void TryDecreasePriority_OnlyLowers()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        PriorityQueueHandle a = queue.Enqueue("a", 10);
        queue.Enqueue("b", 5);

        Assert.False(queue.TryDecreasePriority(a, 10));
        Assert.False(queue.TryDecreasePriority(a, 11));
        Assert.Equal(10, queue.GetPriority(a));
        Assert.True(queue.TryDecreasePriority(a, 1));
        Assert.Equal("a", queue.Peek());
    }

    [Fact]
    public void Remove_ByHandle_RemovesThatEntryOnly()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        PriorityQueueHandle first = queue.Enqueue("same", 1);
        PriorityQueueHandle second = queue.Enqueue("same", 2);

        Assert.True(queue.Remove(first, out string? element, out int priority));
        Assert.Equal(("same", 1), (element, priority));
        Assert.False(queue.Contains(first));
        Assert.True(queue.Contains(second));
        Assert.False(queue.Remove(first));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void Handles_GoStale_AndStayStaleWhenSlotsAreReused()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        PriorityQueueHandle old = queue.Enqueue(1, 1);
        queue.Dequeue();
        PriorityQueueHandle reused = queue.Enqueue(2, 2);

        Assert.NotEqual(old, reused);
        Assert.False(queue.Contains(old));
        Assert.True(queue.Contains(reused));
        Assert.Throws<ArgumentException>("handle", () => queue.GetElement(old));
        Assert.Throws<ArgumentException>("handle", () => queue.GetPriority(old));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(old, 0));
        Assert.Throws<ArgumentException>("handle", () => queue.TryDecreasePriority(old, 0));
        Assert.Equal(2, queue.GetElement(reused));
    }

    [Fact]
    public void DefaultHandle_IsNeverLive()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        queue.Enqueue(1, 1);

        Assert.True(default(PriorityQueueHandle).IsDefault);
        Assert.False(queue.Contains(default));
        Assert.False(queue.Remove(default));
        Assert.Throws<ArgumentException>(() => queue.GetElement(default));
    }

    [Fact]
    public void ForeignHandles_AreRejected()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        var other = new IndexedPriorityQueue<string, int>();
        PriorityQueueHandle own = queue.Enqueue("a", 1);
        PriorityQueueHandle foreign = other.Enqueue("x", 1);

        Assert.Equal((own.Slot, own.Generation), (foreign.Slot, foreign.Generation));
        Assert.NotEqual(own, foreign);
        Assert.False(queue.Contains(foreign));
        Assert.False(queue.Remove(foreign));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(foreign, 0));
        Assert.True(queue.Contains(own));

        var keyed = new KeyedPriorityQueue<string, int>();
        keyed.Enqueue("a", 1);
        Assert.False(keyed.Contains(own));
    }

    [Fact]
    public void Clear_MakesEveryHandleStale()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        PriorityQueueHandle[] handles = Enumerable.Range(0, 10).Select(i => queue.Enqueue(i, i)).ToArray();
        queue.Clear();

        Assert.Equal(0, queue.Count);
        PriorityQueueHandle[] next = Enumerable.Range(0, 10).Select(i => queue.Enqueue(i, i)).ToArray();
        Assert.All(handles, h => Assert.False(queue.Contains(h)));
        Assert.All(next, h => Assert.True(queue.Contains(h)));
        queue.CheckInvariants();
    }

    [Fact]
    public void TrimExcess_DropsSlots_WithoutReviving_OldHandles()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        PriorityQueueHandle[] handles = Enumerable.Range(0, 100).Select(i => queue.Enqueue(i, i)).ToArray();
        for (int i = 0; i < 99; i++)
        {
            queue.Dequeue();
        }

        queue.TrimExcess();
        queue.CheckInvariants();
        Assert.True(queue.Contains(handles[99]));
        Assert.True(queue.Capacity < 100);

        PriorityQueueHandle[] next = Enumerable.Range(0, 100).Select(i => queue.Enqueue(i, i)).ToArray();
        Assert.All(handles.Take(99), h => Assert.False(queue.Contains(h)));
        Assert.All(next, h => Assert.True(queue.Contains(h)));
        queue.CheckInvariants();
    }

    [Fact]
    public void Stable_DequeuesTiesInEnqueueOrder()
    {
        var queue = new IndexedPriorityQueue<int, int>(stable: true);
        for (int i = 0; i < 1000; i++)
        {
            queue.Enqueue(i, i % 3);
        }

        int[] drained = DrainElements(queue);
        int[] expected = Enumerable.Range(0, 1000).OrderBy(i => i % 3).ToArray(); // OrderBy is stable
        Assert.Equal(expected, drained);
    }

    [Fact]
    public void Stable_UpdatePriority_KeepsOriginalEnqueueOrder()
    {
        var queue = new IndexedPriorityQueue<string, int>(stable: true);
        PriorityQueueHandle a = queue.Enqueue("a", 5);
        queue.Enqueue("b", 1);
        queue.UpdatePriority(a, 1);

        Assert.Equal(["a", "b"], DrainElements(queue));
    }

    [Fact]
    public void Stable_EnqueueDequeue_ReturnsEarlierTieFirst()
    {
        var queue = new IndexedPriorityQueue<string, int>(stable: true);
        queue.Enqueue("old", 1);
        Assert.Equal("old", queue.EnqueueDequeue("new", 1));

        var unstable = new IndexedPriorityQueue<string, int>();
        unstable.Enqueue("old", 1);
        Assert.Equal("new", unstable.EnqueueDequeue("new", 1)); // matches PriorityQueue<,>
    }

    [Fact]
    public void CustomComparer_ReversesOrder()
    {
        var queue = new IndexedPriorityQueue<int, int>(Comparer<int>.Create((x, y) => y.CompareTo(x)));
        queue.EnqueueRange([1, 5, 3], 0);
        foreach (int i in new[] { 1, 5, 3 })
        {
            queue.Enqueue(i, i);
        }

        Assert.Equal(5, queue.Peek());
        Assert.NotSame(Comparer<int>.Default, queue.Comparer);
    }

    [Fact]
    public void ReferenceTypePriorities_UseDefaultComparer()
    {
        var queue = new IndexedPriorityQueue<int, string>();
        queue.Enqueue(1, "pear");
        queue.Enqueue(2, "apple");
        queue.Enqueue(3, "fig");

        Assert.Same(Comparer<string>.Default, queue.Comparer);
        Assert.Equal([2, 3, 1], DrainElements(queue));
    }

    [Fact]
    public void Constructor_FromItems_BuildsHeap()
    {
        var random = new Random(7);
        (int, int)[] items = Enumerable.Range(0, 1000).Select(i => (i, random.Next(100))).ToArray();
        var queue = new IndexedPriorityQueue<int, int>(items);
        queue.CheckInvariants();

        int[] priorities = DrainPriorities(queue);
        Assert.Equal(items.Select(i => i.Item2).Order(), priorities);
    }

    [Fact]
    public void EnqueueRange_IntoNonEmptyQueue_KeepsHeap()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        for (int i = 0; i < 100; i++)
        {
            queue.Enqueue(i, 100 - i);
        }

        queue.EnqueueRange([(1000, 50), (1001, -1), (1002, 500)]);
        queue.CheckInvariants();
        Assert.Equal(1001, queue.Peek());
        Assert.Equal(103, queue.Count);
    }

    [Fact]
    public void EnqueueDequeue_And_DequeueEnqueue_MatchPriorityQueue()
    {
        var random = new Random(11);
        var ours = new IndexedPriorityQueue<int, int>();
        var bcl = new PriorityQueue<int, int>();
        for (int i = 0; i < 500; i++)
        {
            int p = random.Next(50);
            switch (random.Next(3))
            {
                case 0:
                    ours.Enqueue(i, p);
                    bcl.Enqueue(i, p);
                    break;
                case 1:
                    // Both hand back the offered element exactly when it would not displace the root.
                    Assert.Equal(bcl.EnqueueDequeue(i, p) == i, ours.EnqueueDequeue(i, p) == i);
                    break;
                case 2 when bcl.Count > 0:
                    bcl.TryPeek(out _, out int bclRoot);
                    ours.TryPeek(out _, out int ourRoot);
                    Assert.Equal(bclRoot, ourRoot);
                    bcl.DequeueEnqueue(i, p);
                    ours.DequeueEnqueue(i, p);
                    break;
            }

            ours.CheckInvariants();
        }

        Assert.Equal(DrainPriorities(bcl), DrainPriorities(ours));
    }

    [Fact]
    public void RemoveAll_RemovesMatches_AndThrowingPredicateChangesNothing()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        PriorityQueueHandle[] handles = Enumerable.Range(0, 50).Select(i => queue.Enqueue(i, 50 - i)).ToArray();

        Assert.Throws<FormatException>(() => queue.RemoveAll((e, _) => e == 25 ? throw new FormatException() : e < 10));
        Assert.Equal(50, queue.Count);

        Assert.Equal(25, queue.RemoveAll((e, _) => e % 2 == 0));
        queue.CheckInvariants();
        Assert.All(handles.Where((_, i) => i % 2 == 0), h => Assert.False(queue.Contains(h)));
        Assert.All(handles.Where((_, i) => i % 2 == 1), h => Assert.True(queue.Contains(h)));
        Assert.Equal(49, queue.Peek());
    }

    [Fact]
    public void EnumerateOrdered_DoesNotChangeQueue_AndGivesTopK()
    {
        var random = new Random(3);
        var queue = new IndexedPriorityQueue<int, int>();
        for (int i = 0; i < 1000; i++)
        {
            queue.Enqueue(i, random.Next(10_000));
        }

        int[] top10 = queue.EnumerateOrdered().Take(10).Select(x => x.Priority).ToArray();
        Assert.Equal(1000, queue.Count);
        Assert.Equal(DrainPriorities(queue).Take(10), top10);
        Assert.Empty(queue.EnumerateOrdered());
    }

    [Fact]
    public void Enumerators_ThrowAfterChange()
    {
        var queue = new IndexedPriorityQueue<int, int>();
        PriorityQueueHandle h = queue.Enqueue(1, 1);
        queue.Enqueue(2, 2);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in queue.UnorderedItems)
            {
                queue.UpdatePriority(h, 5);
            }
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in queue.EnumerateOrdered())
            {
                queue.Enqueue(3, 3);
            }
        });
    }

    [Fact]
    public void UnorderedItems_ContainsEverything()
    {
        var queue = new IndexedPriorityQueue<string, int>();
        queue.Enqueue("a", 2);
        queue.Enqueue("b", 1);

        Assert.Equal(2, queue.UnorderedItems.Count);
        Assert.Equal([("a", 2), ("b", 1)], queue.UnorderedItems.OrderBy(x => x.Element));

        var array = new (string, int)[3];
        ((System.Collections.ICollection)queue.UnorderedItems).CopyTo(array, 1);
        Assert.Contains(("a", 2), array);
    }

    [Fact]
    public void Works_ThroughInterfaces()
    {
        IUpdatablePriorityQueue<string, int> queue = new IndexedPriorityQueue<string, int>();
        PriorityQueueHandle h = queue.Enqueue("x", 3);
        ((IPriorityQueue<string, int>)queue).Enqueue("y", 2);
        queue.UpdatePriority(h, 1);

        Assert.Equal("x", queue.Dequeue());
        Assert.Equal("y", queue.Dequeue());
    }

    [Fact]
    public void ReferenceTypes_AreReleasedOnRemoval()
    {
        var queue = new IndexedPriorityQueue<object, string>();
        WeakReference weak = EnqueueAndDequeue(queue);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.False(weak.IsAlive);

        static WeakReference EnqueueAndDequeue(IndexedPriorityQueue<object, string> q)
        {
            var o = new object();
            q.Enqueue(o, "p");
            q.Dequeue();
            return new WeakReference(o);
        }
    }

    private static TElement[] DrainElements<TElement, TPriority>(IndexedPriorityQueue<TElement, TPriority> queue)
    {
        var result = new List<TElement>();
        while (queue.TryDequeue(out TElement? e, out _))
        {
            result.Add(e);
        }

        return [.. result];
    }

    private static int[] DrainPriorities(IndexedPriorityQueue<int, int> queue)
    {
        var result = new List<int>();
        while (queue.TryDequeue(out _, out int p))
        {
            result.Add(p);
        }

        return [.. result];
    }

    private static int[] DrainPriorities(PriorityQueue<int, int> queue)
    {
        var result = new List<int>();
        while (queue.TryDequeue(out _, out int p))
        {
            result.Add(p);
        }

        return [.. result];
    }
}
