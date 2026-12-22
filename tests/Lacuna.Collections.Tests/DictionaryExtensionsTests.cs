namespace Lacuna.Collections.Tests;

public class DictionaryExtensionsTests
{
    // ---- GetOrAdd(key, value) ----

    [Fact]
    public void GetOrAdd_Value_AddsMissingKey()
    {
        var d = new Dictionary<string, int>();
        Assert.Equal(5, d.GetOrAdd("a", 5));
        Assert.Equal(5, d["a"]);
        Assert.Single(d);
    }

    [Fact]
    public void GetOrAdd_Value_ReturnsExistingWithoutChangingIt()
    {
        var d = new Dictionary<string, int> { ["a"] = 1 };
        Assert.Equal(1, d.GetOrAdd("a", 5));
        Assert.Equal(1, d["a"]);
    }

    [Fact]
    public void GetOrAdd_Value_UsesTheDictionaryComparer()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Key"] = 1 };
        Assert.Equal(1, d.GetOrAdd("KEY", 2));
        Assert.Single(d);
    }

    // ---- GetOrAdd(key, factory) ----

    [Fact]
    public void GetOrAdd_Factory_CalledOnlyWhenMissing()
    {
        var d = new Dictionary<int, string>();
        int calls = 0;
        Assert.Equal("1", d.GetOrAdd(1, k => { calls++; return k.ToString(); }));
        Assert.Equal("1", d.GetOrAdd(1, k => { calls++; return "other"; }));
        Assert.Equal(1, calls);
        Assert.Equal("1", d[1]);
    }

    [Fact]
    public void GetOrAdd_Factory_ReturnsTheSameInstanceForEveryCall()
    {
        var d = new Dictionary<string, List<int>>();
        d.GetOrAdd("a", _ => []).Add(1);
        d.GetOrAdd("a", _ => []).Add(2);
        Assert.Equal([1, 2], d["a"]);
    }

    [Fact]
    public void GetOrAdd_Factory_SupportsRecursiveMemoization()
    {
        var memo = new Dictionary<int, long>();
        long Fib(int n) => n < 2 ? n : memo.GetOrAdd(n, k => Fib(k - 1) + Fib(k - 2));

        Assert.Equal(12_586_269_025L, Fib(50)); // the inner calls add many entries and force resizes
        Assert.Equal(49, memo.Count);
    }

    [Fact]
    public void GetOrAdd_Factory_KeepsAValueTheFactoryAddedForTheSameKey()
    {
        var d = new Dictionary<int, int>();
        int result = d.GetOrAdd(1, k => { d[k] = 10; return 20; });
        Assert.Equal(10, result);
        Assert.Equal(10, d[1]);
    }

    [Fact]
    public void GetOrAdd_Factory_ThatThrowsAddsNothing()
    {
        var d = new Dictionary<int, int>();
        Assert.Throws<FormatException>(() => d.GetOrAdd(1, _ => throw new FormatException()));
        Assert.Empty(d);
    }

    [Fact]
    public void GetOrAdd_FactoryWithArgument_PassesTheArgument()
    {
        var d = new Dictionary<string, int>();
        Assert.Equal(13, d.GetOrAdd("a", static (k, offset) => k.Length + offset, 12));
        Assert.Equal(13, d.GetOrAdd("a", static (_, _) => throw new InvalidOperationException(), 0));
    }

    [Fact]
    public void GetOrAdd_FactoryWithArgument_AcceptsASpan()
    {
        var d = new Dictionary<int, int>();
        ReadOnlySpan<int> values = [3, 4, 5];
        Assert.Equal(12, d.GetOrAdd(0, static (_, span) => span[0] + span[1] + span[2], values));
    }

    // ---- AddOrUpdate(key, addValue, update) ----

    [Fact]
    public void AddOrUpdate_Value_AddsThenUpdates()
    {
        var d = new Dictionary<string, int>();
        Assert.Equal(1, d.AddOrUpdate("a", 1, static (_, c) => c + 1));
        Assert.Equal(2, d.AddOrUpdate("a", 1, static (_, c) => c + 1));
        Assert.Equal(3, d.AddOrUpdate("a", 1, static (_, c) => c + 1));
        Assert.Equal(3, d["a"]);
    }

    [Fact]
    public void AddOrUpdate_Value_PassesKeyAndCurrentValue()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Key"] = "old" };
        Assert.Equal("KEY:old", d.AddOrUpdate("KEY", "new", static (k, v) => $"{k}:{v}"));
        Assert.Equal("KEY:old", d["key"]);
        Assert.Single(d);
    }

    [Fact]
    public void AddOrUpdate_UpdateThatThrows_KeepsOldValue()
    {
        var d = new Dictionary<int, int> { [1] = 7 };
        Assert.Throws<FormatException>(() => d.AddOrUpdate(1, 0, (_, _) => throw new FormatException()));
        Assert.Equal(7, d[1]);
    }

    [Fact]
    public void AddOrUpdate_UpdateThatAddsAnEntry_Throws()
    {
        var d = new Dictionary<int, int> { [1] = 7 };
        Assert.Throws<InvalidOperationException>(() => d.AddOrUpdate(1, 0, (_, v) => { d[2] = 2; return v + 1; }));
        Assert.Equal(7, d[1]);
        Assert.Equal(2, d[2]);
    }

    [Fact]
    public void AddOrUpdate_UpdateThatRemovesTheKey_Throws()
    {
        var d = new Dictionary<int, int> { [1] = 7, [2] = 8 };
        Assert.Throws<InvalidOperationException>(() => d.AddOrUpdate(1, 0, (k, v) => { d.Remove(k); return v + 1; }));
        Assert.False(d.ContainsKey(1));
        Assert.Equal(8, d[2]);
    }

    [Fact]
    public void AddOrUpdate_UpdateThatResizes_Throws()
    {
        var d = new Dictionary<int, int> { [1] = 7 };
        Assert.Throws<InvalidOperationException>(() => d.AddOrUpdate(1, 0, (_, v) => { d.EnsureCapacity(1_000); return v + 1; }));
        Assert.Equal(7, d[1]);
    }

    [Fact]
    public void AddOrUpdate_UpdateThatSetsAnotherExistingKey_IsAllowed()
    {
        var d = new Dictionary<int, int> { [1] = 7, [2] = 8 };
        Assert.Equal(8, d.AddOrUpdate(1, 0, (_, v) => { d[2] = 20; return v + 1; }));
        Assert.Equal(8, d[1]);
        Assert.Equal(20, d[2]);
    }

    // ---- AddOrUpdate(key, addFactory, update) ----

    [Fact]
    public void AddOrUpdate_Factories_CallOnlyTheMatchingDelegate()
    {
        var d = new Dictionary<int, string>();
        int adds = 0, updates = 0;
        string Add(int k) { adds++; return $"a{k}"; }
        string Update(int k, string v) { updates++; return v + "u"; }

        Assert.Equal("a1", d.AddOrUpdate(1, Add, Update));
        Assert.Equal("a1u", d.AddOrUpdate(1, Add, Update));
        Assert.Equal((1, 1), (adds, updates));
        Assert.Equal("a1u", d[1]);
    }

    [Fact]
    public void AddOrUpdate_AddFactoryMayUseTheDictionary()
    {
        var d = new Dictionary<int, int>();
        for (int i = 0; i < 100; i++)
        {
            d.AddOrUpdate(i, k => { d[k + 1000] = k; return k * 2; }, static (_, v) => v);
        }

        Assert.Equal(200, d.Count);
        Assert.Equal(198, d[99]);
    }

    [Fact]
    public void AddOrUpdate_AddFactoryThatAddsTheKey_IsReplacedByItsResult()
    {
        var d = new Dictionary<int, int>();
        Assert.Equal(20, d.AddOrUpdate(1, k => { d[k] = 10; return 20; }, static (_, v) => v + 1));
        Assert.Equal(20, d[1]);
    }

    [Fact]
    public void AddOrUpdate_AddFactoryThatThrows_AddsNothing()
    {
        var d = new Dictionary<int, int>();
        Assert.Throws<FormatException>(() => d.AddOrUpdate(1, _ => throw new FormatException(), static (_, v) => v));
        Assert.Empty(d);
    }

    [Fact]
    public void AddOrUpdate_FactoriesWithArgument_PassTheArgument()
    {
        var d = new Dictionary<string, int>();
        Assert.Equal(4, d.AddOrUpdate("a", static (_, step) => step, static (_, v, step) => v + step, 4));
        Assert.Equal(7, d.AddOrUpdate("a", static (_, step) => step, static (_, v, step) => v + step, 3));
    }

    [Fact]
    public void AddOrUpdate_FactoriesWithArgument_UpdateThatAddsAnEntry_Throws()
    {
        var d = new Dictionary<int, int> { [1] = 1 };
        Assert.Throws<InvalidOperationException>(() =>
            d.AddOrUpdate(1, static (_, _) => 0, (_, v, _) => { d[2] = 2; return v; }, 0));
        Assert.Equal(1, d[1]);
    }

    // ---- TryUpdate ----

    [Fact]
    public void TryUpdate_ReplacesOnlyExistingKeys()
    {
        var d = new Dictionary<string, int> { ["a"] = 1 };
        Assert.True(d.TryUpdate("a", 2));
        Assert.False(d.TryUpdate("b", 3));
        Assert.Equal(2, d["a"]);
        Assert.False(d.ContainsKey("b"));
    }

    // ---- Argument validation ----

    [Fact]
    public void NullArguments_ThrowWithTheParameterName()
    {
        Dictionary<string, int> none = null!;
        var d = new Dictionary<string, int>();
        Func<string, int> add = null!;
        Func<string, int, int> update = null!;
        Func<string, int, int> add2 = null!;
        Func<string, int, int, int> update2 = null!;

        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetOrAdd("a", 1)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetOrAdd("a", _ => 1)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.AddOrUpdate("a", 1, (_, v) => v)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.TryUpdate("a", 1)).ParamName);

        Assert.Equal("valueFactory", Assert.Throws<ArgumentNullException>(() => d.GetOrAdd("a", add)).ParamName);
        Assert.Equal("valueFactory", Assert.Throws<ArgumentNullException>(() => d.GetOrAdd("a", add2, 0)).ParamName);
        Assert.Equal("updateValueFactory", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate("a", 1, update)).ParamName);
        Assert.Equal("addValueFactory", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate("a", add, (_, v) => v)).ParamName);
        Assert.Equal("updateValueFactory", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate("a", _ => 1, update)).ParamName);
        Assert.Equal("addValueFactory", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate("a", add2, (_, v, _) => v, 0)).ParamName);
        Assert.Equal("updateValueFactory", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate("a", (_, _) => 1, update2, 0)).ParamName);

        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => d.GetOrAdd(null!, 1)).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => d.GetOrAdd(null!, _ => throw new InvalidOperationException())).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => d.AddOrUpdate(null!, 1, (_, v) => v)).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => d.TryUpdate(null!, 1)).ParamName);
        Assert.Empty(d);
    }

    // ---- AlternateLookup ----

    [Fact]
    public void AlternateLookup_CountsWordsFromSpans()
    {
        var counts = new Dictionary<string, int>();
        var lookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ReadOnlySpan<char> text = "the cat and the hat and the bat";

        foreach (Range word in text.Split(' '))
        {
            lookup.AddOrUpdate(text[word], 1, static (_, c) => c + 1);
        }

        Assert.Equal(3, counts["the"]);
        Assert.Equal(2, counts["and"]);
        Assert.Equal(1, counts["bat"]);
        Assert.Equal(5, counts.Count);
    }

    [Fact]
    public void AlternateLookup_GetOrAdd_KeepsTheExistingKeyAndValue()
    {
        var d = new Dictionary<string, int>();
        var lookup = d.GetAlternateLookup<ReadOnlySpan<char>>();

        Assert.Equal(1, lookup.GetOrAdd("abc".AsSpan(), 1));
        string stored = d.Keys.Single();
        Assert.Equal(1, lookup.GetOrAdd("abc".AsSpan(), 2));
        Assert.Same(stored, d.Keys.Single());
    }

    [Fact]
    public void AlternateLookup_GetOrAddFactory_CalledOnlyWhenMissing()
    {
        var d = new Dictionary<string, int>();
        var lookup = d.GetAlternateLookup<ReadOnlySpan<char>>();
        int calls = 0;

        Assert.Equal(3, lookup.GetOrAdd("abc".AsSpan(), k => { calls++; return k.Length; }));
        Assert.Equal(3, lookup.GetOrAdd("abc".AsSpan(), k => { calls++; return 99; }));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void AlternateLookup_GetOrAddFactory_KeepsAValueTheFactoryAddedForTheSameKey()
    {
        var d = new Dictionary<string, int>();
        var lookup = d.GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.Equal(10, lookup.GetOrAdd("k".AsSpan(), k => { d[k.ToString()] = 10; return 20; }));
        Assert.Equal(10, d["k"]);
    }

    [Fact]
    public void AlternateLookup_UpdateThatAddsAnEntry_Throws()
    {
        var d = new Dictionary<string, int> { ["a"] = 1 };
        var lookup = d.GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.Throws<InvalidOperationException>(() => lookup.AddOrUpdate("a".AsSpan(), 0, (_, v) => { d["b"] = 2; return v + 1; }));
        Assert.Equal(1, d["a"]);
    }

    [Fact]
    public void AlternateLookup_TryUpdate_ReplacesOnlyExistingKeys()
    {
        var d = new Dictionary<string, int> { ["a"] = 1 };
        var lookup = d.GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.True(lookup.TryUpdate("a".AsSpan(), 5));
        Assert.False(lookup.TryUpdate("b".AsSpan(), 6));
        Assert.Equal(5, d["a"]);
        Assert.Single(d);
    }

    [Fact]
    public void AlternateLookup_NullDelegates_Throw()
    {
        var lookup = new Dictionary<string, int>().GetAlternateLookup<ReadOnlySpan<char>>();
        Assert.Equal("valueFactory", Assert.Throws<ArgumentNullException>(() => lookup.GetOrAdd("a".AsSpan(), (Func<ReadOnlySpan<char>, int>)null!)).ParamName);
        Assert.Equal("updateValueFactory", Assert.Throws<ArgumentNullException>(() => lookup.AddOrUpdate("a".AsSpan(), 1, null!)).ParamName);
    }
}
