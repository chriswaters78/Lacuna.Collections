using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class RadixTreeTests
{
    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var routes = new RadixTree<string>
        {
            ["/"] = "home",
            ["/api"] = "api root",
            ["/api/users"] = "users",
            ["/api/users/me"] = "current user",
            ["/api/orders"] = "orders",
        };

        // Prefix queries: O(prefix length) to count or start enumerating.
        Assert.Equal(4, routes.CountPrefix("/api"));
        Assert.Equal(["/api/users", "/api/users/me"], routes.EnumeratePrefix("/api/u").Select(p => p.Key));

        // Longest-prefix match, as a router does.
        Assert.True(routes.TryGetLongestPrefix("/api/users/42/orders", out string? route, out string? handler));
        Assert.Equal("/api/users", route);
        Assert.Equal("users", handler);

        // Approximate search, as a spell checker does.
        var words = new RadixTree<int> { ["apple"] = 1, ["apply"] = 2, ["ample"] = 3, ["maple"] = 4 };
        Assert.Equal(["ample", "apple", "maple"], words.FindWithinEditDistance("aple", 1).Select(m => m.Key));

        // Drop a whole branch in O(prefix length).
        Assert.Equal(3, routes.RemovePrefix("/api/"));
        Assert.Equal(["/", "/api"], routes.Keys);
    }

    [Fact]
    public void NewTree_IsEmpty()
    {
        var tree = new RadixTree<int>();

        Assert.Empty(tree);
        Assert.Empty(tree.Keys);
        Assert.Empty(tree.Values);
        Assert.False(tree.ContainsKey(""));
        Assert.False(tree.ContainsPrefix(""));
        Assert.Equal(0, tree.CountPrefix(""));
        Assert.Empty(tree.EnumeratePrefix(""));
        Assert.False(tree.TryGetLongestPrefix("abc", out _, out _));
        Assert.Empty(tree.FindWithinEditDistance("abc", 5));
        Assert.Equal(0, tree.RemovePrefix(""));
        Assert.False(tree.Remove("a"));
        tree.CheckInvariants();
    }

    [Fact]
    public void Add_SplitsLabelsAndKeepsOrdinalOrder()
    {
        var tree = new RadixTree<int>();
        string[] keys = ["romane", "romanus", "romulus", "rubens", "ruber", "rubicon", "rubicundus", "rom", "r", "Rome", ""];
        for (int i = 0; i < keys.Length; i++)
        {
            tree.Add(keys[i], i);
            tree.CheckInvariants();
        }

        Assert.Equal(keys.Order(StringComparer.Ordinal), tree.Keys);
        Assert.Equal(keys.Length, tree.Count);
        foreach (string key in keys)
        {
            Assert.Equal(Array.IndexOf(keys, key), tree[key]);
        }
    }

    [Fact]
    public void Add_DuplicateKey_Throws()
    {
        var tree = new RadixTree<int> { { "a", 1 } };

        ArgumentException e = Assert.Throws<ArgumentException>(() => tree.Add("a", 2));
        Assert.Contains("Key: a", e.Message);
        Assert.False(tree.TryAdd("a", 3));
        Assert.Equal(1, tree["a"]);
    }

    [Fact]
    public void Indexer_SetOverwritesAndKeepsStoredKeyInstance()
    {
        var tree = new RadixTree<int>();
        string original = new('k', 3);
        tree[original] = 1;
        tree[new string('k', 3)] = 2;

        Assert.Equal(2, tree["kkk"]);
        Assert.True(tree.TryGetValue("kkk".AsSpan(), out string? stored, out _));
        Assert.Same(original, stored);
    }

    [Fact]
    public void Indexer_MissingKey_ThrowsKeyNotFound()
    {
        var tree = new RadixTree<int> { ["abc"] = 1 };

        Assert.Throws<KeyNotFoundException>(() => tree["ab"]);
        Assert.Throws<KeyNotFoundException>(() => tree["abcd"]);
        Assert.Throws<KeyNotFoundException>(() => tree["x"]);
    }

    [Fact]
    public void NullKeys_AreRejected()
    {
        var tree = new RadixTree<int>();

        Assert.Throws<ArgumentNullException>(() => tree.Add(null!, 1));
        Assert.Throws<ArgumentNullException>(() => tree[null!] = 1);
        Assert.Throws<ArgumentNullException>(() => tree.TryGetValue((string)null!, out _));
        Assert.Throws<ArgumentNullException>(() => tree.ContainsKey((string)null!));
        Assert.Throws<ArgumentNullException>(() => tree.Remove((string)null!));
    }

    [Fact]
    public void EmptyKey_IsStoredAtTheRoot()
    {
        var tree = new RadixTree<int> { [""] = 7, ["a"] = 1 };

        Assert.Equal(7, tree[""]);
        Assert.Equal(["", "a"], tree.Keys);
        Assert.True(tree.TryGetLongestPrefix("zzz", out string? key, out int value));
        Assert.Equal("", key);
        Assert.Equal(7, value);
        Assert.True(tree.Remove(""));
        Assert.Equal(["a"], tree.Keys);
        tree.CheckInvariants();
    }

    [Fact]
    public void Remove_MergesNodesBackTogether()
    {
        var tree = new RadixTree<int> { ["test"] = 1, ["team"] = 2, ["tea"] = 3, ["toast"] = 4 };

        Assert.True(tree.Remove("tea"));     // "tea" had children: becomes a plain branch node
        tree.CheckInvariants();
        Assert.True(tree.Remove("team"));    // leaves "te" with one child, which must merge into "test"
        tree.CheckInvariants();
        Assert.True(tree.Remove("toast"));   // root keeps a single child
        tree.CheckInvariants();
        Assert.Equal(["test"], tree.Keys);
        Assert.False(tree.Remove("te"));     // a prefix of a key is not a key
        Assert.True(tree.Remove("test".AsSpan()));
        Assert.Empty(tree);
        tree.CheckInvariants();
    }

    [Fact]
    public void Remove_OutReturnsValue()
    {
        var tree = new RadixTree<string> { ["a"] = "x" };

        Assert.True(tree.Remove("a", out string? value));
        Assert.Equal("x", value);
        Assert.False(tree.Remove("a", out value));
        Assert.Null(value);
    }

    [Fact]
    public void LookupsBySpan_DoNotNeedAString()
    {
        var tree = new RadixTree<int> { ["hello"] = 1, ["help"] = 2 };
        ReadOnlySpan<char> buffer = "say hello world".AsSpan(4, 5);

        Assert.True(tree.TryGetValue(buffer, out int value));
        Assert.Equal(1, value);
        Assert.True(tree.ContainsKey(buffer));
        Assert.False(tree.ContainsKey("hel".AsSpan()));
    }

    [Fact]
    public void Prefix_EndingInsideALabel_MatchesTheWholeBranch()
    {
        var tree = new RadixTree<int> { ["international"] = 1, ["internet"] = 2, ["interval"] = 3, ["in"] = 4 };

        Assert.Equal(3, tree.CountPrefix("inte"));
        Assert.Equal(2, tree.CountPrefix("intern"));
        Assert.Equal(1, tree.CountPrefix("internati"));
        Assert.Equal(0, tree.CountPrefix("internatz"));
        Assert.Equal(0, tree.CountPrefix("internationalist"));
        Assert.Equal(4, tree.CountPrefix(""));
        Assert.Equal(["internet", "interval"], tree.EnumeratePrefix("inter").Skip(1).Select(p => p.Key));
    }

    [Fact]
    public void RemovePrefix_RemovesBranchAndCompacts()
    {
        var tree = new RadixTree<int> { ["car"] = 1, ["cart"] = 2, ["carton"] = 3, ["cat"] = 4, ["dog"] = 5 };

        Assert.Equal(3, tree.RemovePrefix("car"));
        tree.CheckInvariants();
        Assert.Equal(["cat", "dog"], tree.Keys);
        Assert.Equal(0, tree.RemovePrefix("x"));
        Assert.Equal(0, tree.RemovePrefix("catapult"));
        Assert.Equal(1, tree.RemovePrefix("do"));
        Assert.Equal(1, tree.RemovePrefix(""));
        Assert.Empty(tree);
        tree.CheckInvariants();
    }

    [Fact]
    public void EnumeratePrefixesOf_FindsEveryKeyThatStartsTheText()
    {
        var tokens = new RadixTree<int> { ["a"] = 1, ["ab"] = 2, ["abc"] = 3, ["abd"] = 4, ["b"] = 5 };
        var found = new List<string>();

        foreach (KeyValuePair<string, int> pair in tokens.EnumeratePrefixesOf("abcz"))
        {
            found.Add(pair.Key);
        }

        Assert.Equal(["a", "ab", "abc"], found);
    }

    [Fact]
    public void FindWithinEditDistance_ReturnsClosestFirst_ThenOrdinal()
    {
        var tree = new RadixTree<int> { ["kitten"] = 1, ["sitting"] = 2, ["mitten"] = 3, ["kit"] = 4, ["written"] = 5, ["bitten"] = 6 };

        List<RadixTree<int>.EditDistanceMatch> matches = tree.FindWithinEditDistance("kitten", 3);

        Assert.Equal(
            [new("kitten", 1, 0), new("bitten", 6, 1), new("mitten", 3, 1), new("written", 5, 2), new("kit", 4, 3), new("sitting", 2, 3)],
            matches);
        Assert.Equal(["kitten"], tree.FindWithinEditDistance("kitten", 0).Select(m => m.Key));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.FindWithinEditDistance("x", -1));
    }

    [Fact]
    public void FindWithinEditDistance_HandlesLongKeysAndLargeDistances()
    {
        var tree = new RadixTree<int>();
        string longKey = new('a', 300);
        tree.Add(longKey, 1);
        tree.Add(longKey + "b", 2);

        Assert.Equal(2, tree.FindWithinEditDistance(longKey, 1).Count);
        Assert.Equal(2, tree.FindWithinEditDistance("", int.MaxValue).Count);
        Assert.Equal(301, tree.FindWithinEditDistance("", 1000).Single(m => m.Value == 2).Distance);
        Assert.Equal([1, 2], tree.FindWithinEditDistance("", 1000).Select(m => m.Value));
        Assert.Equal([2, 1], tree.FindWithinEditDistance(longKey + "bb", 2).Select(m => m.Value));
    }

    [Fact]
    public void LongChainsOfNestedKeys_DoNotOverflow()
    {
        var tree = new RadixTree<int>();
        for (int i = 0; i <= 2000; i++)
        {
            tree.Add(new string('x', i), i);
        }

        tree.CheckInvariants();
        Assert.Equal(2001, tree.Count);
        Assert.Equal(Enumerable.Range(0, 2001), tree.Values);
        Assert.Equal(1001, tree.CountPrefix(new string('x', 1000)));
        Assert.True(tree.TryGetLongestPrefix(new string('x', 5000), out string? longest, out _));
        Assert.Equal(2000, longest.Length);
        Assert.Equal(1000, tree.RemovePrefix(new string('x', 1001)));
        tree.CheckInvariants();
    }

    [Fact]
    public void Enumerators_AreInvalidatedByAddsAndRemoves()
    {
        var tree = new RadixTree<int> { ["a"] = 1, ["b"] = 2 };
        RadixTree<int>.PrefixEnumerable all = tree.EnumeratePrefix("");

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (KeyValuePair<string, int> pair in tree)
            {
                tree.Remove(pair.Key);
            }
        });
        Assert.Throws<InvalidOperationException>(() => all.GetEnumerator().MoveNext());
    }

    [Fact]
    public void Enumerators_SurviveValueOverwrites()
    {
        var tree = new RadixTree<int> { ["a"] = 1, ["b"] = 2 };

        foreach (KeyValuePair<string, int> pair in tree)
        {
            tree[pair.Key] = pair.Value * 10;
        }

        Assert.Equal([10, 20], tree.Values);
    }

    [Fact]
    public void Clear_EmptiesTree()
    {
        var tree = new RadixTree<int> { ["a"] = 1, ["ab"] = 2 };

        tree.Clear();

        Assert.Empty(tree);
        Assert.False(tree.ContainsKey("a"));
        tree.Add("ab", 3);
        Assert.Equal(3, tree["ab"]);
        tree.CheckInvariants();
    }

    [Fact]
    public void DictionaryInterfaces_Work()
    {
        IDictionary<string, int> dictionary = new RadixTree<int>(new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 });
        ICollection<KeyValuePair<string, int>> collection = dictionary;
        IReadOnlyDictionary<string, int> readOnly = (RadixTree<int>)dictionary;

        Assert.Equal(["a", "b"], dictionary.Keys);
        Assert.Equal([1, 2], dictionary.Values);
        Assert.Equal(["a", "b"], readOnly.Keys);
        Assert.True(collection.Contains(new("a", 1)));
        Assert.False(collection.Contains(new("a", 9)));
        Assert.False(collection.Remove(new("a", 9)));
        Assert.True(collection.Remove(new("a", 1)));
        collection.Add(new("c", 3));
        Assert.False(collection.IsReadOnly);
        Assert.Equal(2, readOnly.GetValueOrDefault("b"));

        var array = new KeyValuePair<string, int>[3];
        collection.CopyTo(array, 1);
        Assert.Equal([default, new("b", 2), new("c", 3)], array);
        Assert.Throws<ArgumentException>(() => collection.CopyTo(array, 2));
    }

    [Fact]
    public void KeyAndValueCollections_AreLiveReadOnlyViews()
    {
        var tree = new RadixTree<int> { ["a"] = 1 };
        RadixTree<int>.KeyCollection keys = tree.Keys;
        RadixTree<int>.ValueCollection values = tree.Values;

        tree.Add("b", 2);

        Assert.Equal(2, keys.Count);
        bool hasKey = keys.Contains("b"), hasTwo = values.Contains(2), hasThree = values.Contains(3);
        Assert.True(hasKey);
        Assert.True(hasTwo);
        Assert.False(hasThree);
        Assert.Throws<NotSupportedException>(() => ((ICollection<string>)keys).Add("c"));
        Assert.Throws<NotSupportedException>(() => ((ICollection<int>)values).Clear());
        var keyArray = new string[2];
        keys.CopyTo(keyArray, 0);
        Assert.Equal(["a", "b"], keyArray);
        var valueArray = new int[2];
        values.CopyTo(valueArray, 0);
        Assert.Equal([1, 2], valueArray);
    }

    [Fact]
    public void DebugViews_ShowEntriesAndKeys()
    {
        var tree = new RadixTree<int> { ["b"] = 2, ["a"] = 1 };

        Assert.Equal([new KeyValuePair<string, int>("a", 1), new KeyValuePair<string, int>("b", 2)], new RadixTreeDebugView<int>(tree).Items);
        Assert.Equal(["a", "b"], new RadixTreeKeyCollectionDebugView<int>(tree.Keys).Items);
        Assert.Equal([1, 2], new CollectionDebugView<int>(tree.Values).Items);
    }
}
