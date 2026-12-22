namespace Lacuna.Collections.Samples;

/// <summary>
/// Seat prices in a theatre row, changed by section-wide discounts and surcharges, with the total and the
/// cheapest seat of any block booking.
/// </summary>
/// <remarks>
/// Each pricing rule changes a whole range of seats, and a booking asks about a range. Repricing seat by
/// seat costs O(range) per rule. A lazy segment tree applies a rule to a range in O(log n) by tagging
/// whole blocks. None of the built-in policies combines "multiply then add" with "total and minimum", so
/// this example defines its own policy: <see cref="SeatPricing"/>.
/// </remarks>
public static class LazySegmentTreeExample
{
    // A block of seats: their total price and the cheapest one.
    public readonly record struct PriceSummary(decimal Total, decimal Cheapest);

    // A pricing rule: each price p becomes p × Multiplier + Surcharge. Multiplier must not be negative.
    public readonly record struct PriceRule(decimal Multiplier, decimal Surcharge);

    // How summaries combine (the monoid) and how a rule changes a summary (the action).
    public readonly struct SeatPricing : IMonoidAction<PriceSummary, PriceRule>
    {
        public static PriceSummary Identity => new(0m, decimal.MaxValue);

        public static PriceSummary Combine(PriceSummary left, PriceSummary right) =>
            new(left.Total + right.Total, Math.Min(left.Cheapest, right.Cheapest));

        public static PriceRule IdentityAction => new(1m, 0m);

        // Older first, then newer: m2 × (m1 × p + s1) + s2.
        public static PriceRule Compose(PriceRule newer, PriceRule older) =>
            new(newer.Multiplier * older.Multiplier, newer.Multiplier * older.Surcharge + newer.Surcharge);

        // A block's total gains the surcharge once per seat; a non-negative multiplier keeps the cheapest seat cheapest.
        public static PriceSummary Apply(PriceRule rule, PriceSummary block, int length) =>
            new(block.Total * rule.Multiplier + rule.Surcharge * length, block.Cheapest * rule.Multiplier + rule.Surcharge);
    }

    public static void Run(TextWriter output)
    {
        // Row A has 12 seats at 40.00 each.
        var row = new LazySegmentTree<PriceSummary, PriceRule, SeatPricing>(
            Enumerable.Repeat(new PriceSummary(40m, 40m), 12));

        row.Apply(0, 3, new PriceRule(0.8m, 0m));    // seats 1-3 have a restricted view: 20% off
        row.Apply(4..8, new PriceRule(1m, 15m));     // seats 5-8 are centre stalls: +15.00
        row.Apply(.., new PriceRule(0.9m, 0m));      // early-bird sale on the whole row: 10% off

        output.WriteLine("Row A: " + string.Join(" ", row.Select(seat => seat.Total.ToString("0.00"))));

        foreach ((int first, int count) in (ValueTuple<int, int>[])[(2, 4), (5, 3), (0, 12)])
        {
            PriceSummary block = row.Aggregate(first, count);   // O(log n), whatever the size of the block
            output.WriteLine($"Seats {first + 1}-{first + count}: total {block.Total:0.00}, cheapest {block.Cheapest:0.00}");
        }
    }
}
