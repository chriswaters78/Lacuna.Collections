using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class DisjointSetTests
{
    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var network = new DisjointSet<string>(["a", "b", "c", "d", "e"]);

        network.Union("a", "b");
        network.Union("c", "d");
        network.Union("b", "d");

        Assert.True(network.AreConnected("a", "c"));
        Assert.Equal(4, network.SizeOf("d"));
        Assert.Equal(2, network.SetCount);
        Assert.False(network.Union("a", "d"));
        network.CheckInvariants();
    }

    [Fact]
    public void NewSet_IsEmpty()
    {
        var set = new DisjointSet<int>();

        Assert.Empty(set);
        Assert.Equal(0, set.SetCount);
        Assert.Same(EqualityComparer<int>.Default, set.Comparer);
        set.CheckInvariants();
    }

    [Fact]
    public void Add_PutsEachElementInASetOfItsOwn()
    {
        var set = new DisjointSet<long> { 10, 20, 30 };

        Assert.Equal(3, set.Count);
        Assert.Equal(3, set.SetCount);
        Assert.Equal(20, set.Find(20));
        Assert.Equal(1, set.SizeOf(20));
        Assert.False(set.AreConnected(10, 20));
        Assert.False(set.Add(10));
        set.CheckInvariants();
    }

    [Fact]
    public void CollectionConstructor_SkipsDuplicates()
    {
        var set = new DisjointSet<int>([3, 1, 3, 2, 1]);

        Assert.Equal([1, 2, 3], set.Order());
        Assert.Equal(3, set.SetCount);
        set.CheckInvariants();
    }

    [Fact]
    public void Union_MergesSetsAndReportsWhetherItDidAnything()
    {
        var set = new DisjointSet<int>([1, 2, 3]);

        Assert.True(set.Union(1, 2));
        Assert.False(set.Union(2, 1));
        Assert.True(set.AreConnected(1, 2));
        Assert.False(set.AreConnected(1, 3));
        Assert.Equal(set.Find(1), set.Find(2));
        Assert.Equal(2, set.SizeOf(2));
        Assert.Equal(2, set.SetCount);
        set.CheckInvariants();
    }

    [Fact]
    public void Union_PutsTheSmallerSetUnderTheLarger()
    {
        var set = new DisjointSet<int>([1, 2, 3, 4]);
        set.Union(1, 2);
        set.Union(1, 3);
        int bigRoot = set.Find(1);

        set.Union(4, 1); // the singleton goes under the three-element set, whichever argument comes first

        Assert.Equal(bigRoot, set.Find(4));
        Assert.Equal(1, set.DepthOf(4));
        set.CheckInvariants();
    }

    [Fact]
    public void Find_CompressesThePathItWalks()
    {
        // Equal-size merges of 1, 2, 4, ... 64 elements build the tallest tree union by size allows.
        var set = new DisjointSet<int>(Enumerable.Range(0, 64));
        for (int width = 1; width < 64; width *= 2)
        {
            for (int i = 0; i < 64; i += 2 * width)
            {
                set.Union(i, i + width);
            }
        }

        int deepest = Enumerable.Range(0, 64).MaxBy(set.DepthOf);
        Assert.Equal(6, set.DepthOf(deepest));
        set.CheckInvariants();

        set.Find(deepest);

        Assert.Equal(1, set.DepthOf(deepest));
        set.CheckInvariants();
    }

    [Fact]
    public void UnknownElements_ThrowKeyNotFoundException()
    {
        var set = new DisjointSet<int>([1]);

        Assert.Throws<KeyNotFoundException>(() => set.Find(2));
        Assert.Throws<KeyNotFoundException>(() => set.Union(1, 2));
        Assert.Throws<KeyNotFoundException>(() => set.AreConnected(2, 1));
        Assert.Throws<KeyNotFoundException>(() => set.SizeOf(2));
        Assert.False(set.TryFind(2, out _));
        Assert.False(set.Contains(2));
        Assert.Equal(1, set.SetCount);
    }

    [Fact]
    public void NullElements_ThrowArgumentNullExceptionNamingTheParameter()
    {
        var set = new DisjointSet<string>(["a"]);

        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Add(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Contains(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.Find(null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.TryFind(null!, out _)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => set.SizeOf(null!)).ParamName);
        Assert.Equal("x", Assert.Throws<ArgumentNullException>(() => set.Union(null!, "a")).ParamName);
        Assert.Equal("y", Assert.Throws<ArgumentNullException>(() => set.AreConnected("a", null!)).ParamName);
        Assert.Equal("collection", Assert.Throws<ArgumentNullException>(() => new DisjointSet<string>((IEnumerable<string>)null!)).ParamName);
    }

    [Fact]
    public void TryFind_ReturnsTheRepresentative()
    {
        var set = new DisjointSet<int>([1, 2]);
        set.Union(1, 2);

        Assert.True(set.TryFind(2, out int representative));
        Assert.Equal(set.Find(1), representative);
    }

    [Fact]
    public void ElementsWithTheSameHashCode_AreKeptApart()
    {
        CollidingKey[] keys = [.. Enumerable.Range(0, 50).Select(i => new CollidingKey(i))];
        var set = new DisjointSet<CollidingKey>(keys);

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
        var set = new DisjointSet<string>(StringComparer.OrdinalIgnoreCase) { "Alpha", "Beta" };

        Assert.False(set.Add("ALPHA"));
        set.Union("alpha", "BETA");

        Assert.True(set.AreConnected("Alpha", "beta"));
        Assert.Same(StringComparer.OrdinalIgnoreCase, set.Comparer);
    }

    [Fact]
    public void Enumeration_ReturnsEveryElementAndSurvivesUnions()
    {
        var set = new DisjointSet<int>([1, 2, 3, 4]);
        var seen = new List<int>();

        foreach (int item in set)
        {
            seen.Add(item);
            set.Union(item, 1);
        }

        Assert.Equal([1, 2, 3, 4], seen.Order());
        Assert.Equal(1, set.SetCount);
    }

    [Fact]
    public void Enumeration_ThrowsAfterAnAdd()
    {
        var set = new DisjointSet<int>([1, 2]);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int item in set)
            {
                set.Add(item + 10);
            }
        });
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var set = new DisjointSet<int>([1, 2, 3]);
        set.Union(1, 2);

        set.Clear();

        Assert.Empty(set);
        Assert.Equal(0, set.SetCount);
        Assert.False(set.Contains(1));
        set.CheckInvariants();
    }

    [Fact]
    public void DebugView_GroupsElementsBySetWithoutCompressing()
    {
        var set = new DisjointSet<int>(Enumerable.Range(0, 8));
        set.Union(0, 1);
        set.Union(2, 3);
        set.Union(0, 2);
        int[] depthsBefore = [.. Enumerable.Range(0, 8).Select(set.DepthOf)];

        int[][] sets = new DisjointSetDebugView<int>(set).Sets;

        Assert.Equal(5, sets.Length);
        Assert.Contains(sets, s => s.Order().SequenceEqual([0, 1, 2, 3]));
        Assert.Equal(depthsBefore, Enumerable.Range(0, 8).Select(set.DepthOf));
    }

    [Fact]
    public void Constructors_RejectInvalidArguments()
    {
        Assert.Equal("capacity", Assert.Throws<ArgumentOutOfRangeException>(() => new DisjointSet<int>(-1)).ParamName);
    }

    /// <summary>A key whose hash code is always the same, to force collisions.</summary>
    private readonly record struct CollidingKey(int Id)
    {
        public override int GetHashCode() => 42;
    }
}
