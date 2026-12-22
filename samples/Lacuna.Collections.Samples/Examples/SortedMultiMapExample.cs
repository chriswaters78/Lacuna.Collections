namespace Lacuna.Collections.Samples;

/// <summary>A conference timeline: several sessions can start at the same time, in parallel tracks.</summary>
/// <remarks>
/// A dictionary can't hold two sessions at 10:00, and <c>SortedDictionary&lt;TimeOnly, List&lt;string&gt;&gt;</c>
/// leaves you creating and removing the lists, with no "what's on between 10:00 and 12:00?" except a scan.
/// SortedMultiMap keeps every (time, session) pair sorted by time, sessions at one time in the order added,
/// and answers range, next and previous queries in O(log n).
/// </remarks>
public static class SortedMultiMapExample
{
    public static void Run(TextWriter output)
    {
        var agenda = new SortedMultiMap<TimeOnly, string>();
        agenda.Add(new(9, 0), "Keynote (Main hall)");
        agenda.AddRange(new(10, 0), ["Intro to caching (Room A)", "Data modelling (Room B)"]);
        agenda.Add(new(11, 30), "Hands-on lab (Room A)");
        agenda.Add(new(10, 0), "Accessibility clinic (Room C)");   // joins the other 10:00 sessions
        agenda.AddRange(new(13, 0), ["Lightning talks (Main hall)", "Office hours (Room B)"]);
        agenda.Add(new(16, 0), "Closing panel (Main hall)");

        output.WriteLine($"{agenda.Count} sessions in {agenda.KeyCount} time slots:");
        foreach (TimeOnly slot in agenda.Keys)
        {
            output.WriteLine($"  {slot:HH:mm}  {string.Join(" | ", agenda[slot])}");   // agenda[slot] is a view, not a copy
        }

        // Range query: everything starting from 10:00 to 12:00 inclusive.
        output.WriteLine("Starting 10:00-12:00: " + string.Join("; ",
            agenda.EnumerateBetween(new(10, 0), new(12, 0)).Select(p => $"{p.Key:HH:mm} {p.Value}")));

        // "What's next?" for someone checking the app at 11:15: the first slot at or after now.
        var now = new TimeOnly(11, 15);
        if (agenda.TryGetCeiling(now, out TimeOnly nextSlot, out var nextSessions))
        {
            output.WriteLine($"At {now:HH:mm} the next slot is {nextSlot:HH:mm}: {string.Join(", ", nextSessions)}");
        }

        // A session is cancelled: remove that one pair; the other sessions at 13:00 stay.
        agenda.Remove(new(13, 0), "Office hours (Room B)");
        output.WriteLine($"After the cancellation 13:00 has {agenda.CountOf(new(13, 0))} session(s); afternoon total {agenda.CountBetween(new(12, 0), new(18, 0))}");
    }
}
