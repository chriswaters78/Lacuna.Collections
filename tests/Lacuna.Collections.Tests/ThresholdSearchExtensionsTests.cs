using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// <see cref="ThresholdSearchExtensions"/> against <see cref="List{T}.FindIndex(int, Predicate{T})"/> and
/// <see cref="List{T}.FindLastIndex(int, Predicate{T})"/> over the entries in key order, with random changes, for
/// results and for exceptions alike, by index and by key, with the maximum and with the minimum, and the
/// <c>Enumerate</c> methods against a filter of the entries; then the edge cases.
/// </summary>
public class ThresholdSearchExtensionsTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    #region Model

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Int_MatchListFindIndex(int seed) =>
        Run(
            seed,
            random => random.Next(-50, 50),
            random => random.Next(10) switch
            {
                0 => int.MinValue,
                1 => int.MaxValue,
                _ => random.Next(-55, 55),
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_DoubleWithNaN_MatchListFindIndex(int seed) =>
        Run(
            seed,
            random => random.Next(40) == 0 ? double.NaN : Math.Round(random.NextDouble() * 100, 1),
            random => random.Next(10) switch
            {
                0 => double.NegativeInfinity,
                1 => double.PositiveInfinity,
                _ => Math.Round(random.NextDouble() * 110 - 5, 1),
            });

    private static void Run<TValue>(int seed, Func<Random, TValue> nextValue, Func<Random, TValue> nextThreshold)
        where TValue : INumber<TValue>, IMinMaxValue<TValue>
    {
        var random = new Random(seed);
        var highs = new AggregatingSortedDictionary<int, TValue, MaxMonoid<TValue>>();
        var lows = new AggregatingSortedDictionary<int, TValue, MinMonoid<TValue>>();
        for (int step = 0; step < 4_000; step++)
        {
            int key = random.Next(300);
            if (random.Next(3) == 0)
            {
                Assert.Equal(highs.Remove(key), lows.Remove(key));
            }
            else
            {
                TValue value = nextValue(random);
                highs[key] = value;
                lows[key] = value;
            }

            if (step % 10 != 0)
            {
                continue;
            }

            List<KeyValuePair<int, TValue>> entries = [.. highs];
            for (int i = 0; i < 8; i++)
            {
                TValue threshold = nextThreshold(random);

                // NaN propagates through the maximum and the minimum, so it counts as meeting every threshold.
                Predicate<KeyValuePair<int, TValue>> atLeast = e => e.Value >= threshold || TValue.IsNaN(e.Value);
                Predicate<KeyValuePair<int, TValue>> atMost = e => e.Value <= threshold || TValue.IsNaN(e.Value);

                int start = random.Next(-2, entries.Count + 3);
                int probe = random.Next(-5, 306);

                Assert.Equal(entries.FindIndex(atLeast), highs.IndexOfFirstAtLeast(threshold));
                Assert.Equal(entries.FindLastIndex(atLeast), highs.IndexOfLastAtLeast(threshold));
                AssertSame(() => entries.FindIndex(start, atLeast), () => highs.IndexOfFirstAtLeast(threshold, start));
                AssertSame(() => entries.FindLastIndex(start, atLeast), () => highs.IndexOfLastAtLeast(threshold, start));
                AssertEntry(entries, entries.FindIndex(atLeast), highs.TryGetFirstAtLeast(threshold, out var entry), entry);
                AssertEntry(entries, entries.FindLastIndex(atLeast), highs.TryGetLastAtLeast(threshold, out entry), entry);
                AssertEntry(entries, FirstFrom(entries, probe, atLeast), highs.TryGetFirstAtLeast(threshold, probe, out entry), entry);
                AssertEntry(entries, LastUpTo(entries, probe, atLeast), highs.TryGetLastAtLeast(threshold, probe, out entry), entry);

                Assert.Equal(entries.FindIndex(atMost), lows.IndexOfFirstAtMost(threshold));
                Assert.Equal(entries.FindLastIndex(atMost), lows.IndexOfLastAtMost(threshold));
                AssertSame(() => entries.FindIndex(start, atMost), () => lows.IndexOfFirstAtMost(threshold, start));
                AssertSame(() => entries.FindLastIndex(start, atMost), () => lows.IndexOfLastAtMost(threshold, start));
                AssertEntry(entries, entries.FindIndex(atMost), lows.TryGetFirstAtMost(threshold, out entry), entry);
                AssertEntry(entries, entries.FindLastIndex(atMost), lows.TryGetLastAtMost(threshold, out entry), entry);
                AssertEntry(entries, FirstFrom(entries, probe, atMost), lows.TryGetFirstAtMost(threshold, probe, out entry), entry);
                AssertEntry(entries, LastUpTo(entries, probe, atMost), lows.TryGetLastAtMost(threshold, probe, out entry), entry);

                // Every match, against a filter of the window.
                int index = random.Next(entries.Count + 1);
                int count = random.Next(entries.Count - index + 1);
                int lowKey = random.Next(-5, 306);
                int highKey = lowKey + random.Next(120);
                Predicate<KeyValuePair<int, TValue>> inKeys = e => e.Key >= lowKey && e.Key <= highKey;
                Assert.Equal(entries.FindAll(atLeast), highs.EnumerateAtLeast(threshold));
                Assert.Equal(entries.GetRange(index, count).FindAll(atLeast), highs.EnumerateAtLeastRange(threshold, index, count));
                Assert.Equal(entries.FindAll(e => inKeys(e) && atLeast(e)), highs.EnumerateAtLeastBetween(threshold, lowKey, highKey));
                Assert.Equal(entries.FindAll(atMost), lows.EnumerateAtMost(threshold));
                Assert.Equal(entries.GetRange(index, count).FindAll(atMost), lows.EnumerateAtMostRange(threshold, index, count));
                Assert.Equal(entries.FindAll(e => inKeys(e) && atMost(e)), lows.EnumerateAtMostBetween(threshold, lowKey, highKey));
            }
        }
    }

    private static int FirstFrom<TValue>(List<KeyValuePair<int, TValue>> entries, int fromKey, Predicate<KeyValuePair<int, TValue>> meets) =>
        entries.FindIndex(e => e.Key >= fromKey && meets(e));

    private static int LastUpTo<TValue>(List<KeyValuePair<int, TValue>> entries, int throughKey, Predicate<KeyValuePair<int, TValue>> meets) =>
        entries.FindLastIndex(e => e.Key <= throughKey && meets(e));

    private static void AssertEntry<TValue>(List<KeyValuePair<int, TValue>> entries, int expected, bool found, KeyValuePair<int, TValue> entry)
    {
        Assert.Equal(expected >= 0, found);
        Assert.Equal(expected >= 0 ? entries[expected] : default, entry);
    }

    /// <summary>Both return the same index, or both throw <see cref="ArgumentOutOfRangeException"/>.</summary>
    private static void AssertSame(Func<int> expected, Func<int> actual)
    {
        int want;
        try
        {
            want = expected();
        }
        catch (ArgumentOutOfRangeException)
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => actual());
            Assert.Equal("startIndex", e.ParamName);
            return;
        }

        Assert.Equal(want, actual());
    }

    #endregion

    #region Edge cases, by index

    private static AggregatingSortedDictionary<int, int, MaxMonoid<int>> Gusts() =>
        new() { [600] = 22, [630] = 41, [700] = 28, [730] = 41, [800] = 35 };

    private static AggregatingSortedDictionary<int, int, MinMonoid<int>> Lows() =>
        new() { [600] = 22, [630] = 3, [700] = 28, [730] = 3, [800] = 15 };

    [Fact]
    public void AtLeast_FindsFirstAndLast()
    {
        var gusts = Gusts();
        Assert.Equal(1, gusts.IndexOfFirstAtLeast(40));
        Assert.Equal(1, gusts.IndexOfFirstAtLeast(41)); // equal counts
        Assert.Equal(-1, gusts.IndexOfFirstAtLeast(42));
        Assert.Equal(3, gusts.IndexOfFirstAtLeast(40, 2));
        Assert.Equal(-1, gusts.IndexOfFirstAtLeast(40, 4));
        Assert.Equal(-1, gusts.IndexOfFirstAtLeast(40, 5)); // startIndex == Count finds nothing

        Assert.Equal(3, gusts.IndexOfLastAtLeast(40));
        Assert.Equal(1, gusts.IndexOfLastAtLeast(40, 2));
        Assert.Equal(-1, gusts.IndexOfLastAtLeast(40, 0));
        Assert.Equal(4, gusts.IndexOfLastAtLeast(30));
    }

    [Fact]
    public void AtMost_FindsFirstAndLast()
    {
        var lows = Lows();
        Assert.Equal(1, lows.IndexOfFirstAtMost(5));
        Assert.Equal(1, lows.IndexOfFirstAtMost(3)); // equal counts
        Assert.Equal(-1, lows.IndexOfFirstAtMost(2));
        Assert.Equal(3, lows.IndexOfFirstAtMost(5, 2));
        Assert.Equal(-1, lows.IndexOfFirstAtMost(5, 4));
        Assert.Equal(-1, lows.IndexOfFirstAtMost(5, 5));

        Assert.Equal(3, lows.IndexOfLastAtMost(5));
        Assert.Equal(1, lows.IndexOfLastAtMost(5, 2));
        Assert.Equal(-1, lows.IndexOfLastAtMost(5, 0));
        Assert.Equal(4, lows.IndexOfLastAtMost(20));
    }

    [Fact]
    public void Empty_FindsNothing()
    {
        var highs = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(0));
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(0, 0));
        Assert.Equal(-1, highs.IndexOfLastAtLeast(0));
        Assert.Equal(-1, highs.IndexOfLastAtLeast(0, -1));
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(int.MinValue));
        Assert.Equal(-1, highs.IndexOfLastAtLeast(int.MinValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => highs.IndexOfFirstAtLeast(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => highs.IndexOfLastAtLeast(0, 0));

        var lows = new AggregatingSortedDictionary<int, int, MinMonoid<int>>();
        Assert.Equal(-1, lows.IndexOfFirstAtMost(0));
        Assert.Equal(-1, lows.IndexOfLastAtMost(0));
        Assert.Equal(-1, lows.IndexOfFirstAtMost(int.MaxValue));
        Assert.Equal(-1, lows.IndexOfLastAtMost(int.MaxValue, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => lows.IndexOfFirstAtMost(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => lows.IndexOfLastAtMost(0, 0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void IndexOfFirst_StartOutOfRange_Throws(int startIndex)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Gusts().IndexOfFirstAtLeast(40, startIndex));
        Assert.Equal("startIndex", e.ParamName);
        Assert.Equal(startIndex, e.ActualValue);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Lows().IndexOfFirstAtMost(5, startIndex)).ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void IndexOfLast_StartOutOfRange_Throws(int startIndex)
    {
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Gusts().IndexOfLastAtLeast(40, startIndex)).ParamName);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Lows().IndexOfLastAtMost(5, startIndex)).ParamName);
    }

    [Fact]
    public void ThresholdBeyondIdentity_EveryValueQualifies()
    {
        var gusts = Gusts();
        Assert.Equal(0, gusts.IndexOfFirstAtLeast(int.MinValue));
        Assert.Equal(2, gusts.IndexOfFirstAtLeast(int.MinValue, 2));
        Assert.Equal(4, gusts.IndexOfLastAtLeast(int.MinValue));

        var lows = Lows();
        Assert.Equal(0, lows.IndexOfFirstAtMost(int.MaxValue));
        Assert.Equal(2, lows.IndexOfFirstAtMost(int.MaxValue, 2));
        Assert.Equal(4, lows.IndexOfLastAtMost(int.MaxValue));

        var highs = new AggregatingSortedDictionary<int, double, MaxMonoid<double>> { [1] = double.NegativeInfinity, [2] = 3 };
        Assert.Equal(0, highs.IndexOfFirstAtLeast(double.NegativeInfinity));
        Assert.Equal(1, highs.IndexOfLastAtLeast(double.NegativeInfinity));
        Assert.Equal(1, highs.IndexOfFirstAtLeast(-1e300));
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(double.PositiveInfinity));

        var mins = new AggregatingSortedDictionary<int, double, MinMonoid<double>> { [1] = double.PositiveInfinity, [2] = 3 };
        Assert.Equal(0, mins.IndexOfFirstAtMost(double.PositiveInfinity));
        Assert.Equal(1, mins.IndexOfFirstAtMost(1e300));
        Assert.Equal(-1, mins.IndexOfFirstAtMost(double.NegativeInfinity));
    }

    [Fact]
    public void NaNThreshold_Throws()
    {
        var highs = new AggregatingSortedDictionary<int, double, MaxMonoid<double>> { [5] = 1 };
        var lows = new AggregatingSortedDictionary<int, double, MinMonoid<double>> { [5] = 1 };
        Action[] calls =
        [
            () => highs.IndexOfFirstAtLeast(double.NaN),
            () => highs.IndexOfLastAtLeast(double.NaN),
            () => highs.IndexOfFirstAtLeast(double.NaN, 0),
            () => highs.IndexOfLastAtLeast(double.NaN, 0),
            () => highs.TryGetFirstAtLeast(double.NaN, out _),
            () => highs.TryGetLastAtLeast(double.NaN, out _),
            () => highs.TryGetFirstAtLeast(double.NaN, 9, out _),
            () => highs.TryGetLastAtLeast(double.NaN, 0, out _), // before every key: still checked
            () => lows.IndexOfFirstAtMost(double.NaN),
            () => lows.IndexOfLastAtMost(double.NaN),
            () => lows.IndexOfFirstAtMost(double.NaN, 0),
            () => lows.IndexOfLastAtMost(double.NaN, 0),
            () => lows.TryGetFirstAtMost(double.NaN, out _),
            () => lows.TryGetLastAtMost(double.NaN, out _),
            () => lows.TryGetFirstAtMost(double.NaN, 9, out _),
            () => lows.TryGetLastAtMost(double.NaN, 0, out _),
        ];
        Assert.All(calls, call => Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(call).ParamName));
    }

    [Fact]
    public void NaNValue_StopsTheSearch()
    {
        var highs = new AggregatingSortedDictionary<int, double, MaxMonoid<double>> { [1] = 1, [2] = double.NaN, [3] = 9, [4] = 2 };
        Assert.Equal(1, highs.IndexOfFirstAtLeast(5));
        Assert.Equal(2, highs.IndexOfFirstAtLeast(5, 2));
        Assert.Equal(2, highs.IndexOfLastAtLeast(5));
        Assert.Equal(1, highs.IndexOfLastAtLeast(5, 1));

        var lows = new AggregatingSortedDictionary<int, double, MinMonoid<double>> { [1] = 9, [2] = double.NaN, [3] = 1, [4] = 8 };
        Assert.Equal(1, lows.IndexOfFirstAtMost(5));
        Assert.Equal(2, lows.IndexOfFirstAtMost(5, 2));
        Assert.Equal(2, lows.IndexOfLastAtMost(5));
    }

    #endregion

    #region Edge cases, by key

    [Fact]
    public void ByKey_KeyIsInclusiveAndNeedNotBePresent()
    {
        var gusts = Gusts();
        Assert.True(gusts.TryGetFirstAtLeast(40, 630, out var entry));
        Assert.Equal(new(630, 41), entry);
        Assert.True(gusts.TryGetFirstAtLeast(40, 645, out entry));
        Assert.Equal(new(730, 41), entry);
        Assert.True(gusts.TryGetLastAtLeast(40, 730, out entry));
        Assert.Equal(new(730, 41), entry);
        Assert.True(gusts.TryGetLastAtLeast(40, 715, out entry));
        Assert.Equal(new(630, 41), entry);

        var lows = Lows();
        Assert.True(lows.TryGetFirstAtMost(5, 645, out entry));
        Assert.Equal(new(730, 3), entry);
        Assert.True(lows.TryGetLastAtMost(5, 715, out entry));
        Assert.Equal(new(630, 3), entry);
    }

    [Fact]
    public void ByKey_NoneFound_ReturnsFalseAndDefault()
    {
        var gusts = Gusts();
        Assert.False(gusts.TryGetFirstAtLeast(40, 731, out var entry));
        Assert.Equal(default, entry);
        Assert.False(gusts.TryGetLastAtLeast(40, 629, out entry));
        Assert.Equal(default, entry);
        Assert.False(gusts.TryGetLastAtLeast(0, 599, out entry)); // before every key
        Assert.False(gusts.TryGetFirstAtLeast(0, 801, out entry)); // after every key
        Assert.False(gusts.TryGetFirstAtLeast(42, out entry));
        Assert.False(gusts.TryGetLastAtLeast(42, out entry));

        var lows = Lows();
        Assert.False(lows.TryGetFirstAtMost(5, 731, out entry));
        Assert.False(lows.TryGetLastAtMost(5, 629, out entry));
        Assert.False(lows.TryGetLastAtMost(int.MaxValue, 599, out entry));
        Assert.False(lows.TryGetFirstAtMost(2, out entry));
        Assert.False(lows.TryGetLastAtMost(2, out entry));
    }

    [Fact]
    public void ByKey_Empty_ReturnsFalse()
    {
        var highs = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        Assert.False(highs.TryGetFirstAtLeast(int.MinValue, out _));
        Assert.False(highs.TryGetLastAtLeast(int.MinValue, out _));
        Assert.False(highs.TryGetFirstAtLeast(int.MinValue, 0, out _));
        Assert.False(highs.TryGetLastAtLeast(int.MinValue, 0, out _));

        var lows = new AggregatingSortedDictionary<int, int, MinMonoid<int>>();
        Assert.False(lows.TryGetFirstAtMost(int.MaxValue, out _));
        Assert.False(lows.TryGetLastAtMost(int.MaxValue, out _));
        Assert.False(lows.TryGetFirstAtMost(int.MaxValue, 0, out _));
        Assert.False(lows.TryGetLastAtMost(int.MaxValue, 0, out _));
    }

    [Fact]
    public void ByKey_ThresholdBeyondIdentity_ReturnsStartOrLast()
    {
        var gusts = Gusts();
        Assert.True(gusts.TryGetFirstAtLeast(int.MinValue, 645, out var entry));
        Assert.Equal(700, entry.Key);
        Assert.True(gusts.TryGetLastAtLeast(int.MinValue, 645, out entry));
        Assert.Equal(630, entry.Key);
        Assert.True(Lows().TryGetLastAtMost(int.MaxValue, out entry));
        Assert.Equal(800, entry.Key);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        AggregatingSortedDictionary<string, int, MaxMonoid<int>> noHighs = null!;
        AggregatingSortedDictionary<string, int, MinMonoid<int>> noLows = null!;
        Action[] nullDictionary =
        [
            () => noHighs.IndexOfFirstAtLeast(1),
            () => noHighs.IndexOfFirstAtLeast(1, 0),
            () => noHighs.IndexOfLastAtLeast(1),
            () => noHighs.IndexOfLastAtLeast(1, 0),
            () => noHighs.TryGetFirstAtLeast(1, out _),
            () => noHighs.TryGetFirstAtLeast(1, "a@example.com", out _),
            () => noHighs.TryGetLastAtLeast(1, out _),
            () => noHighs.TryGetLastAtLeast(1, "a@example.com", out _),
            () => noLows.IndexOfFirstAtMost(1),
            () => noLows.IndexOfFirstAtMost(1, 0),
            () => noLows.IndexOfLastAtMost(1),
            () => noLows.IndexOfLastAtMost(1, 0),
            () => noLows.TryGetFirstAtMost(1, out _),
            () => noLows.TryGetFirstAtMost(1, "a@example.com", out _),
            () => noLows.TryGetLastAtMost(1, out _),
            () => noLows.TryGetLastAtMost(1, "a@example.com", out _),
        ];
        Assert.All(nullDictionary, call => Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(call).ParamName));

        var highs = new AggregatingSortedDictionary<string, int, MaxMonoid<int>> { ["a@example.com"] = 1 };
        var lows = new AggregatingSortedDictionary<string, int, MinMonoid<int>> { ["a@example.com"] = 1 };
        var flags = new AggregatingSortedDictionary<string, bool, AnyMonoid> { ["a@example.com"] = true };
        Action[] nullFromKey =
        [
            () => highs.TryGetFirstAtLeast(1, null!, out _),
            () => lows.TryGetFirstAtMost(1, null!, out _),
            () => flags.TryGetFirstTrue(null!, out _),
        ];
        Assert.All(nullFromKey, call => Assert.Equal("fromKey", Assert.Throws<ArgumentNullException>(call).ParamName));

        Action[] nullThroughKey =
        [
            () => highs.TryGetLastAtLeast(1, null!, out _),
            () => lows.TryGetLastAtMost(1, null!, out _),
            () => flags.TryGetLastTrue(null!, out _),
        ];
        Assert.All(nullThroughKey, call => Assert.Equal("throughKey", Assert.Throws<ArgumentNullException>(call).ParamName));
    }

    #endregion

    #region Every match

    [Fact]
    public void EnumerateAtLeast_ListsEveryMatchInKeyOrder()
    {
        var gusts = Gusts();
        Assert.Equal([new(630, 41), new(730, 41), new(800, 35)], gusts.EnumerateAtLeast(35));
        Assert.Equal([new(730, 41), new(800, 35)], gusts.EnumerateAtLeastBetween(35, 645, 900));
        Assert.Equal([new KeyValuePair<int, int>(630, 41)], gusts.EnumerateAtLeastRange(35, 0, 3));
        Assert.Empty(gusts.EnumerateAtLeast(42));
        Assert.Equal(gusts, gusts.EnumerateAtLeast(int.MinValue));
    }

    [Fact]
    public void EnumerateAtMost_ListsEveryMatchInKeyOrder()
    {
        var lows = Lows();
        Assert.Equal([new(630, 3), new(730, 3), new(800, 15)], lows.EnumerateAtMost(15));
        Assert.Equal([new KeyValuePair<int, int>(630, 3)], lows.EnumerateAtMostBetween(15, 600, 700));
        Assert.Equal([new KeyValuePair<int, int>(800, 15)], lows.EnumerateAtMostRange(15, 4, 1));
        Assert.Empty(lows.EnumerateAtMost(2));
        Assert.Equal(lows, lows.EnumerateAtMost(int.MaxValue));
    }

    [Fact]
    public void Enumerate_Empty_FindsNothing()
    {
        Assert.Empty(new AggregatingSortedDictionary<int, int, MaxMonoid<int>>().EnumerateAtLeast(0));
        Assert.Empty(new AggregatingSortedDictionary<int, int, MinMonoid<int>>().EnumerateAtMostRange(0, 0, 0));
        Assert.Empty(new AggregatingSortedDictionary<int, bool, AnyMonoid>().EnumerateTrueBetween(1, 9));
    }

    [Fact]
    public void Enumerate_NaNValue_IsReportedAndDoesNotHideMatches()
    {
        // The maximum of every run that contains 07:00 is NaN; the matches either side of it must still be found.
        var levels = new AggregatingSortedDictionary<int, double, MaxMonoid<double>>();
        var lows = new AggregatingSortedDictionary<int, double, MinMonoid<double>>();
        double[] values = [1.0, 3.0, 1.0, double.NaN, 1.0, 3.0, 1.0, 1.0, 3.0];
        for (int i = 0; i < values.Length; i++)
        {
            levels[i] = values[i];
            lows[i] = -values[i];
        }

        Assert.Equal([1, 3, 5, 8], levels.EnumerateAtLeast(2.0).Select(e => e.Key));
        Assert.Equal([1, 3, 5, 8], lows.EnumerateAtMost(-2.0).Select(e => e.Key));
        Assert.Equal([3, 5], levels.EnumerateAtLeastBetween(2.0, 2, 7).Select(e => e.Key));
    }

    [Fact]
    public void EnumerateTrue_ListsEveryTrueValue()
    {
        var flags = new AggregatingSortedDictionary<int, bool, AnyMonoid>
        {
            [1] = false, [2] = true, [3] = false, [5] = false, [8] = true, [13] = true, [21] = false,
        };

        Assert.Equal([2, 8, 13], flags.EnumerateTrue().Select(e => e.Key));
        Assert.Equal([8, 13], flags.EnumerateTrueBetween(3, 20).Select(e => e.Key));
        Assert.Equal([2], flags.EnumerateTrueRange(0, 4).Select(e => e.Key));
        Assert.Empty(flags.EnumerateTrueBetween(14, 21));
    }

    [Fact]
    public void EnumerateTrue_MatchesFilter_OnRandomFlags()
    {
        var random = new Random(7);
        var flags = new AggregatingSortedDictionary<int, bool, AnyMonoid>();
        for (int i = 0; i < 2_000; i++)
        {
            flags[random.Next(5_000)] = random.Next(50) == 0;
        }

        List<KeyValuePair<int, bool>> entries = [.. flags];
        for (int i = 0; i < 50; i++)
        {
            int index = random.Next(entries.Count + 1);
            int count = random.Next(entries.Count - index + 1);
            int low = random.Next(-10, 5_010);
            int high = low + random.Next(1_000);
            Assert.Equal(entries.FindAll(e => e.Value), flags.EnumerateTrue());
            Assert.Equal(entries.GetRange(index, count).FindAll(e => e.Value), flags.EnumerateTrueRange(index, count));
            Assert.Equal(entries.FindAll(e => e.Value && e.Key >= low && e.Key <= high), flags.EnumerateTrueBetween(low, high));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FirstAndLastTrue_MatchListFindIndex_OnRandomFlags(int seed)
    {
        var random = new Random(seed);
        var flags = new AggregatingSortedDictionary<int, bool, AnyMonoid>();
        for (int k = 0; k < 400; k++)
        {
            int key = random.Next(300);
            if (random.Next(5) == 0)
            {
                flags.Remove(key);
            }
            else
            {
                flags[key] = random.Next(8) == 0;   // sparse true values
            }

            var entries = flags.ToList();
            int start = random.Next(entries.Count + 1);
            Assert.Equal(entries.FindIndex(e => e.Value), flags.IndexOfFirstTrue());
            Assert.Equal(entries.FindIndex(start, e => e.Value), flags.IndexOfFirstTrue(start));
            Assert.Equal(entries.FindLastIndex(e => e.Value), flags.IndexOfLastTrue());
            if (entries.Count > 0)
            {
                int back = random.Next(entries.Count);
                Assert.Equal(entries.FindLastIndex(back, e => e.Value), flags.IndexOfLastTrue(back));
            }

            int probe = random.Next(-5, 306);
            AssertEntry(entries, FirstFrom(entries, probe, e => e.Value), flags.TryGetFirstTrue(probe, out var entry), entry);
            AssertEntry(entries, LastUpTo(entries, probe, e => e.Value), flags.TryGetLastTrue(probe, out entry), entry);
            AssertEntry(entries, entries.FindIndex(e => e.Value), flags.TryGetFirstTrue(out entry), entry);
            AssertEntry(entries, entries.FindLastIndex(e => e.Value), flags.TryGetLastTrue(out entry), entry);
        }
    }

    [Fact]
    public void FirstAndLastTrue_EdgeCases()
    {
        var flags = new AggregatingSortedDictionary<int, bool, AnyMonoid>();
        Assert.Equal(-1, flags.IndexOfFirstTrue());
        Assert.Equal(-1, flags.IndexOfLastTrue());
        Assert.Equal(-1, flags.IndexOfLastTrue(-1));
        Assert.False(flags.TryGetFirstTrue(out var entry));
        Assert.Equal(default, entry);
        Assert.False(flags.TryGetLastTrue(5, out _));

        flags[1] = false;
        flags[4] = true;
        flags[7] = false;
        flags[9] = true;
        Assert.Equal(1, flags.IndexOfFirstTrue());
        Assert.Equal(3, flags.IndexOfFirstTrue(2));
        Assert.Equal(-1, flags.IndexOfFirstTrue(4));
        Assert.Equal(1, flags.IndexOfLastTrue(2));
        Assert.True(flags.TryGetFirstTrue(4, out entry));       // inclusive, and the key is present
        Assert.Equal(4, entry.Key);
        Assert.True(flags.TryGetFirstTrue(5, out entry));       // the key need not be present
        Assert.Equal(9, entry.Key);
        Assert.True(flags.TryGetLastTrue(8, out entry));
        Assert.Equal(4, entry.Key);
        Assert.False(flags.TryGetLastTrue(3, out _));

        Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfFirstTrue(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfFirstTrue(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfLastTrue(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfLastTrue(-1));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, bool, AnyMonoid>)null!).IndexOfFirstTrue());
    }

    [Fact]
    public void Enumerate_InvalidArguments_Throw()
    {
        var levels = new AggregatingSortedDictionary<int, double, MaxMonoid<double>> { [1] = 1.0, [2] = 2.0 };
        var lows = new AggregatingSortedDictionary<int, double, MinMonoid<double>> { [1] = 1.0, [2] = 2.0 };
        var flags = new AggregatingSortedDictionary<string, bool, AnyMonoid> { ["a"] = true };

        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => levels.EnumerateAtLeast(double.NaN)).ParamName);
        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => levels.EnumerateAtLeastRange(double.NaN, 0, 1)).ParamName);
        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => levels.EnumerateAtLeastBetween(double.NaN, 1, 2)).ParamName);
        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => lows.EnumerateAtMost(double.NaN)).ParamName);
        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => lows.EnumerateAtMostRange(double.NaN, 0, 1)).ParamName);
        Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(() => lows.EnumerateAtMostBetween(double.NaN, 1, 2)).ParamName);

        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => levels.EnumerateAtLeastRange(0.0, 0, -1)).ParamName);
        Assert.Throws<ArgumentException>(() => lows.EnumerateAtMostRange(0.0, 1, 2));
        Assert.Throws<ArgumentException>(() => levels.EnumerateAtLeastBetween(0.0, 2, 1));
        Assert.Throws<ArgumentException>(() => flags.EnumerateTrueRange(1, 1));
        Assert.Throws<ArgumentException>(() => flags.EnumerateTrueBetween("b", "a"));
        Assert.Equal("lowerKey", Assert.Throws<ArgumentNullException>(() => flags.EnumerateTrueBetween(null!, "a")).ParamName);
        Assert.Equal("upperKey", Assert.Throws<ArgumentNullException>(() => flags.EnumerateTrueBetween("a", null!)).ParamName);

        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MaxMonoid<double>>)null!).EnumerateAtLeast(1.0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MaxMonoid<double>>)null!).EnumerateAtLeastRange(1.0, 0, 0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MaxMonoid<double>>)null!).EnumerateAtLeastBetween(1.0, 0, 0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MinMonoid<double>>)null!).EnumerateAtMost(1.0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MinMonoid<double>>)null!).EnumerateAtMostRange(1.0, 0, 0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, double, MinMonoid<double>>)null!).EnumerateAtMostBetween(1.0, 0, 0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, bool, AnyMonoid>)null!).EnumerateTrue());
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, bool, AnyMonoid>)null!).EnumerateTrueRange(0, 0));
        Assert.Throws<ArgumentNullException>(() => ((AggregatingSortedDictionary<int, bool, AnyMonoid>)null!).EnumerateTrueBetween(0, 0));
    }

    #endregion
}
