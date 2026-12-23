# Aggregates: choosing what to compute

[`SegmentTree`](segment-tree.md) and [`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md) can give you the
sum, maximum or average of any range. You choose which with a type parameter:

```csharp
using Lacuna.Collections;

int[] readings = [12, 48, 93, 30];

var highest = new SegmentTree<int, MaxMonoid<int>>(readings);
var total = new SegmentTree<int, SumMonoid<int>>(readings);

Console.WriteLine(highest.Aggregate(0, 2));   // 48: the highest of the first two
Console.WriteLine(total.Aggregate(0, 2));     // 60: the first two added up
```

These types are called *monoids*. All that means is a way to combine two values into one, plus a starting value that
changes nothing, such as 0 for a sum.

## Ready-made

| Monoid | `Combine` | `Identity` | `T` constraint |
| --- | --- | --- | --- |
| `SumMonoid<T>` | `a + b` (unchecked) | 0 | `IAdditionOperators`, `IAdditiveIdentity` (any number, `BigInteger`, `Complex`) |
| `ProductMonoid<T>` | `a * b` (unchecked) | 1 | `IMultiplyOperators`, `IMultiplicativeIdentity` |
| `MinMonoid<T>` | smaller; NaN propagates | `MaxValue`, or +∞ for `double`/`float`/`Half`/`NFloat` | `IComparisonOperators`, `IMinMaxValue` |
| `MaxMonoid<T>` | larger; NaN propagates | `MinValue`, or −∞ for floating point | `IComparisonOperators`, `IMinMaxValue` |
| `GcdMonoid<T>` | greatest common divisor | 0 | `IBinaryInteger` (a monoid on non-negative values) |
| `BitwiseAndMonoid<T>`, `BitwiseOrMonoid<T>`, `BitwiseXorMonoid<T>` | `&`, `\|`, `^` | all bits set, 0, 0 | `IBinaryInteger` |
| `AnyMonoid`, `AllMonoid` | `\|\|`, `&&` | `false`, `true` | `bool` |

Whole-number sums and products wrap round on overflow, like ordinary C# arithmetic.

## Statistics

An average can't be combined from two averages alone, because you also need to know how many values went into each. So
statistics use a small summary type. Store `new(value)` for each reading, and read the result from the combined summary.

| Summary | Monoid | Gives | `T` |
| --- | --- | --- | --- |
| `MeanSummary<T>(Count, Sum)` | `MeanMonoid<T>` | `Mean` | `IFloatingPoint`: `double`, `decimal`, … |
| `VarianceSummary<T>(Count, Mean, SumOfSquaredDeviations)` | `VarianceMonoid<T>` | `Mean`, `Variance`, `SampleVariance`, `StandardDeviation`, `SampleStandardDeviation` | `IFloatingPointIeee754`: `double`, `float`, … |
| `ArgExtremum<T, TArg>(Value, Arg)` | `ArgMaxMonoid<T, TArg>`, `ArgMinMonoid<T, TArg>` | the extreme `Value`, where it was (`Arg`), `HasValue` | any `T` that `Comparer<T>.Default` orders |
| `OhlcSummary<T>(Open, High, Low, Close, Count)` | `OhlcMonoid<T>` | first, highest, lowest and last value | `INumber` |
| `MinMaxSummary<T>(Min, Max, Count)` | `MinMaxMonoid<T>` | the lowest and highest value together | any `T` that `Comparer<T>.Default` orders |
| `ExtremumCount<T>(Value, Count)` | `MaxCountMonoid<T>`, `MinCountMonoid<T>` | the extreme value and how many times it occurs | any `T` that `Comparer<T>.Default` orders |
| `FirstLastSummary<T>(First, Last, Count)` | `FirstLastMonoid<T>` | the first and last value; with gaps, the last known value | any `T` |
| `WeightedMeanSummary<T>(value, weight)` | `WeightedMeanMonoid<T>` | `Mean`, `Weight`: a weighted mean such as VWAP | `IFloatingPoint` |
| `RegressionSummary<T>(x, y)` | `RegressionMonoid<T>` | `Slope`, `Intercept`, `Correlation`, `Covariance`, `SampleCovariance`, `Predict(x)` | `IFloatingPointIeee754` |

Here are the average temperature and how much it varied, for part of a morning:

```csharp
using Lacuna.Collections;

var temperatures = new AggregatingSortedDictionary<TimeOnly, VarianceSummary<double>, VarianceMonoid<double>>
{
    [new(9, 0)] = new(4.0),
    [new(10, 0)] = new(5.0),
    [new(11, 0)] = new(9.0),
};

VarianceSummary<double> early = temperatures.AggregateBetween(new(9, 0), new(10, 30));
Console.WriteLine(early.Mean);                 // 4.5
Console.WriteLine(early.StandardDeviation);    // 0.5
```

And here is a price candle (the first, highest, lowest and last price) for half an hour of trading:

```csharp
using Lacuna.Collections;

var trades = new AggregatingSortedDictionary<TimeOnly, OhlcSummary<decimal>, OhlcMonoid<decimal>>
{
    [new(9, 0)] = new(10m),
    [new(9, 10)] = new(12m),
    [new(9, 20)] = new(9m),
    [new(9, 40)] = new(11m),
};

OhlcSummary<decimal> candle = trades.AggregateBetween(new(9, 0), new(9, 30));
Console.WriteLine($"{candle.Open} {candle.High} {candle.Low} {candle.Close}");   // 10 12 9 9
```

Asking for the mean of an empty range throws `InvalidOperationException`, as LINQ's `Average` does. Check `Count`,
`Weight` or `HasValue` first if the range might be empty.

## Two at once

`PairMonoid` puts any two monoids side by side, so one query gives both answers. Store each value twice, once for each
half:

```csharp
using Lacuna.Collections;

int[] readings = [12, 48, 93, 30];

var tree = new SegmentTree<(int Total, int Highest), PairMonoid<int, int, SumMonoid<int>, MaxMonoid<int>>>(
    readings.Select(x => (x, x)));

var firstTwo = tree.Aggregate(0, 2);
Console.WriteLine(firstTwo.Total);      // 60
Console.WriteLine(firstTwo.Highest);    // 48
```

The statistics work here too, as in `(MeanSummary<double>, OhlcSummary<double>)`. For three or more answers, or a type
you'll use in several places, [write your own](#writing-your-own): it reads better than nested pairs.

## Without a collection

`Monoid.Fold` combines the values of an array or span directly. Use it when you want one answer and don't need to ask
about other ranges, or to join results from several collections:

```csharp
using Lacuna.Collections;

int[] orders = [12, 18, 24];

Console.WriteLine(Monoid.Fold<int, GcdMonoid<int>>(orders));    // 6: the largest pack size that divides them all
```

With no values, it returns the monoid's `Identity`.

## Writing your own

Write your own when you want something that isn't built in, or several answers with names of their own. Say you want the takings and the
number of orders for any run of days, so that you can work out the average order.

First, make a small type that holds both. It needs two things:

- `Identity`: the value for no days at all, which is no takings and no orders
- `Combine`: how to turn two results into one. Here that means adding the takings and adding the orders

Then use it as the value, and again as the last type parameter:

```csharp
using Lacuna.Collections;

var days = new SegmentTree<Sales, Sales>(
[
    new(Takings: 120m, Orders: 4),
    new(Takings: 80m, Orders: 1),
    new(Takings: 200m, Orders: 10),
]);

Sales firstTwoDays = days.Aggregate(0, 2);
Console.WriteLine(firstTwoDays.Takings);         // 200
Console.WriteLine(firstTwoDays.Orders);          // 5
Console.WriteLine(firstTwoDays.AverageOrder);    // 40

public readonly record struct Sales(decimal Takings, int Orders) : IMonoid<Sales>
{
    public static Sales Identity => new(0m, 0);

    public static Sales Combine(Sales left, Sales right) =>
        new(left.Takings + right.Takings, left.Orders + right.Orders);

    public decimal AverageOrder => Takings / Orders;
}
```

There is one rule for `Combine`: combining A with B and then C must give the same result as combining A with the result
of B and C. Adding does, and so does taking the larger. Subtracting doesn't.

Values are always combined from first to last, so the order can matter. A price candle relies on that to know which price
came first.

## What won't work

The summary has to stay small however many values it covers. Sums, averages, spreads, highs and lows all do. The median
of an arbitrary range doesn't, because you would have to keep every value. For the median or a percentile of a *whole*
collection, use [`SortedBag<T>`](sorted-bag.md) or [order statistics](order-statistics.md).

## Samples

| Sample | Monoids |
| --- | --- |
| [`SegmentTree`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs) | `MaxMonoid`, `MinMonoid` |
| [`SegmentTreeBuiltInMonoids`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeBuiltInMonoidsExample.cs) | `SumMonoid`, `ProductMonoid`, `GcdMonoid`, `ArgMinMonoid`, `MinCountMonoid`, `PairMonoid` |
| [`SegmentTreeFlags`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs) | `AllMonoid`, `AnyMonoid`, `BitwiseAndMonoid`, `BitwiseOrMonoid`, `BitwiseXorMonoid` |
| [`SegmentTreeLastKnown`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeLastKnownExample.cs) | `FirstLastMonoid` |
| [`AggregatingSortedDictionaryStatistics`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs) | `VarianceMonoid`, `ArgMaxMonoid`, `OhlcMonoid`, `MeanMonoid`, `WeightedMeanMonoid` |
| [`AggregatingSortedDictionaryWeather`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs) | `MinMaxMonoid`, `MaxCountMonoid`, `RegressionMonoid` |
| [`AggregatingSortedDictionaryPercentiles`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs) | `SumMonoid` as an order-statistic tree |
| [`AggregatingSortedDictionaryThresholds`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs) | `MaxMonoid` and `MinMonoid` threshold searches |

---

[Design notes](design/segment-trees.md) · [All structures](../README.md#whats-included)
