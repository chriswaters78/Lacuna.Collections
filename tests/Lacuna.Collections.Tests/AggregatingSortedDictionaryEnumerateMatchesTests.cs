namespace Lacuna.Collections.Tests;

/// <summary>
/// <c>EnumerateMatches</c>, <c>EnumerateMatchesRange</c> and <c>EnumerateMatchesBetween</c> against a filter of the
/// entries, over random dictionaries, ranges and predicates, with the maximum, the minimum, string concatenation (not
/// commutative) and a (min, max) span whose test is sound but loose; then the cost in predicate calls, the edge cases,
/// argument validation and changes during enumeration.
/// </summary>
public class AggregatingSortedDictionaryEnumerateMatchesTests
{
    private readonly struct Concat : IMonoid<string>
    {
        public static string Identity => "";

        public static string Combine(string left, string right) => left + right;
    }

    /// <summary>The smallest and largest value of a run. "Holds a value in [lo, hi]" is sound on it, but loose.</summary>
    private readonly struct Span : IMonoid<(int Min, int Max)>
    {
        public static (int Min, int Max) Identity => (int.MaxValue, int.MinValue);

        public static (int Min, int Max) Combine((int Min, int Max) left, (int Min, int Max) right) =>
            (Math.Min(left.Min, right.Min), Math.Max(left.Max, right.Max));
    }

    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    #region Model

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Max_MatchFilter(int seed) =>
        Run<int, MaxMonoid<int>>(
            seed,
            random => random.Next(1_000),
            random =>
            {
                int threshold = random.Next(-10, 1_010);
                return v => v >= threshold;
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Min_MatchFilter(int seed) =>
        Run<int, MinMonoid<int>>(
            seed,
            random => random.Next(1_000),
            random =>
            {
                int threshold = random.Next(-10, 1_010);
                return v => v <= threshold;
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_NonCommutativeCustomMonoid_MatchFilter(int seed) =>
        Run<string, Concat>(
            seed,
            random => ((char)('a' + random.Next(26))).ToString(),
            random =>
            {
                char letter = (char)('a' + random.Next(26));
                return random.Next(2) == 0 ? s => s.Contains(letter) : s => s.Contains(letter) || s.Contains("zz");
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_LooseCustomMonoid_MatchFilter(int seed) =>
        Run<(int Min, int Max), Span>(
            seed,
            random =>
            {
                int v = random.Next(1_000);
                return (v, v);
            },
            random =>
            {
                int low = random.Next(1_000);
                int high = low + random.Next(30);
                return s => s.Min <= high && s.Max >= low; // the run's span meets [low, high]; exact only for one value
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_UnsoundPredicate_ReturnsOnlyPassingEntries(int seed) =>
        Run<long, SumMonoid<long>>(
            seed,
            random => random.Next(1, 10),
            random =>
            {
                long target = random.Next(1, 10);
                return s => s == target; // a run's sum says nothing about its values: entries may be missed
            },
            sound: false);

    /// <summary>
    /// Random adds, removes and value changes; every few steps, every form of the search against a filter of the
    /// entries in key order. Each predicate call is also checked: never the identity, and never a run outside the
    /// range searched (for <see cref="Concat"/>, a substring of the window's concatenation).
    /// </summary>
    private static void Run<TValue, TOp>(
        int seed, Func<Random, TValue> nextValue, Func<Random, Predicate<TValue>> nextPredicate, bool sound = true)
        where TOp : struct, IMonoid<TValue>
    {
        var random = new Random(seed);
        var map = new AggregatingSortedDictionary<int, TValue, TOp>();
        const int keyRange = 500;
        for (int step = 0; step < 6_000; step++)
        {
            int key = random.Next(keyRange);
            switch (random.Next(10))
            {
                case 0 or 1:
                    map.Remove(key);
                    break;
                case 2 when map.Count > 0:
                    map.SetValueAtIndex(random.Next(map.Count), nextValue(random));
                    break;
                default:
                    map[key] = nextValue(random);
                    break;
            }

            if (step % 15 != 0)
            {
                continue;
            }

            List<KeyValuePair<int, TValue>> entries = [.. map];
            Predicate<TValue> predicate = nextPredicate(random);
            int index = random.Next(entries.Count + 1);
            int count = random.Next(entries.Count - index + 1);
            int lowKey = random.Next(-5, keyRange + 5);
            int highKey = lowKey + random.Next(keyRange / 2);

            Check(entries, predicate, sound, e => true, (p) => map.EnumerateMatches(p));
            Check(entries.GetRange(index, count), predicate, sound, e => true, (p) => map.EnumerateMatchesRange(index, count, p));
            Check(entries, predicate, sound, e => e.Key >= lowKey && e.Key <= highKey, (p) => map.EnumerateMatchesBetween(lowKey, highKey, p));
        }

        map.CheckInvariants();
    }

    private static void Check<TValue, TOp>(
        List<KeyValuePair<int, TValue>> entries,
        Predicate<TValue> predicate,
        bool sound,
        Func<KeyValuePair<int, TValue>, bool> inRange,
        Func<Predicate<TValue>, AggregatingSortedDictionary<int, TValue, TOp>.MatchEnumerable> search)
        where TOp : struct, IMonoid<TValue>
    {
        List<KeyValuePair<int, TValue>> window = [.. entries.Where(inRange)];
        List<KeyValuePair<int, TValue>> expected = window.FindAll(e => predicate(e.Value));
        string? windowText = window is List<KeyValuePair<int, string>> strings ? string.Concat(strings.Select(e => e.Value)) : null;

        Predicate<TValue> watched = v =>
        {
            Assert.False(EqualityComparer<TValue>.Default.Equals(v, TOp.Identity), "The predicate was called with the identity.");
            if (windowText is not null)
            {
                Assert.Contains((string)(object)v!, windowText);
            }

            return predicate(v);
        };

        List<KeyValuePair<int, TValue>> actual = [.. search(watched)];
        if (sound)
        {
            Assert.Equal(expected, actual);
        }
        else
        {
            Assert.All(actual, e => Assert.Contains(e, expected));
            Assert.Equal(actual.OrderBy(e => e.Key), actual); // still in key order
        }
    }

    [Fact]
    public void SmallDictionaries_EveryWindowAndThreshold_MatchFilter()
    {
        // Small sizes reach the paths where the list has one level and the search starts at a node, not the head.
        var random = new Random(5);
        for (int n = 0; n <= 14; n++)
        {
            for (int trial = 0; trial < 4; trial++)
            {
                var map = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
                for (int i = 0; i < n; i++)
                {
                    map.Add(i * 2, random.Next(10));
                }

                List<KeyValuePair<int, int>> entries = [.. map];
                for (int threshold = -1; threshold <= 10; threshold++)
                {
                    int t = threshold;
                    Assert.Equal(entries.FindAll(e => e.Value >= t), map.EnumerateMatches(v => v >= t));
                    for (int index = 0; index <= n; index++)
                    {
                        for (int count = 0; index + count <= n; count++)
                        {
                            Assert.Equal(entries.GetRange(index, count).FindAll(e => e.Value >= t), map.EnumerateMatchesRange(index, count, v => v >= t));
                        }
                    }

                    for (int low = -1; low <= 2 * n; low++)
                    {
                        int high = low + random.Next(2 * n + 1);
                        Assert.Equal(
                            entries.FindAll(e => e.Key >= low && e.Key <= high && e.Value >= t),
                            map.EnumerateMatchesBetween(low, high, v => v >= t));
                    }
                }
            }
        }
    }

    #endregion

    #region Cost

    [Theory]
    [InlineData(1, 1 << 14)]
    [InlineData(2, 1 << 16)]
    [InlineData(3, 1_000)]
    public void ExactPredicate_CallsStayWithinSmallMultipleOfMatchesTimesLogN(int seed, int n)
    {
        var random = new Random(seed);
        var map = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        for (int i = 0; i < n; i++)
        {
            map.Add(i, random.Next(1_000_000));
        }

        int[] sorted = [.. map.Values.OrderDescending()];
        double log = Math.Log2(n);
        double worst = 0;
        foreach (int k in new[] { 0, 1, 2, 5, 20, 100, 1_000 })
        {
            if (k > n)
            {
                continue;
            }

            int threshold = k == 0 ? 1_000_000 : sorted[k - 1]; // values are distinct enough; k counts the ties too
            int expected = sorted.Count(v => v >= threshold);
            int calls = 0;
            int found = map.EnumerateMatches(v => { calls++; return v >= threshold; }).Count();
            Assert.Equal(expected, found);
            worst = Math.Max(worst, calls / ((found + 1) * log));

            // A window in the middle, by index and by key.
            int index = n / 4;
            int count = n / 2;
            int windowFound = map.EnumerateMatchesRange(index, count, v => v >= threshold).Count();
            calls = 0;
            Assert.Equal(windowFound, map.EnumerateMatchesRange(index, count, v => { calls++; return v >= threshold; }).Count());
            worst = Math.Max(worst, calls / ((windowFound + 1) * log));
            calls = 0;
            Assert.Equal(windowFound, map.EnumerateMatchesBetween(index, index + count - 1, v => { calls++; return v >= threshold; }).Count());
            worst = Math.Max(worst, calls / ((windowFound + 1) * log));
        }

        // About 3 log₂ n per match is expected with p = 1/4 (climb and descend, three links a level).
        Assert.True(worst <= 6, $"Predicate calls reached {worst:0.00} × (k + 1) log₂ n.");
    }

    [Fact]
    public void PredicateThatRulesNothingOut_CallsAboutOncePerLink()
    {
        // A predicate that rules nothing out descends everywhere and tests each link once: about 4/3 links per entry.
        var map = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        for (int i = 0; i < 10_000; i++)
        {
            map.Add(i, i % 7);
        }

        int calls = 0;
        int found = map.EnumerateMatches(_ => { calls++; return true; }).Count();
        Assert.Equal(10_000, found);
        Assert.InRange(calls, 10_000, 20_000);
    }

    #endregion

    #region Edge cases

    private static AggregatingSortedDictionary<int, int, MaxMonoid<int>> Readings() =>
        new() { [10] = 4, [20] = 9, [30] = 1, [40] = 9, [50] = 2, [60] = 7 };

    [Fact]
    public void Empty_FindsNothingAndNeverCallsThePredicate()
    {
        var map = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        Predicate<int> fail = _ => throw new InvalidOperationException("called");
        Assert.Empty(map.EnumerateMatches(fail));
        Assert.Empty(map.EnumerateMatchesRange(0, 0, fail));
        Assert.Empty(map.EnumerateMatchesBetween(-5, 5, fail));
    }

    [Fact]
    public void SingleEntry_FoundOrNot()
    {
        var map = new AggregatingSortedDictionary<int, int, MaxMonoid<int>> { [7] = 3 };
        Assert.Equal([new KeyValuePair<int, int>(7, 3)], map.EnumerateMatches(v => v >= 3));
        Assert.Empty(map.EnumerateMatches(v => v >= 4));
        Assert.Equal([new KeyValuePair<int, int>(7, 3)], map.EnumerateMatchesRange(0, 1, v => v >= 3));
        Assert.Equal([new KeyValuePair<int, int>(7, 3)], map.EnumerateMatchesBetween(7, 7, v => v >= 3));
        Assert.Empty(map.EnumerateMatchesBetween(8, 9, v => v >= 3));
    }

    [Fact]
    public void EmptyRange_FindsNothingAndNeverCallsThePredicate()
    {
        var map = Readings();
        Predicate<int> fail = _ => throw new InvalidOperationException("called");
        Assert.Empty(map.EnumerateMatchesRange(3, 0, fail));
        Assert.Empty(map.EnumerateMatchesRange(map.Count, 0, fail));
        Assert.Empty(map.EnumerateMatchesBetween(21, 29, fail));
        Assert.Empty(map.EnumerateMatchesBetween(25, 25, fail));
    }

    [Fact]
    public void EveryEntryMatching_ReturnsTheRange()
    {
        var map = Readings();
        Assert.Equal(map, map.EnumerateMatches(_ => true));
        Assert.Equal(map.EnumerateRange(1, 4), map.EnumerateMatchesRange(1, 4, v => v >= 0));
        Assert.Equal(map.EnumerateBetween(20, 50), map.EnumerateMatchesBetween(20, 50, v => v >= 1));
    }

    [Fact]
    public void NoEntryMatching_ReturnsNothing()
    {
        var map = Readings();
        Assert.Empty(map.EnumerateMatches(v => v >= 10));
        Assert.Empty(map.EnumerateMatchesRange(2, 4, _ => false));
        Assert.Empty(map.EnumerateMatchesBetween(25, 35, v => v >= 2));
    }

    [Fact]
    public void Matches_InKeyOrder_WithinTheRange()
    {
        var map = Readings();
        Assert.Equal([new(20, 9), new(40, 9), new(60, 7)], map.EnumerateMatches(v => v >= 7));
        Assert.Equal([new(40, 9), new(60, 7)], map.EnumerateMatchesRange(2, 4, v => v >= 7));
        Assert.Equal([new KeyValuePair<int, int>(40, 9)], map.EnumerateMatchesBetween(21, 59, v => v >= 7));
    }

    [Fact]
    public void KeyBoundsOutsideTheKeys()
    {
        var map = Readings();
        Assert.Equal([new(20, 9), new(40, 9)], map.EnumerateMatchesBetween(int.MinValue, int.MaxValue, v => v >= 8));
        Assert.Equal([new(20, 9), new(40, 9)], map.EnumerateMatchesBetween(-100, 45, v => v >= 8));
        Assert.Equal([new(40, 9), new(60, 7)], map.EnumerateMatchesBetween(35, 1_000, v => v >= 7));
        Assert.Empty(map.EnumerateMatchesBetween(-100, 9, _ => true));
        Assert.Empty(map.EnumerateMatchesBetween(61, 1_000, _ => true));
    }

    [Fact]
    public void Lazy_PredicateRunsOnlyWhenEnumerated()
    {
        var map = Readings();
        int calls = 0;
        var matches = map.EnumerateMatches(v => { calls++; return v >= 7; });
        Assert.Equal(0, calls);
        using var e = matches.GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.Equal(new KeyValuePair<int, int>(20, 9), e.Current);
        Assert.True(calls > 0);
    }

    [Fact]
    public void Enumerable_CanBeEnumeratedAgain_AndReset()
    {
        var map = Readings();
        var matches = map.EnumerateMatchesBetween(15, 65, v => v >= 7);
        KeyValuePair<int, int>[] expected = [new(20, 9), new(40, 9), new(60, 7)];
        Assert.Equal(expected, matches);
        Assert.Equal(expected, matches);

        IEnumerator<KeyValuePair<int, int>> e = matches.GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.True(e.MoveNext());
        e.Reset();
        var again = new List<KeyValuePair<int, int>>();
        while (e.MoveNext())
        {
            again.Add(e.Current);
        }

        Assert.Equal(expected, again);
        Assert.False(e.MoveNext());
        Assert.Equal(default, e.Current);
        Assert.Equal(expected.Cast<object>(), ((System.Collections.IEnumerable)matches).Cast<object>());
    }

    [Fact]
    public void ThrowingPredicate_LeavesTheEnumeratorUsable()
    {
        var map = Readings();
        bool fail = true;
        using var e = map.EnumerateMatches(v => fail && v == 1 ? throw new InvalidOperationException("once") : v >= 7).GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.Equal(20, e.Current.Key);
        Assert.Throws<InvalidOperationException>(() => e.MoveNext());
        fail = false;
        Assert.True(e.MoveNext());
        Assert.Equal(40, e.Current.Key);
        Assert.True(e.MoveNext());
        Assert.Equal(60, e.Current.Key);
        Assert.False(e.MoveNext());
    }

    #endregion

    #region Arguments

    [Fact]
    public void NullPredicate_Throws()
    {
        var map = Readings();
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => map.EnumerateMatches(null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => map.EnumerateMatchesRange(0, 1, null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => map.EnumerateMatchesBetween(1, 2, null!)).ParamName);
    }

    [Fact]
    public void InvalidIndexRange_Throws()
    {
        var map = Readings();
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => map.EnumerateMatchesRange(-1, 1, _ => true)).ParamName);
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => map.EnumerateMatchesRange(0, -1, _ => true)).ParamName);
        Assert.Throws<ArgumentException>(() => map.EnumerateMatchesRange(5, 2, _ => true));
        Assert.Throws<ArgumentException>(() => map.EnumerateMatchesRange(7, 0, _ => true));
    }

    [Fact]
    public void InvalidKeyRange_Throws()
    {
        var map = new AggregatingSortedDictionary<string, int, MaxMonoid<int>> { ["a"] = 1 };
        Assert.Equal("lowerKey", Assert.Throws<ArgumentNullException>(() => map.EnumerateMatchesBetween(null!, "b", _ => true)).ParamName);
        Assert.Equal("upperKey", Assert.Throws<ArgumentNullException>(() => map.EnumerateMatchesBetween("a", null!, _ => true)).ParamName);
        Assert.Throws<ArgumentException>(() => map.EnumerateMatchesBetween("b", "a", _ => true));
    }

    #endregion

    #region Changes during enumeration

    [Fact]
    public void AddOrRemove_DuringEnumeration_Throws()
    {
        var map = Readings();
        using (var e = map.EnumerateMatches(v => v >= 7).GetEnumerator())
        {
            Assert.True(e.MoveNext());
            map.Add(25, 8);
            Assert.Throws<InvalidOperationException>(() => e.MoveNext());
        }

        using (var e = map.EnumerateMatchesRange(0, 3, v => v >= 7).GetEnumerator())
        {
            Assert.True(e.MoveNext());
            map.Remove(30);
            Assert.Throws<InvalidOperationException>(() => e.MoveNext());
            Assert.Throws<InvalidOperationException>(() => ((System.Collections.IEnumerator)e).Reset());
        }

        var stale = map.EnumerateMatchesBetween(0, 100, v => v >= 7);
        map.Clear();
        Assert.Throws<InvalidOperationException>(() => stale.GetEnumerator().MoveNext());
    }

    [Fact]
    public void ValueChange_DuringEnumeration_IsSeenAhead()
    {
        var map = Readings(); // 10:4 20:9 30:1 40:9 50:2 60:7
        var found = new List<int>();
        foreach (var entry in map.EnumerateMatches(v => v >= 7))
        {
            found.Add(entry.Key);
            if (entry.Key == 20)
            {
                map[10] = 8;               // behind: not revisited
                map[30] = 8;               // ahead: now matches
                map.SetValueAtIndex(5, 0); // 60 ahead: no longer matches
            }
        }

        Assert.Equal([20, 30, 40], found);
        map.CheckInvariants();
    }

    #endregion
}
