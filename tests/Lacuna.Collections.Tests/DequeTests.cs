using System.Collections;

namespace Lacuna.Collections.Tests;

public class DequeTests
{
    /// <summary>
    /// Returns a deque holding <paramref name="values"/> whose first element sits <paramref name="offset"/> slots into
    /// an array of <paramref name="capacity"/>, so the elements wrap past the end of the array when they don't fit.
    /// </summary>
    private static Deque<T> Wrapped<T>(int capacity, int offset, params T[] values)
    {
        var deque = new Deque<T>(capacity);
        for (int i = 0; i < offset; i++)
        {
            deque.AddLast(default!);
            deque.RemoveFirst();
        }

        foreach (T value in values)
        {
            deque.AddLast(value);
        }

        Assert.Equal(capacity, deque.Capacity);
        deque.CheckInvariants();
        return deque;
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var deque = new Deque<int>([3, 4, 5]);
        deque.AddFirst(2);
        deque.AddLast(6);
        Assert.Equal([2, 3, 4, 5, 6], deque);
        Assert.Equal(2, deque.RemoveFirst());
        Assert.Equal(6, deque.RemoveLast());
        Assert.Equal(4, deque[1]);
        deque.Insert(1, 9);
        Assert.Equal([3, 9, 4, 5], deque);
        deque.Rotate(1);
        Assert.Equal([9, 4, 5, 3], deque);
        Assert.Equal([3, 5, 4, 9], deque.EnumerateBackward());
        deque.CheckInvariants();
    }

    [Fact]
    public void NewDeque_IsEmpty()
    {
        var deque = new Deque<string>();

        Assert.Empty(deque);
        Assert.Equal(0, deque.Capacity);
        Assert.Empty(deque.EnumerateBackward());
        Assert.Throws<InvalidOperationException>(() => deque.RemoveFirst());
        Assert.Throws<InvalidOperationException>(() => deque.RemoveLast());
        Assert.Throws<InvalidOperationException>(() => deque.PeekFirst());
        Assert.Throws<InvalidOperationException>(() => deque.PeekLast());
        Assert.False(deque.TryRemoveFirst(out _));
        Assert.False(deque.TryRemoveLast(out _));
        Assert.False(deque.TryPeekFirst(out _));
        Assert.False(deque.TryPeekLast(out _));
        Assert.Equal(-1, deque.IndexOf("a"));
        Assert.False(deque.Remove("a"));
        Assert.Empty(deque.ToArray());
        deque.Rotate(3);
        deque.Clear();
        deque.TrimExcess();
        deque.CheckInvariants();
    }

    [Fact]
    public void Constructors_CopyInOrder_AndValidate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Deque<int>(-1));
        Assert.Throws<ArgumentNullException>(() => new Deque<int>(null!));

        var sized = new Deque<int>(10);
        Assert.Equal(10, sized.Capacity);
        Assert.Empty(sized);

        var fromList = new Deque<int>([1, 2, 3]);
        Assert.Equal([1, 2, 3], fromList);
        Assert.Equal(3, fromList.Capacity);

        var fromLazy = new Deque<int>(Enumerable.Range(1, 5).Where(i => i > 0));
        Assert.Equal([1, 2, 3, 4, 5], fromLazy);
        fromLazy.CheckInvariants();
    }

    [Fact]
    public void BothEnds_AddAndRemove_InOrder()
    {
        var deque = new Deque<int>();
        deque.AddLast(3);
        deque.AddFirst(2);
        deque.AddLast(4);
        deque.AddFirst(1);

        Assert.Equal([1, 2, 3, 4], deque);
        Assert.Equal(1, deque.PeekFirst());
        Assert.Equal(4, deque.PeekLast());
        Assert.True(deque.TryPeekFirst(out int first));
        Assert.True(deque.TryPeekLast(out int last));
        Assert.Equal((1, 4), (first, last));
        Assert.Equal(1, deque.RemoveFirst());
        Assert.Equal(4, deque.RemoveLast());
        Assert.True(deque.TryRemoveFirst(out first));
        Assert.True(deque.TryRemoveLast(out last));
        Assert.Equal((2, 3), (first, last));
        Assert.Empty(deque);
        deque.CheckInvariants();
    }

    [Fact]
    public void AddFirst_WrapsBelowIndexZero_AndGrowsInOrder()
    {
        var deque = new Deque<int>(4);
        deque.AddFirst(3);   // the head wraps to the last slot
        deque.AddFirst(2);
        deque.AddLast(4);
        deque.AddFirst(1);
        Assert.Equal(4, deque.Capacity);
        Assert.Equal([1, 2, 3, 4], deque);
        deque.CheckInvariants();

        deque.AddFirst(0);   // grows while wrapped
        Assert.Equal([0, 1, 2, 3, 4], deque);
        Assert.Equal(8, deque.Capacity);
        deque.CheckInvariants();
    }

    [Fact]
    public void QueueUse_CyclesThroughTheArrayWithoutGrowing()
    {
        var deque = new Deque<int>(4);
        for (int i = 0; i < 100; i++)
        {
            deque.AddLast(i);
            if (deque.Count == 3)
            {
                Assert.Equal(i - 2, deque.RemoveFirst());
            }
        }

        Assert.Equal(4, deque.Capacity);
        Assert.Equal([98, 99], deque);
        deque.CheckInvariants();
    }

    [Fact]
    public void Indexer_ReadsAndWritesAcrossTheWrap()
    {
        Deque<int> deque = Wrapped(5, 3, 10, 11, 12, 13, 14);

        Assert.Equal([10, 11, 12, 13, 14], Enumerable.Range(0, 5).Select(i => deque[i]));
        deque[4] = 40;
        deque[0] = 0;
        Assert.Equal([0, 11, 12, 13, 40], deque);
        Assert.Throws<ArgumentOutOfRangeException>(() => deque[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => deque[5]);
        Assert.Throws<ArgumentOutOfRangeException>(() => deque[5] = 1);
        deque.CheckInvariants();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(7)]
    public void Insert_AtEveryIndex_MatchesList(int offset)
    {
        for (int index = 0; index <= 6; index++)
        {
            Deque<string> deque = Wrapped(8, offset, "a", "b", "c", "d", "e", "f");
            List<string> model = ["a", "b", "c", "d", "e", "f"];

            deque.Insert(index, "X");
            model.Insert(index, "X");

            Assert.Equal(model, deque);
            Assert.Equal(8, deque.Capacity);
            deque.CheckInvariants();

            deque.Insert(index, "Y");   // the deque is full, so this one grows first
            model.Insert(index, "Y");
            Assert.Equal(model, deque);
            deque.CheckInvariants();
        }

        var empty = new Deque<int>();
        Assert.Throws<ArgumentOutOfRangeException>(() => empty.Insert(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => empty.Insert(-1, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void RemoveAt_AtEveryIndex_MatchesList_AndClearsTheSlot(int offset)
    {
        for (int index = 0; index < 7; index++)
        {
            Deque<string> deque = Wrapped(8, offset, "a", "b", "c", "d", "e", "f", "g");
            List<string> model = ["a", "b", "c", "d", "e", "f", "g"];

            deque.RemoveAt(index);
            model.RemoveAt(index);

            Assert.Equal(model, deque);
            deque.CheckInvariants();
        }

        var one = new Deque<int>([1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => one.RemoveAt(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => one.RemoveAt(-1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void RemoveRange_EveryRange_MatchesList(int offset)
    {
        string[] values = ["a", "b", "c", "d", "e", "f", "g", "h"];
        for (int index = 0; index <= values.Length; index++)
        {
            for (int count = 0; index + count <= values.Length; count++)
            {
                Deque<string> deque = Wrapped(10, offset, values);
                List<string> model = [.. values];

                deque.RemoveRange(index, count);
                model.RemoveRange(index, count);

                Assert.Equal(model, deque);
                deque.CheckInvariants();
            }
        }

        var three = new Deque<int>([1, 2, 3]);
        Assert.Throws<ArgumentOutOfRangeException>(() => three.RemoveRange(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => three.RemoveRange(0, -1));
        Assert.Throws<ArgumentException>(() => three.RemoveRange(2, 2));
    }

    [Theory]
    [InlineData(6, 0)]    // full: rotation only moves the head
    [InlineData(6, 4)]
    [InlineData(9, 0)]
    [InlineData(9, 5)]
    [InlineData(9, 8)]
    [InlineData(20, 17)]
    public void Rotate_ByAnyAmount_MatchesModel(int capacity, int offset)
    {
        string[] values = ["a", "b", "c", "d", "e", "f"];
        for (int count = -13; count <= 13; count++)
        {
            Deque<string> deque = Wrapped(capacity, offset, values);
            int k = ((count % values.Length) + values.Length) % values.Length;
            string[] expected = [.. values[k..], .. values[..k]];

            deque.Rotate(count);

            Assert.Equal(expected, deque);
            Assert.Equal(capacity, deque.Capacity);
            deque.CheckInvariants();
        }
    }

    [Fact]
    public void Rotate_OneElement_DoesNothing()
    {
        var deque = new Deque<int>([7]);
        Deque<int>.Enumerator enumerator = deque.GetEnumerator();
        deque.Rotate(5);
        Assert.True(enumerator.MoveNext());   // nothing changed, so the enumerator is still valid
        Assert.Equal(7, enumerator.Current);
    }

    [Fact]
    public void Search_FindsElementsOnBothSidesOfTheWrap()
    {
        Deque<string> deque = Wrapped(6, 4, "a", "b", "c", "d", "c");

        Assert.Equal(0, deque.IndexOf("a"));
        Assert.Equal(1, deque.IndexOf("b"));
        Assert.Equal(2, deque.IndexOf("c"));   // the first of two
        Assert.Equal(3, deque.IndexOf("d"));
        Assert.Equal(-1, deque.IndexOf("z"));
        Assert.Contains("d", deque);   // ICollection<T>.Contains
        Assert.DoesNotContain("z", deque);

        Assert.True(deque.Remove("c"));
        Assert.Equal(["a", "b", "d", "c"], deque);
        Assert.False(deque.Remove("z"));
        deque.CheckInvariants();
    }

    [Fact]
    public void AddRange_CopiesCollectionsAndSequences_EvenAcrossTheWrap()
    {
        Deque<int> deque = Wrapped(8, 6, 1, 2);
        deque.AddRange([3, 4, 5, 6]);   // wraps: copied through a pooled buffer
        Assert.Equal([1, 2, 3, 4, 5, 6], deque);
        Assert.Equal(8, deque.Capacity);
        deque.CheckInvariants();

        deque.AddRange(Enumerable.Range(7, 3).Select(i => i));   // not a collection; grows
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9], deque);

        deque.AddRange(deque);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 1, 2, 3, 4, 5, 6, 7, 8, 9], deque);
        deque.AddRange([]);
        Assert.Equal(18, deque.Count);
        Assert.Throws<ArgumentNullException>(() => deque.AddRange(null!));
        deque.CheckInvariants();
    }

    [Fact]
    public void CopyTo_And_ToArray_UnwrapTheRing()
    {
        Deque<int> deque = Wrapped(5, 3, 1, 2, 3, 4);

        Assert.Equal([1, 2, 3, 4], deque.ToArray());

        var array = new int[6];
        deque.CopyTo(array, 2);
        Assert.Equal([0, 0, 1, 2, 3, 4], array);
        Assert.Throws<ArgumentNullException>(() => deque.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => deque.CopyTo(array, -1));
        Assert.Throws<ArgumentException>(() => deque.CopyTo(array, 3));

        var objects = new object[4];
        ((ICollection)deque).CopyTo(objects, 0);
        Assert.Equal([1, 2, 3, 4], objects.Cast<int>());
        Assert.Throws<ArgumentException>(() => ((ICollection)deque).CopyTo(new string[4], 0));
    }

    [Fact]
    public void Capacity_GrowsAndTrims()
    {
        var deque = new Deque<int>();
        Assert.Equal(0, deque.EnsureCapacity(0));
        Assert.Equal(10, deque.EnsureCapacity(10));
        Assert.Equal(10, deque.EnsureCapacity(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => deque.EnsureCapacity(-1));

        deque.AddRange([1, 2, 3]);
        deque.TrimExcess();
        Assert.Equal(3, deque.Capacity);
        Assert.Equal([1, 2, 3], deque);

        deque.TrimExcess(7);
        Assert.Equal(7, deque.Capacity);
        Assert.Throws<ArgumentOutOfRangeException>(() => deque.TrimExcess(2));
        deque.Clear();
        deque.TrimExcess(0);
        Assert.Equal(0, deque.Capacity);
        deque.CheckInvariants();
    }

    [Fact]
    public void Clear_ReleasesReferences_AndKeepsCapacity()
    {
        Deque<string> deque = Wrapped(6, 4, "a", "b", "c", "d");
        deque.Clear();

        Assert.Empty(deque);
        Assert.Equal(6, deque.Capacity);
        deque.CheckInvariants();   // every slot is null again
        deque.AddFirst("z");
        Assert.Equal(["z"], deque);
    }

    [Fact]
    public void Removals_ReleaseReferences()
    {
        Deque<string> deque = Wrapped(6, 5, "a", "b", "c", "d", "e");
        deque.RemoveFirst();
        deque.CheckInvariants();
        deque.RemoveLast();
        deque.CheckInvariants();
        Assert.True(deque.TryRemoveFirst(out _));
        Assert.True(deque.TryRemoveLast(out _));
        deque.CheckInvariants();
        Assert.Equal(["c"], deque);
    }

    [Fact]
    public void Enumerators_WalkBothWays_AndFailAfterAChange()
    {
        Deque<int> deque = Wrapped(4, 2, 1, 2, 3, 4);
        Assert.Equal([1, 2, 3, 4], deque);
        Assert.Equal([4, 3, 2, 1], deque.EnumerateBackward());

        Action[] changes =
        [
            () => deque.AddFirst(0), () => deque.AddLast(0), () => deque.RemoveFirst(), () => deque.RemoveLast(),
            () => deque[0] = 9, () => deque.Insert(1, 0), () => deque.RemoveAt(1), () => deque.Rotate(1),
            () => deque.Clear(),
        ];
        foreach (Action change in changes)
        {
            deque = Wrapped(4, 2, 1, 2, 3, 4);
            IEnumerator<int> forward = deque.GetEnumerator();
            IEnumerator<int> backward = deque.EnumerateBackward().GetEnumerator();
            Assert.True(forward.MoveNext());
            change();
            Assert.Throws<InvalidOperationException>(() => forward.MoveNext());
            Assert.Throws<InvalidOperationException>(() => backward.MoveNext());
            Assert.Throws<InvalidOperationException>(() => forward.Reset());
        }

        deque = new Deque<int>([1, 2]);
        IEnumerator<int> enumerator = deque.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, enumerator.Current);
        Assert.Equal(1, ((IEnumerator)enumerator).Current);
    }

    [Fact]
    public void InterfaceMembers_BehaveLikeList()
    {
        IList<int> list = new Deque<int>();
        list.Add(1);
        list.Add(3);
        list.Insert(1, 2);
        Assert.Equal([1, 2, 3], list);
        Assert.False(list.IsReadOnly);
        Assert.Equal(2, ((IReadOnlyList<int>)list)[1]);

        var collection = (ICollection)list;
        Assert.False(collection.IsSynchronized);
        Assert.Same(list, collection.SyncRoot);
        Assert.Equal(3, collection.Count);
    }
}
