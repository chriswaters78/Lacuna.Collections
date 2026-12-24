using System.Diagnostics;
using System.Reflection;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;

namespace Lacuna.Collections.Tests;

public class LockFreeHashSetTests
{
    // ---- Construction ----

    [Fact]
    public void Constructors_ValidateArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeHashSet<int>(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeHashSet<int>((1 << 29) + 1));
        Assert.Throws<ArgumentNullException>(() => new LockFreeHashSet<int>((IEnumerable<int>)null!));
    }

    [Fact]
    public void FromCollection_KeepsDistinctItems()
    {
        var set = new LockFreeHashSet<string>(["a", "B", "b", "a"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, set.Count);
        Assert.Contains("A", set);
        Assert.True(set.TryGetValue("b", out string? actual));
        Assert.Equal("B", actual);
        set.CheckInvariants();
    }

    [Fact]
    public void Comparer_IsTheOneGiven_OrTheDefault()
    {
        Assert.Same(EqualityComparer<int>.Default, new LockFreeHashSet<int>().Comparer);
        Assert.Same(EqualityComparer<int>.Default, new LockFreeHashSet<int>(EqualityComparer<int>.Default).Comparer);
        Assert.Same(EqualityComparer<string>.Default, new LockFreeHashSet<string>().Comparer);
        Assert.Same(StringComparer.Ordinal, new LockFreeHashSet<string>(StringComparer.Ordinal).Comparer);
    }

    // ---- Basic operations ----

    [Fact]
    public void AddRemoveContains_AnswerAsAHashSet()
    {
        var set = new LockFreeHashSet<int>();
        Assert.True(set.IsEmpty);
        Assert.True(set.Add(1));
        Assert.False(set.Add(1));
        Assert.Contains(1, set);
        Assert.DoesNotContain(2, set);
        Assert.Single(set);
        Assert.False(set.IsEmpty);
        Assert.False(set.Remove(2));
        Assert.True(set.Remove(1));
        Assert.False(set.Remove(1));
        Assert.DoesNotContain(1, set);
        Assert.Empty(set);
        Assert.True(set.IsEmpty);
        set.CheckInvariants();
    }

    [Fact]
    public void AddingARemovedItem_ReusesItsSlot()
    {
        var set = new LockFreeHashSet<int>();
        set.Add(5);
        set.Remove(5);
        Assert.True(set.Add(5));
        Assert.Equal(1, set.ProbeStatistics().Entries);
        set.CheckInvariants();
    }

    [Fact]
    public void TryGetValue_ReturnsTheStoredInstance()
    {
        var set = new LockFreeHashSet<string>(StringComparer.OrdinalIgnoreCase);
        string stored = new('x', 3);
        set.Add(stored);
        Assert.True(set.TryGetValue("XXX", out string? actual));
        Assert.Same(stored, actual);
        Assert.False(set.TryGetValue("yyy", out actual));
        Assert.Null(actual);
    }

    [Fact]
    public void NullItem_IsAnItemLikeAnyOther()
    {
        var set = new LockFreeHashSet<string?>(StringComparer.Ordinal);
        Assert.True(set.Add(null));
        Assert.False(set.Add(null));
        Assert.Contains(null, set);
        Assert.Equal(new string?[] { null }, set.ToArray());
        Assert.True(set.Remove(null));
        set.CheckInvariants();
    }

    [Fact]
    public void Clear_RemovesEverything_AndShrinksToTheStartingSize()
    {
        var set = new LockFreeHashSet<int>(100);
        int startLength = set.ProbeStatistics().Length;
        for (int i = 0; i < 10_000; i++)
        {
            set.Add(i);
        }

        Assert.True(set.ProbeStatistics().Length > startLength);
        set.Clear();
        Assert.Empty(set);
        Assert.True(set.IsEmpty);
        Assert.DoesNotContain(5, set);
        Assert.Equal(startLength, set.ProbeStatistics().Length);
        set.CheckInvariants();

        Assert.True(set.Add(5));
        Assert.Single(set);
        set.CheckInvariants();
    }

    // ---- Hashing and growth ----

    [Fact]
    public void SequentialIntegers_DontCluster()
    {
        // int.GetHashCode is the identity: without the mixer, 200,000 sequential keys would fill consecutive slots.
        var set = new LockFreeHashSet<int>();
        const int n = 200_000;
        for (int i = 0; i < n; i++)
        {
            set.Add(i);
        }

        (int length, int entries, int maxDistance, double meanDistance) = set.ProbeStatistics();
        Assert.Equal(n, entries);
        Assert.True(length <= 4 * n, $"The table grew to {length} slots for {n} keys.");
        Assert.True(maxDistance <= 32, $"A key sits {maxDistance} slots from its home.");
        Assert.True(meanDistance < 1, $"Keys sit {meanDistance:F2} slots from home on average.");
        set.CheckInvariants();
    }

    [Fact]
    public void StridedIntegers_DontCluster()
    {
        // Multiples of a large power of two share their low bits, which a mask-the-low-bits table would collide.
        var set = new LockFreeHashSet<int>();
        for (int i = 0; i < 10_000; i++)
        {
            set.Add(i << 16);
        }

        (int length, _, int maxDistance, _) = set.ProbeStatistics();
        Assert.True(length <= 40_000, $"The table grew to {length} slots.");
        Assert.True(maxDistance <= 32, $"A key sits {maxDistance} slots from its home.");
    }

    [Fact]
    public void KeysWithOneHashCode_AllFit_ByGrowingAtTheReprobeLimit()
    {
        var set = new LockFreeHashSet<int>(new ConstantHashComparer());
        for (int i = 0; i < 200; i++)
        {
            Assert.True(set.Add(i));
        }

        for (int i = 0; i < 200; i++)
        {
            Assert.Contains(i, set);
        }

        Assert.DoesNotContain(1_000, set);
        Assert.Equal(200, set.Count);
        set.CheckInvariants();
    }

    /// <summary>The key's probe path is as full as it may be, so only a longer look would tell; an add would grow the table.</summary>
    [Fact]
    public void RemovingAnAbsentKey_AtTheReprobeLimit_AllocatesNothing()
    {
        var set = new LockFreeHashSet<int>(HashCluster.Capacity, new HashCluster.Comparer());
        int[] keys = [.. HashCluster.OldKeys, -HashCluster.ReprobeLimit];
        Assert.All(keys, key => Assert.True(set.Add(key)));

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool removed = set.Remove(-1_001);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(removed);
        Assert.Equal(0, allocated);
        Assert.Equal(1, set.TableChainLength());
        Assert.Equal(keys.Length, set.Count);
        set.CheckInvariants();

        Assert.True(set.Add(-1_001));
        Assert.True(set.Remove(-1_001));
        Assert.All(keys, key => Assert.True(set.Remove(key)));
        Assert.Empty(set);
        set.CheckInvariants();
    }

    [Fact]
    public void Tombstones_AreClearedBySameSizeCopies()
    {
        var set = new LockFreeHashSet<int>();
        for (int i = 0; i < 100_000; i++)
        {
            Assert.True(set.Add(i));
            Assert.True(set.Remove(i));
        }

        Assert.True(set.ProbeStatistics().Length <= 16, $"The table grew to {set.ProbeStatistics().Length} slots holding no keys.");
        Assert.Empty(set);
        set.CheckInvariants();
    }

    /// <summary>
    /// A copy that places an entry in a table whose probe path is already full moves it on to a table after that, from
    /// inside the copy (see <see cref="HashCluster"/>). Nothing is lost, and the table chain stays consistent.
    /// </summary>
    [Fact]
    public void Migration_ThatOverrunsTheReprobeLimit_WhilePlacing_MovesTheEntryOn()
    {
        var set = new LockFreeHashSet<int>(HashCluster.Capacity, new HashCluster.Comparer());
        Assert.Equal(HashCluster.Length, set.ProbeStatistics().Length);
        foreach (int key in HashCluster.OldKeys)
        {
            Assert.True(set.Add(key));
        }

        Assert.Equal(1, set.TableChainLength());
        set.BeginMigration(grow: false);
        foreach (int key in HashCluster.NewKeys)
        {
            Assert.True(set.Add(key));
            set.CheckInvariants();
        }

        // The fourth write's copy ran into the limit and installed a third table: the root has moved to the second,
        // which is itself migrating.
        Assert.Equal(2, set.TableChainLength());
        int[] all = [.. HashCluster.OldKeys, .. HashCluster.NewKeys];
        Assert.Equal(all.Length, set.Count);
        Assert.All(all, key => Assert.Contains(key, set));
        Assert.Equal(all.Order(), set.ToArray().Order());

        // The moved-on entries are shared: removing and re-adding one works, whichever table holds it.
        Assert.True(set.Remove(-HashCluster.ReprobeLimit + 1));
        Assert.DoesNotContain(-HashCluster.ReprobeLimit + 1, set);
        Assert.True(set.Add(-HashCluster.ReprobeLimit + 1));
        set.CheckInvariants();

        // Writes finish the migration.
        for (int i = 0; i < 40; i++)
        {
            set.Add(i);
        }

        Assert.Equal(1, set.TableChainLength());
        Assert.All(all, key => Assert.Contains(key, set));
        Assert.Equal(all.Length + 40, set.Count);
        set.CheckInvariants();
    }

    [Fact]
    public void Migration_LeftPartWay_AnswersCorrectly()
    {
        var set = new LockFreeHashSet<int>(3_000);   // 8,192 slots: 8 chunks
        for (int i = 0; i < 2_000; i += 2)
        {
            set.Add(i);
        }

        set.BeginMigration(grow: true);
        for (int i = 0; i < 8_192; i += 3)
        {
            set.CopySlot(i);
        }

        Assert.Equal(2, set.TableChainLength());
        for (int i = 0; i < 2_000; i++)
        {
            Assert.Equal(i % 2 == 0, set.Contains(i));
        }

        Assert.Equal(1_000, set.ToArray().Length);
        set.CheckInvariants();

        // Writes help: after enough of them every chunk is copied and the root moves on.
        for (int i = 1; i < 40; i += 2)
        {
            Assert.True(set.Add(i));
        }

        Assert.Equal(1, set.TableChainLength());
        Assert.Equal(1_020, set.Count);
        set.CheckInvariants();
    }

    // ---- Alternate lookup ----

    [Fact]
    public void AlternateLookup_ByDefaultStringComparer_TakesSpans()
    {
        var set = new LockFreeHashSet<string>();
        LockFreeHashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = set.GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.Same(set, lookup.Set);

        Assert.True(lookup.Add("apple".AsSpan()));
        Assert.False(lookup.Add("apple"));
        Assert.Contains("apple", set);
        Assert.True(lookup.Contains("apple pie".AsSpan(0, 5)));
        Assert.True(lookup.TryGetValue("apple", out string? actual));
        Assert.Equal("apple", actual);
        Assert.False(lookup.TryGetValue("pear", out _));
        Assert.True(lookup.Remove("apple"));
        Assert.False(lookup.Remove("apple"));
        Assert.DoesNotContain("apple", set);
    }

    [Fact]
    public void AlternateLookup_UsesTheComparers()
    {
        var set = new LockFreeHashSet<string>(StringComparer.OrdinalIgnoreCase) { "Apple" };
        Assert.True(set.TryGetAlternateLookup(out LockFreeHashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup));
        Assert.True(lookup.Contains("APPLE"));
        Assert.True(lookup.TryGetValue("apple", out string? actual));
        Assert.Equal("Apple", actual);
    }

    [Fact]
    public void AlternateLookup_WithoutSupport_IsRefused()
    {
        var set = new LockFreeHashSet<string>(new LengthComparer());
        Assert.False(set.TryGetAlternateLookup(out LockFreeHashSet<string>.AlternateLookup<ReadOnlySpan<char>> _));
        Assert.Throws<InvalidOperationException>(() => set.GetAlternateLookup<ReadOnlySpan<char>>());
    }

    // ---- Enumeration and copying ----

    [Fact]
    public void Enumeration_ToleratesWrites_AndReturnsEachItemOnce()
    {
        var set = new LockFreeHashSet<int>(Enumerable.Range(0, 100));
        var seen = new HashSet<int>();
        int added = 100;
        foreach (int item in set)
        {
            Assert.True(seen.Add(item));
            set.Remove(item + 1);
            if (added < 2_000)
            {
                set.Add(added++);   // forces several migrations along the way
            }
        }

        Assert.Contains(0, seen);
        set.CheckInvariants();
    }

    [Fact]
    public void Enumeration_Ends_EvenIfEveryStepStartsAMigration()
    {
        // An enumerator that followed every newer table would never finish here: each step adds a table.
        var set = new LockFreeHashSet<int>(Enumerable.Range(0, 100));
        var seen = new HashSet<int>();
        int next = 1_000;
        int steps = 0;
        foreach (int item in set)
        {
            Assert.True(seen.Add(item));
            set.Add(next++);
            if (set.TableChainLength() < 8)
            {
                set.BeginMigration(grow: false);
            }

            Assert.True(++steps < 10_000, "The enumeration didn't end.");
        }

        Assert.Superset(new HashSet<int>(Enumerable.Range(0, 100)), seen);
        set.CheckInvariants();
    }

    [Fact]
    public void Enumerator_Resets()
    {
        var set = new LockFreeHashSet<int>([1, 2, 3]);
        LockFreeHashSet<int>.Enumerator enumerator = set.GetEnumerator();
        var first = new List<int>();
        while (enumerator.MoveNext())
        {
            first.Add(enumerator.Current);
        }

        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        var second = new List<int>();
        while (enumerator.MoveNext())
        {
            second.Add(enumerator.Current);
        }

        Assert.Equal(first, second);
        Assert.Equal([1, 2, 3], first.Order());
        enumerator.Dispose();
    }

    [Fact]
    public void CopyTo_ValidatesAndCopies()
    {
        var set = new LockFreeHashSet<int>([1, 2, 3]);
        Assert.Throws<ArgumentNullException>(() => set.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.CopyTo(new int[3], -1));
        Assert.Throws<ArgumentException>(() => set.CopyTo(new int[3], 1));
        int[] array = new int[5];
        set.CopyTo(array, 2);
        Assert.Equal([0, 0], array[..2]);
        Assert.Equal([1, 2, 3], array[2..].Order());
    }

    [Fact]
    public void IsNotACollection_SoCopiesEnumerateIt()
    {
        // Given an ICollection, List<T> and LINQ read Count and then call CopyTo. A write in between makes them throw,
        // or leaves default values in the copy, so the set must not be one.
        object set = new LockFreeHashSet<int>([1, 2, 3]);
        Assert.False(set is ICollection<int>);
        Assert.False(set is System.Collections.ICollection);

        var readOnly = Assert.IsAssignableFrom<IReadOnlySet<int>>(set);
        Assert.Equal(3, readOnly.Count);
        Assert.False(readOnly.TryGetNonEnumeratedCount(out _));
        Assert.Equal([1, 2, 3], readOnly.ToList().Order());
        Assert.Equal([1, 2, 3], new List<int>(readOnly).Order());
        Assert.Equal([1, 2, 3], readOnly.OrderBy(item => item));
    }

    [Fact]
    public void Constructor_FromAnotherSet_MakesRoomForItsItems()
    {
        var source = new LockFreeHashSet<int>(Enumerable.Range(0, 1_000));
        var copy = new LockFreeHashSet<int>(source);
        Assert.Equal(1_000, copy.Count);
        Assert.Equal(new LockFreeHashSet<int>(1_000).ProbeStatistics().Length, copy.ProbeStatistics().Length);
        Assert.True(copy.SetEquals(source));
    }

    [Theory]
    [InlineData(new int[0], new int[0])]
    [InlineData(new[] { 1, 2 }, new int[0])]
    [InlineData(new int[0], new[] { 1 })]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 2 })]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2, 2 })]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2, 3 })]
    [InlineData(new[] { 1, 2 }, new[] { 3, 4 })]
    [InlineData(new[] { 1, 2 }, new[] { 2, 3 })]
    public void SetComparisons_MatchHashSet(int[] items, int[] other)
    {
        var set = new LockFreeHashSet<int>(items);
        var model = new HashSet<int>(items);
        Assert.Equal(model.Overlaps(other), set.Overlaps(other));
        Assert.Equal(model.IsSupersetOf(other), set.IsSupersetOf(other));
        Assert.Equal(model.IsProperSupersetOf(other), set.IsProperSupersetOf(other));
        Assert.Equal(model.IsSubsetOf(other), set.IsSubsetOf(other));
        Assert.Equal(model.IsProperSubsetOf(other), set.IsProperSubsetOf(other));
        Assert.Equal(model.SetEquals(other), set.SetEquals(other));
    }

    [Fact]
    public void SetComparisons_RejectNull()
    {
        var set = new LockFreeHashSet<int>();
        Assert.Throws<ArgumentNullException>(() => set.Overlaps(null!));
        Assert.Throws<ArgumentNullException>(() => set.IsSupersetOf(null!));
        Assert.Throws<ArgumentNullException>(() => set.IsProperSupersetOf(null!));
        Assert.Throws<ArgumentNullException>(() => set.IsSubsetOf(null!));
        Assert.Throws<ArgumentNullException>(() => set.IsProperSubsetOf(null!));
        Assert.Throws<ArgumentNullException>(() => set.SetEquals(null!));
    }

    // ---- Debugger ----

    [Fact]
    public void Debugger_ShowsCountAndItems()
    {
        Assert.Equal("Count = {Count}", typeof(LockFreeHashSet<int>).GetCustomAttribute<DebuggerDisplayAttribute>()!.Value);
        Type proxy = Type.GetType(typeof(LockFreeHashSet<int>).GetCustomAttribute<DebuggerTypeProxyAttribute>()!.ProxyTypeName)!;
        Assert.Equal(typeof(CollectionDebugView<>), proxy);

        var view = new CollectionDebugView<int>(new LockFreeHashSet<int>([3, 1, 2]));
        Assert.Equal([1, 2, 3], view.Items.Order());
    }

    private sealed class ConstantHashComparer : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;

        public int GetHashCode(int obj) => 42;
    }

    private sealed class LengthComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => x?.Length == y?.Length;

        public int GetHashCode(string obj) => obj.Length;
    }
}
