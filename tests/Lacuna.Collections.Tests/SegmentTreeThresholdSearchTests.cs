using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// <see cref="ThresholdSearchExtensions"/> on a <see cref="SegmentTree{T, TOp}"/> against
/// <see cref="List{T}.FindIndex(int, Predicate{T})"/>, <see cref="List{T}.FindLastIndex(int, Predicate{T})"/> and a
/// filter of the elements, with random changes, for results and for exceptions alike, with the maximum, the minimum and
/// <see cref="AnyMonoid"/>; then the edge cases.
/// </summary>
public class SegmentTreeThresholdSearchTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    #region Model

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Int_MatchList(int seed) =>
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
    public void RandomOperations_DoubleWithNaN_MatchList(int seed) =>
        Run(
            seed,
            random => random.Next(40) == 0 ? double.NaN : Math.Round(random.NextDouble() * 100, 1),
            random => random.Next(10) switch
            {
                0 => double.NegativeInfinity,
                1 => double.PositiveInfinity,
                _ => Math.Round(random.NextDouble() * 110 - 5, 1),
            });

    private static void Run<T>(int seed, Func<Random, T> nextValue, Func<Random, T> nextThreshold)
        where T : INumber<T>, IMinMaxValue<T>
    {
        var random = new Random(seed);
        foreach (int length in new[] { 0, 1, 2, 5, 16, 33, 300 })
        {
            List<T> model = [.. Enumerable.Range(0, length).Select(_ => nextValue(random))];
            var highs = new SegmentTree<T, MaxMonoid<T>>(model);
            var lows = new SegmentTree<T, MinMonoid<T>>(model);
            for (int step = 0; step < 200; step++)
            {
                if (length > 0)
                {
                    int at = random.Next(length);
                    model[at] = nextValue(random);
                    highs[at] = model[at];
                    lows[at] = model[at];
                }

                T threshold = nextThreshold(random);

                // NaN propagates through the maximum and the minimum, so it counts as meeting every threshold.
                Predicate<T> atLeast = v => v >= threshold || T.IsNaN(v);
                Predicate<T> atMost = v => v <= threshold || T.IsNaN(v);
                int start = random.Next(-2, length + 3);

                Assert.Equal(model.FindIndex(atLeast), highs.IndexOfFirstAtLeast(threshold));
                Assert.Equal(model.FindLastIndex(atLeast), highs.IndexOfLastAtLeast(threshold));
                AssertSame(() => model.FindIndex(start, atLeast), () => highs.IndexOfFirstAtLeast(threshold, start));
                AssertSame(() => model.FindLastIndex(start, atLeast), () => highs.IndexOfLastAtLeast(threshold, start));

                Assert.Equal(model.FindIndex(atMost), lows.IndexOfFirstAtMost(threshold));
                Assert.Equal(model.FindLastIndex(atMost), lows.IndexOfLastAtMost(threshold));
                AssertSame(() => model.FindIndex(start, atMost), () => lows.IndexOfFirstAtMost(threshold, start));
                AssertSame(() => model.FindLastIndex(start, atMost), () => lows.IndexOfLastAtMost(threshold, start));

                // Every match, against a filter of the range.
                int index = random.Next(length + 1);
                int count = random.Next(length - index + 1);
                Assert.Equal(Filter(model, 0, length, atLeast), highs.EnumerateAtLeast(threshold));
                Assert.Equal(Filter(model, index, count, atLeast), highs.EnumerateAtLeast(threshold, index, count));
                Assert.Equal(Filter(model, index, count, atLeast), highs.EnumerateAtLeast(threshold, index..(index + count)));
                Assert.Equal(Filter(model, 0, length, atMost), lows.EnumerateAtMost(threshold));
                Assert.Equal(Filter(model, index, count, atMost), lows.EnumerateAtMost(threshold, index, count));
                Assert.Equal(Filter(model, index, count, atMost), lows.EnumerateAtMost(threshold, index..(index + count)));
            }

            highs.CheckInvariants();
            lows.CheckInvariants();
        }
    }

    private static List<(int Index, T Value)> Filter<T>(List<T> model, int index, int count, Predicate<T> test) =>
        [.. model.Index().Skip(index).Take(count).Where(e => test(e.Item))];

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

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomFlags_MatchList(int seed)
    {
        var random = new Random(seed);
        foreach (int length in new[] { 0, 1, 3, 64, 1_000 })
        {
            List<bool> model = [.. Enumerable.Range(0, length).Select(_ => random.Next(20) == 0)];
            var flags = new SegmentTree<bool, AnyMonoid>(model);
            for (int step = 0; step < 100; step++)
            {
                if (length > 0)
                {
                    int at = random.Next(length);
                    model[at] = random.Next(20) == 0;
                    flags[at] = model[at];
                }

                Predicate<bool> isTrue = b => b;
                int start = random.Next(-2, length + 3);
                int index = random.Next(length + 1);
                int count = random.Next(length - index + 1);

                Assert.Equal(model.FindIndex(isTrue), flags.IndexOfFirstTrue());
                Assert.Equal(model.FindLastIndex(isTrue), flags.IndexOfLastTrue());
                AssertSame(() => model.FindIndex(start, isTrue), () => flags.IndexOfFirstTrue(start));
                AssertSame(() => model.FindLastIndex(start, isTrue), () => flags.IndexOfLastTrue(start));
                Assert.Equal(Filter(model, 0, length, isTrue), flags.EnumerateTrue());
                Assert.Equal(Filter(model, index, count, isTrue), flags.EnumerateTrue(index, count));
                Assert.Equal(Filter(model, index, count, isTrue), flags.EnumerateTrue(index..(index + count)));
            }
        }
    }

    #endregion

    #region Edge cases

    private static SegmentTree<int, MaxMonoid<int>> Gusts() => new([12, 31, 18, 40, 27]);

    private static SegmentTree<int, MinMonoid<int>> Lows() => new([7, 3, 9, 1, 6]);

    [Fact]
    public void AtLeastAndAtMost_FindFirstLastAndEvery()
    {
        var gusts = Gusts();
        Assert.Equal(1, gusts.IndexOfFirstAtLeast(30));
        Assert.Equal(3, gusts.IndexOfFirstAtLeast(30, 2));
        Assert.Equal(3, gusts.IndexOfLastAtLeast(30));
        Assert.Equal(1, gusts.IndexOfLastAtLeast(30, 2));
        Assert.Equal(-1, gusts.IndexOfFirstAtLeast(41));
        Assert.Equal(-1, gusts.IndexOfFirstAtLeast(30, 5));
        Assert.Equal([(1, 31), (3, 40)], gusts.EnumerateAtLeast(30));
        Assert.Equal([(3, 40), (4, 27)], gusts.EnumerateAtLeast(20, 3, 2));
        Assert.Equal([(4, 27)], gusts.EnumerateAtLeast(20, ^1..));

        var lows = Lows();
        Assert.Equal(1, lows.IndexOfFirstAtMost(3));
        Assert.Equal(3, lows.IndexOfFirstAtMost(3, 2));
        Assert.Equal(3, lows.IndexOfLastAtMost(3));
        Assert.Equal(-1, lows.IndexOfLastAtMost(0));
        Assert.Equal([(1, 3), (3, 1)], lows.EnumerateAtMost(3));
        Assert.Equal([(3, 1)], lows.EnumerateAtMost(3, 2, 3));
        Assert.Equal([(1, 3)], lows.EnumerateAtMost(3, ..3));
    }

    [Fact]
    public void Empty_FindsNothing()
    {
        var highs = new SegmentTree<int, MaxMonoid<int>>(0);
        var lows = new SegmentTree<int, MinMonoid<int>>(0);
        var flags = new SegmentTree<bool, AnyMonoid>(0);
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(0));
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(int.MinValue, 0));
        Assert.Equal(-1, highs.IndexOfLastAtLeast(0));
        Assert.Equal(-1, highs.IndexOfLastAtLeast(int.MinValue, -1));
        Assert.Equal(-1, lows.IndexOfFirstAtMost(0));
        Assert.Equal(-1, lows.IndexOfLastAtMost(int.MaxValue));
        Assert.Equal(-1, flags.IndexOfFirstTrue());
        Assert.Equal(-1, flags.IndexOfLastTrue());
        Assert.Equal(-1, flags.IndexOfLastTrue(-1));
        Assert.Empty(highs.EnumerateAtLeast(0));
        Assert.Empty(lows.EnumerateAtMost(0, 0, 0));
        Assert.Empty(flags.EnumerateTrue(..));
    }

    [Fact]
    public void ThresholdBeyondIdentity_EveryValueQualifies()
    {
        var gusts = Gusts();
        Assert.Equal(0, gusts.IndexOfFirstAtLeast(int.MinValue));
        Assert.Equal(2, gusts.IndexOfFirstAtLeast(int.MinValue, 2));
        Assert.Equal(4, gusts.IndexOfLastAtLeast(int.MinValue));
        Assert.Equal(5, gusts.EnumerateAtLeast(int.MinValue).Count());

        var lows = Lows();
        Assert.Equal(0, lows.IndexOfFirstAtMost(int.MaxValue));
        Assert.Equal(4, lows.IndexOfLastAtMost(int.MaxValue));

        var highs = new SegmentTree<double, MaxMonoid<double>>([double.NegativeInfinity, 3]);
        Assert.Equal(0, highs.IndexOfFirstAtLeast(double.NegativeInfinity));
        Assert.Equal(1, highs.IndexOfFirstAtLeast(-1e300));
        Assert.Equal(-1, highs.IndexOfFirstAtLeast(double.PositiveInfinity));
    }

    [Fact]
    public void NaNThreshold_Throws()
    {
        var highs = new SegmentTree<double, MaxMonoid<double>>([1.0]);
        var lows = new SegmentTree<double, MinMonoid<double>>([1.0]);
        Action[] calls =
        [
            () => highs.IndexOfFirstAtLeast(double.NaN),
            () => highs.IndexOfLastAtLeast(double.NaN),
            () => highs.IndexOfFirstAtLeast(double.NaN, 0),
            () => highs.IndexOfLastAtLeast(double.NaN, 0),
            () => highs.EnumerateAtLeast(double.NaN),
            () => highs.EnumerateAtLeast(double.NaN, 0, 1),
            () => highs.EnumerateAtLeast(double.NaN, ..),
            () => lows.IndexOfFirstAtMost(double.NaN),
            () => lows.IndexOfLastAtMost(double.NaN),
            () => lows.IndexOfFirstAtMost(double.NaN, 0),
            () => lows.IndexOfLastAtMost(double.NaN, 0),
            () => lows.EnumerateAtMost(double.NaN),
            () => lows.EnumerateAtMost(double.NaN, 0, 1),
            () => lows.EnumerateAtMost(double.NaN, ..),
        ];
        Assert.All(calls, call => Assert.Equal("threshold", Assert.Throws<ArgumentOutOfRangeException>(call).ParamName));
    }

    [Fact]
    public void NaNValue_StopsTheSearch_ButDoesNotHideMatches()
    {
        double[] values = [1.0, 3.0, 1.0, double.NaN, 1.0, 3.0, 1.0, 1.0, 3.0];
        var levels = new SegmentTree<double, MaxMonoid<double>>(values);
        var lows = new SegmentTree<double, MinMonoid<double>>(values.Select(v => -v).ToArray());

        // No real value reaches 5, so each search stops at the NaN; one that reaches 2 stops at the first 3.0.
        Assert.Equal(1, levels.IndexOfFirstAtLeast(2));
        Assert.Equal(3, levels.IndexOfFirstAtLeast(5));
        Assert.Equal(3, levels.IndexOfFirstAtLeast(5, 2));
        Assert.Equal(-1, levels.IndexOfFirstAtLeast(5, 4));
        Assert.Equal(3, levels.IndexOfLastAtLeast(5));
        Assert.Equal(3, lows.IndexOfFirstAtMost(-5, 2));

        // The maximum of every block that holds index 3 is NaN; the matches either side of it must still be found.
        Assert.Equal([1, 3, 5, 8], levels.EnumerateAtLeast(2.0).Select(e => e.Index));
        Assert.Equal([1, 3, 5, 8], lows.EnumerateAtMost(-2.0).Select(e => e.Index));
        Assert.Equal([3, 5], levels.EnumerateAtLeast(2.0, 2..8).Select(e => e.Index));
    }

    [Fact]
    public void FirstAndLastTrue()
    {
        var flags = new SegmentTree<bool, AnyMonoid>([false, true, false, false, true, true, false]);
        Assert.Equal(1, flags.IndexOfFirstTrue());
        Assert.Equal(4, flags.IndexOfFirstTrue(2));
        Assert.Equal(-1, flags.IndexOfFirstTrue(6));
        Assert.Equal(-1, flags.IndexOfFirstTrue(7));
        Assert.Equal(5, flags.IndexOfLastTrue());
        Assert.Equal(1, flags.IndexOfLastTrue(3));
        Assert.Equal(-1, flags.IndexOfLastTrue(0));
        Assert.Equal([1, 4, 5], flags.EnumerateTrue().Select(e => e.Index));
        Assert.Equal([4], flags.EnumerateTrue(2, 3).Select(e => e.Index));
        Assert.Equal([5], flags.EnumerateTrue(5..).Select(e => e.Index));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void IndexOfFirst_StartOutOfRange_Throws(int startIndex)
    {
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Gusts().IndexOfFirstAtLeast(40, startIndex)).ParamName);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Lows().IndexOfFirstAtMost(5, startIndex)).ParamName);
        var flags = new SegmentTree<bool, AnyMonoid>(5);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfFirstTrue(startIndex)).ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void IndexOfLast_StartOutOfRange_Throws(int startIndex)
    {
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Gusts().IndexOfLastAtLeast(40, startIndex)).ParamName);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => Lows().IndexOfLastAtMost(5, startIndex)).ParamName);
        var flags = new SegmentTree<bool, AnyMonoid>(5);
        Assert.Equal("startIndex", Assert.Throws<ArgumentOutOfRangeException>(() => flags.IndexOfLastTrue(startIndex)).ParamName);
    }

    [Fact]
    public void InvalidRanges_Throw()
    {
        var gusts = Gusts();
        var lows = Lows();
        var flags = new SegmentTree<bool, AnyMonoid>(5);
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => gusts.EnumerateAtLeast(0, 0, -1)).ParamName);
        Assert.Throws<ArgumentException>(() => lows.EnumerateAtMost(0, 4, 2));
        Assert.Throws<ArgumentException>(() => flags.EnumerateTrue(6, 0));
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => gusts.EnumerateAtLeast(0, 3..6)).ParamName);
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => lows.EnumerateAtMost(0, ^6..)).ParamName);
        Assert.Equal("range", Assert.Throws<ArgumentOutOfRangeException>(() => flags.EnumerateTrue(3..2)).ParamName);
    }

    [Fact]
    public void NullTree_Throws()
    {
        SegmentTree<int, MaxMonoid<int>> highs = null!;
        SegmentTree<int, MinMonoid<int>> lows = null!;
        SegmentTree<bool, AnyMonoid> flags = null!;
        Action[] calls =
        [
            () => highs.IndexOfFirstAtLeast(1),
            () => highs.IndexOfFirstAtLeast(1, 0),
            () => highs.IndexOfLastAtLeast(1),
            () => highs.IndexOfLastAtLeast(1, 0),
            () => highs.EnumerateAtLeast(1),
            () => highs.EnumerateAtLeast(1, 0, 0),
            () => highs.EnumerateAtLeast(1, ..),
            () => lows.IndexOfFirstAtMost(1),
            () => lows.IndexOfFirstAtMost(1, 0),
            () => lows.IndexOfLastAtMost(1),
            () => lows.IndexOfLastAtMost(1, 0),
            () => lows.EnumerateAtMost(1),
            () => lows.EnumerateAtMost(1, 0, 0),
            () => lows.EnumerateAtMost(1, ..),
            () => flags.IndexOfFirstTrue(),
            () => flags.IndexOfFirstTrue(0),
            () => flags.IndexOfLastTrue(),
            () => flags.IndexOfLastTrue(0),
            () => flags.EnumerateTrue(),
            () => flags.EnumerateTrue(0, 0),
            () => flags.EnumerateTrue(..),
        ];
        Assert.All(calls, call => Assert.Equal("tree", Assert.Throws<ArgumentNullException>(call).ParamName));
    }

    #endregion
}
