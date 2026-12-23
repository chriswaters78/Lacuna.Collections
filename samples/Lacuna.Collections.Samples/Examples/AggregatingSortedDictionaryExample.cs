namespace Lacuna.Collections.Samples;

/// <summary>
/// A shop's takings by date: the total for any range of dates, takings that are entered late, and the day the total
/// went over a limit. Then the same dates with two totals at once.
/// </summary>
/// <remarks>
/// Some days have no entry, and a late one lands between two others. <see cref="SegmentTree{T, TOp}"/> needs a fixed
/// sequence of positions, so it can't take a new date in the middle. A sorted dictionary can, but then every total
/// means adding up the range. AggregatingSortedDictionary keeps the dates sorted and the totals up to date, so a late
/// entry, a range's total and "when did we go over the limit?" are each O(log n).
/// </remarks>
public static class AggregatingSortedDictionaryExample
{
    /// <summary>The takings and number of orders for one or more days. Combining two adds both.</summary>
    public readonly record struct Sales(decimal Takings, int Orders) : IMonoid<Sales>
    {
        public static Sales Identity => default;   // no takings, no orders

        public static Sales Combine(Sales left, Sales right) =>
            new(left.Takings + right.Takings, left.Orders + right.Orders);

        public decimal AverageOrder => Takings / Orders;
    }

    public static void Run(TextWriter output)
    {
        // SumMonoid means "add the values up".
        var takings = new AggregatingSortedDictionary<DateOnly, decimal, SumMonoid<decimal>>
        {
            [new(2026, 3, 2)] = 120m,
            [new(2026, 3, 5)] = 80m,
            [new(2026, 3, 9)] = 200m,
            [new(2026, 3, 12)] = 50m,
        };

        output.WriteLine($"Total: {takings.Aggregate()}");

        // The first week of March. Neither date needs to have an entry.
        DateOnly from = new(2026, 3, 1), to = new(2026, 3, 7);
        output.WriteLine($"1-7 March: {takings.AggregateBetween(from, to)}");

        // The takings for 3 March arrive late. Totals include them straight away.
        takings[new(2026, 3, 3)] = 30m;
        output.WriteLine($"1-7 March with the late entry: {takings.AggregateBetween(from, to)}");

        // On which day did the month's takings go over 300? (If they never had, daysWithin would equal Count.)
        int daysWithin = takings.MaxRight(0, sum => sum <= 300m);
        DateOnly wentOver = takings.GetKeyAtIndex(daysWithin);
        output.WriteLine($"Takings went over 300 on {wentOver.Day} March");

        // Two totals at once: the value is a Sales, which says how to combine itself with another.
        var sales = new AggregatingSortedDictionary<DateOnly, Sales, Sales>
        {
            [new(2026, 3, 2)] = new(Takings: 120m, Orders: 4),
            [new(2026, 3, 5)] = new(Takings: 80m, Orders: 1),
            [new(2026, 3, 9)] = new(Takings: 200m, Orders: 10),
        };

        Sales firstWeek = sales.AggregateBetween(from, to);
        output.WriteLine($"1-7 March: {firstWeek.Takings} from {firstWeek.Orders} orders, {firstWeek.AverageOrder} on average");
    }
}
