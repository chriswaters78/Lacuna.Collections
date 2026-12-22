namespace Lacuna.Collections.Samples;

/// <summary>Peak CPU over any window of a day's hourly readings, and the hours over a threshold.</summary>
/// <remarks>
/// A prefix-sum array can't answer "what was the peak between 09:00 and 17:00?", because a maximum can't be
/// subtracted out. A segment tree over <see cref="MaxMonoid{T}"/> answers any window in O(log n), still
/// handles a corrected reading in O(log n), can binary-search for the first hour at or over a limit, and can
/// list every such hour while skipping the blocks of hours whose peak is below it.
/// </remarks>
public static class SegmentTreeExample
{
    public static void Run(TextWriter output)
    {
        // Hourly CPU % for one server, 00:00 to 23:00.
        int[] cpu = [12, 10, 9, 8, 8, 11, 25, 48, 66, 71, 64, 58, 62, 69, 74, 70, 63, 55, 41, 33, 28, 22, 17, 14];
        var peaks = new SegmentTree<int, MaxMonoid<int>>(cpu);

        output.WriteLine($"Peak over the whole day:   {peaks.Aggregate()}%");
        output.WriteLine($"Peak 09:00-17:00:          {peaks.Aggregate(9..17)}%");
        output.WriteLine($"Peak 00:00-06:00:          {peaks.Aggregate(0, 6)}%");

        // The 11:00 sample was lost and re-sent later: replace it in O(log n).
        peaks[11] = 93;
        output.WriteLine($"After correcting 11:00 to 93%, the 09:00-17:00 peak is {peaks.Aggregate(9..17)}%");

        // MaxRight finds the longest run from a start hour for which the predicate holds. With max as the
        // aggregate, "peak below 70" stops at the first hour that reaches 70: an O(log n) search.
        foreach (int from in (int[])[0, 10, 15])
        {
            int end = peaks.MaxRight(from, peak => peak < 70);
            output.WriteLine(end < peaks.Count
                ? $"From {from:00}:00 the first hour at 70% or more is {end:00}:00 ({peaks[end]}%)"
                : $"From {from:00}:00 no later hour reaches 70%");
        }

        // ThresholdSearchExtensions names the common searches. EnumerateAtLeast lists every hour at or over the
        // limit, with its reading, in O(log n) per hour found: a block whose peak is below 70 is skipped whole.
        var busy = peaks.EnumerateAtLeast(70, 9..17).Select(hour => $"{hour.Index:00}:00 ({hour.Value}%)");
        output.WriteLine($"Hours at 70% or more, 09:00-17:00: {string.Join(", ", busy)}");
        output.WriteLine($"Last hour of the day at 70% or more: {peaks.IndexOfLastAtLeast(70):00}:00");

        // The same type works for any associative operation; minimum shows the quietest maintenance slot.
        var lows = new SegmentTree<int, MinMonoid<int>>(cpu);
        output.WriteLine($"Lowest load between 00:00 and 06:00: {lows.Aggregate(0, 6)}%");
        var quiet = lows.EnumerateAtMost(10).Select(hour => $"{hour.Index:00}:00");
        output.WriteLine($"Hours at 10% or less: {string.Join(", ", quiet)}");
    }
}
