using System.Collections;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class IndexableSortedDictionaryTests
{
    private static KeyValuePair<TKey, TValue> P<TKey, TValue>(TKey key, TValue value) => new(key, value);

    /// <summary>Keys 10, 20, …, 10 × count with values "v10", "v20", ….</summary>
    private static IndexableSortedDictionary<int, string> Tens(int count = 5)
    {
        var map = new IndexableSortedDictionary<int, string>();
        for (int i = 1; i <= count; i++)
        {
            map.Add(i * 10, "v" + (i * 10));
        }

        return map;
    }

    private static int[] KeysOf<TValue>(IEnumerable<KeyValuePair<int, TValue>> entries) => entries.Select(e => e.Key).ToArray();

    #region README

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var prices = new IndexableSortedDictionary<DateOnly, decimal>
        {
            [new(2026, 1, 5)] = 101.2m,
            [new(2026, 1, 2)] = 100.0m,
            [new(2026, 1, 9)] = 99.1m,
            [new(2026, 1, 7)] = 102.5m,
        };

        prices.TryGetFloor(new(2026, 1, 8), out var asOf);
        Assert.Equal(P(new DateOnly(2026, 1, 7), 102.5m), asOf);
        Assert.Equal(new DateOnly(2026, 1, 2), prices.Min.Key);
        Assert.Equal(new DateOnly(2026, 1, 9), prices.Max.Key);
        Assert.Equal(2, prices.IndexOfKey(new(2026, 1, 7)));
        Assert.Equal(new DateOnly(2026, 1, 7), prices.GetKeyAtIndex(prices.Count / 2));
        Assert.Equal(2, prices.CountBetween(new(2026, 1, 3), new(2026, 1, 7)));
        Assert.Equal([101.2m, 102.5m], prices.EnumerateBetween(new(2026, 1, 3), new(2026, 1, 7)).Select(e => e.Value));

        ref decimal price = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(prices, new(2026, 1, 12), out bool existed);
        price = 98.4m;
        Assert.False(existed);
        Assert.Equal(98.4m, prices[new(2026, 1, 12)]);

        Assert.Equal(2, prices.RemoveBetween(DateOnly.MinValue, new(2026, 1, 5)));
        Assert.Equal([new(2026, 1, 7), new(2026, 1, 9), new(2026, 1, 12)], prices.Keys);
    }

    #endregion

    #region Construction

    [Fact]
    public void NewDictionary_IsEmpty()
    {
        var map = new IndexableSortedDictionary<int, string>();

        Assert.Empty(map);
        Assert.Same(Comparer<int>.Default, map.Comparer);
        Assert.Empty(map.Keys);
        Assert.Empty(map.Values);
        Assert.Empty(map.Reverse());
        Assert.Equal(default, map.Min);
        Assert.Equal(default, map.Max);
        Assert.False(map.TryGetMin(out var first));
        Assert.Equal(default, first);
        Assert.False(map.TryGetMax(out _));
        Assert.False(map.TryRemoveMin(out _));
        Assert.False(map.TryRemoveMax(out _));
        Assert.False(map.Remove(1));
        Assert.False(map.Remove(1, out string? removed));
        Assert.Null(removed);
        Assert.False(map.ContainsKey(1));
        Assert.False(map.TryGetValue(1, out _));
        Assert.Equal(-1, map.IndexOfKey(1));
        Assert.Equal(0, map.LowerBound(1));
        Assert.Equal(0, map.UpperBound(1));
        Assert.Equal(0, map.CountBetween(0, 10));
        Assert.Empty(map.EnumerateBetween(0, 10));
        Assert.Empty(map.EnumerateRange(0, 0));
        Assert.Equal(0, map.RemoveBetween(0, 10));
        Assert.False(map.TryGetFloor(1, out _));
        Assert.False(map.TryGetCeiling(1, out _));
        Assert.False(map.TryGetPredecessor(1, out _));
        Assert.False(map.TryGetSuccessor(1, out _));
        Assert.Throws<KeyNotFoundException>(() => map[1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetAt(0));
        map.RemoveRange(0, 0);
        map.Clear();
        map.CheckInvariants();
    }

    [Fact]
    public void Constructor_NullComparer_UsesDefault()
    {
        var map = new IndexableSortedDictionary<string, int>((IComparer<string>?)null);
        Assert.Same(Comparer<string>.Default, map.Comparer);
    }

    [Fact]
    public void Constructor_CustomComparer_OrdersByIt()
    {
        var map = new IndexableSortedDictionary<int, string>(Comparer<int>.Create((a, b) => b.CompareTo(a)))
        {
            { 1, "a" }, { 3, "c" }, { 2, "b" },
        };

        Assert.Equal([3, 2, 1], map.Keys);
        Assert.Equal(3, map.Min.Key);
        // Navigation follows the comparer's order: no key orders at or before 5, and 3 is the first after it.
        Assert.False(map.TryGetFloor(5, out _));
        Assert.True(map.TryGetCeiling(5, out var ceiling));
        Assert.Equal(3, ceiling.Key);
        Assert.True(map.TryGetSuccessor(2, out var successor));
        Assert.Equal(1, successor.Key);
        map.CheckInvariants();
    }

    [Fact]
    public void Constructor_CaseInsensitiveComparer_TreatsKeysAsEqual()
    {
        var map = new IndexableSortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Apple"] = 1 };

        map["APPLE"] = 2;

        Assert.Single(map);
        Assert.Equal("Apple", map.Min.Key); // the original key is kept, as in SortedDictionary
        Assert.Equal(2, map["apple"]);
        Assert.Throws<ArgumentException>(() => new IndexableSortedDictionary<string, int>(
            [P("a", 1), P("A", 2)], StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Constructor_FromUnsortedCollection_SortsByKey()
    {
        var map = new IndexableSortedDictionary<int, string>([P(3, "c"), P(1, "a"), P(4, "d"), P(2, "b")]);

        Assert.Equal([1, 2, 3, 4], map.Keys);
        Assert.Equal(["a", "b", "c", "d"], map.Values);
        map.CheckInvariants();
    }

    [Fact]
    public void Constructor_FromSortedCollectionAndDictionary()
    {
        var sorted = Enumerable.Range(0, 1000).Select(i => P(i, i * 2)).ToArray();
        var fromSorted = new IndexableSortedDictionary<int, int>(sorted);
        var fromDictionary = new IndexableSortedDictionary<int, int>(sorted.Reverse().ToDictionary());
        var fromSelf = new IndexableSortedDictionary<int, int>(fromSorted);

        Assert.Equal(sorted, fromSorted);
        Assert.Equal(sorted, fromDictionary);
        Assert.Equal(sorted, fromSelf);
        fromSorted.CheckInvariants();
        fromDictionary.CheckInvariants();
        fromSelf.CheckInvariants();
    }

    [Fact]
    public void Constructor_RejectsNullsAndDuplicates()
    {
        Assert.Throws<ArgumentNullException>("collection", () => new IndexableSortedDictionary<int, int>((IEnumerable<KeyValuePair<int, int>>)null!));
        Assert.Throws<ArgumentNullException>("key", () => new IndexableSortedDictionary<string, int>([P("a", 1), P<string, int>(null!, 2)]));

        var sortedDuplicate = Assert.Throws<ArgumentException>(() => new IndexableSortedDictionary<int, int>([P(1, 1), P(2, 2), P(2, 3)]));
        Assert.Contains("Key: 2", sortedDuplicate.Message);
        var unsortedDuplicate = Assert.Throws<ArgumentException>(() => new IndexableSortedDictionary<int, int>([P(5, 1), P(1, 2), P(5, 3)]));
        Assert.Contains("Key: 5", unsortedDuplicate.Message);
    }

    #endregion

    #region Adding and updating

    [Fact]
    public void Add_KeepsKeysSorted_AndRejectsDuplicates()
    {
        var map = new IndexableSortedDictionary<int, string>();
        foreach (int key in new[] { 5, 1, 4, 2, 3 })
        {
            map.Add(key, "v" + key);
        }

        Assert.Equal([1, 2, 3, 4, 5], map.Keys);
        Assert.Equal("v3", map[3]);
        var e = Assert.Throws<ArgumentException>("key", () => map.Add(3, "again"));
        Assert.Contains("Key: 3", e.Message);
        Assert.Equal("v3", map[3]);
        map.CheckInvariants();
    }

    [Fact]
    public void TryAdd_AddsOnlyNewKeys()
    {
        var map = Tens();

        Assert.True(map.TryAdd(25, "v25"));
        Assert.False(map.TryAdd(20, "other"));
        Assert.Equal("v20", map[20]);
        Assert.Equal(6, map.Count);
        map.CheckInvariants();
    }

    [Fact]
    public void IndexerSet_AddsOrReplaces()
    {
        var map = Tens();

        map[20] = "twenty";
        map[25] = "twenty-five";

        Assert.Equal("twenty", map[20]);
        Assert.Equal("twenty-five", map[25]);
        Assert.Equal([10, 20, 25, 30, 40, 50], map.Keys);
        map.CheckInvariants();
    }

    [Fact]
    public void ReplacingValues_DoesNotInvalidateEnumerators_ButAddingDoes()
    {
        var map = Tens();

        foreach (var entry in map)
        {
            map[entry.Key] = entry.Value + "!";
        }

        for (int i = 0; i < map.Count; i++)
        {
            map.SetValueAtIndex(i, map.GetValueAtIndex(i) + "?");
        }

        Assert.All(map.Values, v => Assert.EndsWith("!?", v));

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var entry in map)
            {
                map[entry.Key + 1] = "new";
            }
        });
    }

    [Fact]
    public void AddRange_LargeBatch_MergesInOnePass()
    {
        var map = Tens(100);

        map.AddRange(Enumerable.Range(0, 500).Select(i => P(i * 10 + 5, "x")).Reverse());

        Assert.Equal(600, map.Count);
        Assert.Equal(Enumerable.Range(1, 100).Select(i => i * 10).Concat(Enumerable.Range(0, 500).Select(i => i * 10 + 5)).Order(), map.Keys);
        map.CheckInvariants();
    }

    [Fact]
    public void AddRange_SmallBatch_AddsOneByOne()
    {
        var map = Tens(1000);

        map.AddRange([P(15, "a"), P(5, "b")]);

        Assert.Equal(1002, map.Count);
        Assert.Equal([5, 10, 15, 20], map.Keys.Take(4));
        map.CheckInvariants();
    }

    [Theory]
    [InlineData(5)]    // merged
    [InlineData(1000)] // one by one
    public void AddRange_DuplicateKey_ThrowsAndLeavesDictionaryUnchanged(int existing)
    {
        var map = Tens(existing);
        var before = map.ToArray();

        Assert.Throws<ArgumentException>(() => map.AddRange([P(15, "new"), P(20, "clash")]));
        Assert.Throws<ArgumentException>(() => map.AddRange([P(15, "new"), P(17, "a"), P(15, "again")]));

        Assert.Equal(before, map);
        map.CheckInvariants();
    }

    [Fact]
    public void AddRange_EmptyOrNull()
    {
        var map = Tens();
        map.AddRange([]);
        Assert.Equal(5, map.Count);
        Assert.Throws<ArgumentNullException>("collection", () => map.AddRange(null!));
    }

    #endregion

    #region Removing

    [Fact]
    public void Remove_RemovesOnlyPresentKeys()
    {
        var map = Tens();

        Assert.True(map.Remove(30));
        Assert.False(map.Remove(30));
        Assert.False(map.Remove(35));
        Assert.True(map.Remove(50, out string? value));
        Assert.Equal("v50", value);
        Assert.False(map.Remove(50, out value));
        Assert.Null(value);
        Assert.Equal([10, 20, 40], map.Keys);
        map.CheckInvariants();
    }

    [Fact]
    public void RemoveAt_RemovesByIndex()
    {
        var map = Tens();

        map.RemoveAt(0);
        map.RemoveAt(3);
        map.RemoveAt(1);

        Assert.Equal([20, 40], map.Keys);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.RemoveAt(2));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.RemoveAt(-1));
        map.CheckInvariants();
    }

    [Fact]
    public void RemoveRange_RemovesByIndexRange()
    {
        var map = Tens(10);

        map.RemoveRange(2, 3);
        Assert.Equal([10, 20, 60, 70, 80, 90, 100], map.Keys);
        map.RemoveRange(5, 2);
        Assert.Equal([10, 20, 60, 70, 80], map.Keys);
        map.RemoveRange(0, 1);
        map.RemoveRange(1, 0);
        Assert.Equal([20, 60, 70, 80], map.Keys);
        map.CheckInvariants();

        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.RemoveRange(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => map.RemoveRange(0, -1));
        Assert.Throws<ArgumentException>(() => map.RemoveRange(2, 3));

        map.RemoveRange(0, map.Count);
        Assert.Empty(map);
        map.CheckInvariants();
    }

    [Fact]
    public void RemoveBetween_RemovesInclusiveKeyRange()
    {
        var map = Tens(10);

        Assert.Equal(3, map.RemoveBetween(25, 50));
        Assert.Equal([10, 20, 60, 70, 80, 90, 100], map.Keys);
        Assert.Equal(0, map.RemoveBetween(61, 69));
        Assert.Equal(2, map.RemoveBetween(90, 1000));
        Assert.Equal(1, map.RemoveBetween(10, 10));
        Assert.Equal([20, 60, 70, 80], map.Keys);
        map.CheckInvariants();

        var e = Assert.Throws<ArgumentException>("lowerKey", () => map.RemoveBetween(5, 4));
        Assert.Contains("upperKey", e.Message);

        Assert.Equal(4, map.RemoveBetween(int.MinValue, int.MaxValue));
        Assert.Empty(map);
        map.CheckInvariants();
    }

    [Fact]
    public void TryRemoveMinAndMax_PopTheEnds()
    {
        var map = Tens(3);

        Assert.True(map.TryRemoveMin(out var first));
        Assert.Equal(P(10, "v10"), first);
        Assert.True(map.TryRemoveMax(out var last));
        Assert.Equal(P(30, "v30"), last);
        map.CheckInvariants();
        Assert.True(map.TryRemoveMax(out last));
        Assert.Equal(P(20, "v20"), last);
        Assert.False(map.TryRemoveMin(out first));
        Assert.Equal(default, first);
        map.CheckInvariants();
    }

    [Fact]
    public void TryRemoveMin_DrainsInOrder()
    {
        var random = new Random(3);
        var map = new IndexableSortedDictionary<int, int>();
        for (int i = 0; i < 2000; i++)
        {
            map[random.Next(10_000)] = i;
        }

        var expected = map.Keys.ToArray();
        var drained = new List<int>();
        while (map.TryRemoveMin(out var entry))
        {
            drained.Add(entry.Key);
            if (drained.Count % 250 == 0)
            {
                map.CheckInvariants();
            }
        }

        Assert.Equal(expected, drained);
        map.CheckInvariants();
    }

    [Fact]
    public void Clear_EmptiesAndAllowsReuse()
    {
        var map = Tens(100);

        map.Clear();
        Assert.Empty(map);
        map.CheckInvariants();

        map.Add(1, "one");
        Assert.Equal("one", map.Min.Value);
        map.CheckInvariants();
    }

    #endregion

    #region Lookup, rank and select

    [Fact]
    public void Lookup_FindsPresentKeysOnly()
    {
        var map = Tens();

        Assert.True(map.ContainsKey(40));
        Assert.False(map.ContainsKey(45));
        Assert.True(map.TryGetValue(40, out string? value));
        Assert.Equal("v40", value);
        Assert.False(map.TryGetValue(45, out value));
        Assert.Null(value);
        var e = Assert.Throws<KeyNotFoundException>(() => map[45]);
        Assert.Contains("'45'", e.Message);
        Assert.True(map.ContainsValue("v20"));
        Assert.False(map.ContainsValue("v25"));
        Assert.Equal(1, map.IndexOfValue("v20"));
        Assert.Equal(-1, map.IndexOfValue("v25"));
    }

    [Fact]
    public void ContainsValue_HandlesNull()
    {
        var map = new IndexableSortedDictionary<int, string?> { [1] = "a", [2] = null };

        Assert.True(map.ContainsValue(null));
        Assert.Equal(1, map.IndexOfValue(null));
    }

    [Fact]
    public void RankAndSelect_AgreeWithSortedOrder()
    {
        var map = Tens();

        Assert.Equal(0, map.IndexOfKey(10));
        Assert.Equal(4, map.IndexOfKey(50));
        Assert.Equal(-1, map.IndexOfKey(35));

        Assert.Equal(0, map.LowerBound(5));
        Assert.Equal(0, map.LowerBound(10));
        Assert.Equal(1, map.UpperBound(10));
        Assert.Equal(3, map.LowerBound(35));
        Assert.Equal(3, map.UpperBound(35));
        Assert.Equal(5, map.LowerBound(55));

        Assert.Equal(P(30, "v30"), map.GetAt(2));
        Assert.Equal(30, map.GetKeyAtIndex(2));
        Assert.Equal("v30", map.GetValueAtIndex(2));
        Assert.Equal(P(50, "v50"), ((IReadOnlyList<KeyValuePair<int, string>>)map)[4]);

        map.SetValueAtIndex(2, "thirty");
        Assert.Equal("thirty", map[30]);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.GetAt(5));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.GetKeyAtIndex(-1));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.GetValueAtIndex(5));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.SetValueAtIndex(5, "x"));
    }

    [Fact]
    public void Linq_UsesIndexedAccess()
    {
        var map = Tens();

        Assert.Equal(P(40, "v40"), map.ElementAt(3));
        Assert.Equal(50, map.Keys.ElementAt(4));
        Assert.Equal("v20", map.Values.ElementAt(1));
    }

    #endregion

    #region Navigation

    [Fact]
    public void FirstAndLast_AreTheEnds()
    {
        var map = Tens();

        Assert.Equal(P(10, "v10"), map.Min);
        Assert.Equal(P(50, "v50"), map.Max);
        Assert.True(map.TryGetMin(out var first));
        Assert.Equal(P(10, "v10"), first);
        Assert.True(map.TryGetMax(out var last));
        Assert.Equal(P(50, "v50"), last);
        Assert.Equal(default, new IndexableSortedDictionary<int, int>().Min);
        Assert.Equal(default, new IndexableSortedDictionary<int, int>().Max);
    }

    [Theory]
    [InlineData(5, null, 10, null, 10)]
    [InlineData(10, 10, 10, null, 20)]
    [InlineData(25, 20, 30, 20, 30)]
    [InlineData(30, 30, 30, 20, 40)]
    [InlineData(50, 50, 50, 40, null)]
    [InlineData(55, 50, null, 50, null)]
    public void Neighbours_FloorCeilingPredecessorSuccessor(int key, int? floor, int? ceiling, int? predecessor, int? successor)
    {
        var map = Tens();

        Check(map.TryGetFloor(key, out var f), f, floor);
        Check(map.TryGetCeiling(key, out var c), c, ceiling);
        Check(map.TryGetPredecessor(key, out var p), p, predecessor);
        Check(map.TryGetSuccessor(key, out var s), s, successor);

        static void Check(bool found, KeyValuePair<int, string> entry, int? expected)
        {
            Assert.Equal(expected.HasValue, found);
            Assert.Equal(expected.HasValue ? P(expected.Value, "v" + expected.Value) : default, entry);
        }
    }

    #endregion

    #region Ranges and enumeration

    [Fact]
    public void EnumerateBetween_IsInclusiveAndCounts()
    {
        var map = Tens(10);

        Assert.Equal([30, 40, 50], KeysOf(map.EnumerateBetween(30, 50)));
        Assert.Equal([30, 40, 50], KeysOf(map.EnumerateBetween(25, 55)));
        Assert.Empty(map.EnumerateBetween(31, 39));
        Assert.Equal([10], KeysOf(map.EnumerateBetween(int.MinValue, 10)));
        Assert.Equal(3, map.EnumerateBetween(25, 55).Count);
        Assert.Equal(3, map.CountBetween(25, 55));
        Assert.Equal(10, map.CountBetween(int.MinValue, int.MaxValue));
        Assert.Equal(0, map.CountBetween(101, 200));

        Assert.Throws<ArgumentException>("lowerKey", () => map.EnumerateBetween(2, 1));
        Assert.Throws<ArgumentException>("lowerKey", () => map.CountBetween(2, 1));
    }

    [Fact]
    public void EnumerateRange_ReturnsAPageByIndex()
    {
        var map = Tens(10);

        Assert.Equal([40, 50, 60], KeysOf(map.EnumerateRange(3, 3)));
        Assert.Equal(3, map.EnumerateRange(3, 3).Count);
        Assert.Equal([100], KeysOf(map.EnumerateRange(9, 1)));
        Assert.Empty(map.EnumerateRange(10, 0));
        Assert.Equal(map, map.EnumerateRange(0, 10));

        Assert.Throws<ArgumentOutOfRangeException>("index", () => map.EnumerateRange(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => map.EnumerateRange(0, -1));
        Assert.Throws<ArgumentException>(() => map.EnumerateRange(8, 3));
    }

    [Fact]
    public void Ranges_ThrowIfEnumeratedAfterAStructuralChange()
    {
        var map = Tens(10);
        var between = map.EnumerateBetween(20, 60);
        var range = map.EnumerateRange(1, 4);
        var reverse = map.Reverse();

        map[25] = "new";

        Assert.Throws<InvalidOperationException>(() => between.First());
        Assert.Throws<InvalidOperationException>(() => range.First());
        Assert.Throws<InvalidOperationException>(() => reverse.First());
    }

    [Fact]
    public void Reverse_IteratesFromLargestKey()
    {
        var map = Tens();

        Assert.Equal([50, 40, 30, 20, 10], KeysOf(map.Reverse()));
        Assert.Equal(["v50", "v40", "v30", "v20", "v10"], map.Reverse().Select(e => e.Value));
    }

    [Fact]
    public void Enumerator_ResetAndCurrent()
    {
        var map = Tens(3);

        IEnumerator enumerator = ((IEnumerable)map).GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(P(10, "v10"), enumerator.Current);
        Assert.True(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(P(10, "v10"), enumerator.Current);
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        Assert.Equal(default(KeyValuePair<int, string>), enumerator.Current);

        IEnumerator reverse = ((IEnumerable)map.Reverse()).GetEnumerator();
        Assert.True(reverse.MoveNext());
        reverse.Reset();
        Assert.True(reverse.MoveNext());
        Assert.Equal(P(30, "v30"), reverse.Current);

        map.Remove(20);
        Assert.Throws<InvalidOperationException>(() => enumerator.Reset());
        Assert.Throws<InvalidOperationException>(() => reverse.Reset());
        ((IDisposable)enumerator).Dispose();
    }

    [Fact]
    public void NonGenericEnumeration_YieldsTheSameItems()
    {
        var map = Tens(3);

        Assert.Equal([P(10, "v10"), P(20, "v20"), P(30, "v30")], ((IEnumerable)map).Cast<KeyValuePair<int, string>>());
        Assert.Equal([P(20, "v20"), P(30, "v30")], ((IEnumerable)map.EnumerateRange(1, 2)).Cast<KeyValuePair<int, string>>());
        Assert.Equal([P(30, "v30"), P(20, "v20"), P(10, "v10")], ((IEnumerable)map.Reverse()).Cast<KeyValuePair<int, string>>());
        Assert.Equal([10, 20, 30], ((IEnumerable)map.Keys).Cast<int>());
        Assert.Equal(["v10", "v20", "v30"], ((IEnumerable)map.Values).Cast<string>());
    }

    #endregion

    #region Interfaces

    [Fact]
    public void ICollectionOfPairs_ComparesValues()
    {
        ICollection<KeyValuePair<int, string>> collection = Tens();

        Assert.False(collection.IsReadOnly);
        Assert.Contains(P(20, "v20"), collection);
        Assert.DoesNotContain(P(20, "other"), collection);
        Assert.DoesNotContain(P(25, "v25"), collection);
        Assert.False(collection.Remove(P(20, "other")));
        Assert.False(collection.Remove(P(25, "v25")));
        Assert.True(collection.Remove(P(20, "v20")));
        collection.Add(P(25, "v25"));
        Assert.Throws<ArgumentException>(() => collection.Add(P(25, "v25")));
        Assert.Equal([10, 25, 30, 40, 50], collection.Select(e => e.Key));
        Assert.False(new IndexableSortedDictionary<int, string>().AsCollection().Remove(P(1, "x")));
    }

    [Fact]
    public void CopyTo_CopiesInKeyOrderAndValidates()
    {
        var map = Tens(3);
        var array = new KeyValuePair<int, string>[5];

        map.CopyTo(array, 1);

        Assert.Equal([default, P(10, "v10"), P(20, "v20"), P(30, "v30"), default], array);
        Assert.Throws<ArgumentNullException>("array", () => map.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => map.CopyTo(array, -1));
        Assert.Throws<ArgumentException>("array", () => map.CopyTo(array, 3));
    }

    [Fact]
    public void Interfaces_ExposeTheSameData()
    {
        var map = Tens(3);
        IDictionary<int, string> dictionary = map;
        IReadOnlyDictionary<int, string> readOnly = map;
        IReadOnlyList<KeyValuePair<int, string>> list = map;

        Assert.Equal([10, 20, 30], dictionary.Keys);
        Assert.Equal(["v10", "v20", "v30"], dictionary.Values);
        Assert.Equal([10, 20, 30], readOnly.Keys);
        Assert.Equal(["v10", "v20", "v30"], readOnly.Values);
        Assert.Equal(3, list.Count);
        Assert.Equal(P(20, "v20"), list[1]);
        Assert.Equal("v20", readOnly.GetValueOrDefault(20));
        Assert.Null(readOnly.GetValueOrDefault(25));
    }

    [Fact]
    public void NullKeys_AreRejectedEverywhere()
    {
        var map = new IndexableSortedDictionary<string, int> { ["a"] = 1 };
        string nullKey = null!;

        Assert.Throws<ArgumentNullException>("key", () => map[nullKey]);
        Assert.Throws<ArgumentNullException>("key", () => map[nullKey] = 1);
        Assert.Throws<ArgumentNullException>("key", () => map.Add(nullKey, 1));
        Assert.Throws<ArgumentNullException>("key", () => map.TryAdd(nullKey, 1));
        Assert.Throws<ArgumentNullException>("key", () => map.Remove(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.Remove(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.AsCollection().Remove(P(nullKey, 1)));
        Assert.Throws<ArgumentNullException>("key", () => map.AsCollection().Contains(P(nullKey, 1)));
        Assert.Throws<ArgumentNullException>("key", () => map.ContainsKey(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.TryGetValue(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.IndexOfKey(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.LowerBound(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.UpperBound(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.TryGetFloor(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.TryGetCeiling(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.TryGetPredecessor(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.TryGetSuccessor(nullKey, out _));
        Assert.Throws<ArgumentNullException>("key", () => map.Keys.Contains(nullKey));
        Assert.Throws<ArgumentNullException>("key", () => map.AddRange([P(nullKey, 1)]));
        Assert.Throws<ArgumentNullException>("lowerKey", () => map.CountBetween(nullKey, "z"));
        Assert.Throws<ArgumentNullException>("upperKey", () => map.EnumerateBetween("a", nullKey));
        Assert.Throws<ArgumentNullException>("lowerKey", () => map.RemoveBetween(nullKey, "z"));
        Assert.Throws<ArgumentNullException>("key", () => IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(map, nullKey));
        Assert.Throws<ArgumentNullException>("key", () => IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(map, nullKey, out _));
        Assert.Single(map);
        map.CheckInvariants();
    }

    #endregion

    #region Keys and Values views

    [Fact]
    public void Keys_IsALiveIndexableView()
    {
        var map = Tens(3);
        var keys = map.Keys;

        Assert.Same(keys, map.Keys);
        map.Add(15, "v15");
        Assert.Equal([10, 15, 20, 30], keys);
        Assert.Equal(4, keys.Count);
        Assert.Equal(15, keys[1]);
        bool hit = keys.Contains(30), miss = keys.Contains(35); // the view's own O(log n) Contains
        Assert.True(hit);
        Assert.False(miss);
        Assert.Equal(2, keys.IndexOf(20));
        Assert.Equal(-1, keys.IndexOf(25));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => keys[4]);

        var array = new int[6];
        keys.CopyTo(array, 2);
        Assert.Equal([0, 0, 10, 15, 20, 30], array);
        Assert.Throws<ArgumentException>("array", () => keys.CopyTo(array, 3));
    }

    [Fact]
    public void Keys_RejectsChanges()
    {
        IList<int> keys = Tens(3).Keys;

        Assert.True(keys.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => keys.Add(1));
        Assert.Throws<NotSupportedException>(() => keys.Remove(10));
        Assert.Throws<NotSupportedException>(() => keys.Clear());
        Assert.Throws<NotSupportedException>(() => keys.Insert(0, 1));
        Assert.Throws<NotSupportedException>(() => keys.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => keys[0] = 1);
        Assert.Equal(20, keys[1]);
    }

    [Fact]
    public void Values_IsALiveIndexableView()
    {
        var map = Tens(3);
        var values = map.Values;

        Assert.Same(values, map.Values);
        map[20] = "twenty";
        Assert.Equal(["v10", "twenty", "v30"], values);
        Assert.Equal(3, values.Count);
        Assert.Equal("v30", values[2]);
        bool hit = values.Contains("twenty"), miss = values.Contains("v20");
        Assert.True(hit);
        Assert.False(miss);
        Assert.Equal(1, values.IndexOf("twenty"));
        Assert.Equal(-1, values.IndexOf("v20"));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => values[3]);

        var array = new string[4];
        values.CopyTo(array, 1);
        Assert.Null(array[0]);
        Assert.Equal(["v10", "twenty", "v30"], array[1..]);
        Assert.Throws<ArgumentNullException>("array", () => values.CopyTo(null!, 0));
    }

    [Fact]
    public void Values_RejectsChanges()
    {
        IList<string> values = Tens(3).Values;

        Assert.True(values.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => values.Add("x"));
        Assert.Throws<NotSupportedException>(() => values.Remove("v10"));
        Assert.Throws<NotSupportedException>(() => values.Clear());
        Assert.Throws<NotSupportedException>(() => values.Insert(0, "x"));
        Assert.Throws<NotSupportedException>(() => values.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => values[0] = "x");
        Assert.Equal("v20", values[1]);
    }

    [Fact]
    public void ViewEnumerators_ResetAndDetectChanges()
    {
        var map = Tens(3);

        IEnumerator<int> keys = ((IEnumerable<int>)map.Keys).GetEnumerator();
        Assert.True(keys.MoveNext());
        Assert.True(keys.MoveNext());
        Assert.Equal(20, keys.Current);
        keys.Reset();
        Assert.True(keys.MoveNext());
        Assert.Equal(10, keys.Current);
        Assert.Equal(10, ((IEnumerator)keys).Current);

        IEnumerator<string> values = ((IEnumerable<string>)map.Values).GetEnumerator();
        Assert.True(values.MoveNext());
        Assert.True(values.MoveNext());
        values.Reset();
        Assert.True(values.MoveNext());
        Assert.Equal("v10", values.Current);
        Assert.Equal("v10", ((IEnumerator)values).Current);

        map.Remove(10);
        Assert.Throws<InvalidOperationException>(() => keys.MoveNext());
        Assert.Throws<InvalidOperationException>(() => values.MoveNext());
        keys.Dispose();
        values.Dispose();
    }

    #endregion

    #region By-reference access

    [Fact]
    public void GetValueRefOrNullRef_UpdatesInPlaceOrReturnsNullRef()
    {
        var map = new IndexableSortedDictionary<int, int> { [1] = 10, [2] = 20 };

        ref int value = ref IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(map, 2);
        value += 5;
        Assert.Equal(25, map[2]);

        Assert.True(Unsafe.IsNullRef(ref IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(map, 3)));
        Assert.True(Unsafe.IsNullRef(ref IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(new IndexableSortedDictionary<int, int>(), 3)));
    }

    [Fact]
    public void GetValueRefOrAddDefault_CountsWithOneSearch()
    {
        var counts = new IndexableSortedDictionary<string, int>(StringComparer.Ordinal);
        string[] words = ["b", "a", "b", "c", "b", "a"];
        var existed = new List<bool>();

        foreach (string word in words)
        {
            ref int count = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(counts, word, out bool exists);
            existed.Add(exists);
            count++;
        }

        Assert.Equal([P("a", 2), P("b", 3), P("c", 1)], counts);
        Assert.Equal([false, false, true, false, true, true], existed);
        counts.CheckInvariants();
    }

    [Fact]
    public void References_SurviveOtherChanges()
    {
        var map = Tens(100);
        ref string value = ref IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(map, 500);

        map.RemoveBetween(10, 490);
        map.AddRange(Enumerable.Range(0, 300).Select(i => P(i * 10 + 5, "x")));
        value = "still here";

        Assert.Equal("still here", map[500]);
    }

    [Fact]
    public void GetValueRefAtIndex_ReachesTheValue()
    {
        var map = Tens(3);

        IndexableSortedDictionaryMarshal.GetValueRefAtIndex(map, 1) = "changed";

        Assert.Equal("changed", map[20]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => IndexableSortedDictionaryMarshal.GetValueRefAtIndex(map, 3));
    }

    [Fact]
    public void Marshal_RejectsNullDictionary()
    {
        IndexableSortedDictionary<int, int> none = null!;

        Assert.Throws<ArgumentNullException>("dictionary", () => IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(none, 1));
        Assert.Throws<ArgumentNullException>("dictionary", () => IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(none, 1, out _));
        Assert.Throws<ArgumentNullException>("dictionary", () => IndexableSortedDictionaryMarshal.GetValueRefAtIndex(none, 0));
    }

    #endregion

    #region Debugger support

    [Fact]
    public void DebugViews_ShowEntriesKeysAndValues()
    {
        var map = Tens(2);

        var items = new DictionaryDebugView<int, string>(map).Items;
        Assert.Equal([10, 20], items.Select(i => i.Key));
        Assert.Equal(["v10", "v20"], items.Select(i => i.Value));
        Assert.Equal([10, 20], new DictionaryKeyCollectionDebugView<int, string>(map.Keys).Items);
        Assert.Equal(["v10", "v20"], new DictionaryValueCollectionDebugView<int, string>(map.Values).Items);
        Assert.Throws<ArgumentNullException>(() => new DictionaryDebugView<int, string>(null!));
        Assert.Throws<ArgumentNullException>(() => new DictionaryKeyCollectionDebugView<int, string>(null!));
        Assert.Throws<ArgumentNullException>(() => new DictionaryValueCollectionDebugView<int, string>(null!));
    }

    #endregion

    [Fact]
    public void LargeDictionary_RankAndSelectAreConsistent()
    {
        var random = new Random(7);
        var map = new IndexableSortedDictionary<int, int>();
        for (int i = 0; i < 100_000; i++)
        {
            map[random.Next()] = i;
        }

        map.CheckInvariants();
        int[] keys = [.. map.Keys];
        Assert.True(keys.AsSpan().SequenceEqual([.. keys.Order()]));

        for (int i = 0; i < keys.Length; i += 97)
        {
            Assert.Equal(keys[i], map.GetKeyAtIndex(i));
            Assert.Equal(i, map.IndexOfKey(keys[i]));
        }
    }
}

internal static class CollectionTestExtensions
{
    public static ICollection<KeyValuePair<TKey, TValue>> AsCollection<TKey, TValue>(this IndexableSortedDictionary<TKey, TValue> map)
        where TKey : notnull => map;
}
