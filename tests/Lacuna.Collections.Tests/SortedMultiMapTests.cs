using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class SortedMultiMapTests
{
    private static SortedMultiMap<int, string> Sample() => new()
    {
        { 3, "c1" }, { 1, "a1" }, { 2, "b1" }, { 3, "c2" }, { 1, "a2" }, { 3, "c3" },
    };

    private static KeyValuePair<int, string> P(int key, string value) => KeyValuePair.Create(key, value);

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var bids = new SortedMultiMap<decimal, string>();
        bids.Add(101.5m, "order-1");
        bids.Add(101.0m, "order-2");
        bids.Add(101.5m, "order-3");
        bids.AddRange(100.5m, ["order-4", "order-5"]);

        Assert.Equal(["order-1", "order-3"], bids[101.5m]);
        Assert.Equal(5, bids.Count);
        Assert.Equal(3, bids.KeyCount);
        Assert.Equal(101.5m, bids.MaxKey);
        Assert.True(bids.TryGetFloor(101.2m, out decimal level));
        Assert.Equal(101.0m, level);
        Assert.Equal(3, bids.CountBetween(100.5m, 101.0m));
        Assert.Equal(KeyValuePair.Create(100.5m, "order-4"), bids.GetAt(0));
        Assert.True(bids.Remove(101.5m, "order-1"));
        Assert.Equal(2, bids.RemoveBetween(0m, 100.9m));
        Assert.Equal(["order-2", "order-3"], bids.Select(p => p.Value));
    }

    [Fact]
    public void NewMap_IsEmpty()
    {
        var map = new SortedMultiMap<int, string>();

        Assert.Empty(map);
        Assert.Equal(0, map.KeyCount);
        Assert.Equal(0, map.MinKey);
        Assert.Equal(0, map.MaxKey);
        Assert.Same(Comparer<int>.Default, map.Comparer);
        Assert.Empty(map.Keys);
        Assert.Empty(map.Reverse());
        Assert.Empty(map[1]);
        Assert.Empty(map.ToArray());
        Assert.False(map.Remove(1));
        Assert.False(map.Remove(1, "x"));
        Assert.Equal(0, map.RemoveBetween(0, 10));
        Assert.Equal(-1, map.IndexOfKey(1));
        Assert.Equal(0, map.LowerBound(1));
        Assert.False(map.TryGetFloor(1, out _));
        Assert.False(map.TryGetValues(1, out var values));
        Assert.Empty(values);
        map.CheckInvariants();
    }

    [Fact]
    public void Add_OrdersKeysAndKeepsValuesInInsertionOrder()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Equal([P(1, "a1"), P(1, "a2"), P(2, "b1"), P(3, "c1"), P(3, "c2"), P(3, "c3")], map);
        Assert.Equal(6, map.Count);
        Assert.Equal(3, map.KeyCount);
        Assert.Equal([1, 2, 3], map.Keys);
        Assert.Equal(3, map.Keys.Count);
        Assert.Equal(1, map.MinKey);
        Assert.Equal(3, map.MaxKey);
        Assert.Equal(["c1", "c2", "c3"], map[3]);
        Assert.Equal(3, map.CountOf(3));
        Assert.Equal(0, map.CountOf(4));
        map.CheckInvariants();
    }

    [Fact]
    public void Add_ManyValuesUnderOneKey_GrowsTheBucket()
    {
        var map = new SortedMultiMap<string, int>();
        for (int i = 0; i < 1_000; i++)
        {
            map.Add(i % 2 == 0 ? "even" : "odd", i);
        }

        Assert.Equal(2, map.KeyCount);
        Assert.Equal(Enumerable.Range(0, 500).Select(i => i * 2), map["even"]);
        Assert.Equal(Enumerable.Range(0, 500).Select(i => i * 2 + 1), map.GetValues("odd"));
        map.CheckInvariants();
    }

    [Fact]
    public void AddRange_ForOneKey_AppendsInOrder()
    {
        SortedMultiMap<int, string> map = Sample();

        map.AddRange(2, ["b2", "b3"]);
        map.AddRange(4, new List<string> { "d1" });
        map.AddRange(5, []);

        Assert.Equal(["b1", "b2", "b3"], map[2]);
        Assert.Equal(["d1"], map[4]);
        Assert.False(map.ContainsKey(5));
        Assert.Equal(9, map.Count);
        Assert.Throws<ArgumentNullException>("values", () => map.AddRange(1, null!));
        map.CheckInvariants();
    }

    [Fact]
    public void Constructor_FromUnsortedPairs_KeepsSuppliedOrderPerKey()
    {
        var map = new SortedMultiMap<int, string>([P(2, "x"), P(1, "y"), P(2, "z"), P(1, "w")]);

        Assert.Equal([P(1, "y"), P(1, "w"), P(2, "x"), P(2, "z")], map);
        map.CheckInvariants();
        Assert.Throws<ArgumentNullException>("collection", () => new SortedMultiMap<int, string>((IEnumerable<KeyValuePair<int, string>>)null!));
    }

    [Fact]
    public void AddRange_OfPairs_AppendsAfterExistingValues()
    {
        SortedMultiMap<int, string> map = Sample();

        // Large enough relative to the map to take the merge path.
        map.AddRange([P(3, "c4"), P(0, "z1"), P(1, "a3"), P(4, "d1"), P(1, "a4")]);

        Assert.Equal(["z1"], map[0]);
        Assert.Equal(["a1", "a2", "a3", "a4"], map[1]);
        Assert.Equal(["c1", "c2", "c3", "c4"], map[3]);
        Assert.Equal(["d1"], map[4]);
        Assert.Equal(11, map.Count);
        Assert.Equal(5, map.KeyCount);
        map.CheckInvariants();
    }

    [Fact]
    public void AddRange_OfPairs_WhenComparerThrowsDuringMerge_LeavesMapUnchanged()
    {
        bool fail = false;
        var comparer = Comparer<int>.Create((a, b) =>
        {
            if (fail && (a == 99 || b == 99)) throw new InvalidOperationException("boom");
            return a.CompareTo(b);
        });
        var map = new SortedMultiMap<int, string>(comparer) { { 1, "a" }, { 5, "e" } };
        KeyValuePair<int, string>[] before = map.ToArray();

        fail = true;
        Assert.Throws<InvalidOperationException>(() => map.AddRange([P(1, "b"), P(5, "f"), P(99, "x")]));

        fail = false;
        Assert.Equal(before, map);
        map.CheckInvariants();
    }

    [Fact]
    public void Remove_Key_RemovesAllItsValues()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.True(map.Remove(3));
        Assert.False(map.Remove(3));
        Assert.Equal([P(1, "a1"), P(1, "a2"), P(2, "b1")], map);
        Assert.Equal(2, map.KeyCount);
        Assert.Equal(2, map.MaxKey);
        map.CheckInvariants();
    }

    [Fact]
    public void Remove_Pair_RemovesFirstMatchOnly()
    {
        var map = new SortedMultiMap<int, string> { { 1, "x" }, { 1, "y" }, { 1, "x" } };

        Assert.True(map.Remove(1, "x"));
        Assert.Equal(["y", "x"], map[1]);
        Assert.False(map.Remove(1, "nope"));
        Assert.False(map.Remove(2, "x"));
        map.CheckInvariants();
    }

    [Fact]
    public void Remove_Pair_UsesSuppliedValueComparer()
    {
        var map = new SortedMultiMap<int, string> { { 1, "Apple" }, { 1, "banana" } };

        Assert.False(map.Remove(1, "BANANA"));
        Assert.False(map.Contains(1, "APPLE"));
        Assert.True(map.Contains(1, "APPLE", StringComparer.OrdinalIgnoreCase));
        Assert.True(map.Remove(1, "BANANA", StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["Apple"], map[1]);
    }

    [Fact]
    public void Remove_LastValueOfKey_RemovesTheKey()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.True(map.Remove(2, "b1"));

        Assert.False(map.ContainsKey(2));
        Assert.Equal(2, map.KeyCount);
        Assert.Equal(5, map.Count);
        map.CheckInvariants();
    }

    [Fact]
    public void RemoveAt_RemovesThePairAtThatPosition()
    {
        SortedMultiMap<int, string> map = Sample();

        map.RemoveAt(4); // (3, "c2")
        Assert.Equal(["c1", "c3"], map[3]);
        map.RemoveAt(2); // (2, "b1"), the key's only value
        Assert.False(map.ContainsKey(2));
        map.RemoveAt(0);
        Assert.Equal([P(1, "a2"), P(3, "c1"), P(3, "c3")], map);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.RemoveAt(3));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.RemoveAt(-1));
        map.CheckInvariants();
    }

    [Theory]
    [InlineData(0, 0, 0, "1,2,3,4,5,6,7,8,9")]
    [InlineData(3, 5, 6, "1,2,6,7,8,9")]
    [InlineData(3, 3, 2, "1,2,4,5,6,7,8,9")]
    [InlineData(0, 100, 18, "")]
    [InlineData(9, 20, 2, "1,2,3,4,5,6,7,8")]
    [InlineData(4, 4, 2, "1,2,3,5,6,7,8,9")]
    public void RemoveBetween_RemovesKeysInRange(int low, int high, int removed, string remainingKeys)
    {
        var map = new SortedMultiMap<int, int>();
        for (int key = 1; key <= 9; key++)
        {
            map.Add(key, key * 10);
            map.Add(key, key * 10 + 1);
        }

        Assert.Equal(removed, map.RemoveBetween(low, high));

        Assert.Equal(remainingKeys, string.Join(",", map.Keys));
        Assert.Equal(18 - removed, map.Count);
        map.CheckInvariants();
    }

    [Fact]
    public void RemoveBetween_OnLargeMap_KeepsStructureValid()
    {
        var map = new SortedMultiMap<int, int>();
        for (int i = 0; i < 5_000; i++)
        {
            map.Add(i / 3, i);
        }

        Assert.Equal(3 * 500, map.RemoveBetween(1_000, 1_499));
        map.CheckInvariants();
        Assert.Equal(999, map.GetKeyAtIndex(999));
        Assert.Equal(1_500, map.GetKeyAtIndex(1_000));
        Assert.Equal(3_000, map.LowerBound(1_500));
        Assert.Throws<ArgumentException>("lowerKey", () => map.RemoveBetween(2, 1));
    }

    [Fact]
    public void Clear_EmptiesTheMap()
    {
        SortedMultiMap<int, string> map = Sample();

        map.Clear();

        Assert.Empty(map);
        Assert.Equal(0, map.KeyCount);
        map.CheckInvariants();
        map.Add(1, "again");
        Assert.Single(map);
    }

    [Fact]
    public void ValueList_IsReadOnlyListOfOneKeysValues()
    {
        SortedMultiMap<int, string> map = Sample();

        SortedMultiMap<int, string>.ValueList values = map[3];

        Assert.Equal(3, values.Count);
        Assert.Equal("c2", values[1]);
        Assert.Equal(["c1", "c2", "c3"], values.AsSpan().ToArray());
        Assert.Equal(["c1", "c2", "c3"], values.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>("index", () => values[3]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => values[-1]);
        Assert.Empty(map[42]);
        Assert.Empty(default(SortedMultiMap<int, string>.ValueList));
        Assert.True(default(SortedMultiMap<int, string>.ValueList).AsSpan().IsEmpty);
    }

    [Fact]
    public void ValueList_IsInvalidatedByChanges()
    {
        SortedMultiMap<int, string> map = Sample();
        SortedMultiMap<int, string>.ValueList values = map[1];
        SortedMultiMap<int, string>.ValueList missing = map[7];

        map.Add(9, "z");

        Assert.Throws<InvalidOperationException>(() => values.Count);
        Assert.Throws<InvalidOperationException>(() => values[0]);
        Assert.Throws<InvalidOperationException>(() => values.AsSpan().Length);
        Assert.Throws<InvalidOperationException>(() => values.GetEnumerator());
        Assert.Throws<InvalidOperationException>(() => missing.Count);
    }

    [Fact]
    public void ValueList_Enumerator_DetectsChanges()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (string value in map[3])
            {
                map.Add(3, value + "!");
            }
        });
    }

    [Fact]
    public void Navigation_FindsNeighbouringKeys()
    {
        var map = new SortedMultiMap<int, string> { { 10, "a" }, { 20, "b" }, { 20, "c" }, { 30, "d" } };

        Assert.True(map.TryGetFloor(25, out int floor, out var floorValues));
        Assert.Equal(20, floor);
        Assert.Equal(["b", "c"], floorValues);
        Assert.True(map.TryGetFloor(20, out floor));
        Assert.Equal(20, floor);
        Assert.False(map.TryGetFloor(9, out _, out var none));
        Assert.Empty(none);

        Assert.True(map.TryGetCeiling(11, out int ceiling));
        Assert.Equal(20, ceiling);
        Assert.True(map.TryGetCeiling(30, out ceiling, out var ceilingValues));
        Assert.Equal(["d"], ceilingValues);
        Assert.False(map.TryGetCeiling(31, out _));

        Assert.True(map.TryGetPredecessor(20, out int predecessor, out var predecessorValues));
        Assert.Equal(10, predecessor);
        Assert.Equal(["a"], predecessorValues);
        Assert.False(map.TryGetPredecessor(10, out _));

        Assert.True(map.TryGetSuccessor(20, out int successor));
        Assert.Equal(30, successor);
        Assert.False(map.TryGetSuccessor(30, out _, out _));
    }

    [Fact]
    public void RankAndSelect_WorkOverPairsAndOverKeys()
    {
        SortedMultiMap<int, string> map = Sample(); // 1:a1,a2  2:b1  3:c1,c2,c3

        Assert.Equal(P(1, "a2"), map.GetAt(1));
        Assert.Equal(P(3, "c1"), map.GetAt(3));
        Assert.Equal(P(3, "c3"), map.GetAt(5));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.GetAt(6));

        Assert.Equal(0, map.LowerBound(0));
        Assert.Equal(2, map.LowerBound(2));
        Assert.Equal(3, map.UpperBound(2));
        Assert.Equal(6, map.UpperBound(3));
        Assert.Equal(4, map.CountBetween(2, 3));
        Assert.Throws<ArgumentException>("lowerKey", () => map.CountBetween(3, 2));

        Assert.Equal(2, map.GetKeyAtIndex(1));
        Assert.Equal(3, map.GetKeyAtIndex(2));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.GetKeyAtIndex(3));
        Assert.Equal(2, map.IndexOfKey(3));
        Assert.Equal(-1, map.IndexOfKey(4));
    }

    [Fact]
    public void EnumerateRange_PagesThroughPairs()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Equal([P(1, "a2"), P(2, "b1"), P(3, "c1")], map.EnumerateRange(1, 3));
        Assert.Equal([P(3, "c2"), P(3, "c3")], map.EnumerateRange(4, 2));
        Assert.Empty(map.EnumerateRange(6, 0));
        Assert.Equal(3, map.EnumerateRange(1, 3).Count);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.EnumerateRange(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => map.EnumerateRange(0, -1));
        Assert.Throws<ArgumentException>(() => map.EnumerateRange(5, 2));
    }

    [Fact]
    public void EnumerateBetween_ReturnsPairsInKeyRange()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Equal([P(2, "b1"), P(3, "c1"), P(3, "c2"), P(3, "c3")], map.EnumerateBetween(2, 5));
        Assert.Equal([P(1, "a1"), P(1, "a2")], map.EnumerateBetween(-5, 1));
        Assert.Empty(map.EnumerateBetween(4, 9));
        Assert.Equal(0, map.EnumerateBetween(4, 9).Count);
        Assert.Throws<ArgumentException>("lowerKey", () => map.EnumerateBetween(2, 1));
    }

    [Fact]
    public void Reverse_IsTheExactReverseOfEnumeration()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Equal([P(3, "c3"), P(3, "c2"), P(3, "c1"), P(2, "b1"), P(1, "a2"), P(1, "a1")], map.Reverse());
    }

    [Fact]
    public void Enumerators_DetectChanges()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Throws<InvalidOperationException>(() => { foreach (var _ in map) map.Add(0, "x"); });
        Assert.Throws<InvalidOperationException>(() => { foreach (var _ in map.Reverse()) map.Remove(1); });
        Assert.Throws<InvalidOperationException>(() => { foreach (var _ in map.Keys) map.Clear(); });

        SortedMultiMap<int, string>.RangeEnumerable range = map.EnumerateBetween(1, 2);
        map.Add(5, "e");
        Assert.Throws<InvalidOperationException>(() => range.First());
    }

    [Fact]
    public void Enumerator_Reset_RestartsTheRange()
    {
        SortedMultiMap<int, string> map = Sample();
        IEnumerator<KeyValuePair<int, string>> enumerator = ((IEnumerable<KeyValuePair<int, string>>)map.EnumerateRange(2, 2)).GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(P(2, "b1"), enumerator.Current);
        Assert.Equal(P(2, "b1"), ((IEnumerator)enumerator).Current);
    }

    [Fact]
    public void AsLookup_ActsAsILookup()
    {
        SortedMultiMap<int, string> map = Sample();

        ILookup<int, string> lookup = map.AsLookup();

        Assert.Equal(3, lookup.Count);
        Assert.Equal(["c1", "c2", "c3"], lookup[3]);
        Assert.Empty(lookup[99]);
        Assert.True(lookup.Contains(2));
        Assert.False(lookup.Contains(99));
        Assert.Equal([1, 2, 3], lookup.Select(g => g.Key));
        Assert.Equal([2, 1, 3], lookup.Select(g => g.Count()));

        map.Add(4, "d1");
        Assert.Equal(4, lookup.Count); // live
        Assert.Throws<InvalidOperationException>(() => { foreach (var _ in lookup) map.Add(5, "e"); });
    }

    [Fact]
    public void CollectionInterfaces_TreatTheMapAsACollectionOfPairs()
    {
        ICollection<KeyValuePair<int, string>> collection = Sample();

        Assert.False(collection.IsReadOnly);
        collection.Add(P(2, "b2"));
        Assert.Contains(P(2, "b2"), collection);
        Assert.True(collection.Contains(P(2, "b2")));
        Assert.False(collection.Contains(P(2, "zz")));
        Assert.True(collection.Remove(P(2, "b2")));
        Assert.False(collection.Remove(P(2, "b2")));

        var array = new KeyValuePair<int, string>[8];
        collection.CopyTo(array, 2);
        Assert.Equal(P(1, "a1"), array[2]);
        Assert.Equal(P(3, "c3"), array[7]);
        Assert.Throws<ArgumentException>("array", () => collection.CopyTo(array, 3));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => collection.CopyTo(array, -1));
        Assert.Throws<ArgumentNullException>("array", () => collection.CopyTo(null!, 0));

        IReadOnlyCollection<KeyValuePair<int, string>> readOnly = Sample();
        Assert.Equal(6, readOnly.Count);
    }

    [Fact]
    public void Linq_WorksOnTheMap()
    {
        SortedMultiMap<int, string> map = Sample();

        Assert.Equal(["c1", "c2", "c3"], map.Where(p => p.Key == 3).Select(p => p.Value));
        Assert.Equal(6, map.Count());
        Assert.Equal(P(3, "c3"), map.Last());
    }

    [Fact]
    public void CustomComparer_OrdersKeys()
    {
        var map = new SortedMultiMap<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "b", 1 }, { "A", 2 }, { "a", 3 }, { "B", 4 },
        };

        Assert.Equal(["A", "b"], map.Keys); // the first key added for each group is the one kept
        Assert.Equal([2, 3], map["a"]);
        Assert.Equal([1, 4], map["B"]);
        Assert.Same(StringComparer.OrdinalIgnoreCase, map.Comparer);

        var descending = new SortedMultiMap<int, int>(Comparer<int>.Create((x, y) => y.CompareTo(x))) { { 1, 1 }, { 3, 3 }, { 2, 2 } };
        Assert.Equal([3, 2, 1], descending.Keys);
    }

    [Fact]
    public void NullValues_AreAllowed()
    {
        var map = new SortedMultiMap<int, string?> { { 1, null }, { 1, "x" }, { 1, null } };

        Assert.True(map.Contains(1, null));
        Assert.True(map.Remove(1, null));
        Assert.Equal(["x", null], map[1]);
        map.CheckInvariants();
    }

    [Fact]
    public void NullKeys_AreAllowedWhenTheComparerAcceptsThem()
    {
        var map = new SortedMultiMap<string?, int> { { "b", 1 }, { null, 2 }, { null, 3 } };

        Assert.Null(map.MinKey);
        Assert.True(map.ContainsKey(null));
        Assert.Equal([2, 3], map[null]);
        Assert.Equal(0, map.IndexOfKey(null));
        Assert.True(map.Remove(null));
        Assert.Equal(["b"], map.Keys);
        map.CheckInvariants();
    }

    [Fact]
    public void SingleValueKeys_MoveToAnArrayAndBack()
    {
        var map = new SortedMultiMap<int, string> { { 1, "a" } };
        ReadOnlySpan<string> one = map[1].AsSpan();
        Assert.Equal(["a"], one.ToArray());

        map.Add(1, "b");
        map.AddRange(2, ["only"]);
        map.AddRange(1, ["c", "d", "e"]);
        Assert.Equal(["a", "b", "c", "d", "e"], map[1]);
        Assert.Equal(["only"], map[2].AsSpan().ToArray());
        Assert.True(map.Contains(2, "ONLY", StringComparer.OrdinalIgnoreCase));
        Assert.False(map.Remove(2, "ONLY"));
        map.CheckInvariants();

        for (int i = 0; i < 4; i++) Assert.True(map.Remove(1, map[1][0]));
        Assert.Equal(["e"], map[1]);
        Assert.Equal(KeyValuePair.Create(1, "e"), map.GetAt(0));
        map.CheckInvariants();
    }

    [Fact]
    public void DebuggerView_ShowsOneGroupPerKey()
    {
        SortedMultiMap<int, string> map = Sample();

        var view = new SortedMultiMapDebugView<int, string>(map);

        Assert.Equal([1, 2, 3], view.Groups.Select(g => g.Key));
        Assert.Equal(["c1", "c2", "c3"], view.Groups[2].Values);
    }

    [Fact]
    public void ForeachOverMap_DoesNotAllocate()
    {
        var map = new SortedMultiMap<int, int>();
        for (int i = 0; i < 100; i++)
        {
            map.Add(i % 10, i);
        }

        long Sum()
        {
            long sum = 0;
            foreach (KeyValuePair<int, int> pair in map) sum += pair.Value;
            foreach (int value in map[3]) sum += value;
            foreach (KeyValuePair<int, int> pair in map.EnumerateBetween(2, 4)) sum += pair.Value;
            foreach (KeyValuePair<int, int> pair in map.Reverse()) sum += pair.Value;
            foreach (int key in map.Keys) sum += key;
            return sum;
        }

        Sum(); // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        Sum();
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
