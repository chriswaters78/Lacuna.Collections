using System.Collections;

namespace Lacuna.Collections.Tests;

public class IndexableSkipListTests
{
    private sealed record Item(int Key, string Tag);

    private static readonly IComparer<Item> ByKey = Comparer<Item>.Create((a, b) => a.Key.CompareTo(b.Key));

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var scores = new IndexableSkipList<int> { 70, 95, 82, 95, 60 };

        Assert.Equal(82, scores[scores.Count / 2]);
        Assert.Equal(3, scores.LowerBound(90));
        Assert.Equal(95, scores.Max);
        Assert.True(scores.TryGetCeiling(75, out int next));
        Assert.Equal(82, next);
        Assert.Equal([82, 95, 95], scores.EnumerateBetween(80, 100));
        scores.RemoveAt(0);
        Assert.Equal([70, 82, 95, 95], scores);
    }

    [Fact]
    public void NewList_IsEmpty()
    {
        var list = new IndexableSkipList<int>();

        Assert.Empty(list);
        Assert.Equal(0, list.Min);
        Assert.Equal(0, list.Max);
        Assert.Same(Comparer<int>.Default, list.Comparer);
        Assert.True(list.AllowDuplicates);
        Assert.Empty(list.Reverse());
        Assert.Empty(list.ToArray());
        Assert.False(list.Remove(1));
        Assert.Equal(-1, list.IndexOf(1));
        Assert.Equal(~0, list.BinarySearch(1));
        Assert.False(list.TryGetFloor(1, out _));
        list.CheckInvariants();
    }

    [Fact]
    public void Add_KeepsElementsSorted()
    {
        var list = new IndexableSkipList<int> { 5, 1, 4, 2, 3 };

        Assert.Equal([1, 2, 3, 4, 5], list);
        Assert.Equal(1, list.Min);
        Assert.Equal(5, list.Max);
        Assert.Equal(3, list[2]);
        list.CheckInvariants();
    }

    [Fact]
    public void Duplicates_KeepInsertionOrder()
    {
        var list = new IndexableSkipList<Item>(ByKey)
        {
            new(2, "a"), new(1, "x"), new(2, "b"), new(3, "y"), new(2, "c"),
        };

        Assert.Equal(["x", "a", "b", "c", "y"], list.Select(i => i.Tag));
        Assert.Equal(1, list.IndexOf(new Item(2, "?")));
        Assert.Equal(3, list.LastIndexOf(new Item(2, "?")));
        Assert.Equal(3, list.CountOf(new Item(2, "?")));
        Assert.True(list.TryGetValue(new Item(2, "?"), out Item? actual));
        Assert.Equal("a", actual.Tag);

        Assert.True(list.Remove(new Item(2, "?")));
        Assert.Equal(["x", "b", "c", "y"], list.Select(i => i.Tag));
    }

    [Fact]
    public void AddRange_KeepsSuppliedOrderOfEqualElementsAfterExistingOnes()
    {
        var list = new IndexableSkipList<Item>(ByKey) { new(1, "existing") };

        list.AddRange([new(3, "c"), new(1, "a"), new(2, "b"), new(1, "z")]);

        Assert.Equal(["existing", "a", "z", "b", "c"], list.Select(i => i.Tag));
        list.CheckInvariants();
    }

    [Fact]
    public void WithoutDuplicates_RejectsEqualElements()
    {
        var list = new IndexableSkipList<int>(allowDuplicates: false);

        Assert.True(list.Add(1));
        Assert.False(list.Add(1));
        ((ICollection<int>)list).Add(1); // ignored, like HashSet<T> and SortedSet<T>
        Assert.Equal(2, list.AddRange([1, 2, 2, 3]));

        Assert.False(list.AllowDuplicates);
        Assert.Equal([1, 2, 3], list);
        Assert.Equal(1, list.CountOf(2));
        list.CheckInvariants();
    }

    [Fact]
    public void Constructor_FromCollection_SortsAndDeduplicatesFirstWins()
    {
        Item[] source = [new(2, "first"), new(1, "one"), new(2, "second")];

        var list = new IndexableSkipList<Item>(source, ByKey, allowDuplicates: false);

        Assert.Equal(["one", "first"], list.Select(i => i.Tag));
        list.CheckInvariants();
    }

    [Fact]
    public void Constructor_FromSortedCollection_BuildsValidStructure()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 10_000));

        list.CheckInvariants();
        Assert.Equal(10_000, list.Count);
        Assert.Equal(1234, list[1234]);
    }

    [Fact]
    public void CustomComparer_DefinesOrder()
    {
        var list = new IndexableSkipList<string>(["b", "A", "c"], StringComparer.OrdinalIgnoreCase);

        Assert.Equal(["A", "b", "c"], list);
        bool foundIgnoringCase = list.Contains("B");
        Assert.True(foundIgnoringCase);
        Assert.Same(StringComparer.OrdinalIgnoreCase, list.Comparer);
    }

    [Fact]
    public void ReferenceTypes_WithNulls_UseDefaultComparer()
    {
        var list = new IndexableSkipList<string?> { "b", null, "a" };

        Assert.Equal([null, "a", "b"], list);
        bool foundNull = list.Contains(null);
        Assert.True(foundNull);
        Assert.Equal(0, list.IndexOf(null));
    }

    [Fact]
    public void Indexer_OutOfRange_Throws()
    {
        var list = new IndexableSkipList<int> { 1, 2, 3 };

        Assert.Throws<ArgumentOutOfRangeException>("index", () => list[-1]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => list[3]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => list.RemoveAt(3));
        Assert.Equal(3, list[2]);
    }

    [Fact]
    public void BoundsAndNeighbours()
    {
        var list = new IndexableSkipList<int> { 10, 20, 20, 30 };

        Assert.Equal(1, list.LowerBound(20));
        Assert.Equal(3, list.UpperBound(20));
        Assert.Equal(0, list.LowerBound(5));
        Assert.Equal(4, list.UpperBound(99));
        Assert.Equal(1, list.BinarySearch(20));
        Assert.Equal(~1, list.BinarySearch(15));
        Assert.Equal(~4, list.BinarySearch(35));
        Assert.Equal(3, list.CountBetween(15, 30));
        Assert.Equal(0, list.CountBetween(21, 29));

        Assert.True(list.TryGetFloor(25, out int floor));
        Assert.Equal(20, floor);
        Assert.True(list.TryGetCeiling(25, out int ceiling));
        Assert.Equal(30, ceiling);
        Assert.True(list.TryGetPredecessor(20, out int predecessor));
        Assert.Equal(10, predecessor);
        Assert.True(list.TryGetSuccessor(20, out int successor));
        Assert.Equal(30, successor);
        Assert.False(list.TryGetPredecessor(10, out _));
        Assert.False(list.TryGetSuccessor(30, out _));
        Assert.False(list.TryGetFloor(9, out _));
        Assert.False(list.TryGetCeiling(31, out _));

        Assert.Throws<ArgumentException>("lowerValue", () => list.CountBetween(30, 10));
        Assert.Throws<ArgumentException>("lowerValue", () => list.EnumerateBetween(30, 10));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 10)]
    [InlineData(5, 0)]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(10, 50)]
    [InlineData(50, 50)]
    [InlineData(0, 100)]
    public void RemoveRange_RemovesExactlyTheRange(int index, int count)
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 100));

        list.RemoveRange(index, count);

        Assert.Equal(Enumerable.Range(0, 100).Where(v => v < index || v >= index + count), list);
        list.CheckInvariants();
    }

    [Fact]
    public void RemoveRange_InvalidArguments_Throw()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 10));

        Assert.Throws<ArgumentOutOfRangeException>("index", () => list.RemoveRange(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => list.RemoveRange(0, -1));
        Assert.Throws<ArgumentException>(() => list.RemoveRange(5, 6));
    }

    [Fact]
    public void RemoveAll_RemovesMatches()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 1000));

        Assert.Equal(500, list.RemoveAll(v => v % 2 == 1));
        Assert.Equal(0, list.RemoveAll(v => v % 2 == 1));

        Assert.Equal(Enumerable.Range(0, 500).Select(v => v * 2), list);
        list.CheckInvariants();
    }

    [Fact]
    public void RemoveAll_PredicateThatModifiesList_Throws()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 10));

        Assert.Throws<InvalidOperationException>(() => list.RemoveAll(v => list.Remove(v + 1)));
    }

    [Fact]
    public void GetRange_ReturnsIndependentCopy()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 100), null, allowDuplicates: false);

        IndexableSkipList<int> range = list.GetRange(10, 20);
        list.Clear();

        Assert.Equal(Enumerable.Range(10, 20), range);
        Assert.False(range.AllowDuplicates);
        range.CheckInvariants();
        Assert.Empty(new IndexableSkipList<int>([1, 2]).GetRange(1, 0));
    }

    [Fact]
    public void EnumerateRange_AndBetween()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 100).Select(v => v * 2));

        Assert.Equal([20, 22, 24], list.EnumerateRange(10, 3));
        Assert.Equal(3, list.EnumerateRange(10, 3).Count);
        Assert.Empty(list.EnumerateRange(100, 0));
        Assert.Equal([10, 12, 14], list.EnumerateBetween(9, 15));
        Assert.Equal([198], list.EnumerateBetween(197, 1000));
        Assert.Empty(list.EnumerateBetween(1, 1));
    }

    [Fact]
    public void Reverse_EnumeratesDescending()
    {
        var list = new IndexableSkipList<int> { 3, 1, 2 };

        Assert.Equal([3, 2, 1], list.Reverse());
        Assert.Equal([1, 2, 3], list); // unchanged
    }

    [Fact]
    public void Enumerators_ThrowWhenListChanges()
    {
        var list = new IndexableSkipList<int> { 1, 2, 3 };

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in list) list.Add(v);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in list.Reverse()) list.Remove(v);
        });

        IndexableSkipList<int>.RangeEnumerable range = list.EnumerateRange(0, 2);
        list.Add(10);
        Assert.Throws<InvalidOperationException>(() => range.ToList());
    }

    [Fact]
    public void Enumerator_Reset_Restarts()
    {
        var list = new IndexableSkipList<int> { 1, 2 };
        IEnumerator<int> enumerator = ((IEnumerable<int>)list).GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, enumerator.Current);
    }

    [Fact]
    public void CopyTo_Variants()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(1, 5));

        int[] all = new int[7];
        list.CopyTo(all, 1);
        Assert.Equal([0, 1, 2, 3, 4, 5, 0], all);

        int[] part = new int[3];
        list.CopyTo(1, part, 0, 3);
        Assert.Equal([2, 3, 4], part);

        object[] objects = new object[5];
        ((ICollection)list).CopyTo(objects, 0);
        Assert.Equal([1, 2, 3, 4, 5], objects);

        Assert.Throws<ArgumentException>("array", () => list.CopyTo(new int[4]));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)list).CopyTo(new string[5], 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)list).CopyTo(new int[5, 1], 0));
        Assert.Throws<ArgumentNullException>("array", () => list.CopyTo(null!, 0));
    }

    [Fact]
    public void IListMembers_ThatPlaceElements_AreNotSupported()
    {
        IList<int> list = new IndexableSkipList<int> { 1, 2, 3 };

        Assert.Throws<NotSupportedException>(() => list.Insert(0, 5));
        Assert.Throws<NotSupportedException>(() => list[0] = 5);
        Assert.False(list.IsReadOnly);
        Assert.Equal(2, list[1]);
    }

    [Fact]
    public void Linq_UsesIListForPositionalAccess()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 1000));

        Assert.Equal(500, list.ElementAt(500));
        Assert.Equal(999, list.Last());
        Assert.Equal(1000, list.Count());
    }

    [Fact]
    public void ICollection_NonGeneric()
    {
        ICollection list = new IndexableSkipList<int> { 1 };

        Assert.False(list.IsSynchronized);
        Assert.Same(list, list.SyncRoot);
        int count = list.Count;
        Assert.Equal(1, count);
    }

    [Fact]
    public void Clear_ThenReuse()
    {
        var list = new IndexableSkipList<int>(Enumerable.Range(0, 1000));

        list.Clear();
        list.CheckInvariants();
        Assert.Empty(list);

        list.Add(3);
        list.Add(1);
        Assert.Equal([1, 3], list);
        list.CheckInvariants();
    }

    [Fact]
    public void NullArguments_Throw()
    {
        var list = new IndexableSkipList<int>();

        Assert.Throws<ArgumentNullException>("collection", () => new IndexableSkipList<int>((IEnumerable<int>)null!));
        Assert.Throws<ArgumentNullException>("collection", () => list.AddRange(null!));
        Assert.Throws<ArgumentNullException>("match", () => list.RemoveAll(null!));
    }

    [Fact]
    public void ComparerThatThrows_DuringBulkAdd_LeavesListUnchanged()
    {
        int calls = 0;
        var comparer = Comparer<int>.Create((a, b) =>
        {
            if (++calls > 200) throw new InvalidOperationException("boom");
            return a.CompareTo(b);
        });
        var list = new IndexableSkipList<int>(comparer) { 1, 2, 3 };

        Assert.Throws<InvalidOperationException>(() => list.AddRange(Enumerable.Range(0, 1000).Reverse()));

        Assert.Equal([1, 2, 3], list);
    }

    [Fact]
    public void RemoveBetween_RemovesTheInclusiveRange()
    {
        var list = new IndexableSkipList<int>(allowDuplicates: true) { 1, 3, 3, 5, 7, 9 };

        Assert.Equal(3, list.RemoveBetween(3, 5));
        Assert.Equal([1, 7, 9], list);
        Assert.Equal(0, list.RemoveBetween(2, 6));
        Assert.Throws<ArgumentException>("lowerValue", () => list.RemoveBetween(9, 1));
        Assert.Equal(3, list.RemoveBetween(int.MinValue, int.MaxValue));
        Assert.Empty(list);
    }

    [Fact]
    public void CopyTo_ArrayIndexPastTheEnd_ThrowsArgumentOutOfRange()
    {
        var list = new IndexableSkipList<int> { 1, 2 };
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => list.CopyTo(new int[3], 4));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => list.CopyTo(0, new int[3], 4, 0));
        list.CopyTo(0, new int[3], 3, 0);   // the end of the array is a valid place to copy nothing
    }
}
