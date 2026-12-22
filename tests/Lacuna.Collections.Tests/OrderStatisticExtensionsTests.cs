namespace Lacuna.Collections.Tests;

/// <summary>
/// The edge cases and exceptions of <see cref="OrderStatisticExtensions"/>, the nearest-rank definition at its
/// boundaries, and what happens to weights stored through the indexer.
/// </summary>
public class OrderStatisticExtensionsTests
{
    private static AggregatingSortedDictionary<int, long, SumMonoid<long>> Counts(params (int Key, long Count)[] entries)
    {
        var map = new AggregatingSortedDictionary<int, long, SumMonoid<long>>();
        foreach ((int key, long count) in entries)
        {
            map[key] = count;
        }

        return map;
    }

    /// <summary>The keys 1 to <paramref name="n"/>, one item each.</summary>
    private static AggregatingSortedDictionary<int, long, SumMonoid<long>> OneEach(int n) =>
        Counts([.. Enumerable.Range(1, n).Select(k => (k, 1L))]);

    #region Empty dictionary and zero total

    [Fact]
    public void Empty_RankQueriesReturnZero()
    {
        var map = Counts();
        Assert.Equal(0, map.WeightBelow(5));
        Assert.Equal(0, map.WeightAtOrBelow(5));
    }

    [Fact]
    public void Empty_EveryRankIsOutOfRange()
    {
        var map = Counts();
        Assert.Equal("rank", Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(1)).ParamName);
        Assert.Equal("rank", Assert.Throws<ArgumentOutOfRangeException>(() => map.IndexOfRank(1)).ParamName);
    }

    [Fact]
    public void Empty_QuantileAndMedianThrowInvalidOperation()
    {
        var map = Counts();
        Assert.Throws<InvalidOperationException>(() => map.GetQuantile(0.5));
        Assert.Throws<InvalidOperationException>(() => map.GetQuantile(0.5m));
        Assert.Throws<InvalidOperationException>(() => map.GetMedian());
    }

    [Fact]
    public void Empty_QuantileOutOfRangeIsCheckedFirst()
    {
        var map = Counts();
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetQuantile(95.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetQuantile(95m));
    }

    [Fact]
    public void ZeroTotal_BehavesAsEmpty()
    {
        var map = Counts((1, 0), (2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(1));
        Assert.Throws<InvalidOperationException>(() => map.GetQuantile(1.0));
        Assert.Throws<InvalidOperationException>(() => map.GetQuantile(1m));
        Assert.Throws<InvalidOperationException>(() => map.GetMedian());
        Assert.Equal(0, map.WeightAtOrBelow(2));
    }

    #endregion

    #region Select

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 10)]
    [InlineData(4, 20)]
    [InlineData(5, 20)]
    [InlineData(6, 30)]
    public void GetKeyAtRank_ReturnsKeyWhereRunningCountReachesRank(long rank, int expected)
    {
        var map = Counts((10, 3), (20, 2), (30, 1));
        Assert.Equal(expected, map.GetKeyAtRank(rank));
        Assert.Equal(map.IndexOfKey(expected), map.IndexOfRank(rank));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(7L)]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void GetKeyAtRank_OutOfRange_Throws(long rank)
    {
        var map = Counts((10, 3), (20, 2), (30, 1));
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(rank));
        Assert.Equal("rank", e.ParamName);
        Assert.Equal(rank, e.ActualValue);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.0)]
    [InlineData(1.0000001)]
    [InlineData(double.PositiveInfinity)]
    public void GetKeyAtRank_DoubleOutOfRange_Throws(double rank)
    {
        var map = new AggregatingSortedDictionary<string, double, SumMonoid<double>> { ["a"] = 0.25, ["b"] = 0.75 };
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(rank));
    }

    [Fact]
    public void GetKeyAtRank_FractionalWeights()
    {
        var map = new AggregatingSortedDictionary<string, decimal, SumMonoid<decimal>>
        {
            ["a@example.com"] = 0.3m, ["b@example.com"] = 0.2m, ["c@example.com"] = 0.5m,
        };
        Assert.Equal("a@example.com", map.GetKeyAtRank(0.0000001m));
        Assert.Equal("a@example.com", map.GetKeyAtRank(0.3m));
        Assert.Equal("b@example.com", map.GetKeyAtRank(0.3000001m));
        Assert.Equal("b@example.com", map.GetKeyAtRank(0.5m));
        Assert.Equal("c@example.com", map.GetKeyAtRank(1.0m));
    }

    [Fact]
    public void GetKeyAtRank_DoubleRounding_TotalAlwaysReturnsLastKey()
    {
        // Sums of 0.1 round differently in different orders, so the running total MaxRight builds can fall just
        // short of Aggregate(). The search is clamped, so the total and p = 1 still find the last key.
        var random = new Random(7);
        int shortfalls = 0;
        for (int n = 1; n < 300; n++)
        {
            var map = new AggregatingSortedDictionary<int, double, SumMonoid<double>>();
            foreach (int key in Enumerable.Range(0, n).OrderBy(_ => random.Next()))
            {
                map.AddWeight(key, 0.1 + random.Next(3) * 0.7);
            }

            double total = map.Aggregate();
            if (map.MaxRight(0, w => w < total) == n)
            {
                shortfalls++; // the case the clamp is for
            }

            Assert.Equal(n - 1, map.GetKeyAtRank(total));
            Assert.Equal(n - 1, map.GetQuantile(1.0));
        }

        Assert.True(shortfalls > 0);
    }

    #endregion

    #region Rank

    [Fact]
    public void WeightBelowAndAtOrBelow_PresentAndAbsentKeys()
    {
        var map = Counts((10, 3), (20, 2), (30, 1));
        Assert.Equal(0, map.WeightBelow(10));
        Assert.Equal(3, map.WeightAtOrBelow(10));
        Assert.Equal(3, map.WeightBelow(15));
        Assert.Equal(3, map.WeightAtOrBelow(15));
        Assert.Equal(3, map.WeightBelow(20));
        Assert.Equal(5, map.WeightAtOrBelow(20));
        Assert.Equal(0, map.WeightAtOrBelow(int.MinValue));
        Assert.Equal(6, map.WeightBelow(int.MaxValue));
    }

    [Fact]
    public void Rank_NullKey_Throws()
    {
        var map = new AggregatingSortedDictionary<string, long, SumMonoid<long>> { ["a"] = 1 };
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => map.WeightBelow(null!)).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => map.WeightAtOrBelow(null!)).ParamName);
    }

    #endregion

    #region Quantiles and median

    [Theory]
    // The textbook nearest-rank example: 15, 20, 35, 40, 50.
    [InlineData("0.05", 15)]
    [InlineData("0.2", 15)]
    [InlineData("0.3", 20)]
    [InlineData("0.4", 20)]
    [InlineData("0.5", 35)]
    [InlineData("0.8", 40)]
    [InlineData("1", 50)]
    public void GetQuantile_TextbookNearestRank(string p, int expected)
    {
        var map = Counts((15, 1), (20, 1), (35, 1), (40, 1), (50, 1));
        Assert.Equal(expected, map.GetQuantile(decimal.Parse(p, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("0.05", 1)]          // exactly 1 · N / 20: the 1st
    [InlineData("0.0500001", 2)]     // just past it: the 2nd
    [InlineData("0.95", 19)]
    [InlineData("0.9500001", 20)]
    [InlineData("1", 20)]
    [InlineData("0.0000000000000000000000000001", 1)]
    public void GetQuantile_Decimal_BoundariesOfTwentyItems(string p, int expected) =>
        Assert.Equal(expected, OneEach(20).GetQuantile(decimal.Parse(p, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(0.05, 1)]
    [InlineData(0.25, 5)]
    [InlineData(0.2500001, 6)]
    [InlineData(1.0, 20)]
    [InlineData(double.Epsilon, 1)]
    public void GetQuantile_Double_BoundariesOfTwentyItems(double p, int expected) =>
        Assert.Equal(expected, OneEach(20).GetQuantile(p));

    [Fact]
    public void GetQuantile_DoubleFractionNotExact_DecimalIs()
    {
        // 0.07 as a double is a little more than 0.07, so 0.07 · 100 is a little more than 7: the 8th item.
        var map = OneEach(100);
        Assert.Equal(7, map.GetQuantile(0.07m));
        Assert.Equal(8, map.GetQuantile(0.07));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    [InlineData(1.0000000001)]
    [InlineData(95.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GetQuantile_Double_OutOfRange_Throws(double p)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => OneEach(5).GetQuantile(p));
        Assert.Equal("p", e.ParamName);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.5")]
    [InlineData("1.0000000000000000000000000001")]
    [InlineData("95")]
    public void GetQuantile_Decimal_OutOfRange_Throws(string p)
    {
        decimal value = decimal.Parse(p, System.Globalization.CultureInfo.InvariantCulture);
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => OneEach(5).GetQuantile(value));
        Assert.Equal("p", e.ParamName);
        Assert.Equal(value, e.ActualValue);
    }

    [Fact]
    public void GetQuantile_Decimal_TargetOutsideDecimalRange_ThrowsOverflow()
    {
        var map = new AggregatingSortedDictionary<int, double, SumMonoid<double>> { [1] = 1e30 };
        Assert.Throws<OverflowException>(() => map.GetQuantile(0.5m));
        Assert.Equal(1, map.GetQuantile(0.5));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void GetMedian_IsLowerMiddle(int n, int expected) => Assert.Equal(expected, OneEach(n).GetMedian());

    [Fact]
    public void GetMedian_Weighted()
    {
        // Running totals 1, 2, 4 of 4: half is reached at key 2.
        Assert.Equal(2, Counts((1, 1), (2, 1), (3, 2)).GetMedian());
        // Running totals 1, 2, 5 of 5: half (2.5) is reached at key 3.
        Assert.Equal(3, Counts((1, 1), (2, 1), (3, 3)).GetMedian());

        var weights = new AggregatingSortedDictionary<int, decimal, SumMonoid<decimal>> { [1] = 0.3m, [2] = 0.2m, [3] = 0.5m };
        Assert.Equal(2, weights.GetMedian());
        Assert.Equal(2, weights.GetQuantile(0.5m));
    }

    [Fact]
    public void GetMedian_HugeCounts_DoesNotOverflow()
    {
        var map = Counts((1, long.MaxValue / 2), (2, long.MaxValue / 2), (3, 1));
        Assert.Equal(2, map.GetMedian());
        Assert.Equal(1, Counts((1, long.MaxValue - 1), (2, 1)).GetMedian());
    }

    #endregion

    #region Adding and removing weight

    [Fact]
    public void AddWeight_AddsKeyThenAccumulates()
    {
        var map = Counts();
        Assert.Equal(2, map.AddWeight(5, 2));
        Assert.Equal(5, map.AddWeight(5, 3));
        Assert.Equal(1, map.AddWeight(7, 1));
        Assert.Equal(6, map.Aggregate());
        Assert.Equal(2, map.Count);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void AddWeight_NotPositive_Throws(long weight)
    {
        var map = Counts((1, 1));
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => map.AddWeight(1, weight));
        Assert.Equal("weight", e.ParamName);
        Assert.Equal(1, map[1]);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void AddWeight_DoubleNotPositiveOrNotFinite_Throws(double weight)
    {
        var map = new AggregatingSortedDictionary<int, double, SumMonoid<double>>();
        Assert.Throws<ArgumentOutOfRangeException>(() => map.AddWeight(1, weight));
        Assert.Empty(map);
    }

    [Fact]
    public void AddWeight_KeyOverflow_ThrowsAndChangesNothing()
    {
        var map = Counts((1, long.MaxValue - 1));
        Assert.Throws<OverflowException>(() => map.AddWeight(1, 2));
        Assert.Equal(long.MaxValue - 1, map[1]);
        Assert.Equal(long.MaxValue, map.AddWeight(1, 1));
    }

    [Fact]
    public void AddWeight_TotalOverflow_ThrowsAndChangesNothing()
    {
        var map = Counts((1, long.MaxValue));
        Assert.Throws<OverflowException>(() => map.AddWeight(2, 1));
        Assert.False(map.ContainsKey(2));
        Assert.Equal(long.MaxValue, map.Aggregate());
    }

    [Fact]
    public void AddWeight_KeyOverflowWithNegativeStoredWeight_Throws()
    {
        // The total stays in range, but the key's own weight would not.
        var map = Counts((1, long.MaxValue), (2, -10));
        Assert.Throws<OverflowException>(() => map.AddWeight(1, 5));
        Assert.Equal(long.MaxValue, map[1]);
    }

    [Fact]
    public void AddWeight_DoubleTotalWouldBeInfinite_Throws()
    {
        var map = new AggregatingSortedDictionary<int, double, SumMonoid<double>> { [1] = double.MaxValue };
        Assert.Throws<OverflowException>(() => map.AddWeight(2, double.MaxValue));
        Assert.Single(map);
    }

    [Fact]
    public void AddWeight_DecimalOverflow_Throws()
    {
        var map = new AggregatingSortedDictionary<int, decimal, SumMonoid<decimal>> { [1] = decimal.MaxValue };
        Assert.Throws<OverflowException>(() => map.AddWeight(1, 1m));
        Assert.Equal(decimal.MaxValue, map[1]);
    }

    [Fact]
    public void RemoveWeight_PartialThenAll_RemovesKey()
    {
        var map = Counts((1, 5), (2, 1));
        Assert.Equal(3, map.RemoveWeight(1, 2));
        Assert.True(map.ContainsKey(1));
        Assert.Equal(0, map.RemoveWeight(1, 3));
        Assert.False(map.ContainsKey(1));
        Assert.Equal(1, map.Aggregate());
    }

    [Fact]
    public void RemoveWeight_AbsentKey_ThrowsKeyNotFound()
    {
        var map = Counts((1, 5));
        Assert.Throws<KeyNotFoundException>(() => map.RemoveWeight(2, 1));
    }

    [Fact]
    public void RemoveWeight_MoreThanStored_ThrowsAndChangesNothing()
    {
        var map = Counts((1, 5));
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(1, 6));
        Assert.Equal("weight", e.ParamName);
        Assert.Equal(6L, e.ActualValue);
        Assert.Contains("5", e.Message);
        Assert.Equal(5, map[1]);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void RemoveWeight_NotPositive_Throws(long weight)
    {
        var map = Counts((1, 5));
        Assert.Equal("weight", Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(1, weight)).ParamName);
        Assert.Equal(5, map[1]);
    }

    [Fact]
    public void RemoveWeight_NotPositive_IsCheckedBeforeTheKey()
    {
        var map = Counts();
        Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(1, 0));
    }

    [Fact]
    public void RemoveWeight_DoubleResidueKeepsKey()
    {
        var map = new AggregatingSortedDictionary<int, double, SumMonoid<double>>();
        map.AddWeight(1, 0.1);
        map.AddWeight(1, 0.2);
        double left = map.RemoveWeight(1, 0.3);
        Assert.NotEqual(0.0, left);
        Assert.True(map.ContainsKey(1));
    }

    [Fact]
    public void NullArguments_Throw()
    {
        AggregatingSortedDictionary<string, long, SumMonoid<long>> none = null!;
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetKeyAtRank(1)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.IndexOfRank(1)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.WeightBelow("a")).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.WeightAtOrBelow("a")).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetQuantile(0.5)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetQuantile(0.5m)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.GetMedian()).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.AddWeight("a", 1)).ParamName);
        Assert.Equal("dictionary", Assert.Throws<ArgumentNullException>(() => none.RemoveWeight("a", 1)).ParamName);

        var map = new AggregatingSortedDictionary<string, long, SumMonoid<long>>();
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => map.AddWeight(null!, 1)).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentNullException>(() => map.RemoveWeight(null!, 1)).ParamName);
    }

    #endregion

    #region Weights stored through the indexer

    [Fact]
    public void ZeroWeights_AreNeverSelected()
    {
        var map = Counts((1, 0), (2, 3), (3, 0), (4, 2), (5, 0));
        Assert.Equal(2, map.GetKeyAtRank(1));
        Assert.Equal(2, map.GetKeyAtRank(3));
        Assert.Equal(4, map.GetKeyAtRank(4));
        Assert.Equal(4, map.GetKeyAtRank(5));
        Assert.Equal(2, map.GetMedian());
        Assert.Equal(4, map.GetQuantile(1.0));
        Assert.Equal(4, map.GetQuantile(1m));
        Assert.Equal(3, map.WeightBelow(3));
        Assert.Equal(5, map.WeightAtOrBelow(5));
    }

    [Fact]
    public void ZeroWeight_RemoveWeightThrows()
    {
        var map = Counts((1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(1, 1));
        Assert.Equal(1, map.AddWeight(1, 1));
    }

    [Fact]
    public void NegativeWeights_ReturnSomeKeyAndLeaveDictionaryValid()
    {
        var map = Counts((1, 5), (2, -3), (3, 4), (4, -10), (5, 7));
        long total = map.Aggregate(); // 3
        for (long rank = 1; rank <= total; rank++)
        {
            Assert.True(map.ContainsKey(map.GetKeyAtRank(rank)));
        }

        Assert.True(map.ContainsKey(map.GetMedian()));
        Assert.True(map.ContainsKey(map.GetQuantile(0.99)));
        Assert.True(map.ContainsKey(map.GetQuantile(0.99m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(2, 1));
        map.CheckInvariants();

        Assert.Throws<InvalidOperationException>(() => Counts((1, 2), (2, -5)).GetMedian());
    }

    #endregion
}
