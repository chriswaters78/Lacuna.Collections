using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;

namespace Lacuna.Collections.Tests;

public class LockFreeDictionaryTests
{
    // ---- Construction ----

    [Fact]
    public void Constructors_ValidateArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeDictionary<int, int>(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeDictionary<int, int>((1 << 29) + 1));
        Assert.Throws<ArgumentNullException>(() => new LockFreeDictionary<int, int>((IEnumerable<KeyValuePair<int, int>>)null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeDictionary<int, int>(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeDictionary<int, int>(-2, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LockFreeDictionary<int, int>(0, [], null));
        _ = new LockFreeDictionary<int, int>(-1, 10);
        _ = new LockFreeDictionary<int, int>(64, 10, EqualityComparer<int>.Default);
    }

    [Fact]
    public void FromCollection_AddsEveryPair_AndRefusesDuplicatesAndNullKeys()
    {
        var dictionary = new LockFreeDictionary<string, int>([new("a", 1), new("B", 2)], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, dictionary.Count);
        Assert.Equal(2, dictionary["b"]);
        dictionary.CheckInvariants();

        Assert.Throws<ArgumentException>(() => new LockFreeDictionary<string, int>([new("a", 1), new("A", 2)], StringComparer.OrdinalIgnoreCase));
        Assert.Throws<ArgumentNullException>(() => new LockFreeDictionary<string, int>([new(null!, 1)]));
        Assert.Single(new LockFreeDictionary<int, int>(4, [new(1, 1)], null));
    }

    [Fact]
    public void Comparer_IsTheOneGiven_OrTheDefault()
    {
        Assert.Same(EqualityComparer<int>.Default, new LockFreeDictionary<int, int>().Comparer);
        Assert.Same(EqualityComparer<string>.Default, new LockFreeDictionary<string, int>().Comparer);
        Assert.Same(StringComparer.Ordinal, new LockFreeDictionary<string, int>(StringComparer.Ordinal).Comparer);
    }

    // ---- Basic operations ----

    [Fact]
    public void TryAddTryGetValueTryRemove_AnswerAsADictionary()
    {
        var dictionary = new LockFreeDictionary<int, string>();
        Assert.True(dictionary.IsEmpty);
        Assert.True(dictionary.TryAdd(1, "one"));
        Assert.False(dictionary.TryAdd(1, "uno"));
        Assert.Equal("one", dictionary[1]);
        Assert.True(dictionary.ContainsKey(1));
        Assert.False(dictionary.ContainsKey(2));
        Assert.False(dictionary.TryGetValue(2, out _));
        Assert.Single(dictionary);
        Assert.False(dictionary.IsEmpty);

        Assert.False(dictionary.TryRemove(2, out _));
        Assert.True(dictionary.TryRemove(1, out string? removed));
        Assert.Equal("one", removed);
        Assert.False(dictionary.TryRemove(1, out removed));
        Assert.Null(removed);
        Assert.Empty(dictionary);
        Assert.True(dictionary.TryAdd(1, "again"));   // revives the removed entry
        Assert.Equal("again", dictionary[1]);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Indexer_AddsOrReplaces_AndThrowsForAnAbsentKey()
    {
        var dictionary = new LockFreeDictionary<string, int>();
        dictionary["a"] = 1;
        dictionary["a"] = 2;
        dictionary["b"] = 3;
        Assert.Equal(2, dictionary["a"]);
        Assert.Equal(2, dictionary.Count);
        KeyNotFoundException e = Assert.Throws<KeyNotFoundException>(() => dictionary["c"]);
        Assert.Contains("'c'", e.Message, StringComparison.Ordinal);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void NullKeys_AreRefused()
    {
        var dictionary = new LockFreeDictionary<string, int>();
        Assert.Throws<ArgumentNullException>(() => dictionary.TryAdd(null!, 1));
        Assert.Throws<ArgumentNullException>(() => dictionary.TryGetValue(null!, out _));
        Assert.Throws<ArgumentNullException>(() => dictionary.ContainsKey(null!));
        Assert.Throws<ArgumentNullException>(() => dictionary.TryRemove(null!, out _));
        Assert.Throws<ArgumentNullException>(() => dictionary.TryRemove(new KeyValuePair<string, int>(null!, 1)));
        Assert.Throws<ArgumentNullException>(() => dictionary.TryUpdate(null!, 1, 2));
        Assert.Throws<ArgumentNullException>(() => dictionary[null!] = 1);
        Assert.Throws<ArgumentNullException>(() => dictionary[null!]);
        Assert.Throws<ArgumentNullException>(() => dictionary.GetOrAdd(null!, 1));
        Assert.Throws<ArgumentNullException>(() => dictionary.GetOrAdd(null!, _ => 1));
        Assert.Throws<ArgumentNullException>(() => dictionary.AddOrUpdate(null!, 1, (_, v) => v));
        Assert.Throws<ArgumentNullException>(() => dictionary.GetOrAdd("a", (Func<string, int>)null!));
        Assert.Throws<ArgumentNullException>(() => dictionary.AddOrUpdate("a", 1, null!));
        Assert.Throws<ArgumentNullException>(() => dictionary.AddOrUpdate("a", null!, (_, v) => v));
        Assert.Throws<ArgumentNullException>(() => dictionary.AddOrUpdate("a", null!, (_, v, _) => v, 0));
        Assert.Empty(dictionary);
    }

    [Fact]
    public void TryUpdate_ReplacesOnlyAnEqualValue()
    {
        var dictionary = new LockFreeDictionary<int, string>();
        Assert.False(dictionary.TryUpdate(1, "x", "y"));
        Assert.False(dictionary.ContainsKey(1));
        dictionary[1] = "a";
        Assert.False(dictionary.TryUpdate(1, "b", "z"));
        Assert.True(dictionary.TryUpdate(1, "b", new string(['a'])));   // equal, not the same instance
        Assert.Equal("b", dictionary[1]);
        dictionary.TryRemove(1, out _);
        Assert.False(dictionary.TryUpdate(1, "c", "b"));
        Assert.False(dictionary.TryUpdate(1, "c", null!));
        dictionary.CheckInvariants();
    }

    [Fact]
    public void TryRemovePair_RemovesOnlyAnEqualValue()
    {
        var dictionary = new LockFreeDictionary<int, int> { [1] = 10 };
        Assert.False(dictionary.TryRemove(new KeyValuePair<int, int>(1, 11)));
        Assert.True(dictionary.ContainsKey(1));
        Assert.True(dictionary.TryRemove(new KeyValuePair<int, int>(1, 10)));
        Assert.False(dictionary.TryRemove(new KeyValuePair<int, int>(1, 10)));
        Assert.Empty(dictionary);
    }

    [Fact]
    public void GetOrAdd_AddsOnce_AndCallsTheFactoryOnlyForAnAbsentKey()
    {
        var dictionary = new LockFreeDictionary<int, string>();
        int calls = 0;
        Assert.Equal("1", dictionary.GetOrAdd(1, k => { calls++; return k.ToString(); }));
        Assert.Equal("1", dictionary.GetOrAdd(1, k => { calls++; return "other"; }));
        Assert.Equal(1, calls);
        Assert.Equal("1", dictionary.GetOrAdd(1, "value"));
        Assert.Equal("2", dictionary.GetOrAdd(2, "2"));
        Assert.Equal("3!", dictionary.GetOrAdd(3, (k, suffix) => k + suffix, "!"));
        Assert.Equal("3!", dictionary.GetOrAdd(3, (_, _) => throw new InvalidOperationException(), "?"));
        Assert.Equal(3, dictionary.Count);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void AddOrUpdate_AddsOrAppliesTheFactory()
    {
        var dictionary = new LockFreeDictionary<string, int>();
        Assert.Equal(1, dictionary.AddOrUpdate("a", 1, (_, v) => v + 1));
        Assert.Equal(2, dictionary.AddOrUpdate("a", 1, (_, v) => v + 1));
        Assert.Equal(5, dictionary.AddOrUpdate("b", k => 5, (_, v) => v * 10));
        Assert.Equal(50, dictionary.AddOrUpdate("b", k => 5, (_, v) => v * 10));
        Assert.Equal(7, dictionary.AddOrUpdate("c", (_, arg) => arg, (_, v, arg) => v + arg, 7));
        Assert.Equal(14, dictionary.AddOrUpdate("c", (_, arg) => arg, (_, v, arg) => v + arg, 7));
        dictionary.TryRemove("a", out _);
        Assert.Equal(1, dictionary.AddOrUpdate("a", 1, (_, v) => v + 1));   // removed, so added again
        Assert.Equal(3, dictionary.Count);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void FactoryExceptions_LeaveTheDictionaryUnchanged()
    {
        var dictionary = new LockFreeDictionary<int, int> { [1] = 1 };
        Assert.Throws<InvalidOperationException>(() => dictionary.AddOrUpdate(1, 0, (_, _) => throw new InvalidOperationException()));
        Assert.Throws<InvalidOperationException>(() => dictionary.AddOrUpdate(2, _ => throw new InvalidOperationException(), (_, v) => v));
        Assert.Throws<InvalidOperationException>(() => dictionary.GetOrAdd(3, _ => throw new InvalidOperationException()));
        Assert.Equal(1, dictionary[1]);
        Assert.Single(dictionary);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void AddOrUpdate_CallsTheUpdateFactoryAgain_WhenTheValueChangedUnderIt()
    {
        var dictionary = new LockFreeDictionary<int, int> { [1] = 1 };
        var seen = new List<int>();
        int result = dictionary.AddOrUpdate(1, 0, (key, value) =>
        {
            seen.Add(value);
            if (seen.Count == 1)
            {
                dictionary[key] = 100;   // another "thread" writes between the read and the write
            }

            return value + 1;
        });

        Assert.Equal([1, 100], seen);
        Assert.Equal(101, result);
        Assert.Equal(101, dictionary[1]);
    }

    [Fact]
    public void AddOrUpdate_AddsAgain_WhenTheKeyWasRemovedUnderIt()
    {
        var dictionary = new LockFreeDictionary<int, int> { [1] = 1 };
        int adds = 0;
        int result = dictionary.AddOrUpdate(
            1,
            _ => ++adds * 1_000,
            (key, value) =>
            {
                dictionary.TryRemove(key, out _);
                return value + 1;
            });

        Assert.Equal(1_000, result);
        Assert.Equal(1_000, dictionary[1]);
        Assert.Equal(1, adds);
    }

    [Fact]
    public void ValuesSurviveGrowth_AndRemovedKeysDont()
    {
        var dictionary = new LockFreeDictionary<int, long>();
        for (int i = 0; i < 50_000; i++)
        {
            Assert.True(dictionary.TryAdd(i, i * 3L));
            if (i % 3 == 0)
            {
                Assert.True(dictionary.TryRemove(i, out long value));
                Assert.Equal(i * 3L, value);
            }
        }

        for (int i = 0; i < 50_000; i++)
        {
            Assert.Equal(i % 3 != 0, dictionary.TryGetValue(i, out long value));
            Assert.Equal(i % 3 != 0 ? i * 3L : 0, value);
        }

        Assert.Equal(50_000 - 16_667, dictionary.Count);
        dictionary.CheckInvariants();
    }

    /// <summary>
    /// Writes that can't add a key, on one whose probe path is as full as it may be. With values packed into the state, and
    /// not. <c>AddOrUpdate</c> then has to find the key absent, and grow to add it.
    /// </summary>
    [Fact]
    public void WritesToAnAbsentKey_AtTheReprobeLimit_DoNotGrowTheTable()
    {
        WriteToAnAbsentKeyAtTheReprobeLimit(key => key * 3);
        WriteToAnAbsentKeyAtTheReprobeLimit(key => (long)key << 33);
    }

    private static void WriteToAnAbsentKeyAtTheReprobeLimit<TValue>(Func<int, TValue> valueOf)
    {
        const int Absent = -1_001;
        var dictionary = new LockFreeDictionary<int, TValue>(HashCluster.Capacity, new HashCluster.Comparer());
        int[] keys = [.. HashCluster.OldKeys, -HashCluster.ReprobeLimit];
        Assert.All(keys, key => Assert.True(dictionary.TryAdd(key, valueOf(key))));

        Assert.False(dictionary.TryRemove(Absent, out _));
        Assert.False(dictionary.TryUpdate(Absent, valueOf(1), valueOf(2)));
        Assert.Equal(1, dictionary.TableChainLength());
        Assert.Equal(keys.Length, dictionary.Count);
        dictionary.CheckInvariants();

        Assert.Equal(valueOf(1), dictionary.AddOrUpdate(Absent, valueOf(1), (_, _) => valueOf(2)));
        Assert.Equal(valueOf(1), dictionary[Absent]);
        Assert.Equal(2, dictionary.TableChainLength());
        Assert.All(keys, key => Assert.Equal(valueOf(key), dictionary[key]));
        dictionary.CheckInvariants();
    }

    [Fact]
    public void KeysWithOneHashCode_AllFit_ByGrowingAtTheReprobeLimit()
    {
        var dictionary = new LockFreeDictionary<int, int>(new ConstantHashComparer());
        for (int i = 0; i < 200; i++)
        {
            Assert.True(dictionary.TryAdd(i, -i));
        }

        for (int i = 0; i < 200; i++)
        {
            Assert.Equal(-i, dictionary[i]);
        }

        Assert.Equal(200, dictionary.Count);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Tombstones_AreClearedBySameSizeCopies()
    {
        var dictionary = new LockFreeDictionary<int, int>();
        for (int i = 0; i < 100_000; i++)
        {
            Assert.True(dictionary.TryAdd(i, i));
            Assert.True(dictionary.TryRemove(i, out _));
        }

        Assert.True(dictionary.ProbeStatistics().Length <= 16, $"The table grew to {dictionary.ProbeStatistics().Length} slots holding no keys.");
        Assert.Empty(dictionary);
        dictionary.CheckInvariants();
    }

    /// <summary>
    /// A copy that places an entry in a table whose probe path is already full moves it on to a table after that, from
    /// inside the copy (see <see cref="HashCluster"/>), with its value: packed (<c>int</c>) and boxed (<c>long</c>).
    /// </summary>
    [Fact]
    public void Migration_ThatOverrunsTheReprobeLimit_WhilePlacing_MovesTheEntryOn()
    {
        OverrunTheReprobeLimit(key => key * 3);
        OverrunTheReprobeLimit(key => (long)key << 33);
    }

    private static void OverrunTheReprobeLimit<TValue>(Func<int, TValue> valueOf)
    {
        var dictionary = new LockFreeDictionary<int, TValue>(HashCluster.Capacity, new HashCluster.Comparer());
        Assert.Equal(HashCluster.Length, dictionary.ProbeStatistics().Length);
        foreach (int key in HashCluster.OldKeys)
        {
            Assert.True(dictionary.TryAdd(key, valueOf(key)));
        }

        dictionary.BeginMigration(grow: false);
        foreach (int key in HashCluster.NewKeys)
        {
            Assert.True(dictionary.TryAdd(key, valueOf(key)));
            dictionary.CheckInvariants();
        }

        Assert.Equal(2, dictionary.TableChainLength());
        int[] all = [.. HashCluster.OldKeys, .. HashCluster.NewKeys];
        Assert.Equal(all.Length, dictionary.Count);
        Assert.All(all, key => Assert.Equal(valueOf(key), dictionary[key]));

        // The moved-on entries are shared: updating one is seen through every table.
        int last = -HashCluster.ReprobeLimit + 1;
        Assert.True(dictionary.TryUpdate(last, valueOf(1), valueOf(last)));
        Assert.Equal(valueOf(1), dictionary[last]);
        dictionary.CheckInvariants();

        for (int i = 0; i < 40; i++)
        {
            dictionary[i] = valueOf(i);
        }

        Assert.Equal(1, dictionary.TableChainLength());
        Assert.Equal(all.Length + 40, dictionary.Count);
        Assert.Equal(valueOf(1), dictionary[last]);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Migration_LeftPartWay_AnswersCorrectly_AndWritesInPlace()
    {
        var dictionary = new LockFreeDictionary<int, int>(3_000);   // 8,192 slots: 8 chunks
        for (int i = 0; i < 2_000; i += 2)
        {
            dictionary[i] = i;
        }

        dictionary.BeginMigration(grow: true);
        for (int i = 0; i < 8_192; i += 3)
        {
            dictionary.CopySlot(i);
        }

        Assert.Equal(2, dictionary.TableChainLength());
        for (int i = 0; i < 2_000; i++)
        {
            Assert.Equal(i % 2 == 0, dictionary.TryGetValue(i, out int value));
            Assert.Equal(i % 2 == 0 ? i : 0, value);
        }

        Assert.Equal(1_000, dictionary.ToArray().Length);
        dictionary.CheckInvariants();

        // Updating a key mid-migration updates its shared entry, whichever table the writer found it in.
        Assert.True(dictionary.TryUpdate(0, -1, 0));
        Assert.Equal(-1, dictionary[0]);

        // Writes help: after enough of them every chunk is copied and the root moves on.
        for (int i = 1; i < 40; i += 2)
        {
            Assert.True(dictionary.TryAdd(i, i));
        }

        Assert.Equal(1, dictionary.TableChainLength());
        Assert.Equal(1_020, dictionary.Count);
        Assert.Equal(-1, dictionary[0]);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Clear_RemovesEverything_AndShrinksToTheStartingSize()
    {
        var dictionary = new LockFreeDictionary<int, int>(100);
        int start = dictionary.ProbeStatistics().Length;
        for (int i = 0; i < 10_000; i++)
        {
            dictionary[i] = i;
        }

        dictionary.Clear();
        Assert.Empty(dictionary);
        Assert.True(dictionary.IsEmpty);
        Assert.Equal(start, dictionary.ProbeStatistics().Length);
        Assert.False(dictionary.ContainsKey(5));
        dictionary[5] = 50;
        Assert.Equal(50, dictionary[5]);
        dictionary.CheckInvariants();
    }

    // ---- Alternate lookup ----

    [Fact]
    public void AlternateLookup_ByDefaultStringComparer_TakesSpans()
    {
        var dictionary = new LockFreeDictionary<string, int>();
        LockFreeDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lookup = dictionary.GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.Same(dictionary, lookup.Dictionary);

        Assert.True(lookup.TryAdd("apple".AsSpan(), 1));
        Assert.False(lookup.TryAdd("apple", 2));
        Assert.Equal(1, dictionary["apple"]);
        Assert.True(lookup.ContainsKey("apple pie".AsSpan(0, 5)));
        Assert.True(lookup.TryGetValue("apple", out int value));
        Assert.Equal(1, value);
        Assert.True(lookup.TryGetValue("apple", out string? actual, out value));
        Assert.Equal("apple", actual);
        lookup["apple"] = 3;
        lookup["pear"] = 4;
        Assert.Equal(3, lookup["apple"]);
        Assert.Equal(4, dictionary["pear"]);
        Assert.Throws<KeyNotFoundException>(() => dictionary.GetAlternateLookup<ReadOnlySpan<char>>()["plum"]);
        Assert.False(lookup.TryGetValue("plum", out _));
        Assert.True(lookup.TryRemove("apple", out value));
        Assert.Equal(3, value);
        Assert.False(lookup.TryRemove("apple", out _));
        Assert.True(lookup.TryRemove("pear", out actual, out value));
        Assert.Equal(("pear", 4), (actual, value));
        Assert.False(lookup.TryRemove("pear", out actual, out _));
        Assert.Null(actual);
        Assert.Empty(dictionary);
    }

    [Fact]
    public void AlternateLookup_UsesTheComparers()
    {
        var dictionary = new LockFreeDictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Apple"] = 1 };
        Assert.True(dictionary.TryGetAlternateLookup(out LockFreeDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lookup));
        Assert.True(lookup.ContainsKey("APPLE"));
        Assert.True(lookup.TryGetValue("apple", out string? actual, out _));
        Assert.Equal("Apple", actual);
    }

    [Fact]
    public void AlternateLookup_WithoutSupport_IsRefused()
    {
        var dictionary = new LockFreeDictionary<string, int>(new LengthComparer());
        Assert.False(dictionary.TryGetAlternateLookup(out LockFreeDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _));
        Assert.Throws<InvalidOperationException>(() => dictionary.GetAlternateLookup<ReadOnlySpan<char>>());
    }

    // ---- Enumeration, views and copying ----

    [Fact]
    public void Enumeration_ToleratesWrites_AndReturnsEachKeyOnce()
    {
        var dictionary = new LockFreeDictionary<int, int>(Enumerable.Range(0, 100).Select(i => KeyValuePair.Create(i, i)));
        var seen = new HashSet<int>();
        int added = 100;
        foreach (KeyValuePair<int, int> pair in dictionary)
        {
            Assert.True(seen.Add(pair.Key));
            Assert.True(pair.Value == pair.Key || pair.Value == -pair.Key, $"Key {pair.Key} has value {pair.Value}.");
            dictionary.TryRemove(pair.Key + 1, out _);
            dictionary[pair.Key + 2] = -(pair.Key + 2);
            if (added < 2_000)
            {
                dictionary[added] = added++;   // forces several migrations along the way
            }
        }

        Assert.Contains(0, seen);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Enumeration_Ends_EvenIfEveryStepStartsAMigration()
    {
        var dictionary = new LockFreeDictionary<int, int>(Enumerable.Range(0, 100).Select(i => KeyValuePair.Create(i, i)));
        var seen = new HashSet<int>();
        int next = 1_000;
        int steps = 0;
        foreach (KeyValuePair<int, int> pair in dictionary)
        {
            Assert.True(seen.Add(pair.Key));
            Assert.Equal(pair.Key, pair.Value);
            dictionary[next] = next++;
            if (dictionary.TableChainLength() < 8)
            {
                dictionary.BeginMigration(grow: false);
            }

            Assert.True(++steps < 10_000, "The enumeration didn't end.");
        }

        Assert.Superset(new HashSet<int>(Enumerable.Range(0, 100)), seen);
        dictionary.CheckInvariants();
    }

    [Fact]
    public void Enumerator_Resets()
    {
        var dictionary = new LockFreeDictionary<int, string> { [1] = "a", [2] = "b", [3] = "c" };
        LockFreeDictionary<int, string>.Enumerator enumerator = dictionary.GetEnumerator();
        var first = new List<KeyValuePair<int, string>>();
        while (enumerator.MoveNext())
        {
            first.Add(enumerator.Current);
        }

        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        var second = new List<KeyValuePair<int, string>>();
        while (enumerator.MoveNext())
        {
            second.Add(((System.Collections.IEnumerator)enumerator).Current is KeyValuePair<int, string> pair ? pair : default);
        }

        Assert.Equal(first, second);
        Assert.Equal(["a", "b", "c"], first.OrderBy(p => p.Key).Select(p => p.Value));
        enumerator.Dispose();
    }

    [Fact]
    public void KeysValuesToArrayAndToList_AreCopies()
    {
        var dictionary = new LockFreeDictionary<int, string> { [1] = "a", [2] = "b" };
        ICollection<int> keys = dictionary.Keys;
        ICollection<string> values = dictionary.Values;
        KeyValuePair<int, string>[] pairs = dictionary.ToArray();
        List<KeyValuePair<int, string>> list = dictionary.ToList();
        dictionary[3] = "c";
        Assert.Equal(pairs, list);
        Assert.Equal([1, 2], keys.Order());
        Assert.Equal(["a", "b"], values.Order());
        Assert.Equal(2, pairs.Length);
        Assert.True(keys.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => keys.Add(4));

        IReadOnlyDictionary<int, string> readOnly = dictionary;
        Assert.Equal([1, 2, 3], readOnly.Keys.Order());
        Assert.Equal(["a", "b", "c"], readOnly.Values.Order());
    }

    [Fact]
    public void DictionaryInterfaces_Work()
    {
        IDictionary<int, int> dictionary = new LockFreeDictionary<int, int>();
        Assert.False(dictionary.IsReadOnly);
        dictionary.Add(1, 10);
        Assert.Throws<ArgumentException>(() => dictionary.Add(1, 11));
        dictionary.Add(new KeyValuePair<int, int>(2, 20));
        Assert.Throws<ArgumentException>(() => dictionary.Add(new KeyValuePair<int, int>(2, 21)));
        Assert.Contains(new KeyValuePair<int, int>(1, 10), dictionary);
        Assert.DoesNotContain(new KeyValuePair<int, int>(1, 11), dictionary);
        Assert.False(dictionary.Remove(new KeyValuePair<int, int>(1, 11)));
        Assert.True(dictionary.Remove(new KeyValuePair<int, int>(1, 10)));
        Assert.True(dictionary.Remove(2));
        Assert.False(dictionary.Remove(2));
        dictionary.Add(3, 30);

        var array = new KeyValuePair<int, int>[3];
        dictionary.CopyTo(array, 1);
        Assert.Equal(new KeyValuePair<int, int>(3, 30), array[1]);
        Assert.Throws<ArgumentNullException>(() => dictionary.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => dictionary.CopyTo(array, -1));
        Assert.Throws<ArgumentException>(() => dictionary.CopyTo(array, 3));
        dictionary.Clear();
        Assert.Empty(dictionary);
    }

    // ---- Value representations ----

    [Fact]
    public void SmallUnmanagedValues_ArePacked_OthersAreBoxed()
    {
        Assert.True(LockFreeDictionary<int, int>.PacksValues);
        Assert.True(LockFreeDictionary<int, float>.PacksValues);
        Assert.True(LockFreeDictionary<int, bool>.PacksValues);
        Assert.True(LockFreeDictionary<int, byte>.PacksValues);
        Assert.True(LockFreeDictionary<int, DayOfWeek>.PacksValues);
        Assert.True(LockFreeDictionary<string, (short, short)>.PacksValues);
        Assert.False(LockFreeDictionary<int, long>.PacksValues);
        Assert.False(LockFreeDictionary<int, string>.PacksValues);
        Assert.False(LockFreeDictionary<int, (int, int)>.PacksValues);
    }

    [Fact]
    public void PackedValues_RoundTripEveryBit()
    {
        var floats = new LockFreeDictionary<int, float> { [1] = -0f, [2] = float.NaN, [3] = float.MaxValue, [4] = float.Epsilon };
        Assert.Equal(BitConverter.SingleToInt32Bits(-0f), BitConverter.SingleToInt32Bits(floats[1]));
        Assert.True(float.IsNaN(floats[2]));
        Assert.Equal(float.MaxValue, floats[3]);
        Assert.Equal(float.Epsilon, floats[4]);

        var ints = new LockFreeDictionary<int, int> { [1] = int.MinValue, [2] = -1, [3] = int.MaxValue, [4] = 0 };
        Assert.Equal([int.MinValue, -1, int.MaxValue, 0], ints.OrderBy(p => p.Key).Select(p => p.Value));
        Assert.True(ints.TryRemove(2, out int removed));
        Assert.Equal(-1, removed);
        Assert.True(ints.TryUpdate(1, 7, int.MinValue));

        var bytes = new LockFreeDictionary<string, byte> { ["a"] = 255 };
        Assert.Equal(255, bytes.AddOrUpdate("a", 0, (_, b) => b));
        var pairs = new LockFreeDictionary<int, (short, short)> { [1] = (-1, short.MaxValue) };
        Assert.Equal((-1, short.MaxValue), pairs[1]);
        var days = new LockFreeDictionary<int, DayOfWeek>();
        Assert.Equal(DayOfWeek.Saturday, days.GetOrAdd(1, DayOfWeek.Saturday));

        // Through growth, and with values that leave the state's other bits set.
        for (int i = 0; i < 20_000; i++)
        {
            ints[i] = ~i;
        }

        for (int i = 0; i < 20_000; i++)
        {
            Assert.Equal(~i, ints[i]);
        }

        ints.CheckInvariants();
        floats.CheckInvariants();
    }

    [Fact]
    public void ReferenceValues_WorkThroughGrowthAndRemoval()
    {
        var dictionary = new LockFreeDictionary<int, string>();
        for (int i = 0; i < 10_000; i++)
        {
            dictionary[i] = i.ToString();
            if (i % 2 == 0)
            {
                Assert.True(dictionary.TryRemove(i, out string? removed));
                Assert.Equal(i.ToString(), removed);
            }
        }

        Assert.Equal(5_000, dictionary.Count);
        Assert.Equal("9999", dictionary[9_999]);
        Assert.True(dictionary.TryUpdate(1, "one", "1"));
        Assert.Equal("one", dictionary[1]);
        dictionary.CheckInvariants();
    }

    /// <summary>
    /// A remove shares one removed state per generation rather than allocating one, even for boxed values. Removing,
    /// re-adding and removing a key again puts the very same removed state back in its entry; each step must still
    /// act on the key's current state.
    /// </summary>
    [Fact]
    public void RemovingABoxedValue_AllocatesNothing_AndTheSharedStateActsLikeAFreshOne()
    {
        var dictionary = new LockFreeDictionary<int, long>(capacity: 1_000);
        for (int i = 0; i < 200; i++)
        {
            dictionary[i] = i;
        }

        Assert.True(dictionary.TryRemove(199, out _));   // warm up the remove path
        long sum = 0;
        int removedCount = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            removedCount += dictionary.TryRemove(i, out long removed) ? 1 : 0;   // no assertions in here: they allocate
            sum += removed;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            Assert.Equal(0, allocated);   // an unoptimized (Debug) library allocates elsewhere on this path
        }

        Assert.Equal(100, removedCount);
        Assert.Equal(99 * 100 / 2, sum);

        for (int round = 0; round < 3; round++)
        {
            Assert.False(dictionary.TryRemove(7, out _));
            Assert.False(dictionary.TryUpdate(7, 1, 7));
            Assert.True(dictionary.TryAdd(7, 70 + round));
            Assert.False(dictionary.TryAdd(7, -1));
            Assert.Equal(70 + round, dictionary.AddOrUpdate(7, -1, (_, v) => v));
            Assert.True(dictionary.TryRemove(KeyValuePair.Create(7, 70L + round)));
        }

        Assert.Equal(99, dictionary.Count);
        dictionary.CheckInvariants();
    }

    // ---- Parity with ConcurrentDictionary ----

    /// <summary>
    /// Every public constructor and member of <see cref="ConcurrentDictionary{TKey, TValue}"/> has a counterpart here
    /// with the same name and parameter types, so swapping one for the other compiles.
    /// </summary>
    [Fact]
    public void PublicSurface_CoversConcurrentDictionarys()
    {
        static string Signature(MemberInfo member) => member switch
        {
            MethodBase method => $"{(method.IsConstructor ? ".ctor" : method.Name)}`{method.GetGenericArguments().Length}({string.Join(", ", method.GetParameters().Select(p => Name(p.ParameterType)))})",
            PropertyInfo property => $"{property.Name}[{string.Join(", ", property.GetIndexParameters().Select(p => Name(p.ParameterType)))}]",
            _ => member.Name,
        };

        static string Name(Type type) =>
            type.IsGenericParameter ? type.Name.Replace("TAlternateKey", "TAlt", StringComparison.Ordinal)
            : type.IsByRef ? Name(type.GetElementType()!) + "&"
            : type.IsGenericType ? $"{type.Name.Split('`')[0].Replace("ConcurrentDictionary", "LockFreeDictionary", StringComparison.Ordinal)}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
            : type.Name;

        static HashSet<string> Surface(Type type) =>
        [
            .. type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m is MethodBase { IsSpecialName: false } or ConstructorInfo or PropertyInfo)
                .Select(Signature),
        ];

        HashSet<string> ours = Surface(typeof(LockFreeDictionary<,>));
        HashSet<string> theirs = Surface(typeof(ConcurrentDictionary<,>));
        Assert.Contains("AddOrUpdate`1(TKey, Func<TKey, TArg, TValue>, Func<TKey, TValue, TArg, TValue>, TArg)", theirs);
        Assert.Contains(".ctor`0(Int32, IEnumerable<KeyValuePair<TKey, TValue>>, IEqualityComparer<TKey>)", theirs);
        Assert.Contains("Item[TKey]", theirs);
        Assert.True(theirs.Count >= 25, $"Only {theirs.Count} members compared.");
        string[] missing = [.. theirs.Where(s => !ours.Contains(s)).Order()];
        Assert.True(missing.Length == 0, "Missing: " + string.Join("; ", missing));
    }

    // ---- Debugger ----

    [Fact]
    public void Debugger_ShowsCountAndPairs()
    {
        Assert.Equal("Count = {Count}", typeof(LockFreeDictionary<int, int>).GetCustomAttribute<DebuggerDisplayAttribute>()!.Value);
        Type proxy = Type.GetType(typeof(LockFreeDictionary<int, int>).GetCustomAttribute<DebuggerTypeProxyAttribute>()!.ProxyTypeName)!;
        Assert.Equal(typeof(DictionaryDebugView<,>), proxy);

        var view = new DictionaryDebugView<int, string>(new LockFreeDictionary<int, string> { [2] = "b", [1] = "a" });
        Assert.Equal(["a", "b"], view.Items.OrderBy(i => i.Key).Select(i => i.Value));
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
