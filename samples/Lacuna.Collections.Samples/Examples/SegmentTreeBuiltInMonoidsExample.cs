namespace Lacuna.Collections.Samples;

/// <summary>
/// The simplest ready-made monoids, one short question each: sums, products, the greatest common divisor, the
/// cheapest hour, the lowest price with how often it occurs, and two answers from one query.
/// </summary>
/// <remarks>
/// Each tree takes plain values (or a one-value summary) and answers its question for any range in O(log n), and
/// takes a change to one position in O(log n).
/// </remarks>
public static class SegmentTreeBuiltInMonoidsExample
{
    public static void Run(TextWriter output)
    {
        // SumMonoid: a shop's daily takings for a fortnight.
        int[] takings = [320, 410, 280, 500, 610, 720, 390, 300, 450, 270, 520, 640, 700, 410];
        var sales = new SegmentTree<int, SumMonoid<int>>(takings);
        output.WriteLine($"Takings: week 1 {sales.Aggregate(0, 7)}, week 2 {sales.Aggregate(7..)}");
        sales[9] += 60;                                                   // a late card payment for day 10
        output.WriteLine($"With a late payment on day 10, week 2 {sales.Aggregate(7..)}");

        // ProductMonoid: week-on-week price changes compound by multiplying.
        decimal[] weeklyChange = [1.02m, 0.98m, 1.05m, 1.00m, 0.97m, 1.03m];
        var prices = new SegmentTree<decimal, ProductMonoid<decimal>>(weeklyChange);
        output.WriteLine($"Price change over weeks 2-5: ×{prices.Aggregate(1, 4):0.0000}");

        // GcdMonoid: the largest pack size that divides every order quantity in a range.
        int[] orders = [12, 18, 24, 36, 30, 45, 60];
        var packs = new SegmentTree<int, GcdMonoid<int>>(orders);
        output.WriteLine($"Largest pack size for days 1-4: {packs.Aggregate(0, 4)}; for days 4-7: {packs.Aggregate(3..)}");

        // ArgMinMonoid: the cheapest hour to run a load, and when it is. The value is (price, hour).
        decimal[] pencePerKwh = [18.2m, 16.5m, 14.9m, 14.1m, 15.0m, 19.8m, 24.5m, 27.0m, 22.3m, 20.1m, 17.6m, 14.1m];
        var cheapest = new SegmentTree<ArgExtremum<decimal, int>, ArgMinMonoid<decimal, int>>(
            pencePerKwh.Select((price, hour) => new ArgExtremum<decimal, int>(price, hour)));
        ArgExtremum<decimal, int> night = cheapest.Aggregate(0, 6);
        output.WriteLine($"Cheapest hour from 00:00 to 06:00: {night.Arg:00}:00 at {night.Value}p");

        // MinCountMonoid: the lowest price of the whole day, and how many hours have it.
        var lowest = new SegmentTree<ExtremumCount<decimal>, MinCountMonoid<decimal>>(pencePerKwh.Select(p => new ExtremumCount<decimal>(p)));
        ExtremumCount<decimal> day = lowest.Aggregate();
        output.WriteLine($"Lowest price {day.Value}p, in {day.Count} hours");

        // PairMonoid: two monoids side by side, here the total and the best day of the same takings.
        var both = new SegmentTree<(int Total, int Best), PairMonoid<int, int, SumMonoid<int>, MaxMonoid<int>>>(
            takings.Select(t => (t, t)));
        var weekOne = both.Aggregate(0, 7);
        output.WriteLine($"Week 1 in one query: total {weekOne.Total}, best day {weekOne.Best}");

        // Monoid.Fold: one answer over everything, with no tree to build.
        output.WriteLine($"Largest pack size for every order: {Monoid.Fold<int, GcdMonoid<int>>(orders)}");
    }
}
