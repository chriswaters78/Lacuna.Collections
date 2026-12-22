namespace Lacuna.Collections.Tests;

/// <summary>
/// Checks the statistics monoids: their laws (identity and associativity), their numerics against direct
/// computation, and their behaviour inside <see cref="SegmentTree{T, TOp}"/> and
/// <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>.
/// </summary>
public class StatisticsMonoidTests
{
    private static T Fold<T, TOp>(IEnumerable<T> values)
        where TOp : struct, IMonoid<T> =>
        values.Aggregate(TOp.Identity, TOp.Combine);

    [Fact]
    public void Mean_OfDecimals_IsExact()
    {
        decimal[] prices = [10.10m, 10.25m, 9.95m, 10.40m];
        var summary = Fold<MeanSummary<decimal>, MeanMonoid<decimal>>(prices.Select(p => new MeanSummary<decimal>(p)));

        Assert.Equal(4, summary.Count);
        Assert.Equal(40.70m, summary.Sum);
        Assert.Equal(10.175m, summary.Mean);
        Assert.Equal("Mean = 10.175, Count = 4", summary.ToString());
    }

    [Fact]
    public void Summaries_OfNoValues_ThrowForStatisticsButPrintAsEmpty()
    {
        Assert.Throws<InvalidOperationException>(() => MeanMonoid<double>.Identity.Mean);
        Assert.Throws<InvalidOperationException>(() => VarianceMonoid<double>.Identity.Variance);
        Assert.Throws<InvalidOperationException>(() => new VarianceSummary<double>(3.0).SampleVariance);
        Assert.Equal(0.0, new VarianceSummary<double>(3.0).Variance);
        Assert.Equal("Empty", MeanMonoid<double>.Identity.ToString());
        Assert.Equal("Empty", VarianceMonoid<double>.Identity.ToString());
        Assert.Equal("Empty", ArgMaxMonoid<int, string>.Identity.ToString());
        Assert.Equal("Empty", OhlcMonoid<decimal>.Identity.ToString());
    }

    [Fact]
    public void Variance_MatchesTwoPass_AndSurvivesValuesFarFromZero()
    {
        // Values around 1e9 with a spread of a few units: the textbook Σx² − (Σx)²/n loses every digit here.
        var random = new Random(5);
        double[] values = [.. Enumerable.Range(0, 1_000).Select(_ => 1e9 + random.NextDouble() * 10)];
        double mean = values.Average();
        double expected = values.Sum(v => (v - mean) * (v - mean)) / values.Length;

        var tree = new SegmentTree<VarianceSummary<double>, VarianceMonoid<double>>(values.Select(v => new VarianceSummary<double>(v)));
        VarianceSummary<double> all = tree.Aggregate();

        Assert.Equal(values.Length, all.Count);
        Assert.Equal(mean, all.Mean, 1e-6);
        // A double near 1e9 resolves about 1e-7, so even the two-pass reference is only good to about 1e-8 relative.
        Assert.Equal(expected, all.Variance, expected * 1e-6);
        Assert.Equal(expected * values.Length / (values.Length - 1), all.SampleVariance, expected * 1e-6);
        Assert.Equal(Math.Sqrt(expected), all.StandardDeviation, 1e-6);

        double naive = (values.Sum(v => v * v) - (values.Sum() * values.Sum() / values.Length)) / values.Length;
        Assert.True(Math.Abs(naive - expected) > expected * 0.01, "The textbook formula should be visibly wrong here.");
    }

    [Fact]
    public void Variance_OfRandomRanges_MatchesDirectComputation()
    {
        var random = new Random(6);
        var map = new AggregatingSortedDictionary<int, VarianceSummary<double>, VarianceMonoid<double>>();
        var model = new SortedList<int, double>();
        for (int k = 0; k < 2_000; k++)
        {
            int key = random.Next(5_000);
            double value = random.NextDouble() * 100 - 50;
            map[key] = new(value);
            model[key] = value;
        }

        for (int q = 0; q < 300; q++)
        {
            int low = random.Next(5_000);
            int high = low + random.Next(2_000);
            double[] window = [.. model.Where(e => e.Key >= low && e.Key <= high).Select(e => e.Value)];
            VarianceSummary<double> summary = map.AggregateBetween(low, high);
            Assert.Equal(window.Length, summary.Count);
            if (window.Length > 0)
            {
                double mean = window.Average();
                Assert.Equal(mean, summary.Mean, 1e-9);
                Assert.Equal(window.Sum(v => (v - mean) * (v - mean)), summary.SumOfSquaredDeviations, 1e-6);
            }
        }
    }

    [Fact]
    public void Variance_IsAssociative_UpToRounding_AndHasAnIdentity()
    {
        var random = new Random(7);
        VarianceSummary<double> Run(int n) =>
            Fold<VarianceSummary<double>, VarianceMonoid<double>>(Enumerable.Range(0, n).Select(_ => new VarianceSummary<double>(random.NextDouble() * 1_000)));

        for (int k = 0; k < 200; k++)
        {
            VarianceSummary<double> a = Run(random.Next(4)), b = Run(random.Next(4)), c = Run(random.Next(4));
            VarianceSummary<double> leftFirst = VarianceMonoid<double>.Combine(VarianceMonoid<double>.Combine(a, b), c);
            VarianceSummary<double> rightFirst = VarianceMonoid<double>.Combine(a, VarianceMonoid<double>.Combine(b, c));
            Assert.Equal(leftFirst.Count, rightFirst.Count);
            Assert.Equal(leftFirst.Mean, rightFirst.Mean, 1e-9);
            Assert.Equal(leftFirst.SumOfSquaredDeviations, rightFirst.SumOfSquaredDeviations, 1e-6);
            Assert.Equal(a, VarianceMonoid<double>.Combine(VarianceMonoid<double>.Identity, a));
            Assert.Equal(a, VarianceMonoid<double>.Combine(a, VarianceMonoid<double>.Identity));
        }
    }

    [Fact]
    public void ArgMaxAndArgMin_KeepTheFirstOfEqualValues_LikeMaxByAndMinBy()
    {
        (double Value, int Arg)[] items = [(3, 0), (7, 1), (2, 2), (7, 3), (2, 4), (5, 5)];
        var max = Fold<ArgExtremum<double, int>, ArgMaxMonoid<double, int>>(items.Select(i => new ArgExtremum<double, int>(i.Value, i.Arg)));
        var min = Fold<ArgExtremum<double, int>, ArgMinMonoid<double, int>>(items.Select(i => new ArgExtremum<double, int>(i.Value, i.Arg)));

        Assert.Equal(items.MaxBy(i => i.Value).Arg, max.Arg);
        Assert.Equal(1, max.Arg);
        Assert.Equal(7, max.Value);
        Assert.Equal(2, min.Arg);
        Assert.Equal("7 at 1", max.ToString());

        // Tree grouping must not change which of the equal values wins.
        var tree = new SegmentTree<ArgExtremum<double, int>, ArgMaxMonoid<double, int>>(items.Select(i => new ArgExtremum<double, int>(i.Value, i.Arg)));
        Assert.Equal(3, tree.Aggregate(2, 4).Arg);
        Assert.Equal(1, tree.Aggregate().Arg);
    }

    [Fact]
    public void ArgMaxAndArgMin_OrderNaN_LikeMaxByAndMinBy()
    {
        (double Value, int Arg)[] items = [(1, 0), (double.NaN, 1), (4, 2)];
        var max = Fold<ArgExtremum<double, int>, ArgMaxMonoid<double, int>>(items.Select(i => new ArgExtremum<double, int>(i.Value, i.Arg)));
        var min = Fold<ArgExtremum<double, int>, ArgMinMonoid<double, int>>(items.Select(i => new ArgExtremum<double, int>(i.Value, i.Arg)));

        Assert.Equal(items.MaxBy(i => i.Value).Arg, max.Arg);
        Assert.Equal(items.MinBy(i => i.Value).Arg, min.Arg);
    }

    [Fact]
    public void ArgMax_InADictionary_ReportsTheKeyOfTheFirstPeakInAnyWindow()
    {
        var random = new Random(8);
        var map = new AggregatingSortedDictionary<int, ArgExtremum<int, int>, ArgMaxMonoid<int, int>>();
        var model = new SortedList<int, int>();
        for (int k = 0; k < 1_000; k++)
        {
            int key = random.Next(3_000);
            int value = random.Next(50); // plenty of ties
            map[key] = new(value, key);
            model[key] = value;
        }

        for (int q = 0; q < 300; q++)
        {
            int low = random.Next(3_000);
            int high = low + random.Next(1_000);
            var window = model.Where(e => e.Key >= low && e.Key <= high).ToList();
            ArgExtremum<int, int> peak = map.AggregateBetween(low, high);
            Assert.Equal(window.Count > 0, peak.HasValue);
            if (window.Count > 0)
            {
                Assert.Equal(window.MaxBy(e => e.Value).Key, peak.Arg);
            }
        }
    }

    [Fact]
    public void Ohlc_TakesOpenFromTheFirstAndCloseFromTheLast()
    {
        decimal[] prices = [101.5m, 102.0m, 100.25m, 103.75m, 102.5m];
        var candle = Fold<OhlcSummary<decimal>, OhlcMonoid<decimal>>(prices.Select(p => new OhlcSummary<decimal>(p)));

        Assert.Equal(new OhlcSummary<decimal>(101.5m, 103.75m, 100.25m, 102.5m, 5), candle);
        Assert.Equal("O 101.5 H 103.75 L 100.25 C 102.5 (5)", candle.ToString());

        // Not commutative: the same values in the other order give another candle.
        var reversed = Fold<OhlcSummary<decimal>, OhlcMonoid<decimal>>(prices.Reverse().Select(p => new OhlcSummary<decimal>(p)));
        Assert.Equal(102.5m, reversed.Open);
        Assert.Equal(101.5m, reversed.Close);
    }

    [Fact]
    public void Ohlc_InADictionary_MatchesBruteForceForAnyWindow()
    {
        var random = new Random(9);
        var map = new AggregatingSortedDictionary<int, OhlcSummary<decimal>, OhlcMonoid<decimal>>();
        var model = new SortedList<int, decimal>();
        for (int k = 0; k < 1_500; k++)
        {
            int key = random.Next(4_000);
            decimal price = 100m + random.Next(-500, 500) / 100m;
            map[key] = new(price);
            model[key] = price;
            if (k % 7 == 0)
            {
                int gone = random.Next(4_000);
                Assert.Equal(model.Remove(gone), map.Remove(gone));
            }
        }

        for (int q = 0; q < 300; q++)
        {
            int low = random.Next(4_000);
            int high = low + random.Next(1_000);
            decimal[] window = [.. model.Where(e => e.Key >= low && e.Key <= high).Select(e => e.Value)];
            OhlcSummary<decimal> expected = window.Length == 0
                ? default
                : new(window[0], window.Max(), window.Min(), window[^1], window.Length);
            Assert.Equal(expected, map.AggregateBetween(low, high));
        }
    }
    /// <summary>Checks the monoid laws exactly on random runs, for monoids with exact arithmetic.</summary>
    private static void AssertMonoidLaws<T, TOp>(Func<Random, T> one, int seed)
        where TOp : struct, IMonoid<T>
    {
        var random = new Random(seed);
        T Run() => Fold<T, TOp>(Enumerable.Range(0, random.Next(4)).Select(_ => one(random)));
        for (int k = 0; k < 300; k++)
        {
            T a = Run(), b = Run(), c = Run();
            Assert.Equal(TOp.Combine(TOp.Combine(a, b), c), TOp.Combine(a, TOp.Combine(b, c)));
            Assert.Equal(a, TOp.Combine(TOp.Identity, a));
            Assert.Equal(a, TOp.Combine(a, TOp.Identity));
        }
    }

    [Fact]
    public void NewMonoids_SatisfyTheLawsExactly()
    {
        AssertMonoidLaws<MinMaxSummary<int>, MinMaxMonoid<int>>(r => new(r.Next(10)), 21);
        AssertMonoidLaws<ExtremumCount<int>, MaxCountMonoid<int>>(r => new(r.Next(5)), 22);
        AssertMonoidLaws<ExtremumCount<int>, MinCountMonoid<int>>(r => new(r.Next(5)), 23);
        AssertMonoidLaws<FirstLastSummary<string>, FirstLastMonoid<string>>(r => new(((char)('a' + r.Next(26))).ToString()), 24);
        AssertMonoidLaws<WeightedMeanSummary<decimal>, WeightedMeanMonoid<decimal>>(r => new(r.Next(100, 200) / 4m, r.Next(1, 50)), 25);
    }

    [Fact]
    public void MinMaxAndCounts_MatchLinq_OverRandomWindows()
    {
        var random = new Random(26);
        int[] values = [.. Enumerable.Range(0, 300).Select(_ => random.Next(20))];
        var minMax = new SegmentTree<MinMaxSummary<int>, MinMaxMonoid<int>>(values.Select(v => new MinMaxSummary<int>(v)));
        var maxCount = new SegmentTree<ExtremumCount<int>, MaxCountMonoid<int>>(values.Select(v => new ExtremumCount<int>(v)));
        var minCount = new SegmentTree<ExtremumCount<int>, MinCountMonoid<int>>(values.Select(v => new ExtremumCount<int>(v)));

        for (int k = 0; k < 300; k++)
        {
            int start = random.Next(values.Length);
            int count = random.Next(1, values.Length - start + 1);
            int[] window = values[start..(start + count)];
            Assert.Equal(new MinMaxSummary<int>(window.Min(), window.Max(), count), minMax.Aggregate(start, count));
            Assert.Equal(new ExtremumCount<int>(window.Max(), window.Count(v => v == window.Max())), maxCount.Aggregate(start, count));
            Assert.Equal(new ExtremumCount<int>(window.Min(), window.Count(v => v == window.Min())), minCount.Aggregate(start, count));
        }

        Assert.Equal(0, minMax.Aggregate(5, 0).Count);
        Assert.Equal("3 to 9 (4)", new MinMaxSummary<int>(3, 9, 4).ToString());
        Assert.Equal("9 (×2)", new ExtremumCount<int>(9, 2).ToString());
    }

    [Fact]
    public void MinMax_WorksForAnyComparableType_AndOrdersNaNLikeLinq()
    {
        string[] words = ["pear", "apple", "fig", "quince"];
        var summary = Fold<MinMaxSummary<string>, MinMaxMonoid<string>>(words.Select(w => new MinMaxSummary<string>(w)));
        Assert.Equal(("apple", "quince"), (summary.Min, summary.Max));

        double[] readings = [2, double.NaN, 5];
        var withNaN = Fold<MinMaxSummary<double>, MinMaxMonoid<double>>(readings.Select(v => new MinMaxSummary<double>(v)));
        Assert.Equal(readings.Min(), withNaN.Min);
        Assert.Equal(readings.Max(), withNaN.Max);
    }

    [Fact]
    public void FirstLast_GivesTheLastKnownAndNextValue_AcrossGaps()
    {
        // Slots 0-9; only some hold a value. Empty slots are the identity.
        string?[] slots = [null, "Idle", null, null, "Running", null, "Fault", null, null, null];
        var tree = new SegmentTree<FirstLastSummary<string>, FirstLastMonoid<string>>(
            slots.Select(s => s is null ? default : new FirstLastSummary<string>(s)));

        Assert.Equal(0, tree.Aggregate(0, 1).Count);
        Assert.Equal("Idle", tree.Aggregate(0, 4).Last);         // last known at slot 3
        Assert.Equal("Running", tree.Aggregate(0, 6).Last);      // at slot 5
        Assert.Equal("Fault", tree.Aggregate(0, 10).Last);       // at slot 9, three empty slots later
        Assert.Equal("Running", tree.Aggregate(2..).First);      // next change after slot 1
        Assert.Equal(new FirstLastSummary<string>("Idle", "Fault", 3), tree.Aggregate());

        tree[8] = new("Idle");
        Assert.Equal("Idle", tree.Aggregate(0, 9).Last);
        Assert.Equal("Idle … Idle (4)", tree.Aggregate().ToString());
    }

    [Fact]
    public void WeightedMean_IsExactWithDecimals_AndRejectsZeroWeight()
    {
        (decimal Price, decimal Tonnes)[] trades = [(250.00m, 20), (251.50m, 5), (249.75m, 15)];
        var vwap = Fold<WeightedMeanSummary<decimal>, WeightedMeanMonoid<decimal>>(trades.Select(t => new WeightedMeanSummary<decimal>(t.Price, t.Tonnes)));

        Assert.Equal(40m, vwap.Weight);
        Assert.Equal(trades.Sum(t => t.Price * t.Tonnes) / 40m, vwap.Mean);
        Assert.Throws<InvalidOperationException>(() => WeightedMeanMonoid<decimal>.Identity.Mean);
        Assert.Equal("Empty", WeightedMeanMonoid<decimal>.Identity.ToString());
    }

    [Fact]
    public void Regression_MatchesADirectLeastSquaresFit_OverRandomWindows()
    {
        var random = new Random(27);
        var map = new AggregatingSortedDictionary<int, RegressionSummary<double>, RegressionMonoid<double>>();
        var model = new SortedList<int, double>();
        for (int k = 0; k < 1_500; k++)
        {
            int x = random.Next(5_000);
            double y = (0.3 * x) + 50 + (random.NextDouble() * 40);
            map[x] = new(x, y);
            model[x] = y;
        }

        for (int q = 0; q < 200; q++)
        {
            int low = random.Next(4_000);
            int high = low + 50 + random.Next(1_000);
            var points = model.Where(e => e.Key >= low && e.Key <= high).Select(e => (X: (double)e.Key, Y: e.Value)).ToArray();
            RegressionSummary<double> fit = map.AggregateBetween(low, high);
            Assert.Equal(points.Length, fit.Count);
            if (points.Length < 2)
            {
                continue;
            }

            double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
            double sxx = points.Sum(p => (p.X - mx) * (p.X - mx));
            double syy = points.Sum(p => (p.Y - my) * (p.Y - my));
            double sxy = points.Sum(p => (p.X - mx) * (p.Y - my));
            Assert.Equal(sxy / sxx, fit.Slope, 1e-9);
            Assert.Equal(my - (sxy / sxx * mx), fit.Intercept, 1e-6);
            Assert.Equal(sxy / Math.Sqrt(sxx * syy), fit.Correlation, 1e-9);
            Assert.Equal(sxy / points.Length, fit.Covariance, 1e-6);
            Assert.Equal(sxy / (points.Length - 1), fit.SampleCovariance, 1e-6);
            Assert.Equal(my + (sxy / sxx * (1_000 - mx)), fit.Predict(1_000), 1e-6);
        }
    }

    [Fact]
    public void Regression_NeedsTwoPoints_AndIsExactOnALine()
    {
        Assert.Throws<InvalidOperationException>(() => new RegressionSummary<double>(1, 2).Slope);
        Assert.Throws<InvalidOperationException>(() => RegressionMonoid<double>.Identity.Covariance);
        Assert.Equal("Empty", RegressionMonoid<double>.Identity.ToString());

        // Points on y = 2x + 1 far from zero: the fit is exact despite the large x.
        var line = Fold<RegressionSummary<double>, RegressionMonoid<double>>(
            Enumerable.Range(0, 100).Select(i => new RegressionSummary<double>(1e9 + i, (2 * (1e9 + i)) + 1)));
        Assert.Equal(2, line.Slope, 1e-9);
        Assert.Equal(1, line.Correlation, 1e-12);
        Assert.Equal((2 * (1e9 + 500)) + 1, line.Predict(1e9 + 500), 1e-3);
    }
}
