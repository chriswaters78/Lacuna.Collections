namespace Lacuna.Collections.Tests;

/// <summary>
/// The <see cref="SegmentTree{T, TOp}.EnumerateMatches(Predicate{T})"/> overloads against a filter of the elements, over
/// random trees, ranges and predicates, with the maximum, the minimum, string concatenation (not commutative), a
/// (min, max) span whose test is sound but loose, and a test that breaks the rule; then the cost in predicate calls,
/// the edge cases, argument validation and changes during enumeration.
/// </summary>
public class SegmentTreeEnumerateMatchesTests
{
    private readonly struct Concat : IMonoid<string>
    {
        public static string Identity => "";

        public static string Combine(string left, string right) => left + right;
    }

    /// <summary>The smallest and largest value of a block. "Holds a value in [lo, hi]" is sound on it, but loose.</summary>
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
                return s => s.Min <= high && s.Max >= low; // the block's span meets [low, high]; exact only for one value
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_UnsoundPredicate_ReturnsOnlyPassingElements(int seed) =>
        Run<long, SumMonoid<long>>(
            seed,
            random => random.Next(1, 10),
            random =>
            {
                long target = random.Next(1, 10);
                return s => s == target; // a block's sum says nothing about its elements: elements may be missed
            },
            sound: false);

    /// <summary>
    /// Trees of several lengths, around powers of two; random element changes and, every few steps, every form of the
    /// search against a filter of the elements. Each predicate call is also checked: never the identity, and never a
    /// block outside the range searched (for <see cref="Concat"/>, a substring of the range's concatenation).
    /// </summary>
    private static void Run<T, TOp>(int seed, Func<Random, T> nextValue, Func<Random, Predicate<T>> nextPredicate, bool sound = true)
        where TOp : struct, IMonoid<T>
    {
        var random = new Random(seed);
        foreach (int length in new[] { 0, 1, 2, 3, 7, 8, 9, 31, 100, 257 })
        {
            var model = new T[length];
            for (int i = 0; i < length; i++)
            {
                model[i] = nextValue(random);
            }

            var tree = new SegmentTree<T, TOp>(model);
            for (int step = 0; step < 300; step++)
            {
                if (length > 0)
                {
                    int at = random.Next(length);
                    model[at] = nextValue(random);
                    tree[at] = model[at];
                }

                if (step % 3 != 0)
                {
                    continue;
                }

                Predicate<T> predicate = nextPredicate(random);
                int index = random.Next(length + 1);
                int count = random.Next(length - index + 1);
                int from = random.Next(length + 1);
                int to = random.Next(from, length + 1);

                Check<T, TOp>(model, 0, length, predicate, sound, p => tree.EnumerateMatches(p));
                Check<T, TOp>(model, index, count, predicate, sound, p => tree.EnumerateMatches(index, count, p));
                Check<T, TOp>(model, from, to - from, predicate, sound, p => tree.EnumerateMatches(from..to, p));
                Check<T, TOp>(model, length - (to - from), to - from, predicate, sound, p => tree.EnumerateMatches(^(to - from).., p));
            }

            tree.CheckInvariants();
        }
    }

    private static void Check<T, TOp>(
        T[] model, int index, int count, Predicate<T> predicate, bool sound, Func<Predicate<T>, SegmentTree<T, TOp>.MatchEnumerable> search)
        where TOp : struct, IMonoid<T>
    {
        List<(int Index, T Value)> expected = [.. model.Index().Skip(index).Take(count).Where(e => predicate(e.Item))];
        string? rangeText = model is string[] strings ? string.Concat(strings.AsSpan(index, count)) : null;

        Predicate<T> watched = v =>
        {
            Assert.False(EqualityComparer<T>.Default.Equals(v, TOp.Identity), "The predicate was called with the identity.");
            if (rangeText is not null)
            {
                Assert.Contains((string)(object)v!, rangeText);
            }

            return predicate(v);
        };

        List<(int Index, T Value)> actual = [.. search(watched)];
        if (sound)
        {
            Assert.Equal(expected, actual);
        }
        else
        {
            Assert.All(actual, e => Assert.Contains(e, expected));
            Assert.Equal(actual.OrderBy(e => e.Index), actual); // still in index order
        }
    }

    [Fact]
    public void SmallTrees_EveryRangeAndThreshold_MatchFilter()
    {
        var random = new Random(5);
        for (int n = 0; n <= 17; n++)
        {
            int[] values = [.. Enumerable.Range(0, n).Select(_ => random.Next(10))];
            var tree = new SegmentTree<int, MaxMonoid<int>>(values);
            for (int threshold = -1; threshold <= 10; threshold++)
            {
                int t = threshold;
                Assert.Equal(values.Index().Where(e => e.Item >= t), tree.EnumerateMatches(v => v >= t));
                for (int index = 0; index <= n; index++)
                {
                    for (int count = 0; index + count <= n; count++)
                    {
                        Assert.Equal(
                            values.Index().Skip(index).Take(count).Where(e => e.Item >= t),
                            tree.EnumerateMatches(index, count, v => v >= t));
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
        int[] values = [.. Enumerable.Range(0, n).Select(_ => random.Next(1_000_000))];
        var tree = new SegmentTree<int, MaxMonoid<int>>(values);
        int[] sorted = [.. values.OrderDescending()];
        double log = Math.Log2(n);
        double worst = 0;
        foreach (int k in new[] { 0, 1, 2, 5, 20, 100, 1_000 })
        {
            if (k > n)
            {
                continue;
            }

            int threshold = k == 0 ? 1_000_000 : sorted[k - 1];
            int calls = 0;
            int found = tree.EnumerateMatches(v => { calls++; return v >= threshold; }).Count();
            Assert.Equal(values.Count(v => v >= threshold), found);
            worst = Math.Max(worst, calls / ((found + 1) * log));

            // A range in the middle, not aligned to any block.
            int index = (n / 4) + 3;
            int count = n / 2;
            calls = 0;
            found = tree.EnumerateMatches(index, count, v => { calls++; return v >= threshold; }).Count();
            Assert.Equal(values.Skip(index).Take(count).Count(v => v >= threshold), found);
            worst = Math.Max(worst, calls / ((found + 1) * log));
        }

        // Climb and descend: about 2 log₂ n per match, with a test of each child on the way down.
        Assert.True(worst <= 4, $"Predicate calls reached {worst:0.00} × (k + 1) log₂ n.");
    }

    [Fact]
    public void PredicateThatRulesNothingOut_CallsAtMostTwicePerElement()
    {
        int[] values = [.. Enumerable.Range(0, 10_000).Select(i => i % 7)];
        var tree = new SegmentTree<int, MaxMonoid<int>>(values);
        int calls = 0;
        Assert.Equal(10_000, tree.EnumerateMatches(_ => { calls++; return true; }).Count());
        Assert.InRange(calls, 10_000, 20_000);

        calls = 0;
        Assert.Equal(5_000, tree.EnumerateMatches(2_500, 5_000, _ => { calls++; return true; }).Count());
        Assert.InRange(calls, 5_000, 10_000);
    }

    #endregion

    #region Edge cases

    private static SegmentTree<int, MaxMonoid<int>> Readings() => new([4, 9, 1, 9, 2, 7]);

    [Fact]
    public void Empty_FindsNothingAndNeverCallsThePredicate()
    {
        var tree = new SegmentTree<int, MaxMonoid<int>>(0);
        Predicate<int> fail = _ => throw new InvalidOperationException("called");
        Assert.Empty(tree.EnumerateMatches(fail));
        Assert.Empty(tree.EnumerateMatches(0, 0, fail));
        Assert.Empty(tree.EnumerateMatches(.., fail));
    }

    [Fact]
    public void SingleElement_FoundOrNot()
    {
        var tree = new SegmentTree<int, MaxMonoid<int>>([3]);
        Assert.Equal([(0, 3)], tree.EnumerateMatches(v => v >= 3));
        Assert.Empty(tree.EnumerateMatches(v => v >= 4));
        Assert.Equal([(0, 3)], tree.EnumerateMatches(0, 1, v => v >= 3));
        Assert.Equal([(0, 3)], tree.EnumerateMatches(^1.., v => v >= 3));
    }

    [Fact]
    public void EmptyRange_FindsNothingAndNeverCallsThePredicate()
    {
        var tree = Readings();
        Predicate<int> fail = _ => throw new InvalidOperationException("called");
        Assert.Empty(tree.EnumerateMatches(3, 0, fail));
        Assert.Empty(tree.EnumerateMatches(tree.Count, 0, fail));
        Assert.Empty(tree.EnumerateMatches(2..2, fail));
        Assert.Empty(tree.EnumerateMatches(^0.., fail));
    }

    [Fact]
    public void EveryElementMatching_ReturnsTheRange()
    {
        var tree = Readings();
        Assert.Equal(tree.Index(), tree.EnumerateMatches(_ => true));
        Assert.Equal(tree.Index().Skip(1).Take(4), tree.EnumerateMatches(1, 4, v => v >= 0));
    }

    [Fact]
    public void NoElementMatching_ReturnsNothing()
    {
        var tree = Readings();
        Assert.Empty(tree.EnumerateMatches(v => v >= 10));
        Assert.Empty(tree.EnumerateMatches(2, 4, _ => false));
        Assert.Empty(tree.EnumerateMatches(2..3, v => v >= 2));
    }

    [Fact]
    public void Matches_InIndexOrder_WithinTheRange()
    {
        var tree = Readings(); // 4 9 1 9 2 7
        Assert.Equal([(1, 9), (3, 9), (5, 7)], tree.EnumerateMatches(v => v >= 7));
        Assert.Equal([(3, 9), (5, 7)], tree.EnumerateMatches(2, 4, v => v >= 7));
        Assert.Equal([(3, 9)], tree.EnumerateMatches(2..5, v => v >= 7));
        Assert.Equal([(5, 7)], tree.EnumerateMatches(^2.., v => v >= 7));

        foreach (var (index, value) in tree.EnumerateMatches(v => v >= 9))
        {
            Assert.Equal(tree[index], value);
        }
    }

    [Fact]
    public void PaddedTree_NeverTestsThePadding()
    {
        // Five elements pad to eight leaves, which hold the minimum's identity, int.MaxValue. Blocks that reach into
        // the padding lie outside every range searched, so the predicate never sees them.
        var tree = new SegmentTree<int, MinMonoid<int>>([5, 1, 6, 3, 8]);
        Assert.Equal([(1, 1), (3, 3)], tree.EnumerateMatches(v => { Assert.NotEqual(int.MaxValue, v); return v <= 3; }));
    }

    [Fact]
    public void Lazy_PredicateRunsOnlyWhenEnumerated()
    {
        var tree = Readings();
        int calls = 0;
        var matches = tree.EnumerateMatches(v => { calls++; return v >= 7; });
        Assert.Equal(0, calls);
        using var e = matches.GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.Equal((1, 9), e.Current);
        Assert.True(calls > 0);
    }

    [Fact]
    public void Enumerable_CanBeEnumeratedAgain_AndReset()
    {
        var tree = Readings();
        var matches = tree.EnumerateMatches(1..6, v => v >= 7);
        (int, int)[] expected = [(1, 9), (3, 9), (5, 7)];
        Assert.Equal(expected, matches);
        Assert.Equal(expected, matches);

        IEnumerator<(int Index, int Value)> e = matches.GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.True(e.MoveNext());
        e.Reset();
        var again = new List<(int, int)>();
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
    public void DefaultEnumerable_IsEmpty()
    {
        Assert.Empty(default(SegmentTree<int, MaxMonoid<int>>.MatchEnumerable));
        var e = default(SegmentTree<int, MaxMonoid<int>>.MatchEnumerator);
        Assert.False(e.MoveNext());
    }

    [Fact]
    public void ThrowingPredicate_LeavesTheEnumeratorUsable()
    {
        var tree = Readings(); // 4 9 1 9 2 7
        bool fail = true;
        using var e = tree.EnumerateMatches(v => fail && v == 1 ? throw new InvalidOperationException("once") : v >= 7).GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.Equal(1, e.Current.Index);
        Assert.Throws<InvalidOperationException>(() => e.MoveNext());
        fail = false;
        Assert.True(e.MoveNext());
        Assert.Equal(3, e.Current.Index);
        Assert.True(e.MoveNext());
        Assert.Equal(5, e.Current.Index);
        Assert.False(e.MoveNext());
    }

    #endregion

    #region Arguments

    [Fact]
    public void NullPredicate_Throws()
    {
        var tree = Readings();
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => tree.EnumerateMatches(null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => tree.EnumerateMatches(0, 1, null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => tree.EnumerateMatches(0..1, null!)).ParamName);
    }

    [Fact]
    public void InvalidRange_Throws()
    {
        var tree = Readings();
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => tree.EnumerateMatches(-1, 1, _ => true)).ParamName);
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => tree.EnumerateMatches(0, -1, _ => true)).ParamName);
        Assert.Throws<ArgumentException>(() => tree.EnumerateMatches(5, 2, _ => true));
        Assert.Throws<ArgumentException>(() => tree.EnumerateMatches(7, 0, _ => true));
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => tree.EnumerateMatches(2..7, _ => true)).ParamName);
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => tree.EnumerateMatches(4..2, _ => true)).ParamName);
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => tree.EnumerateMatches(^7.., _ => true)).ParamName);
    }

    #endregion

    #region Changes during enumeration

    [Fact]
    public void SetDuringEnumeration_IsSeenAhead_AndNotRevisitedBehind()
    {
        var tree = Readings(); // 4 9 1 9 2 7
        var found = new List<int>();
        foreach (var (index, _) in tree.EnumerateMatches(v => v >= 7))
        {
            found.Add(index);
            if (index == 1)
            {
                tree[0] = 8; // behind: not revisited
                tree[2] = 8; // ahead: now matches
                tree[5] = 0; // ahead: no longer matches
            }
        }

        Assert.Equal([1, 2, 3], found);
        tree.CheckInvariants();
    }

    [Fact]
    public void SetBeforeAndBetweenMoves_IsSeen()
    {
        var tree = new SegmentTree<int, MaxMonoid<int>>(16);
        tree[12] = 5;
        using var e = tree.EnumerateMatches(v => v >= 5).GetEnumerator();
        tree[3] = 6; // set before the first MoveNext: seen, as the walk has not started
        Assert.True(e.MoveNext());
        Assert.Equal((3, 6), e.Current);
        tree[12] = 4;
        tree[14] = 9;
        Assert.True(e.MoveNext());
        Assert.Equal((14, 9), e.Current);
        Assert.False(e.MoveNext());
    }

    #endregion
}
