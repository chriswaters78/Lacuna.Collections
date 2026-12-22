namespace Lacuna.Collections.Samples;

/// <summary>
/// A building's power meter: peak demand and energy in any time window, when the day's energy budget ran out,
/// and late or corrected readings.
/// </summary>
/// <remarks>
/// <para>
/// Readings are keyed by timestamp, and a gateway that loses its connection sends the missing hours later, into
/// the past. <see cref="SegmentTree{T, TOp}"/> needs a fixed sequence of positions, so it can't take a key that
/// lands between two others. A sorted dictionary takes it, but then every window means a scan.
/// AggregatingSortedDictionary keeps the keys sorted and also keeps the combined value of every link, so a late
/// reading, a window's peak and total, and "when did we pass the budget" are each O(log n).
/// </para>
/// <para>
/// One value type, <see cref="Demand"/>, answers both questions at once: it holds the peak power and the energy,
/// and it is its own monoid, so combining two stretches takes the larger peak and adds the energy.
/// </para>
/// </remarks>
public static class AggregatingSortedDictionaryExample
{
    // A stretch of hourly readings: its peak power and its energy. An hour at an average of kw uses kw kWh.
    // Power is never negative here, so a peak of 0 is the identity.
    public readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid<Demand>
    {
        public static Demand Hour(decimal kw) => new(kw, kw);

        public static Demand Identity => default;

        public static Demand Combine(Demand left, Demand right) =>
            new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
    }

    public static void Run(TextWriter output)
    {
        var day = new DateTime(2026, 12, 18);
        var meter = new AggregatingSortedDictionary<DateTime, Demand, Demand>();

        // Hourly readings from 06:00 to 20:00. The gateway dropped 10:00 and 11:00.
        decimal[] kw = [40, 55, 80, 95, 0, 0, 105, 90, 130, 100, 85, 70, 50, 35, 30];
        for (int hour = 6; hour <= 20; hour++)
        {
            if (hour is not (10 or 11))
            {
                meter.Add(day.AddHours(hour), Demand.Hour(kw[hour - 6]));
            }
        }

        Demand sofar = meter.Aggregate(); // O(1)
        output.WriteLine($"{meter.Count} readings: peak {sofar.PeakKw} kW, {sofar.Kwh} kWh");

        // The missing hours arrive late and land in the middle.
        meter[day.AddHours(11)] = Demand.Hour(120);
        meter[day.AddHours(10)] = Demand.Hour(110);
        Demand whole = meter.Aggregate();
        output.WriteLine($"After the late readings, {meter.Count} readings: peak {whole.PeakKw} kW, {whole.Kwh} kWh");

        // Any window of keys, both ends inclusive.
        Demand morning = meter.AggregateBetween(day.AddHours(9), day.AddHours(12));
        output.WriteLine($"09:00-12:00: peak {morning.PeakKw} kW, {morning.Kwh} kWh");

        // When did the day's energy pass the budget? MaxRight is a search on the running total.
        const decimal Budget = 600;
        int within = meter.MaxRight(0, d => d.Kwh <= Budget);
        if (within < meter.Count)
        {
            DateTime hour = meter.GetKeyAtIndex(within);
            decimal by = meter.AggregateRange(0, within + 1).Kwh;
            output.WriteLine($"The {Budget} kWh budget ran out in the hour from {hour:HH:mm} ({by} kWh by {hour.AddHours(1):HH:mm})");
        }

        // Looking back from the latest reading: the longest recent stretch within 250 kWh.
        int start = meter.MinLeft(meter.Count, d => d.Kwh <= 250);
        output.WriteLine($"Latest stretch within 250 kWh: from {meter.GetKeyAtIndex(start):HH:mm}, {meter.AggregateRange(start..).Kwh} kWh");

        // The 14:00 reading was a meter glitch. Correcting it updates every aggregate that covers it.
        meter[day.AddHours(14)] = Demand.Hour(98);
        whole = meter.Aggregate();
        output.WriteLine($"After correcting 14:00 to 98 kW: peak {whole.PeakKw} kW, {whole.Kwh} kWh");
    }
}
