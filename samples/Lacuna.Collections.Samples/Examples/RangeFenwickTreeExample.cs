namespace Lacuna.Collections.Samples;

/// <summary>Hotel occupancy: every booking adds rooms to a run of nights.</summary>
/// <remarks>
/// A booking of 3 rooms for 4 nights changes four nights at once, and the revenue report needs room-nights
/// over any period. With a plain array a booking is O(nights) and a report O(period). RangeFenwickTree adds
/// to a whole range and sums a whole range in O(log n) each, so neither depends on the length of the stay.
/// </remarks>
public static class RangeFenwickTreeExample
{
    private sealed record Booking(string Guest, int FirstNight, int Nights, int Rooms);

    public static void Run(TextWriter output)
    {
        var start = new DateOnly(2027, 6, 7);                // night 0 is a Monday
        var roomsBooked = new RangeFenwickTree<int>(14);     // two weeks of nights

        Booking[] bookings =
        [
            new("Alice Example", FirstNight: 0, Nights: 5, Rooms: 2),
            new("Example Ltd", FirstNight: 2, Nights: 3, Rooms: 6),
            new("Bob Example", FirstNight: 4, Nights: 7, Rooms: 1),
            new("Carol Example", FirstNight: 9, Nights: 2, Rooms: 3),
        ];
        foreach (Booking b in bookings)
        {
            roomsBooked.AddToRange(b.FirstNight, b.Nights, b.Rooms);   // O(log n), however long the stay
        }

        // Example Ltd cancels one of its six rooms: subtract it from the same nights.
        roomsBooked.AddToRange(2, 3, -1);

        for (int night = 0; night < roomsBooked.Count; night++)
        {
            int rooms = roomsBooked[night];
            output.WriteLine($"{start.AddDays(night):ddd dd MMM}  {rooms,2} {new string('#', rooms)}");
        }

        output.WriteLine($"Room-nights in week 1: {roomsBooked.RangeSum(0, 7)}");
        output.WriteLine($"Room-nights in week 2: {roomsBooked.RangeSum(7..)}");
        output.WriteLine($"Weekend of 12-13 June: {roomsBooked.RangeSum(5, 2)} room-nights");
    }
}
