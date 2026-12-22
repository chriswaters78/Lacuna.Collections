namespace Lacuna.Collections.Samples;

/// <summary>
/// A weather station: the temperature range (<see cref="MinMaxMonoid{T}"/>), the strongest gust and how often it
/// was reached (<see cref="MaxCountMonoid{T}"/>), and how fast it is warming (<see cref="RegressionMonoid{T}"/>), for
/// any window of time, with a reading that arrives late.
/// </summary>
/// <remarks>
/// Each statistic is one dictionary keyed by time, and each window is one O(log n) call. The regression fits a line
/// through (hours since midnight, temperature), so its slope is the warming rate in °C per hour.
/// </remarks>
public static class AggregatingSortedDictionaryWeatherExample
{
    public static void Run(TextWriter output)
    {
        var day = new DateTime(2026, 12, 18);
        var temperature = new AggregatingSortedDictionary<DateTime, MinMaxSummary<double>, MinMaxMonoid<double>>();
        var gusts = new AggregatingSortedDictionary<DateTime, ExtremumCount<int>, MaxCountMonoid<int>>();
        var trend = new AggregatingSortedDictionary<DateTime, RegressionSummary<double>, RegressionMonoid<double>>();

        void Record(DateTime time, double celsius, int gustKmh)
        {
            temperature[time] = new(celsius);
            gusts[time] = new(gustKmh);
            trend[time] = new((time - day).TotalHours, celsius);
        }

        // Half-hourly readings from 06:00 to 12:00.
        double[] celsius = [2.1, 1.8, 1.6, 1.9, 2.6, 3.4, 4.1, 5.0, 5.8, 6.3, 7.1, 7.4, 7.9];
        int[] gust = [22, 25, 31, 28, 35, 41, 38, 41, 33, 41, 29, 27, 24];
        for (int i = 0; i < celsius.Length; i++)
        {
            Record(day.AddHours(6).AddMinutes(30 * i), celsius[i], gust[i]);
        }

        MinMaxSummary<double> morning = temperature.Aggregate();
        ExtremumCount<int> strongest = gusts.Aggregate();
        output.WriteLine($"06:00-12:00: {morning.Min:F1} to {morning.Max:F1} °C; strongest gust {strongest.Value} km/h, reached {strongest.Count} times");

        foreach (int hour in (int[])[6, 8, 10])
        {
            DateTime from = day.AddHours(hour), to = from.AddHours(2).AddTicks(-1);
            MinMaxSummary<double> range = temperature.AggregateBetween(from, to);
            RegressionSummary<double> fit = trend.AggregateBetween(from, to);
            output.WriteLine($"  {from:HH:mm}-{to.AddTicks(1):HH:mm}: {range.Min:F1} to {range.Max:F1} °C, warming {fit.Slope:+0.00;-0.00} °C/h");
        }

        RegressionSummary<double> line = trend.Aggregate();
        output.WriteLine($"Whole morning: warming {line.Slope:F2} °C/h, correlation {line.Correlation:F3}; the line gives {line.Predict(13):F1} °C at 13:00");

        // A reading from a buffered logger arrives late: 07:15, a 45 km/h gust.
        Record(day.AddHours(7.25), 1.7, 45);
        strongest = gusts.Aggregate();
        output.WriteLine($"After the late 07:15 reading: strongest gust {strongest.Value} km/h, reached {strongest.Count} time");
    }
}
