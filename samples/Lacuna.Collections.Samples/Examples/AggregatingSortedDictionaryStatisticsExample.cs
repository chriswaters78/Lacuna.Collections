namespace Lacuna.Collections.Samples;

/// <summary>
/// The ready-made statistics monoids: a cold room's temperature spread and warmest moment in any window, and price
/// candles, average prices and volume-weighted average prices (VWAP) from trades, with a late reading and a corrected
/// trade.
/// </summary>
/// <remarks>
/// <para>
/// Each statistic is a summary type stored as the value, and a monoid that combines two summaries:
/// <see cref="VarianceSummary{T}"/> gives the mean and standard deviation (combined with Chan's formula, which stays
/// accurate for values far from zero), <see cref="ArgExtremum{T, TArg}"/> with <see cref="ArgMaxMonoid{T, TArg}"/> gives
/// the largest value and the key it occurred at, <see cref="OhlcSummary{T}"/> gives open, high, low and close, and
/// <see cref="MeanSummary{T}"/> and <see cref="WeightedMeanSummary{T}"/> give exact <see cref="decimal"/> means, plain
/// and weighted.
/// </para>
/// <para>
/// Any window of keys is O(log n), and a late or corrected value is an O(log n) update, so there is no need to choose
/// the windows in advance or to rebuild anything. One dictionary holds one statistic; to keep several in one, write a
/// monoid over a type that holds them all, as the AggregatingSortedDictionary example does.
/// </para>
/// </remarks>
public static class AggregatingSortedDictionaryStatisticsExample
{
    public static void Run(TextWriter output)
    {
        ColdRoom(output);
        Trades(output);
    }

    private static void ColdRoom(TextWriter output)
    {
        // Cold-room temperatures every 15 minutes from 08:00. The door was propped open for a delivery around 09:30.
        var day = new DateTime(2026, 12, 18);
        double[] celsius = [3.0, 3.2, 3.1, 3.4, 3.6, 4.1, 4.8, 5.2, 4.9, 4.4, 3.9, 3.6, 3.4, 3.3, 3.2, 3.1];
        var spread = new AggregatingSortedDictionary<DateTime, VarianceSummary<double>, VarianceMonoid<double>>();
        var warmest = new AggregatingSortedDictionary<DateTime, ArgExtremum<double, DateTime>, ArgMaxMonoid<double, DateTime>>();
        for (int i = 0; i < celsius.Length; i++)
        {
            DateTime time = day.AddHours(8).AddMinutes(15 * i);
            spread[time] = new(celsius[i]);
            warmest[time] = new(celsius[i], time); // store the key in the value to learn where the peak was
        }

        VarianceSummary<double> morning = spread.Aggregate();
        output.WriteLine($"Morning: {morning.Count} readings, mean {morning.Mean:F2} °C, standard deviation {morning.StandardDeviation:F2}");

        foreach (int hour in (int[])[8, 9, 10, 11])
        {
            DateTime from = day.AddHours(hour);
            DateTime to = from.AddHours(1).AddTicks(-1);
            VarianceSummary<double> h = spread.AggregateBetween(from, to);
            ArgExtremum<double, DateTime> peak = warmest.AggregateBetween(from, to);
            output.WriteLine($"  {from:HH:mm} mean {h.Mean:F2}, sd {h.StandardDeviation:F2}, warmest {peak.Value:F1} °C at {peak.Arg:HH:mm}");
        }

        // A reading the logger buffered arrives late. Both statistics for its hour update in O(log n).
        DateTime late = day.AddHours(9).AddMinutes(50);
        spread[late] = new(5.6);
        warmest[late] = new(5.6, late);
        VarianceSummary<double> nine = spread.AggregateBetween(day.AddHours(9), day.AddHours(10).AddTicks(-1));
        ArgExtremum<double, DateTime> nineAt = warmest.AggregateBetween(day.AddHours(9), day.AddHours(10).AddTicks(-1));
        output.WriteLine($"With the late 09:50 reading: 09:00 mean {nine.Mean:F2}, sd {nine.StandardDeviation:F2}, warmest {nineAt.Value:F1} °C at {nineAt.Arg:HH:mm}");
    }

    private static void Trades(TextWriter output)
    {
        // Trades in one product at irregular times: price per tonne, and tonnes.
        var day = new DateTime(2026, 12, 18);
        (string Time, decimal Price, decimal Tonnes)[] trades =
        [
            ("10:02", 250.00m, 20), ("10:09", 251.50m, 5), ("10:15", 249.75m, 15), ("10:26", 252.25m, 10),
            ("10:31", 253.00m, 8), ("10:38", 251.00m, 12), ("10:47", 254.50m, 4), ("10:55", 253.75m, 6),
            ("11:04", 252.00m, 25), ("11:12", 250.50m, 10), ("11:20", 251.25m, 7), ("11:28", 249.00m, 18),
        ];

        var candles = new AggregatingSortedDictionary<DateTime, OhlcSummary<decimal>, OhlcMonoid<decimal>>();
        var averages = new AggregatingSortedDictionary<DateTime, MeanSummary<decimal>, MeanMonoid<decimal>>();
        var vwap = new AggregatingSortedDictionary<DateTime, WeightedMeanSummary<decimal>, WeightedMeanMonoid<decimal>>();
        foreach (var (time, price, tonnes) in trades)
        {
            DateTime at = day + TimeSpan.Parse(time);
            candles[at] = new(price);
            averages[at] = new(price);
            vwap[at] = new(price, tonnes);         // the volume-weighted average price weighs each trade by its tonnes
        }

        // Half-hour candles, cut from the trades on demand: any other interval would work as well.
        for (DateTime start = day.AddHours(10); start < day.AddHours(11.5); start = start.AddMinutes(30))
        {
            DateTime end = start.AddMinutes(30).AddTicks(-1);
            output.WriteLine($"{start:HH:mm} {candles.AggregateBetween(start, end)}, mean {averages.AggregateBetween(start, end).Mean:0.000}, " +
                             $"VWAP {vwap.AggregateBetween(start, end).Mean:0.000}");
        }

        WeightedMeanSummary<decimal> session = vwap.Aggregate();
        output.WriteLine($"Whole session {candles.Aggregate()}, mean {averages.Aggregate().Mean:0.00}, VWAP {session.Mean:0.00} over {session.Weight} t");

        // The 10:47 trade is corrected. Its candle and average change; nothing else is touched.
        DateTime corrected = day.AddHours(10).AddMinutes(47);
        candles[corrected] = new(252.50m);
        averages[corrected] = new(252.50m);
        vwap[corrected] = new(252.50m, 4);
        DateTime from = day.AddHours(10.5);
        DateTime to = day.AddHours(11).AddTicks(-1);
        output.WriteLine($"After correcting 10:47 to 252.50: 10:30 {candles.AggregateBetween(from, to)}, mean {averages.AggregateBetween(from, to).Mean:0.000}, " +
                         $"VWAP {vwap.AggregateBetween(from, to).Mean:0.000}");
    }
}
