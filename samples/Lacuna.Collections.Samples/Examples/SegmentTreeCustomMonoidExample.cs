namespace Lacuna.Collections.Samples;

/// <summary>
/// The best run of consecutive trading days in any date range, for a market stall's daily profit, with
/// late corrections.
/// </summary>
/// <remarks>
/// <para>
/// "Which unbroken stretch of days made the most?" is the maximum-subarray problem. Kadane's algorithm
/// answers it for one range in O(range), but every new range or correction means another scan. None of the
/// ready-made monoids can answer it, because the best run in two halves joined together may cross the join.
/// </para>
/// <para>
/// <see cref="Runs"/> keeps four numbers per block: its total, its best run from the first day, its best run
/// ending on the last day, and its best run anywhere. Those are enough to combine two neighbouring blocks, so
/// a segment tree answers any range in O(log n) and takes a correction in O(log n). The value is its own
/// monoid: it implements <see cref="IMonoid{T}"/> for itself, so the tree is <c>SegmentTree&lt;Runs, Runs&gt;</c>.
/// Combining is associative but not commutative: the run that crosses the join depends on which block comes
/// first, and the tree always passes the earlier block as <c>left</c>.
/// </para>
/// </remarks>
public static class SegmentTreeCustomMonoidExample
{
    // A block of days: its total profit, and its best runs from the start, to the end and anywhere. A run may be
    // empty, so an all-loss block has a best run of 0: there the best choice is not to trade.
    public readonly record struct Runs(int Total, int BestFromStart, int BestToEnd, int Best) : IMonoid<Runs>
    {
        public static Runs Day(int profit) => new(profit, Math.Max(profit, 0), Math.Max(profit, 0), Math.Max(profit, 0));

        public static Runs Identity => default;

        public static Runs Combine(Runs left, Runs right) => new(
            left.Total + right.Total,
            Math.Max(left.BestFromStart, left.Total + right.BestFromStart),
            Math.Max(right.BestToEnd, left.BestToEnd + right.Total),
            Math.Max(Math.Max(left.Best, right.Best), left.BestToEnd + right.BestFromStart));  // or the run across the join
    }

    public static void Run(TextWriter output)
    {
        // Profit after costs for days 1 to 14. Day 4 had a stock write-off.
        int[] profit = [120, -40, 85, -200, 60, 75, 90, -30, 110, -150, 40, 30, -20, 95];
        var days = new SegmentTree<Runs, Runs>(profit.Select(Runs.Day));

        Runs fortnight = days.Aggregate();   // O(1): the root
        output.WriteLine($"Fortnight: total {fortnight.Total}, best run {fortnight.Best}");

        Runs week1 = days.Aggregate(0, 7);   // days 1-7, O(log n)
        Runs week2 = days.Aggregate(7..);    // days 8-14
        output.WriteLine($"Week 1 best run {week1.Best}; week 2 best run {week2.Best}");

        // The fortnight's best run (days 5-9) crosses from week 1 into week 2. Swapping the operands finds a
        // different "join", which is why the tree never reorders them.
        output.WriteLine($"Week 1 then week 2: best run {Runs.Combine(week1, week2).Best}; " +
                         $"week 2 then week 1 would give {Runs.Combine(week2, week1).Best}");

        // Part of the write-off was recovered from insurance: correct day 4 in O(log n).
        days[3] = Runs.Day(-60);
        output.WriteLine($"After correcting day 4 to -60, the fortnight's best run is {days.Aggregate().Best}");

        // Best only grows as a range gets longer, so "best < 250" is a valid MaxRight predicate: it finds the
        // first day by which some run in the range has made 250 or more, in O(log n).
        foreach (int from in (int[])[0, 9])
        {
            int end = days.MaxRight(from, runs => runs.Best < 250);
            output.WriteLine(end < days.Count
                ? $"Counting from day {from + 1}, a run first reaches 250 on day {end + 1}"
                : $"Counting from day {from + 1}, no run reaches 250");
        }
    }
}
