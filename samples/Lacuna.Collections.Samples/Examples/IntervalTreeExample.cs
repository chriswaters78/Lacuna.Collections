namespace Lacuna.Collections.Samples;

/// <summary>Booking a meeting room: refuse any request that clashes with an existing booking.</summary>
/// <remarks>
/// Each request asks "does anything overlap this time?". Checking every booking is O(n) per request. An
/// interval tree answers in O(log n) by skipping subtrees that end too early, and can then list who
/// holds the room at a given moment. Bookings are half-open [start, end), so a meeting that ends at
/// 10:00 doesn't clash with one that starts at 10:00.
/// </remarks>
public static class IntervalTreeExample
{
    public static void Run(TextWriter output)
    {
        var day = new DateTime(2027, 3, 1);
        var roomA = new IntervalTree<DateTime, string>();   // IntervalBounds.HalfOpen by default

        (string Who, double From, double To)[] requests =
        [
            ("Alice Example", 9, 10),
            ("Bob Example", 10, 11.5),     // back to back with Alice: allowed
            ("Carol Example", 11, 12),     // overlaps Bob
            ("Dan Example", 13, 14),
            ("Erin Example", 8.5, 9.25),   // overlaps Alice
            ("Carol Example", 11.5, 12.5), // Carol tries again after Bob
        ];

        foreach (var (who, from, to) in requests)
        {
            DateTime start = day.AddHours(from), end = day.AddHours(to);
            if (roomA.TryGetFirstOverlapping(start, end, out var clash))   // O(log n)
            {
                var ((heldFrom, heldTo), holder) = clash;   // an entry is (interval, value); both deconstruct
                output.WriteLine($"REFUSED {who,-14} {start:HH:mm}-{end:HH:mm}: clashes with {holder} {heldFrom:HH:mm}-{heldTo:HH:mm}");
            }
            else
            {
                roomA.Add(start, end, who);
                output.WriteLine($"BOOKED  {who,-14} {start:HH:mm}-{end:HH:mm}");
            }
        }

        // Who holds the room at a moment? At exactly 10:00 Alice has left and Bob has arrived.
        foreach (double hour in (double[])[9.5, 10, 12.75])
        {
            DateTime at = day.AddHours(hour);
            var holders = roomA.EnumerateContaining(at).Select(entry => entry.Value).ToList();
            output.WriteLine($"At {at:HH:mm} Room A is held by: {(holders.Count == 0 ? "nobody" : string.Join(", ", holders))}");
        }

        // Is the room free for a lunch slot? The same check, without fetching the clash.
        output.WriteLine($"12:30-13:00 free: {!roomA.AnyOverlapping(day.AddHours(12.5), day.AddHours(13))}");
        output.WriteLine($"Room A is booked from {roomA.Extent.Start:HH:mm} to {roomA.Extent.End:HH:mm} ({roomA.Count} bookings)");
    }
}
