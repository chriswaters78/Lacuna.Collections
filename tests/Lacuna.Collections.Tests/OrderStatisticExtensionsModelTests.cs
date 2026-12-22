using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives <see cref="OrderStatisticExtensions"/> and a brute-force model, a sorted list with one element per unit
/// of weight, with the same random adds and removes, and checks every query against a linear scan of the model.
/// It runs with counts (<see cref="long"/>, unit 1), <see cref="decimal"/> weights (unit 0.1) and
/// <see cref="double"/> weights (unit 0.5, which <see cref="double"/> holds exactly).
/// </summary>
public class OrderStatisticExtensionsModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    // Fractions with an exact double, so the double overload's ranks are the textbook ones too.
    private static readonly double[] s_dyadic = [0.125, 0.25, 0.5, 0.625, 0.75, 0.875, 1.0];
    private static readonly decimal[] s_decimals = [0.01m, 0.05m, 0.07m, 0.1m, 0.25m, 0.333m, 0.5m, 0.9m, 0.95m, 0.99m, 0.999m, 1m];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Counts_MatchRepeatedValuesModel(int seed) => Run(seed, 1L);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_DecimalWeights_MatchRepeatedValuesModel(int seed) => Run(seed, 0.1m);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_DoubleWeights_MatchRepeatedValuesModel(int seed) => Run(seed, 0.5);

    private static void Run<TWeight>(int seed, TWeight unit)
        where TWeight : INumber<TWeight>
    {
        var random = new Random(seed);
        var map = new AggregatingSortedDictionary<int, TWeight, SumMonoid<TWeight>>();
        var model = new List<int>(); // sorted, one element per unit of weight
        const int keyRange = 200;

        TWeight Units(int n) => TWeight.CreateChecked(n) * unit;

        for (int step = 0; step < 6_000; step++)
        {
            int key = random.Next(keyRange);
            int units = random.Next(1, 6);
            int held = model.Count(k => k == key);

            switch (random.Next(10))
            {
                case 0 or 1 or 2 or 3:
                    Assert.Equal(Units(held + units), map.AddWeight(key, Units(units)));
                    model.InsertRange(UpperBound(model, key), Enumerable.Repeat(key, units));
                    break;
                case 4 or 5 or 6:
                    if (held == 0)
                    {
                        Assert.Throws<KeyNotFoundException>(() => map.RemoveWeight(key, Units(units)));
                    }
                    else if (units > held)
                    {
                        var e = Assert.Throws<ArgumentOutOfRangeException>(() => map.RemoveWeight(key, Units(units)));
                        Assert.Equal("weight", e.ParamName);
                        Assert.Equal(Units(held), map[key]);
                    }
                    else
                    {
                        Assert.Equal(Units(held - units), map.RemoveWeight(key, Units(units)));
                        model.RemoveRange(LowerBound(model, key), units);
                        Assert.Equal(held != units, map.ContainsKey(key));
                    }

                    break;
                case 7:
                    if (held > 0)
                    {
                        // Remove all of it: the key goes.
                        Assert.Equal(TWeight.Zero, map.RemoveWeight(key, Units(held)));
                        model.RemoveRange(LowerBound(model, key), held);
                        Assert.False(map.ContainsKey(key));
                    }

                    break;
                default:
                    if (model.Count > 0 && random.Next(4) == 0)
                    {
                        // Expire the smallest item, as a sliding window does.
                        int smallest = map.GetKeyAtRank(unit);
                        Assert.Equal(model[0], smallest);
                        map.RemoveWeight(smallest, unit);
                        model.RemoveAt(0);
                    }

                    break;
            }

            Assert.Equal(model.Distinct().Count(), map.Count);
            Assert.Equal(Units(model.Count), map.Aggregate());

            if (step % 25 == 0)
            {
                CheckQueries(random, map, model, unit);
            }
        }

        CheckQueries(random, map, model, unit);
        map.CheckInvariants();
    }

    private static void CheckQueries<TWeight>(
        Random random, AggregatingSortedDictionary<int, TWeight, SumMonoid<TWeight>> map, List<int> model, TWeight unit)
        where TWeight : INumber<TWeight>
    {
        int n = model.Count;
        TWeight total = map.Aggregate();
        TWeight Units(int count) => TWeight.CreateChecked(count) * unit;

        // Rank: weight below and at or below every key in range, present or not.
        for (int key = -1; key <= 201; key += random.Next(1, 8))
        {
            Assert.Equal(Units(LowerBound(model, key)), map.WeightBelow(key));
            Assert.Equal(Units(UpperBound(model, key)), map.WeightAtOrBelow(key));
        }

        if (n == 0)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(unit));
            Assert.Throws<InvalidOperationException>(() => map.GetMedian());
            Assert.Throws<InvalidOperationException>(() => map.GetQuantile(0.5m));
            Assert.Throws<InvalidOperationException>(() => map.GetQuantile(0.5));
            return;
        }

        // Select: rank k units is the k-th element; a rank part-way into a unit rounds up to the same element.
        for (int i = 0; i < 20; i++)
        {
            int k = random.Next(1, n + 1);
            Assert.Equal(model[k - 1], map.GetKeyAtRank(Units(k)));
            Assert.Equal(model[k - 1], map.GetKeyAtRank(Units(k) - unit / TWeight.CreateChecked(2)));
            Assert.Equal(model[k - 1], map.GetKeyAtIndex(map.IndexOfRank(Units(k))));
        }

        Assert.Equal(model[0], map.GetKeyAtRank(unit));
        Assert.Equal(model[^1], map.GetKeyAtRank(total));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetKeyAtRank(total + unit));

        // Nearest-rank quantiles: the ⌈p · N⌉-th element, in units of weight.
        foreach (decimal p in s_decimals)
        {
            int k = (int)Math.Ceiling(p * n);
            Assert.Equal(model[k - 1], map.GetQuantile(p));
        }

        // A dyadic fraction times a count is exact in double, but 0.1m is not a double, so for decimal weights
        // the double overload is checked only by its own definition, below.
        foreach (double p in typeof(TWeight) == typeof(decimal) ? [] : s_dyadic)
        {
            int k = (int)Math.Ceiling(p * n);
            Assert.Equal(model[k - 1], map.GetQuantile(p));
        }

        // The double overload, for any fraction, by its own definition: the first running total >= p · total in double.
        for (int i = 0; i < 5; i++)
        {
            double p = 1.0 - random.NextDouble(); // (0, 1]
            double target = p * double.CreateChecked(total);
            int k = 1;
            while (double.CreateChecked(Units(k)) < target)
            {
                k++;
            }

            Assert.Equal(model[k - 1], map.GetQuantile(p));
        }

        // The median is the lower middle element, the same as the 0.5 quantile.
        Assert.Equal(model[(n + 1) / 2 - 1], map.GetMedian());
        Assert.Equal(map.GetQuantile(0.5m), map.GetMedian());
    }

    private static int LowerBound(List<int> sorted, int key)
    {
        int i = 0;
        while (i < sorted.Count && sorted[i] < key)
        {
            i++;
        }

        return i;
    }

    private static int UpperBound(List<int> sorted, int key)
    {
        int i = 0;
        while (i < sorted.Count && sorted[i] <= key)
        {
            i++;
        }

        return i;
    }
}
