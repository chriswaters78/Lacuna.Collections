# Aggregates: choosing what to compute

[`SegmentTree`](segment-tree.md) and [`AggregatingSortedDictionary`](aggregating-sorted-dictionary.md) can give you the
sum, maximum or average of any range. You choose which with a type parameter:

```csharp
var peaks  = new SegmentTree<int, MaxMonoid<int>>(readings);
var totals = new AggregatingSortedDictionary<DateOnly, decimal, SumMonoid<decimal>>();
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

```csharp
// A cold room's temperature, keyed by time: the spread, and the warmest moment, of any window.
var spread  = new AggregatingSortedDictionary<DateTime, VarianceSummary<double>, VarianceMonoid<double>>();
var warmest = new AggregatingSortedDictionary<DateTime, ArgExtremum<double, DateTime>, ArgMaxMonoid<double, DateTime>>();
spread[time]  = new(celsius);
warmest[time] = new(celsius, time);          // store the key in the value to learn where the peak was

VarianceSummary<double> hour = spread.AggregateBetween(from, to);
double mean = hour.Mean, sd = hour.StandardDeviation;
ArgExtremum<double, DateTime> peak = warmest.AggregateBetween(from, to);   // peak.Value at peak.Arg

// Price candles of any interval, cut from trades on demand.
var candles = new AggregatingSortedDictionary<DateTime, OhlcSummary<decimal>, OhlcMonoid<decimal>>();
candles[tradeTime] = new(price);
OhlcSummary<decimal> halfHour = candles.AggregateBetween(start, start.AddMinutes(30).AddTicks(-1));
```

Asking for the mean of an empty range throws `InvalidOperationException`, as LINQ's `Average` does. Check `Count`,
`Weight` or `HasValue` first if the range might be empty.

To track several statistics at once, write your own type that holds them all.

## Writing your own

The easiest way is a record that knows how to combine itself with another:

```csharp
// The peak power and the energy of a stretch of hourly readings.
readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid<Demand>
{
    public static Demand Identity => default;

    public static Demand Combine(Demand left, Demand right) =>
        new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
}

var meter = new AggregatingSortedDictionary<DateTime, Demand, Demand>();
var hours = new SegmentTree<Demand, Demand>([new(40, 40), new(95, 95), new(80, 80)]);
Demand all = hours.Aggregate();             // (95, 215)
```

It implements this interface:

```csharp
public interface IMonoid<T>
{
    static abstract T Identity { get; }               // Combine(Identity, x) == x == Combine(x, Identity)
    static abstract T Combine(T left, T right);       // must be associative; need not be commutative
}
```

There is one rule: combining A with B and then C must give the same result as combining A with the result of B and C.
Order can matter. Values are always combined from first to last.

## What won't work

The summary has to stay small however many values it covers. Sums, averages, spreads, highs and lows all do. The median
of an arbitrary range doesn't, because you would have to keep every value. For the median or a percentile of a *whole*
collection, use [`SortedBag<T>`](sorted-bag.md) or [order statistics](order-statistics.md).

## Samples

| Sample | Monoids |
| --- | --- |
| [`SegmentTree`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeExample.cs) | `MaxMonoid`, `MinMonoid` |
| [`SegmentTreeBuiltInMonoids`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeBuiltInMonoidsExample.cs) | `SumMonoid`, `ProductMonoid`, `GcdMonoid`, `ArgMinMonoid`, `MinCountMonoid` |
| [`SegmentTreeFlags`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeFlagsExample.cs) | `AllMonoid`, `AnyMonoid`, `BitwiseAndMonoid`, `BitwiseOrMonoid`, `BitwiseXorMonoid` |
| [`SegmentTreeLastKnown`](../samples/Lacuna.Collections.Samples/Examples/SegmentTreeLastKnownExample.cs) | `FirstLastMonoid` |
| [`AggregatingSortedDictionaryStatistics`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryStatisticsExample.cs) | `VarianceMonoid`, `ArgMaxMonoid`, `OhlcMonoid`, `MeanMonoid`, `WeightedMeanMonoid` |
| [`AggregatingSortedDictionaryWeather`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryWeatherExample.cs) | `MinMaxMonoid`, `MaxCountMonoid`, `RegressionMonoid` |
| [`AggregatingSortedDictionaryPercentiles`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryPercentilesExample.cs) | `SumMonoid` as an order-statistic tree |
| [`AggregatingSortedDictionaryThresholds`](../samples/Lacuna.Collections.Samples/Examples/AggregatingSortedDictionaryThresholdsExample.cs) | `MaxMonoid` and `MinMonoid` threshold searches |

---

[Design notes](design/segment-trees.md) · [All structures](../README.md#whats-included)
