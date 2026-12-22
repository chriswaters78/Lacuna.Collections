namespace Lacuna.Collections.Samples;

/// <summary>
/// Loading-dock bookings at a warehouse: each booking takes a dock for a range of hours, and the labour rate
/// is set for ranges of hours. Uses the ready-made <see cref="RangeAddMin{T}"/> and <see cref="RangeAssignSum{T}"/>.
/// </summary>
/// <remarks>
/// <para>
/// A booking is accepted only if a dock is free in every hour it covers: the minimum number of free docks
/// over the range. Accepting it takes one dock from every hour in the range. Both are range operations, so a
/// lazy segment tree with <see cref="RangeAddMin{T}"/> does each in O(log n), however long the booking.
/// <see cref="LazySegmentTree{T, TAction, TPolicy}.MaxRight"/> then finds how long a booking could run.
/// </para>
/// <para>
/// Labour rates are set for whole shifts and overwrite each other. <see cref="RangeAssignSum{T}"/> assigns a
/// rate to a range of hours and sums any range, so the labour cost of a booking is one O(log n) query.
/// </para>
/// </remarks>
public static class LazySegmentTreeRangePoliciesExample
{
    private const int FirstHour = 6;   // the hours are 06:00 to 18:00, one element each
    private const int Hours = 12;
    private const int Docks = 3;

    public static void Run(TextWriter output)
    {
        // Free docks in each hour: every element starts at 3.
        var free = new LazySegmentTree<int, int, RangeAddMin<int>>(Enumerable.Repeat(Docks, Hours));

        (string Carrier, int From, int To)[] requests =
        [
            ("North Freight", 8, 11),
            ("Coastal Haulage", 9, 12),
            ("Example Logistics", 10, 14),
            ("Riverside Carriers", 9, 11),     // 09:00-11:00 is now fully booked
            ("Valley Transport", 11, 13),
        ];

        foreach ((string carrier, int from, int to) in requests)
        {
            Range hours = (from - FirstHour)..(to - FirstHour);
            int fewest = free.Aggregate(hours);              // min over the range, O(log n)
            if (fewest > 0)
            {
                free.Apply(hours, -1);                       // take one dock in every hour, O(log n)
                output.WriteLine($"BOOKED  {carrier,-18} {from:00}:00-{to:00}:00");
            }
            else
            {
                output.WriteLine($"REFUSED {carrier,-18} {from:00}:00-{to:00}:00: no dock free all the way through");
            }
        }

        output.WriteLine("Free docks: " + string.Join(" ", free.Select((n, i) => $"{FirstHour + i:00}h={n}")));

        // "At least one dock free" holds for the identity (int.MaxValue) and, once false, stays false for every
        // longer range, so MaxRight finds the end of the longest booking that could start at a given hour.
        foreach (int start in (int[])[7, 9, 13])
        {
            int end = free.MaxRight(start - FirstHour, fewest => fewest > 0) + FirstHour;
            output.WriteLine(end > start
                ? $"A booking starting {start:00}:00 could run until {end:00}:00"
                : $"No dock is free at {start:00}:00");
        }

        // Labour rate per dock-hour. Later assignments overwrite earlier ones, whatever ranges they cover.
        var rate = new LazySegmentTree<decimal, decimal?, RangeAssignSum<decimal>>(Hours);
        rate.Apply(.., 18.50m);                              // the standard rate all day
        rate.Apply(0, 2, 24.00m);                            // 06:00-08:00 early shift
        rate.Apply((16 - FirstHour).., 27.75m);              // 16:00-18:00 overtime

        output.WriteLine($"Staffing one dock all day costs {rate.Aggregate():0.00}");
        output.WriteLine($"North Freight's booking (08:00-11:00) costs {rate.Aggregate((8 - FirstHour)..(11 - FirstHour)):0.00} in labour");
    }
}
