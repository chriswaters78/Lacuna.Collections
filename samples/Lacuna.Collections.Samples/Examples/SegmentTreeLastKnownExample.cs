namespace Lacuna.Collections.Samples;

/// <summary>
/// A machine's status, logged only when it changes: the last known status at any minute, the next change after it,
/// and how many changes an hour had (<see cref="FirstLastMonoid{T}"/>).
/// </summary>
/// <remarks>
/// The tree has one position per minute of an 8-hour shift. Minutes without a change hold the empty summary
/// (<see langword="default"/>), which is the identity, so the aggregate of minutes [0, m] has as its
/// <see cref="FirstLastSummary{T}.Last"/> the status in force at minute m. <see cref="SegmentTree{T, TOp}.MaxRight"/>
/// with "still empty" finds the minute of the next change.
/// </remarks>
public static class SegmentTreeLastKnownExample
{
    public static void Run(TextWriter output)
    {
        var start = new TimeOnly(6, 0);
        var log = new SegmentTree<FirstLastSummary<string>, FirstLastMonoid<string>>(new FirstLastSummary<string>[8 * 60]);

        void Record(string time, string status) => log[Minute(time)] = new(status);
        int Minute(string time) => (int)(TimeOnly.Parse(time) - start).TotalMinutes;

        Record("06:00", "Idle");
        Record("06:12", "Running");
        Record("07:41", "Fault");
        Record("07:58", "Running");
        Record("09:30", "Idle");
        Record("09:45", "Running");
        Record("12:15", "Idle");

        foreach (string time in (string[])["07:50", "10:00", "13:59"])
        {
            int m = Minute(time);
            string now = log.Aggregate(0, m + 1).Last;                    // last change at or before m
            int next = log.MaxRight(m + 1, s => s.Count == 0);            // first minute after m with a change
            output.WriteLine(next < log.Count
                ? $"{time}: {now}, until {start.AddMinutes(next):HH:mm} ({log[next].First})"
                : $"{time}: {now}, no further change this shift");
        }

        output.WriteLine($"Changes from 07:00 to 08:00: {log.Aggregate(Minute("07:00"), 60).Count}");

        // A status change reported late lands in the past, and every answer after it updates in O(log n).
        Record("13:20", "Fault");
        output.WriteLine($"After a late report of a fault at 13:20: 13:59 is {log.Aggregate(0, Minute("13:59") + 1).Last}");
    }
}
