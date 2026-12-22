using System.Collections;

namespace Lacuna.Collections.Tests;

public class DoublyLinkedListTests
{
    private sealed record Item(int Key, string Tag);

    private static DoublyLinkedListNode<T> NodeOf<T>(DoublyLinkedList<T> list, T value) =>
        list.Find(value) ?? throw new InvalidOperationException($"{value} is not in the list.");

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        // Round robin: a circular list whose First is the current turn.
        var players = new DoublyLinkedList<string>(["ann", "bob", "cat"]) { IsCircular = true };
        Assert.Equal("ann", players.Last!.Next!.Value);   // wraps around
        players.Rotate(1);                                // bob's turn
        Assert.Equal(["bob", "cat", "ann"], players);

        // Move-to-front for an LRU cache: O(1), and the node keeps its identity.
        var recent = new DoublyLinkedList<int>([1, 2, 3, 4]);
        DoublyLinkedListNode<int> three = recent.Find(3)!;
        recent.MoveFirst(three);
        Assert.Equal([3, 1, 2, 4], recent);

        // Splice a whole list in O(1), then split it off again.
        var tail = new DoublyLinkedList<int>([5, 6]);
        recent.SpliceLast(tail);
        Assert.Equal([3, 1, 2, 4, 5, 6], recent);
        Assert.Empty(tail);
        DoublyLinkedList<int> back = recent.SplitAfter(recent.Find(4)!);
        Assert.Equal([5, 6], back);

        // Cut a range out and paste it elsewhere, in another list or this one.
        recent.MoveFirst(recent.Find(2)!, recent.Last!);   // moves 2, 4
        Assert.Equal([2, 4, 3, 1], recent);
        recent.Sort();
        Assert.Equal([1, 2, 3, 4], recent);
    }

    [Fact]
    public void NewList_IsEmpty()
    {
        var list = new DoublyLinkedList<int>();

        Assert.Empty(list);
        Assert.Null(list.First);
        Assert.Null(list.Last);
        Assert.False(list.IsCircular);
        Assert.Empty(list.EnumerateBackward());
        Assert.False(list.Remove(1));
        Assert.False(list.TryRemoveFirst(out _));
        Assert.False(list.TryRemoveLast(out _));
        Assert.Throws<InvalidOperationException>(list.RemoveFirst);
        Assert.Throws<InvalidOperationException>(list.RemoveLast);
        list.Rotate(5);
        list.Reverse();
        list.Sort();
        list.CheckInvariants();
    }

    [Fact]
    public void Add_PlacesNodesWhereAsked()
    {
        var list = new DoublyLinkedList<int>();
        DoublyLinkedListNode<int> three = list.AddLast(3);
        list.AddFirst(1);
        list.AddBefore(three, 2);
        DoublyLinkedListNode<int> five = list.AddAfter(three, 5);
        list.AddBefore(five, new DoublyLinkedListNode<int>(4));
        list.AddAfter(five, new DoublyLinkedListNode<int>(6));
        list.AddFirst(new DoublyLinkedListNode<int>(0));
        list.AddLast(new DoublyLinkedListNode<int>(7));

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], list);
        Assert.Equal([7, 6, 5, 4, 3, 2, 1, 0], list.EnumerateBackward());
        Assert.Equal(8, list.Count);
        Assert.Same(list, three.List);
        list.CheckInvariants();
    }

    [Fact]
    public void Remove_DetachesNodeSoItCanBeReused()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        var other = new DoublyLinkedList<int>();
        DoublyLinkedListNode<int> two = NodeOf(list, 2);

        list.Remove(two);

        Assert.Equal([1, 3], list);
        Assert.Null(two.List);
        Assert.Null(two.Next);
        Assert.Null(two.Previous);
        other.AddLast(two);
        Assert.Same(other, two.List);
        list.CheckInvariants();
        other.CheckInvariants();
    }

    [Fact]
    public void RemoveFirstAndLast()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3, 4]);

        list.RemoveFirst();
        list.RemoveLast();
        Assert.Equal([2, 3], list);
        Assert.True(list.TryRemoveFirst(out int first));
        Assert.Equal(2, first);
        Assert.True(list.TryRemoveLast(out int last));
        Assert.Equal(3, last);
        Assert.Empty(list);
        list.CheckInvariants();
    }

    [Fact]
    public void RemoveValue_RemovesFirstMatch()
    {
        var list = new DoublyLinkedList<int>([1, 2, 1, 2]);

        Assert.True(list.Remove(2));
        Assert.Equal([1, 1, 2], list);
        Assert.False(list.Remove(9));
    }

    [Fact]
    public void RemoveAll_RemovesMatchesAndDetachesThem()
    {
        var list = new DoublyLinkedList<int>(Enumerable.Range(0, 10));
        DoublyLinkedListNode<int> four = NodeOf(list, 4);

        Assert.Equal(5, list.RemoveAll(v => v % 2 == 0));
        Assert.Equal([1, 3, 5, 7, 9], list);
        Assert.Null(four.List);
        list.CheckInvariants();
    }

    [Fact]
    public void Clear_DetachesEveryNode()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        DoublyLinkedListNode<int> two = NodeOf(list, 2);

        list.Clear();

        Assert.Empty(list);
        Assert.Null(two.List);
        Assert.Null(two.Next);
        list.AddLast(two);
        Assert.Equal([2], list);
        list.CheckInvariants();
    }

    [Fact]
    public void FindAndFindLast_HandleDuplicatesAndNull()
    {
        var list = new DoublyLinkedList<string?>(["a", null, "b", null]);

        Assert.Same(list.First!.Next, list.Find(null));
        Assert.Same(list.Last, list.FindLast(null));
        bool hasB = list.Contains("b"), hasZ = list.Contains("z");
        Assert.True(hasB);
        Assert.False(hasZ);
        Assert.Null(list.Find("z"));
        Assert.Null(list.FindLast("z"));
    }

    [Fact]
    public void NodeValue_CanBeSetOrChangedByReference()
    {
        var list = new DoublyLinkedList<int>([1]);
        DoublyLinkedListNode<int> node = list.First!;

        node.Value = 5;
        node.ValueRef += 2;

        Assert.Equal([7], list);
    }

    [Fact]
    public void Circular_NextAndPreviousWrap()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        Assert.Null(list.Last!.Next);
        Assert.Null(list.First!.Previous);

        list.IsCircular = true;

        Assert.Same(list.First, list.Last!.Next);
        Assert.Same(list.Last, list.First!.Previous);
        Assert.Equal([1, 2, 3], list); // enumeration still visits each element once

        var walked = new List<int>();
        DoublyLinkedListNode<int> node = list.First;
        for (int i = 0; i < 7; i++)
        {
            walked.Add(node.Value);
            node = node.Next!;
        }

        Assert.Equal([1, 2, 3, 1, 2, 3, 1], walked);
    }

    [Fact]
    public void Circular_SingleNodeIsItsOwnNeighbour()
    {
        var list = new DoublyLinkedList<int>([1]) { IsCircular = true };

        Assert.Same(list.First, list.First!.Next);
        Assert.Same(list.First, list.First.Previous);
        Assert.Equal([1], list.EnumerateFrom(list.First));
    }

    [Fact]
    public void EnumerateFrom_StopsAtEndOrWrapsWhenCircular()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3, 4, 5]);
        DoublyLinkedListNode<int> three = NodeOf(list, 3);

        Assert.Equal([3, 4, 5], list.EnumerateFrom(three));
        Assert.Equal([3, 2, 1], list.EnumerateBackwardFrom(three));

        list.IsCircular = true;
        Assert.Equal([3, 4, 5, 1, 2], list.EnumerateFrom(three));
        Assert.Equal([3, 2, 1, 5, 4], list.EnumerateBackwardFrom(three));
    }

    [Fact]
    public void Rotate_ChoosesFirstNodeInEitherDirection()
    {
        var list = new DoublyLinkedList<int>([0, 1, 2, 3, 4]);

        list.Rotate(2);
        Assert.Equal([2, 3, 4, 0, 1], list);
        list.Rotate(-1);
        Assert.Equal([1, 2, 3, 4, 0], list);
        list.Rotate(4); // the long way round goes backwards
        Assert.Equal([0, 1, 2, 3, 4], list);
        list.Rotate(5 * 1000 + 3);
        Assert.Equal([3, 4, 0, 1, 2], list);
        list.Rotate(int.MinValue);
        list.CheckInvariants();
        Assert.Equal(5, list.Count);
    }

    [Fact]
    public void RotateTo_MakesNodeFirst()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3, 4]);

        list.RotateTo(NodeOf(list, 3));

        Assert.Equal([3, 4, 1, 2], list);
        Assert.Null(list.Last!.Next);
        list.CheckInvariants();
    }

    [Fact]
    public void MoveNode_WithinListAndBetweenLists()
    {
        var a = new DoublyLinkedList<int>([1, 2, 3, 4]);
        var b = new DoublyLinkedList<int>([10, 20]);

        a.MoveLast(NodeOf(a, 1));
        Assert.Equal([2, 3, 4, 1], a);
        a.MoveFirst(NodeOf(a, 4));
        Assert.Equal([4, 2, 3, 1], a);
        a.MoveAfter(NodeOf(a, 3), NodeOf(a, 4));
        Assert.Equal([2, 3, 4, 1], a);
        a.MoveBefore(NodeOf(a, 2), NodeOf(a, 1));
        Assert.Equal([1, 2, 3, 4], a);

        DoublyLinkedListNode<int> twenty = NodeOf(b, 20);
        a.MoveAfter(NodeOf(a, 2), twenty);
        Assert.Equal([1, 2, 20, 3, 4], a);
        Assert.Equal([10], b);
        Assert.Same(a, twenty.List);

        var loose = new DoublyLinkedListNode<int>(99);
        b.MoveFirst(loose);
        Assert.Equal([99, 10], b);

        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void MoveNode_ToWhereItAlreadyIs_DoesNotInvalidateEnumerators()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        using DoublyLinkedList<int>.Enumerator e = list.GetEnumerator();

        list.MoveFirst(list.First!);
        list.MoveLast(list.Last!);
        list.MoveAfter(list.First!, list.First!.Next!);

        Assert.True(e.MoveNext());
    }

    [Fact]
    public void MoveNode_BeforeOrAfterItself_Throws()
    {
        var list = new DoublyLinkedList<int>([1, 2]);

        Assert.Throws<InvalidOperationException>(() => list.MoveBefore(list.First!, list.First!));
        Assert.Throws<InvalidOperationException>(() => list.MoveAfter(list.First!, list.First!));
    }

    [Fact]
    public void MoveRange_WithinList()
    {
        var list = new DoublyLinkedList<int>([0, 1, 2, 3, 4, 5, 6]);

        list.MoveLast(NodeOf(list, 1), NodeOf(list, 2));
        Assert.Equal([0, 3, 4, 5, 6, 1, 2], list);
        list.MoveBefore(NodeOf(list, 3), NodeOf(list, 1), NodeOf(list, 2));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], list);
        list.MoveAfter(NodeOf(list, 5), NodeOf(list, 0), NodeOf(list, 2));
        Assert.Equal([3, 4, 5, 0, 1, 2, 6], list);
        list.MoveFirst(NodeOf(list, 0), NodeOf(list, 2));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], list);
        list.CheckInvariants();
    }

    [Fact]
    public void MoveRange_BetweenLists_UpdatesCountsAndOwnership()
    {
        var a = new DoublyLinkedList<int>([1, 2, 3, 4, 5]);
        var b = new DoublyLinkedList<int>([10, 20]);
        DoublyLinkedListNode<int> three = NodeOf(a, 3);

        b.MoveAfter(b.First!, NodeOf(a, 2), NodeOf(a, 4));

        Assert.Equal([1, 5], a);
        Assert.Equal([10, 2, 3, 4, 20], b);
        Assert.Same(b, three.List);
        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void MoveRange_WholeOtherList_IsASplice()
    {
        var a = new DoublyLinkedList<int>([1, 2]);
        var b = new DoublyLinkedList<int>([3, 4]);

        a.MoveLast(b.First!, b.Last!);

        Assert.Equal([1, 2, 3, 4], a);
        Assert.Empty(b);
        Assert.Same(a, NodeOf(a, 4).List);
        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void MoveRange_InvalidRanges_ThrowAndChangeNothing()
    {
        var a = new DoublyLinkedList<int>([1, 2, 3, 4]);
        var b = new DoublyLinkedList<int>([10]);
        DoublyLinkedListNode<int> two = NodeOf(a, 2), three = NodeOf(a, 3);

        Assert.Throws<InvalidOperationException>(() => b.MoveLast(three, two));                     // out of order
        Assert.Throws<InvalidOperationException>(() => b.MoveLast(two, b.First!));                  // different lists
        Assert.Throws<InvalidOperationException>(() => b.MoveLast(new DoublyLinkedListNode<int>(0), two)); // detached
        Assert.Throws<InvalidOperationException>(() => a.MoveBefore(three, two, three));            // position inside
        Assert.Throws<InvalidOperationException>(() => a.MoveAfter(two, two, three));               // position inside
        Assert.Throws<InvalidOperationException>(() => a.MoveAfter(b.First!, two, three));          // position elsewhere
        Assert.Throws<ArgumentNullException>(() => a.MoveLast(two, null!));

        Assert.Equal([1, 2, 3, 4], a);
        Assert.Equal([10], b);
        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void Splice_MovesWholeListsInEveryPosition()
    {
        var list = new DoublyLinkedList<int>([3, 4]);

        list.SpliceFirst(new DoublyLinkedList<int>([1, 2]));
        list.SpliceLast(new DoublyLinkedList<int>([7, 8]));
        list.SpliceAfter(NodeOf(list, 4), new DoublyLinkedList<int>([5]));
        list.SpliceBefore(NodeOf(list, 7), new DoublyLinkedList<int>([6]));
        list.SpliceLast(new DoublyLinkedList<int>());

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], list);
        list.CheckInvariants();
    }

    [Fact]
    public void Splice_LeavesSourceEmptyAndReusable()
    {
        var a = new DoublyLinkedList<int>([1]);
        var b = new DoublyLinkedList<int>([2, 3]);
        DoublyLinkedListNode<int> two = b.First!;

        a.SpliceLast(b);

        Assert.Empty(b);
        Assert.Same(a, two.List);
        b.AddLast(9);
        Assert.Equal([9], b);
        Assert.Same(b, b.First!.List);
        a.Remove(two);
        b.AddFirst(two);
        Assert.Equal([2, 9], b);
        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void Splice_IntoItself_Throws()
    {
        var list = new DoublyLinkedList<int>([1]);

        Assert.Throws<ArgumentException>(() => list.SpliceLast(list));
        Assert.Throws<ArgumentException>(() => list.Merge(list));
        Assert.Throws<ArgumentNullException>(() => list.SpliceLast(null!));
    }

    [Fact]
    public void Ownership_SurvivesChainsOfSplices()
    {
        // Each splice unions ownership trees; every node must still report its current list, and
        // nodes must be rejected by lists they have left.
        var lists = Enumerable.Range(0, 8).Select(i => new DoublyLinkedList<int>([i * 10, i * 10 + 1])).ToArray();
        DoublyLinkedListNode<int>[] nodes = lists.SelectMany(l => new[] { l.First!, l.Last! }).ToArray();

        for (int step = 1; step < lists.Length; step *= 2)
        {
            for (int i = 0; i + step < lists.Length; i += step * 2)
            {
                lists[i].SpliceLast(lists[i + step]);
            }
        }

        Assert.Equal(16, lists[0].Count);
        Assert.All(nodes, n => Assert.Same(lists[0], n.List));
        Assert.Throws<InvalidOperationException>(() => lists[3].Remove(nodes[0]));

        DoublyLinkedList<int> right = lists[0].SplitAfter(nodes[3]);
        Assert.All(nodes.Take(4), n => Assert.Same(lists[0], n.List));
        Assert.All(nodes.Skip(4), n => Assert.Same(right, n.List));
        lists[0].CheckInvariants();
        right.CheckInvariants();
    }

    [Theory]
    [InlineData(0)]   // prefix of one: the prefix is re-owned
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]   // suffix of one: the suffix is re-owned
    [InlineData(9)]   // nothing after the node
    public void SplitAfter_SplitsAtEveryPosition(int index)
    {
        var list = new DoublyLinkedList<int>(Enumerable.Range(0, 10)) { IsCircular = true };
        DoublyLinkedListNode<int>[] nodes = Enumerable.Range(0, 10).Select(i => NodeOf(list, i)).ToArray();

        DoublyLinkedList<int> tail = list.SplitAfter(nodes[index]);

        Assert.Equal(Enumerable.Range(0, index + 1), list);
        Assert.Equal(Enumerable.Range(index + 1, 9 - index), tail);
        Assert.True(tail.IsCircular);
        for (int i = 0; i < 10; i++)
        {
            Assert.Same(i <= index ? list : tail, nodes[i].List);
        }

        list.CheckInvariants();
        tail.CheckInvariants();

        // Both halves must still work as independent lists.
        list.MoveLast(nodes[0]);
        if (tail.Count > 0)
        {
            tail.Remove(tail.First!);
        }

        list.CheckInvariants();
        tail.CheckInvariants();
    }

    [Fact]
    public void Reverse_ReversesInPlace()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3, 4]);
        DoublyLinkedListNode<int> one = list.First!;

        list.Reverse();

        Assert.Equal([4, 3, 2, 1], list);
        Assert.Same(one, list.Last);
        list.CheckInvariants();
    }

    [Fact]
    public void ReverseRange_ReversesOnlyTheRange()
    {
        var list = new DoublyLinkedList<int>([0, 1, 2, 3, 4, 5]);

        list.Reverse(NodeOf(list, 1), NodeOf(list, 4));
        Assert.Equal([0, 4, 3, 2, 1, 5], list);
        list.Reverse(list.First!, list.Last!);
        Assert.Equal([5, 1, 2, 3, 4, 0], list);
        list.Reverse(list.First!, list.First!);
        Assert.Equal([5, 1, 2, 3, 4, 0], list);
        Assert.Throws<InvalidOperationException>(() => list.Reverse(list.Last!, list.First!));
        list.CheckInvariants();
    }

    [Fact]
    public void Swap_HandlesAdjacentAndDistantNodes()
    {
        var list = new DoublyLinkedList<int>([0, 1, 2, 3, 4]);

        list.Swap(NodeOf(list, 0), NodeOf(list, 4));
        Assert.Equal([4, 1, 2, 3, 0], list);
        list.Swap(NodeOf(list, 1), NodeOf(list, 2));
        Assert.Equal([4, 2, 1, 3, 0], list);
        list.Swap(NodeOf(list, 3), NodeOf(list, 1));
        Assert.Equal([4, 2, 3, 1, 0], list);
        list.Swap(list.First!, list.First!);
        Assert.Equal([4, 2, 3, 1, 0], list);
        list.CheckInvariants();
    }

    [Fact]
    public void Sort_IsStableAndKeepsNodes()
    {
        var list = new DoublyLinkedList<Item>([new(2, "a"), new(1, "b"), new(2, "c"), new(0, "d"), new(1, "e")]);
        DoublyLinkedListNode<Item> c = list.First!.Next!.Next!;

        list.Sort((x, y) => x.Key.CompareTo(y.Key));

        Assert.Equal(["d", "b", "e", "a", "c"], list.Select(i => i.Tag));
        Assert.Same(list.Last, c);
        list.CheckInvariants();
    }

    [Theory]
    [InlineData(15)]
    [InlineData(17)]
    [InlineData(1000)]
    [InlineData(10_007)]
    public void Sort_IsStableAcrossMergePasses(int count)
    {
        var random = new Random(count);
        foreach (int[] keys in new[]
        {
            Enumerable.Range(0, count).Select(_ => random.Next(10)).ToArray(),   // many ties
            Enumerable.Range(0, count).ToArray(),                                // already sorted
            Enumerable.Range(0, count).Reverse().ToArray(),                      // reversed
        })
        {
            var list = new DoublyLinkedList<Item>(keys.Select((k, i) => new Item(k, i.ToString())));

            list.Sort((x, y) => x.Key.CompareTo(y.Key));

            Assert.Equal(list.OrderBy(i => i.Key).ThenBy(i => int.Parse(i.Tag)), list);
            Assert.Equal(keys.Select((k, i) => new Item(k, i.ToString())).OrderBy(i => i.Key), list);
            list.CheckInvariants();
        }
    }

    [Fact]
    public void Sort_WithThrowingComparer_LeavesListUnchanged()
    {
        var list = new DoublyLinkedList<int>([3, 1, 2]);
        using DoublyLinkedList<int>.Enumerator e = list.GetEnumerator();

        Assert.Throws<InvalidOperationException>(() => list.Sort((_, _) => throw new FormatException()));

        Assert.Equal([3, 1, 2], list);
        Assert.True(e.MoveNext());
        list.CheckInvariants();
    }

    [Fact]
    public void Sort_WithDefaultAndCustomComparers()
    {
        var random = new Random(7);
        int[] values = Enumerable.Range(0, 1000).Select(_ => random.Next(100)).ToArray();
        var list = new DoublyLinkedList<int>(values);

        list.Sort();
        Assert.Equal(values.Order(), list);
        list.Sort(Comparer<int>.Create((x, y) => y.CompareTo(x)));
        Assert.Equal(values.OrderDescending(), list);
        list.CheckInvariants();
    }

    [Fact]
    public void Merge_IsStableAndEmptiesSource()
    {
        var comparer = Comparer<Item>.Create((x, y) => x.Key.CompareTo(y.Key));
        var a = new DoublyLinkedList<Item>([new(1, "a1"), new(3, "a3"), new(3, "a3'"), new(9, "a9")]);
        var b = new DoublyLinkedList<Item>([new(0, "b0"), new(3, "b3"), new(4, "b4"), new(10, "b10"), new(11, "b11")]);

        a.Merge(b, comparer);

        Assert.Equal(["b0", "a1", "a3", "a3'", "b3", "b4", "a9", "b10", "b11"], a.Select(i => i.Tag));
        Assert.Empty(b);
        Assert.All(EnumerateNodes(a), n => Assert.Same(a, n.List));
        a.CheckInvariants();
        b.CheckInvariants();
    }

    [Fact]
    public void Merge_IntoEmptyList()
    {
        var a = new DoublyLinkedList<int>();
        var b = new DoublyLinkedList<int>([1, 2]);

        a.Merge(b);

        Assert.Equal([1, 2], a);
        Assert.Empty(b);
        a.CheckInvariants();
    }

    [Fact]
    public void NodeFromAnotherList_IsRejected()
    {
        var a = new DoublyLinkedList<int>([1]);
        var b = new DoublyLinkedList<int>([2]);
        DoublyLinkedListNode<int> foreign = b.First!;

        Assert.Throws<InvalidOperationException>(() => a.Remove(foreign));
        Assert.Throws<InvalidOperationException>(() => a.AddAfter(foreign, 5));
        Assert.Throws<InvalidOperationException>(() => a.RotateTo(foreign));
        Assert.Throws<InvalidOperationException>(() => a.SplitAfter(foreign));
        Assert.Throws<InvalidOperationException>(() => a.Swap(a.First!, foreign));
        Assert.Throws<InvalidOperationException>(() => a.EnumerateFrom(foreign));
        Assert.Throws<InvalidOperationException>(() => a.AddLast(foreign));
        Assert.Throws<InvalidOperationException>(() => a.Remove(new DoublyLinkedListNode<int>(1)));
        Assert.Throws<ArgumentNullException>(() => a.AddLast((DoublyLinkedListNode<int>)null!));
    }

    [Fact]
    public void Enumerators_AreInvalidatedByChanges()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        DoublyLinkedList<int>.TraversalEnumerable backward = list.EnumerateBackward();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int value in list)
            {
                list.AddLast(value);
            }
        });
        Assert.Throws<InvalidOperationException>(() => backward.GetEnumerator().MoveNext());

        DoublyLinkedList<int>.Enumerator e = list.GetEnumerator();
        list.RotateTo(list.Last!);
        Assert.Throws<InvalidOperationException>(() => e.MoveNext());
    }

    [Fact]
    public void Enumerator_CanBeResetAndKeepsReturningFalseAtEnd()
    {
        var list = new DoublyLinkedList<int>([1, 2]);
        IEnumerator<int> e = ((IEnumerable<int>)list).GetEnumerator();

        Assert.True(e.MoveNext());
        Assert.True(e.MoveNext());
        Assert.False(e.MoveNext());
        Assert.False(e.MoveNext());
        e.Reset();
        Assert.True(e.MoveNext());
        Assert.Equal(1, e.Current);
    }

    [Fact]
    public void ChangingIsCircular_DoesNotInvalidateEnumerators()
    {
        var list = new DoublyLinkedList<int>([1, 2]);
        DoublyLinkedList<int>.Enumerator e = list.GetEnumerator();

        list.IsCircular = true;

        Assert.True(e.MoveNext());
    }

    [Fact]
    public void CopyTo_ValidatesLikeTheBcl()
    {
        var list = new DoublyLinkedList<int>([1, 2, 3]);
        var array = new int[5];

        list.CopyTo(array, 1);
        Assert.Equal([0, 1, 2, 3, 0], array);
        Assert.Throws<ArgumentNullException>(() => list.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.CopyTo(array, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.CopyTo(array, 6));
        Assert.Throws<ArgumentException>(() => list.CopyTo(array, 3));
    }

    [Fact]
    public void NonGenericCopyTo_SupportsObjectArraysAndRejectsBadArrays()
    {
        ICollection list = new DoublyLinkedList<int>([1, 2]);
        var objects = new object[2];

        list.CopyTo(objects, 0);
        Assert.Equal([1, 2], objects);
        Assert.Throws<ArgumentException>(() => list.CopyTo(new string[2], 0));
        Assert.Throws<ArgumentException>(() => list.CopyTo(new int[2, 2], 0));
        Assert.Throws<ArgumentException>(() => list.CopyTo(Array.CreateInstance(typeof(int), [2], [1]), 0));
        Assert.False(list.IsSynchronized);
        Assert.Same(list, list.SyncRoot);
    }

    [Fact]
    public void CollectionInterfaces_Work()
    {
        ICollection<int> list = new DoublyLinkedList<int>();
        list.Add(1);
        list.Add(2);

        Assert.False(list.IsReadOnly);
        Assert.Equal(2, list.Count);
        Assert.True(list.Contains(2));
        Assert.True(list.Remove(1));
        Assert.Equal([2], list.ToArray());
    }

    private static IEnumerable<DoublyLinkedListNode<T>> EnumerateNodes<T>(DoublyLinkedList<T> list)
    {
        for (DoublyLinkedListNode<T>? node = list.First; node is not null; node = node.Next)
        {
            yield return node;
            if (node == list.Last)
            {
                yield break;
            }
        }
    }
}
