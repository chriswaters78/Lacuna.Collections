using System.Collections;

namespace Lacuna.Collections.Tests;

public class CircularBufferTests
{
    private static T[] Concat<T>(CircularBuffer<T> buffer)
    {
        buffer.GetSpans(out ReadOnlySpan<T> first, out ReadOnlySpan<T> second);
        return [.. first, .. second];
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var recent = new CircularBuffer<int>(capacity: 3);
        recent.AddLast(1);
        recent.AddLast(2);
        recent.AddLast(3);
        Assert.True(recent.IsFull);
        Assert.True(recent.AddLast(4, out int dropped));
        Assert.Equal(1, dropped);
        Assert.Equal([2, 3, 4], recent);
        Assert.Equal(4, recent[^1]);
        Assert.Equal([4, 3, 2], recent.EnumerateBackward());

        recent.GetSpans(out ReadOnlySpan<int> first, out ReadOnlySpan<int> second);
        int sum = 0;
        foreach (int x in first) sum += x;
        foreach (int x in second) sum += x;
        Assert.Equal(9, sum);

        recent.SetCapacity(2);
        Assert.Equal([3, 4], recent);
        recent.CheckInvariants();
    }

    [Fact]
    public void NewBuffer_IsEmpty()
    {
        var buffer = new CircularBuffer<string>(4);

        Assert.Empty(buffer);
        Assert.Equal(4, buffer.Capacity);
        Assert.False(buffer.IsFull);
        Assert.Empty(buffer.EnumerateBackward());
        Assert.Empty(Concat(buffer));
        Assert.Throws<InvalidOperationException>(() => buffer.RemoveFirst());
        Assert.Throws<InvalidOperationException>(() => buffer.RemoveLast());
        Assert.Throws<InvalidOperationException>(() => buffer.PeekFirst());
        Assert.Throws<InvalidOperationException>(() => buffer.PeekLast());
        Assert.False(buffer.TryRemoveFirst(out _));
        Assert.False(buffer.TryRemoveLast(out _));
        Assert.False(buffer.TryPeekFirst(out _));
        Assert.False(buffer.TryPeekLast(out _));
        Assert.Equal(-1, buffer.IndexOf("a"));
        Assert.Empty(buffer.ToArray());
        buffer.Clear();
        buffer.CheckInvariants();
    }

    [Fact]
    public void Constructors_KeepTheLastCapacityElements_AndValidate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircularBuffer<int>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircularBuffer<int>(-1));
        Assert.Throws<ArgumentNullException>(() => new CircularBuffer<int>(3, null!));

        var buffer = new CircularBuffer<int>(3, [1, 2, 3, 4, 5]);
        Assert.Equal([3, 4, 5], buffer);
        Assert.True(buffer.IsFull);

        var partial = new CircularBuffer<int>(5, [1, 2]);
        Assert.Equal([1, 2], partial);
        Assert.False(partial.IsFull);
        buffer.CheckInvariants();
    }

    [Fact]
    public void AddLast_OverwritesTheOldest_WhenFull()
    {
        var buffer = new CircularBuffer<string>(3);
        Assert.False(buffer.AddLast("a", out string? overwritten));
        Assert.Null(overwritten);
        buffer.AddLast("b");
        buffer.AddLast("c");

        for (int i = 0; i < 10; i++)
        {
            string expected = buffer[0];
            Assert.True(buffer.AddLast($"x{i}", out overwritten));
            Assert.Equal(expected, overwritten);
            Assert.Equal(3, buffer.Count);
            Assert.Equal($"x{i}", buffer.PeekLast());
            buffer.CheckInvariants();
        }

        Assert.Equal(["x7", "x8", "x9"], buffer);
    }

    [Fact]
    public void AddFirst_OverwritesTheNewest_WhenFull()
    {
        var buffer = new CircularBuffer<string>(3);
        buffer.AddFirst("c");
        buffer.AddFirst("b");
        Assert.False(buffer.AddFirst("a", out _));
        Assert.Equal(["a", "b", "c"], buffer);

        Assert.True(buffer.AddFirst("z", out string? overwritten));
        Assert.Equal("c", overwritten);
        Assert.Equal(["z", "a", "b"], buffer);

        buffer.AddLast("n");   // overwrites z
        Assert.Equal(["a", "b", "n"], buffer);
        buffer.CheckInvariants();
    }

    [Fact]
    public void Removals_FromBothEnds_ReleaseReferences()
    {
        var buffer = new CircularBuffer<string>(4, ["a", "b", "c", "d", "e", "f"]);   // wrapped: c d e f
        Assert.Equal("c", buffer.PeekFirst());
        Assert.Equal("f", buffer.PeekLast());
        Assert.Equal("c", buffer.RemoveFirst());
        buffer.CheckInvariants();
        Assert.Equal("f", buffer.RemoveLast());
        buffer.CheckInvariants();
        Assert.True(buffer.TryRemoveFirst(out string? first));
        Assert.True(buffer.TryRemoveLast(out string? last));
        Assert.Equal(("d", "e"), (first, last));
        Assert.Empty(buffer);
        buffer.CheckInvariants();
    }

    [Fact]
    public void Indexer_CountsFromTheOldest_AcrossTheWrap()
    {
        var buffer = new CircularBuffer<int>(4, [1, 2, 3, 4, 5, 6]);   // 3 4 5 6, wrapped
        Assert.Equal([3, 4, 5, 6], Enumerable.Range(0, 4).Select(i => buffer[i]));
        buffer[3] = 60;
        Assert.Equal([3, 4, 5, 60], buffer);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer[4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer[-1] = 0);
    }

    [Fact]
    public void GetSpans_ShowTheContentsInOrder_WithoutCopying()
    {
        var buffer = new CircularBuffer<int>(5, [1, 2, 3]);
        buffer.GetSpans(out ReadOnlySpan<int> first, out ReadOnlySpan<int> second);
        Assert.Equal([1, 2, 3], first.ToArray());
        Assert.True(second.IsEmpty);

        buffer.AddLast(4);
        buffer.AddLast(5);
        buffer.AddLast(6);   // wraps: 2 3 4 5 | 6
        buffer.GetSpans(out first, out second);
        Assert.Equal([2, 3, 4, 5], first.ToArray());
        Assert.Equal([6], second.ToArray());
    }

    [Fact]
    public void Search_FindsElementsOnBothSidesOfTheWrap()
    {
        var buffer = new CircularBuffer<string>(4, ["x", "a", "b", "c", "b"]);   // a b c b, wrapped after c
        Assert.Equal(0, buffer.IndexOf("a"));
        Assert.Equal(1, buffer.IndexOf("b"));
        Assert.Equal(2, buffer.IndexOf("c"));
        Assert.Equal(-1, buffer.IndexOf("x"));
        Assert.True(buffer.Contains("a"));
        Assert.False(buffer.Contains("x"));
    }

    [Fact]
    public void SetCapacity_KeepsTheNewest()
    {
        var buffer = new CircularBuffer<string>(4, ["a", "b", "c", "d", "e"]);   // b c d e

        buffer.SetCapacity(6);
        Assert.Equal(["b", "c", "d", "e"], buffer);
        Assert.False(buffer.IsFull);
        buffer.AddLast("f");
        buffer.AddLast("g");
        Assert.True(buffer.IsFull);

        buffer.SetCapacity(2);
        Assert.Equal(["f", "g"], buffer);
        Assert.Equal(2, buffer.Capacity);
        buffer.CheckInvariants();

        buffer.SetCapacity(2);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.SetCapacity(0));
    }

    [Fact]
    public void Clear_ReleasesReferences_AndKeepsCapacity()
    {
        var buffer = new CircularBuffer<string>(4, ["a", "b", "c", "d", "e"]);
        buffer.Clear();
        Assert.Empty(buffer);
        Assert.Equal(4, buffer.Capacity);
        buffer.CheckInvariants();
        buffer.AddLast("z");
        Assert.Equal(["z"], buffer);
    }

    [Fact]
    public void CopyTo_And_ToArray_UnwrapTheRing()
    {
        var buffer = new CircularBuffer<int>(4, [1, 2, 3, 4, 5]);   // 2 3 4 5
        Assert.Equal([2, 3, 4, 5], buffer.ToArray());

        var array = new int[6];
        buffer.CopyTo(array, 1);
        Assert.Equal([0, 2, 3, 4, 5, 0], array);
        Assert.Throws<ArgumentNullException>(() => buffer.CopyTo(null!, 0));
        Assert.Throws<ArgumentException>(() => buffer.CopyTo(array, 3));

        var objects = new object[4];
        ((ICollection)buffer).CopyTo(objects, 0);
        Assert.Equal([2, 3, 4, 5], objects.Cast<int>());

        var collection = (ICollection)buffer;
        Assert.False(collection.IsSynchronized);
        Assert.Same(buffer, collection.SyncRoot);
    }

    [Fact]
    public void Enumerators_WalkBothWays_AndFailAfterAChange()
    {
        Action<CircularBuffer<int>>[] changes =
        [
            b => b.AddLast(0), b => b.AddFirst(0), b => b.RemoveFirst(), b => b.RemoveLast(), b => b[0] = 9,
            b => b.Clear(), b => b.SetCapacity(8),
        ];
        foreach (Action<CircularBuffer<int>> change in changes)
        {
            var buffer = new CircularBuffer<int>(3, [1, 2, 3, 4]);
            Assert.Equal([2, 3, 4], buffer);
            Assert.Equal([4, 3, 2], buffer.EnumerateBackward());

            IEnumerator<int> forward = buffer.GetEnumerator();
            IEnumerator<int> backward = buffer.EnumerateBackward().GetEnumerator();
            Assert.True(forward.MoveNext());
            change(buffer);
            Assert.Throws<InvalidOperationException>(() => forward.MoveNext());
            Assert.Throws<InvalidOperationException>(() => backward.MoveNext());
            Assert.Throws<InvalidOperationException>(() => forward.Reset());
        }

        var two = new CircularBuffer<int>(2, [1, 2]);
        IEnumerator<int> enumerator = two.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, ((IEnumerator)enumerator).Current);
    }
}
