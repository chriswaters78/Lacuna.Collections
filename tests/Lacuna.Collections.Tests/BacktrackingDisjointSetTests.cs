using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class BacktrackingDisjointSetTests
{
    public static TheoryData<DisjointSetPathMode> AllModes() =>
        [DisjointSetPathMode.None, DisjointSetPathMode.Compression, DisjointSetPathMode.Splitting, DisjointSetPathMode.Halving];

    private static BacktrackingDisjointSet<long> Create(DisjointSetPathMode mode, params long[] items)
    {
        var set = new BacktrackingDisjointSet<long>(pathMode: mode);
        foreach (long item in items)
        {
            Assert.True(set.Add(item));
        }

        return set;
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var cities = new BacktrackingDisjointSet<string>(["Leeds", "York", "Hull", "Derby"]);

        cities.Union("Leeds", "York");
        int checkpoint = cities.Checkpoint();
        cities.Union("York", "Hull");
        Assert.True(cities.AreConnected("Leeds", "Hull"));
        Assert.Equal(3, cities.SizeOf("Hull"));
        Assert.Equal(2, cities.SetCount);

        cities.RollbackTo(checkpoint);
        Assert.False(cities.AreConnected("Leeds", "Hull"));
        Assert.True(cities.AreConnected("Leeds", "York"));
        Assert.Equal(3, cities.SetCount);
        cities.CheckInvariants();
    }

    [Fact]
    public void NewSet_IsEmpty()
    {
        var set = new BacktrackingDisjointSet<int>();

        Assert.Empty(set);
        Assert.Equal(0, set.SetCount);
        Assert.Equal(0, set.UnionDepth);
        Assert.Equal(DisjointSetPathMode.None, set.PathMode);
        Assert.Same(EqualityComparer<int>.Default, set.Comparer);
        Assert.False(set.TryDeunion());
        set.CheckInvariants();
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Add_PutsEachElementInASetOfItsOwn(DisjointSetPathMode mode)
    {
        var set = Create(mode, 10, 20, 30);

        Assert.Equal(3, set.Count);
        Assert.Equal(3, set.SetCount);
        Assert.Equal(20, set.Find(20));
        Assert.Equal(1, set.SizeOf(20));
        Assert.False(set.AreConnected(10, 20));
        set.CheckInvariants();
    }

    [Fact]
    public void Add_ReturnsFalseForADuplicate()
    {
        var set = Create(DisjointSetPathMode.None, 1);

        Assert.False(set.Add(1));
        Assert.Single(set);
        Assert.Equal(1, set.SetCount);
    }

    [Fact]
    public void CollectionConstructor_SkipsDuplicates()
    {
        var set = new BacktrackingDisjointSet<int>([3, 1, 3, 2, 1]);

        Assert.Equal(3, set.Count);
        Assert.Equal(3, set.SetCount);
        Assert.Equal([1, 2, 3], set.Order());
        set.CheckInvariants();
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Deunion_RestoresThePreviousState(DisjointSetPathMode mode)
    {
        var set = Create(mode, 1, 2, 3);

        Assert.True(set.Union(1, 2));
        Assert.True(set.AreConnected(1, 2));
        Assert.Equal(2, set.SizeOf(1));
        Assert.Equal(2, set.SetCount);
        Assert.Equal(set.Find(1), set.Find(2));
        set.CheckInvariants();

        set.Deunion();

        Assert.False(set.AreConnected(1, 2));
        Assert.Equal(1, set.SizeOf(1));
        Assert.Equal(1, set.SizeOf(2));
        Assert.Equal(3, set.SetCount);
        Assert.Equal(0, set.UnionDepth);
        set.CheckInvariants();
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Union_WithinOneSet_IsRecordedAndUndoneWithoutSplittingIt(DisjointSetPathMode mode)
    {
        var set = Create(mode, 1, 2);
        set.Union(1, 2);

        Assert.False(set.Union(2, 1));
        Assert.Equal(2, set.UnionDepth);

        set.Deunion(); // undoes the no-op
        Assert.True(set.AreConnected(1, 2));
        Assert.Equal(1, set.SetCount);

        set.Deunion(); // undoes the real union
        Assert.False(set.AreConnected(1, 2));
        set.CheckInvariants();
    }

    [Fact]
    public void Deunion_WithNothingToUndo_Throws()
    {
        var set = Create(DisjointSetPathMode.None, 1);

        Assert.Throws<InvalidOperationException>(set.Deunion);
        Assert.False(set.TryDeunion());
    }

    [Fact]
    public void Deunion_DoesNotRemoveAddedElements()
    {
        var set = Create(DisjointSetPathMode.None, 1, 2);
        set.Union(1, 2);
        set.Add(3);

        set.Deunion();

        Assert.True(set.Contains(3));
        Assert.Equal(3, set.Count);
        Assert.Equal(3, set.SetCount);
        set.CheckInvariants();
    }

    [Fact]
    public void UnknownElements_ThrowKeyNotFoundException()
    {
        var set = Create(DisjointSetPathMode.None, 1);

        Assert.Throws<KeyNotFoundException>(() => set.Find(2));
        Assert.Throws<KeyNotFoundException>(() => set.Union(1, 2));
        Assert.Throws<KeyNotFoundException>(() => set.AreConnected(2, 1));
        Assert.Throws<KeyNotFoundException>(() => set.SizeOf(2));
        Assert.Equal(0, set.UnionDepth);
        Assert.False(set.TryFind(2, out _));
        Assert.False(set.Contains(2));
    }

    [Fact]
    public void NullElements_ThrowArgumentNullExceptionNamingTheParameter()
    {
        var set = new BacktrackingDisjointSet<string>(["a"]);

        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Add(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Contains(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Find(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.TryFind(null!, out _)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.SizeOf(null!)).ParamName);
        Assert.Equal("x", Assert.Throws<ArgumentNullException>(() => set.Union(null!, "a")).ParamName);
        Assert.Equal("y", Assert.Throws<ArgumentNullException>(() => set.AreConnected("a", null!)).ParamName);
        Assert.Equal("collection", Assert.Throws<ArgumentNullException>(() => new BacktrackingDisjointSet<string>((IEnumerable<string>)null!)).ParamName);
    }

    [Fact]
    public void TryFind_ReturnsTheRepresentative()
    {
        var set = Create(DisjointSetPathMode.None, 1, 2);
        set.Union(1, 2);

        Assert.True(set.TryFind(2, out long representative));
        Assert.Equal(set.Find(1), representative);
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void RollbackTo_UndoesBackToTheCheckpoint(DisjointSetPathMode mode)
    {
        var set = Create(mode, 1, 2, 3, 4);
        set.Union(1, 2);
        int checkpoint = set.Checkpoint();
        set.Union(3, 4);
        set.Union(1, 3);
        set.Union(2, 4); // no-op

        set.RollbackTo(checkpoint);

        Assert.Equal(checkpoint, set.UnionDepth);
        Assert.True(set.AreConnected(1, 2));
        Assert.False(set.AreConnected(3, 4));
        Assert.False(set.AreConnected(1, 3));
        Assert.Equal(3, set.SetCount);
        set.CheckInvariants();
    }

    [Fact]
    public void RollbackTo_RejectsOutOfRangeCheckpoints()
    {
        var set = Create(DisjointSetPathMode.None, 1, 2);
        set.Union(1, 2);

        Assert.Equal("checkpoint", Assert.Throws<ArgumentOutOfRangeException>(() => set.RollbackTo(2)).ParamName);
        Assert.Equal("checkpoint", Assert.Throws<ArgumentOutOfRangeException>(() => set.RollbackTo(-1)).ParamName);
        Assert.Equal(1, set.UnionDepth);
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void ShortcutsMadeBeforeAnUndo_AreNotFollowedAfterIt(DisjointSetPathMode mode)
    {
        // Equal-rank merges of 1, 2, 4, ... 64 elements build the tallest tree union by rank allows.
        var set = new BacktrackingDisjointSet<long>(pathMode: mode);
        for (long i = 0; i < 64; i++)
        {
            set.Add(i);
        }

        for (int width = 1; width < 64; width *= 2)
        {
            for (long i = 0; i < 64; i += 2 * width)
            {
                set.Union(i, i + width);
            }
        }

        Assert.Equal(1, set.SetCount);

        // Shorten every path, then undo the last union, which split 0..31 from 32..63.
        for (long i = 0; i < 64; i++)
        {
            set.Find(i);
        }

        set.CheckInvariants();
        set.Deunion();

        Assert.Equal(2, set.SetCount);
        for (long i = 0; i < 64; i++)
        {
            Assert.Equal(i < 32, set.AreConnected(i, 0));
            Assert.Equal(i >= 32, set.AreConnected(i, 63));
            Assert.Equal(32, set.SizeOf(i));
        }

        set.CheckInvariants();

        // Re-joining the other way round still works.
        set.Union(63, 0);
        Assert.Equal(64, set.SizeOf(17));
        set.CheckInvariants();
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void ElementsWithTheSameHashCode_AreKeptApart(DisjointSetPathMode mode)
    {
        var set = new BacktrackingDisjointSet<CollidingKey>(pathMode: mode);
        CollidingKey[] keys = [.. Enumerable.Range(0, 50).Select(i => new CollidingKey(i))];
        foreach (CollidingKey key in keys)
        {
            Assert.True(set.Add(key));
        }

        set.Union(keys[0], keys[1]);
        set.Union(keys[2], keys[3]);

        Assert.True(set.AreConnected(keys[0], keys[1]));
        Assert.False(set.AreConnected(keys[0], keys[2]));
        Assert.Equal(48, set.SetCount);
        Assert.False(set.Add(new CollidingKey(7)));
        set.CheckInvariants();
    }

    [Fact]
    public void Comparer_DecidesWhichElementsAreEqual()
    {
        var set = new BacktrackingDisjointSet<string>(StringComparer.OrdinalIgnoreCase) { "Alpha", "Beta" };

        Assert.False(set.Add("ALPHA"));
        set.Union("alpha", "BETA");

        Assert.True(set.AreConnected("Alpha", "beta"));
        Assert.Same(StringComparer.OrdinalIgnoreCase, set.Comparer);
    }

    [Fact]
    public void Enumeration_ReturnsEveryElementAndSurvivesUnions()
    {
        var set = new BacktrackingDisjointSet<int>([1, 2, 3, 4]);
        var seen = new List<int>();

        foreach (int item in set)
        {
            seen.Add(item);
            set.Union(item, 1); // unions don't change the elements, so they don't invalidate the enumerator
        }

        Assert.Equal([1, 2, 3, 4], seen.Order());
        Assert.Equal(1, set.SetCount);
    }

    [Fact]
    public void Enumeration_ThrowsAfterAnAdd()
    {
        var set = new BacktrackingDisjointSet<int>([1, 2]);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int item in set)
            {
                set.Add(item + 10);
            }
        });
    }

    [Fact]
    public void Clear_RemovesElementsAndHistory()
    {
        var set = new BacktrackingDisjointSet<int>([1, 2, 3]);
        set.Union(1, 2);

        set.Clear();

        Assert.Empty(set);
        Assert.Equal(0, set.SetCount);
        Assert.Equal(0, set.UnionDepth);
        Assert.False(set.Contains(1));
        set.CheckInvariants();

        set.Add(1);
        Assert.Equal(1, set.SetCount);
        set.CheckInvariants();
    }

    [Fact]
    public void DebugView_GroupsElementsBySet()
    {
        var set = new BacktrackingDisjointSet<int>([1, 2, 3, 4, 5]);
        set.Union(1, 3);
        set.Union(3, 5);

        int[][] sets = new DisjointSetDebugView<int>(set).Sets;

        Assert.Equal(3, sets.Length);
        Assert.Contains(sets, s => s.Order().SequenceEqual([1, 3, 5]));
        Assert.Contains(sets, s => s.SequenceEqual([2]));
        Assert.Contains(sets, s => s.SequenceEqual([4]));
    }

    [Fact]
    public void Constructors_RejectInvalidArguments()
    {
        Assert.Equal("capacity", Assert.Throws<ArgumentOutOfRangeException>(() => new BacktrackingDisjointSet<int>(-1)).ParamName);
        Assert.Equal("pathMode", Assert.Throws<ArgumentOutOfRangeException>(() => new BacktrackingDisjointSet<int>(pathMode: (DisjointSetPathMode)99)).ParamName);
    }

    /// <summary>A key whose hash code is always the same, to force collisions.</summary>
    private readonly record struct CollidingKey(int Id)
    {
        public override int GetHashCode() => 42;
    }
}
