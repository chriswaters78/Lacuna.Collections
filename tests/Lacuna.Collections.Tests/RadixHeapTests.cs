using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class RadixHeapTests
{
    #region Construction and properties

    [Fact]
    public void NewQueue_IsEmpty()
    {
        var queue = new RadixHeap<string, uint>();
        Assert.Equal(0, queue.Count);
        Assert.Equal(0, queue.Capacity);
        Assert.Equal(0u, queue.LastDequeuedPriority);
        Assert.Same(Comparer<uint>.Default, queue.Comparer);
        Assert.Empty(queue.UnorderedItems);
        queue.CheckInvariants();
    }

    [Fact]
    public void Constructor_WithCapacity_Preallocates()
    {
        var queue = new RadixHeap<string, uint>(10);
        Assert.Equal(10, queue.Capacity);
        Assert.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new RadixHeap<string, uint>(-1));
    }

    [Fact]
    public void Constructor_WithItems_EnqueuesThem()
    {
        var queue = new RadixHeap<string, int>([("c", 3), ("a", 1), ("b", 2), ("minus", -5)]);
        Assert.Equal(4, queue.Count);
        Assert.Equal(["minus", "a", "b", "c"], DrainElements(queue));
        Assert.Throws<ArgumentNullException>("items", () => new RadixHeap<string, int>(null!));
    }

    [Fact]
    public void LastDequeuedPriority_StartsAtMinValue()
    {
        Assert.Equal(0UL, new RadixHeap<int, ulong>().LastDequeuedPriority);
        Assert.Equal(int.MinValue, new RadixHeap<int, int>().LastDequeuedPriority);
        Assert.Equal(sbyte.MinValue, new RadixHeap<int, sbyte>().LastDequeuedPriority);
        Assert.Equal(Int128.MinValue, new RadixHeap<int, Int128>().LastDequeuedPriority);
    }

    #endregion

    #region Ordering

    [Fact]
    public void Dequeue_ReturnsPrioritiesInAscendingOrder()
    {
        var random = new Random(5);
        ulong[] priorities = Enumerable.Range(0, 2_000).Select(_ => (ulong)random.NextInt64()).ToArray();
        var queue = new RadixHeap<int, ulong>();
        for (int i = 0; i < priorities.Length; i++)
        {
            queue.Enqueue(i, priorities[i]);
        }

        queue.CheckInvariants();
        ulong[] sorted = [.. priorities.Order()];
        for (int i = 0; i < sorted.Length; i++)
        {
            Assert.True(queue.TryDequeue(out int element, out ulong priority));
            Assert.Equal(sorted[i], priority);
            Assert.Equal(priorities[element], priority);
            Assert.Equal(priority, queue.LastDequeuedPriority);
        }

        Assert.False(queue.TryDequeue(out _, out _));
        queue.CheckInvariants();
    }

    [Fact]
    public void EqualPriorities_AreFirstInFirstOut()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("b1", 7);
        queue.Enqueue("a1", 3);
        queue.Enqueue("b2", 7);
        queue.Enqueue("a2", 3);
        queue.Enqueue("c", 100);
        queue.Enqueue("b3", 7);
        Assert.Equal(["a1", "a2", "b1", "b2", "b3", "c"], DrainElements(queue));
    }

    [Fact]
    public void ChangedPriority_CountsAsNewlyEnqueuedForTies()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle first = queue.Enqueue("first", 9);
        queue.Enqueue("second", 5);
        queue.Enqueue("third", 5);
        queue.UpdatePriority(first, 5);
        Assert.Equal(["second", "third", "first"], DrainElements(queue));
    }

    [Fact]
    public void SameUpdatedPriority_KeepsPlace()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle first = queue.Enqueue("first", 5);
        queue.Enqueue("second", 5);
        queue.UpdatePriority(first, 5);
        Assert.Equal(["first", "second"], DrainElements(queue));
    }

    [Fact]
    public void SignedPriorities_OrderNegativesFirst()
    {
        var queue = new RadixHeap<int, int>();
        int[] priorities = [0, -1, int.MinValue, int.MaxValue, 5, -5, 1, int.MinValue + 1, int.MaxValue - 1];
        foreach (int p in priorities)
        {
            queue.Enqueue(p, p);
        }

        queue.CheckInvariants();
        Assert.Equal(priorities.Order(), DrainElements(queue));
    }

    [Fact]
    public void ExtremePriorities_WorkForEveryWidth()
    {
        AssertSorts<byte>([byte.MaxValue, 0, 1, 128, 127, byte.MaxValue]);
        AssertSorts<sbyte>([sbyte.MaxValue, sbyte.MinValue, -1, 0, 1]);
        AssertSorts<char>([char.MaxValue, 'a', '\0', 'Z']);
        AssertSorts<long>([long.MaxValue, long.MinValue, -1, 0, 1]);
        AssertSorts<ulong>([ulong.MaxValue, 0, 1UL << 63, (1UL << 63) - 1]);
        AssertSorts<nuint>([nuint.MaxValue, 0, 1, nuint.MaxValue - 1]);
        AssertSorts<nint>([nint.MaxValue, nint.MinValue, 0, -1]);
        AssertSorts<UInt128>([UInt128.MaxValue, 0, UInt128.One << 127, (UInt128.One << 64) + 1, ulong.MaxValue]);
        AssertSorts<Int128>([Int128.MaxValue, Int128.MinValue, -1, 0, long.MinValue]);
    }

    private static void AssertSorts<TPriority>(TPriority[] priorities)
        where TPriority : System.Numerics.IBinaryInteger<TPriority>, System.Numerics.IMinMaxValue<TPriority>
    {
        var queue = new RadixHeap<TPriority, TPriority>();
        foreach (TPriority p in priorities)
        {
            queue.Enqueue(p, p);
        }

        queue.CheckInvariants();
        Assert.Equal(priorities.Order(), DrainElements(queue));
        queue.CheckInvariants();
    }

    [Fact]
    public void Peek_DoesNotRaiseTheFloor()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("ten", 10);
        queue.Enqueue("twenty", 20);
        Assert.Equal("ten", queue.Peek());
        Assert.Equal(0u, queue.LastDequeuedPriority);

        // Allowed: above the last dequeued priority, even though it is below the peeked minimum.
        queue.Enqueue("five", 5);
        queue.CheckInvariants();
        Assert.Equal("five", queue.Peek());
        Assert.Equal(["five", "ten", "twenty"], DrainElements(queue));
    }

    [Fact]
    public void Peek_AndTryPeek_AgreeWithDequeue()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("x", 40);
        queue.Enqueue("y", 33);
        queue.Enqueue("z", 33);
        Assert.Equal("y", queue.Peek());
        Assert.True(queue.TryPeek(out string? element, out uint priority));
        Assert.Equal(("y", 33u), (element, priority));
        queue.CheckInvariants();
        Assert.Equal("y", queue.Dequeue());
        Assert.Equal("z", queue.Peek());
    }

    [Fact]
    public void EmptyQueue_PeekAndDequeueThrow()
    {
        var queue = new RadixHeap<string, uint>();
        Assert.Equal("Queue empty.", Assert.Throws<InvalidOperationException>(() => queue.Peek()).Message);
        Assert.Equal("Queue empty.", Assert.Throws<InvalidOperationException>(() => queue.Dequeue()).Message);
        Assert.Throws<InvalidOperationException>(() => queue.DequeueEnqueue("a", 1));
        Assert.False(queue.TryPeek(out string? element, out uint priority));
        Assert.Null(element);
        Assert.Equal(0u, priority);
        Assert.False(queue.TryDequeue(out _, out _));
    }

    #endregion

    #region Monotone rule

    [Fact]
    public void Enqueue_BelowLastDequeued_Throws()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        queue.Enqueue("b", 20);
        queue.Dequeue();
        Assert.Equal(10u, queue.LastDequeuedPriority);

        queue.Enqueue("equal is fine", 10);
        var ex = Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.Enqueue("c", 9));
        Assert.Equal(9u, ex.ActualValue);
        Assert.Contains("10", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, queue.Count);
        queue.CheckInvariants();
    }

    [Fact]
    public void UpdateAndDecrease_BelowLastDequeued_Throw()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        PriorityQueueHandle b = queue.Enqueue("b", 20);
        queue.Dequeue();

        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.UpdatePriority(b, 9));
        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.TryDecreasePriority(b, 9));
        Assert.Equal(20u, queue.GetPriority(b));

        Assert.True(queue.TryDecreasePriority(b, 10));
        Assert.False(queue.TryDecreasePriority(b, 10));
        Assert.False(queue.TryDecreasePriority(b, 11));
        queue.UpdatePriority(b, 1_000);
        Assert.Equal(1_000u, queue.GetPriority(b));
        queue.CheckInvariants();
    }

    [Fact]
    public void TryDecreasePriority_HigherCandidate_NeverThrowsForTheFloor()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle a = queue.Enqueue("a", 50);
        queue.Enqueue("b", 40);
        queue.Dequeue();
        Assert.False(queue.TryDecreasePriority(a, 60));
    }

    [Fact]
    public void EnqueueRange_BelowLastDequeued_Throws()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        queue.Dequeue();

        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.EnqueueRange(["x", "y"], 3));
        Assert.Equal(0, queue.Count);

        Assert.Throws<ArgumentOutOfRangeException>("items", () => queue.EnqueueRange([("x", 11u), ("y", 3u)]));
        Assert.Equal(1, queue.Count); // the pair before the bad one stays
        queue.CheckInvariants();
    }

    [Fact]
    public void Clear_ResetsLastDequeued()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        queue.Enqueue("b", 20);
        queue.Dequeue();
        queue.Clear();
        Assert.Equal(0u, queue.LastDequeuedPriority);
        Assert.Equal(0, queue.Count);
        queue.Enqueue("c", 1);
        Assert.Equal("c", queue.Dequeue());
        queue.CheckInvariants();
    }

    [Fact]
    public void Remove_DoesNotChangeLastDequeued()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle a = queue.Enqueue("a", 10);
        Assert.True(queue.Remove(a));
        Assert.Equal(0u, queue.LastDequeuedPriority);
        queue.Enqueue("b", 5);
        Assert.Equal("b", queue.Dequeue());
    }

    #endregion

    #region Handles

    [Fact]
    public void Handles_IdentifyTheirEntries()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle a = queue.Enqueue("a", 5);
        PriorityQueueHandle b = queue.Enqueue("b", 7);
        Assert.NotEqual(a, b);
        Assert.True(queue.Contains(a));
        Assert.Equal("a", queue.GetElement(a));
        Assert.Equal(7u, queue.GetPriority(b));
        Assert.True(queue.TryGetPriority(b, out uint priority));
        Assert.Equal(7u, priority);
    }

    [Fact]
    public void DefaultHandle_IsNeverValid()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 5);
        AssertStale(queue, default);
    }

    [Fact]
    public void Handle_IsStaleAfterDequeueRemoveOrClear()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle a = queue.Enqueue("a", 1);
        PriorityQueueHandle b = queue.Enqueue("b", 2);
        PriorityQueueHandle c = queue.Enqueue("c", 3);

        queue.Dequeue();
        AssertStale(queue, a);

        Assert.True(queue.Remove(b, out string? element, out uint priority));
        Assert.Equal(("b", 2u), (element, priority));
        AssertStale(queue, b);
        Assert.False(queue.Remove(b, out element, out priority));
        Assert.Null(element);
        Assert.Equal(0u, priority);

        queue.Clear();
        AssertStale(queue, c);
    }

    [Fact]
    public void ReusedSlot_DoesNotRevalidateOldHandle()
    {
        var queue = new RadixHeap<string, uint>();
        PriorityQueueHandle old = queue.Enqueue("old", 1);
        queue.Remove(old);
        PriorityQueueHandle fresh = queue.Enqueue("new", 1);
        Assert.NotEqual(old, fresh);
        AssertStale(queue, old);
        Assert.Equal("new", queue.GetElement(fresh));

        queue.Clear();
        PriorityQueueHandle afterClear = queue.Enqueue("after clear", 1);
        AssertStale(queue, fresh);
        Assert.True(queue.Contains(afterClear));
    }

    [Fact]
    public void HandleFromAnotherQueue_IsRejected()
    {
        var first = new RadixHeap<string, uint>();
        var second = new RadixHeap<string, uint>();
        PriorityQueueHandle foreign = first.Enqueue("a", 1);
        second.Enqueue("b", 1);

        // Each queue starts its generations at a random point, so this holds except with
        // negligible probability.
        AssertStale(second, foreign);
    }

    private static void AssertStale(RadixHeap<string, uint> queue, PriorityQueueHandle handle)
    {
        Assert.False(queue.Contains(handle));
        Assert.False(queue.TryGetPriority(handle, out uint priority));
        Assert.Equal(0u, priority);
        Assert.False(queue.Remove(handle));
        var ex = Assert.Throws<ArgumentException>("handle", () => queue.GetElement(handle));
        Assert.StartsWith("The handle does not identify an entry in this queue.", ex.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>("handle", () => queue.GetPriority(handle));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(handle, 100));
        Assert.Throws<ArgumentException>("handle", () => queue.TryDecreasePriority(handle, 0));
    }

    [Fact]
    public void InvalidHandle_IsReportedBeforeTheFloor()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        PriorityQueueHandle stale = queue.Enqueue("b", 20);
        queue.Remove(stale);
        queue.Dequeue();
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(stale, 0));
    }

    #endregion

    #region EnqueueDequeue and DequeueEnqueue

    [Fact]
    public void EnqueueDequeue_ReturnsNewElement_WhenItIsLowest()
    {
        var queue = new RadixHeap<string, uint>();
        Assert.Equal("a", queue.EnqueueDequeue("a", 10));
        Assert.Equal(10u, queue.LastDequeuedPriority);
        Assert.Equal(0, queue.Count);

        queue.Enqueue("b", 30);
        Assert.Equal("c", queue.EnqueueDequeue("c", 20));
        Assert.Equal(20u, queue.LastDequeuedPriority);
        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.Enqueue("d", 19));
        queue.Enqueue("e", 25);
        queue.CheckInvariants();
        Assert.Equal(["e", "b"], DrainElements(queue));
    }

    [Fact]
    public void EnqueueDequeue_PrefersQueuedElement_OnTiesAndWhenLower()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("old", 10);
        Assert.Equal("old", queue.EnqueueDequeue("new", 10));
        Assert.Equal("new", queue.Peek());

        queue.Enqueue("low", 12);
        Assert.Equal("new", queue.EnqueueDequeue("high", 15));
        Assert.Equal(["low", "high"], DrainElements(queue));
        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.EnqueueDequeue("x", 1));
    }

    [Fact]
    public void DequeueEnqueue_ReplacesTheMinimum()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 10);
        queue.Enqueue("b", 20);
        Assert.Equal("a", queue.DequeueEnqueue("c", 15));
        Assert.Equal(10u, queue.LastDequeuedPriority);

        // The new priority may not be below the minimum it replaces; the queue is unchanged.
        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.DequeueEnqueue("d", 14));
        Assert.Equal(2, queue.Count);
        Assert.Equal(10u, queue.LastDequeuedPriority);

        Assert.Equal("c", queue.DequeueEnqueue("e", 15));
        Assert.Equal(["e", "b"], DrainElements(queue));
    }

    #endregion

    #region Ranges, capacity and enumeration

    [Fact]
    public void EnqueueRange_SamePriority_AddsAll()
    {
        var queue = new RadixHeap<string, uint>();
        queue.EnqueueRange(["a", "b", "c"], 4);
        queue.EnqueueRange(Enumerable.Repeat("d", 2), 2);
        Assert.Equal(["d", "d", "a", "b", "c"], DrainElements(queue));
        Assert.Throws<ArgumentNullException>("elements", () => queue.EnqueueRange(null!, 1));
        Assert.Throws<ArgumentNullException>("items", () => queue.EnqueueRange(null!));
    }

    [Fact]
    public void Capacity_GrowsEnsuresAndTrims()
    {
        var queue = new RadixHeap<int, uint>();
        Assert.Equal(100, queue.EnsureCapacity(100));
        Assert.Equal(100, queue.EnsureCapacity(5));
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => queue.EnsureCapacity(-1));

        var handles = new List<PriorityQueueHandle>();
        for (int i = 0; i < 10; i++)
        {
            handles.Add(queue.Enqueue(i, (uint)i));
        }

        queue.Remove(handles[3]);
        queue.Remove(handles[9]);
        queue.Remove(handles[8]);
        queue.TrimExcess();
        Assert.Equal(8, queue.Capacity); // slots 0..7 are in use or are holes between live entries
        queue.CheckInvariants();

        // Handles survive the trim, and the hole is reused.
        Assert.Equal(7, queue.GetElement(handles[7]));
        PriorityQueueHandle reused = queue.Enqueue(42, 42);
        Assert.Equal(8, queue.Capacity);
        queue.CheckInvariants();
        Assert.True(queue.Contains(reused));
        Assert.Equal([0, 1, 2, 4, 5, 6, 7, 42], DrainElements(queue));

        queue.TrimExcess();
        Assert.Equal(0, queue.Capacity);
    }

    [Fact]
    public void UnorderedItems_EnumeratesEveryEntry()
    {
        var queue = new RadixHeap<string, int>();
        PriorityQueueHandle b = queue.Enqueue("b", 2);
        queue.Enqueue("a", -1);
        queue.Enqueue("c", 3);
        queue.Remove(b);

        Assert.Same(queue.UnorderedItems, queue.UnorderedItems);
        Assert.Equal(2, queue.UnorderedItems.Count);
        Assert.Equal([("a", -1), ("c", 3)], queue.UnorderedItems.OrderBy(i => i.Element));

        var array = new (string, int)[3];
        ((ICollection)queue.UnorderedItems).CopyTo(array, 1);
        Assert.Equal([("a", -1), ("c", 3)], array.Skip(1).OrderBy(i => i.Item1));

        var objects = new object[2];
        ((ICollection)queue.UnorderedItems).CopyTo(objects, 0);
        Assert.Contains(("a", -1), objects.Cast<(string, int)>());

        Assert.Throws<ArgumentException>(() => ((ICollection)queue.UnorderedItems).CopyTo(new (string, int)[1], 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)queue.UnorderedItems).CopyTo(new int[5], 0));
    }

    [Fact]
    public void UnorderedItems_ThrowsAfterChange()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);
        RadixHeap<string, uint>.UnorderedItemsCollection.Enumerator enumerator = queue.UnorderedItems.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        queue.Enqueue("c", 3);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
    }

    [Fact]
    public void DebuggerView_ShowsDequeueOrder()
    {
        var queue = new RadixHeap<string, uint>();
        queue.Enqueue("b1", 7);
        queue.Enqueue("a", 3);
        queue.Enqueue("b2", 7);
        queue.Enqueue("c", 900);
        queue.Dequeue();
        queue.Enqueue("b3", 7);

        var view = new PriorityQueueDebugView<string, uint>(queue);
        Assert.Equal(new (string, uint)[] { ("b1", 7), ("b2", 7), ("b3", 7), ("c", 900) }, view.Items);
        Assert.Equal(["b1", "b2", "b3", "c"], DrainElements(queue));
    }

    [Fact]
    public void WorksThroughTheInterfaces()
    {
        IUpdatablePriorityQueue<string, uint> updatable = new RadixHeap<string, uint>();
        PriorityQueueHandle handle = updatable.Enqueue("a", 5);
        IPriorityQueue<string, uint> plain = updatable;
        plain.Enqueue("b", 3);
        Assert.True(updatable.TryDecreasePriority(handle, 1));
        Assert.Equal("a", plain.Dequeue());
        Assert.Equal("b", plain.Peek());
        plain.Clear();
        Assert.Equal(0, plain.Count);
    }

    [Fact]
    public void ForeignHandles_AreRejected()
    {
        var queue = new RadixHeap<string, uint>();
        var other = new RadixHeap<string, uint>();
        PriorityQueueHandle own = queue.Enqueue("a", 1);
        PriorityQueueHandle foreign = other.Enqueue("x", 1);

        Assert.Equal(own.Slot, foreign.Slot);
        Assert.NotEqual(own, foreign);
        Assert.False(queue.Contains(foreign));
        Assert.False(queue.Remove(foreign));
        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(foreign, 2));
        Assert.True(queue.Contains(own));
    }

    #endregion

    #region Dijkstra

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Dijkstra_MatchesBclPriorityQueue(int seed)
    {
        var random = new Random(seed);
        const int Vertices = 2_000;
        var edges = new List<(int To, int Weight)>[Vertices];
        for (int v = 0; v < Vertices; v++)
        {
            edges[v] = [];
            for (int e = 0; e < 5; e++)
            {
                edges[v].Add((random.Next(Vertices), random.Next(0, 1_000)));
            }
        }

        // Reference: BCL queue with lazy deletion.
        long[] expected = new long[Vertices];
        Array.Fill(expected, long.MaxValue);
        expected[0] = 0;
        var bcl = new PriorityQueue<int, long>();
        bcl.Enqueue(0, 0);
        while (bcl.TryDequeue(out int u, out long d))
        {
            if (d > expected[u]) continue;
            foreach ((int to, int weight) in edges[u])
            {
                if (d + weight < expected[to])
                {
                    expected[to] = d + weight;
                    bcl.Enqueue(to, d + weight);
                }
            }
        }

        // Radix heap with decrease-key.
        long[] actual = new long[Vertices];
        Array.Fill(actual, long.MaxValue);
        var handles = new PriorityQueueHandle[Vertices];
        var done = new bool[Vertices];
        var queue = new RadixHeap<int, long>();
        actual[0] = 0;
        handles[0] = queue.Enqueue(0, 0);
        while (queue.TryDequeue(out int u, out long d))
        {
            done[u] = true;
            foreach ((int to, int weight) in edges[u])
            {
                long candidate = d + weight;
                if (done[to] || candidate >= actual[to]) continue;
                actual[to] = candidate;
                if (handles[to].IsDefault)
                {
                    handles[to] = queue.Enqueue(to, candidate);
                }
                else
                {
                    Assert.True(queue.TryDecreasePriority(handles[to], candidate));
                }
            }
        }

        Assert.Equal(expected, actual);
    }

    #endregion

    private static List<TElement> DrainElements<TElement, TPriority>(RadixHeap<TElement, TPriority> queue)
        where TPriority : System.Numerics.IBinaryInteger<TPriority>, System.Numerics.IMinMaxValue<TPriority>
    {
        var result = new List<TElement>();
        TPriority last = TPriority.MinValue;
        while (queue.TryDequeue(out TElement? element, out TPriority? priority))
        {
            Assert.True(priority >= last);
            last = priority;
            result.Add(element);
        }

        return result;
    }
}
