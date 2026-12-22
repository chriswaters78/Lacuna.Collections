namespace Lacuna.Collections.Samples;

/// <summary>
/// Flags over ranges: a hotel room's free nights and conference nights (<see cref="AllMonoid"/>, <see cref="AnyMonoid"/>), which sensors
/// stayed online and which alarms fired in a shift (<see cref="BitwiseAndMonoid{T}"/>, <see cref="BitwiseOrMonoid{T}"/>),
/// and a checksum that spots a changed block (<see cref="BitwiseXorMonoid{T}"/>).
/// </summary>
public static class SegmentTreeFlagsExample
{
    public static void Run(TextWriter output)
    {
        Room(output);
        Shift(output);
        Blocks(output);
    }

    private static void Room(TextWriter output)
    {
        // One room, nights 1 to 14. AllMonoid: is the room free on every night of a stay?
        bool[] free = [true, true, false, false, true, true, true, true, true, false, true, true, true, true];
        var room = new SegmentTree<bool, AllMonoid>(free);
        output.WriteLine($"Free for nights 5-8? {room.Aggregate(4, 4)}; nights 8-11? {room.Aggregate(7, 4)}");

        // The longest stay from night 5: MaxRight finds where the run of free nights ends, in O(log n).
        int end = room.MaxRight(4, ok => ok);
        output.WriteLine($"From night 5, the room is free for {end - 4} nights");

        // AnyMonoid: does a stay include a conference night, charged at a premium?
        bool[] conference = [false, false, false, false, false, false, true, false, false, false, false, false, true, true];
        var premium = new SegmentTree<bool, AnyMonoid>(conference);
        output.WriteLine($"Conference night in 1-6? {premium.Aggregate(0, 6)}; in 5-8? {premium.Aggregate(4, 4)}");

        // Which nights, and the next one after a given night: EnumerateTrue and IndexOfFirstTrue skip every block of
        // nights with no conference, so they cost O(log n) per night found, not a scan of the fortnight.
        string nights = string.Join(", ", premium.EnumerateTrue().Select(night => night.Index + 1));
        output.WriteLine($"Conference nights: {nights}; the next from night 8 is night {premium.IndexOfFirstTrue(7) + 1}");
    }

    private static void Shift(TextWriter output)
    {
        // Eight hourly status words for a plant. Bits 0-3: sensors online. Bits 4-7: alarms raised that hour.
        ushort[] hours = [0b0000_1111, 0b0000_1111, 0b0001_1011, 0b0000_1011, 0b0100_1111, 0b0000_1111, 0b0001_1110, 0b0000_1111];
        var online = new SegmentTree<ushort, BitwiseAndMonoid<ushort>>(hours);   // set in every hour
        var raised = new SegmentTree<ushort, BitwiseOrMonoid<ushort>>(hours);    // set in any hour
        output.WriteLine($"Sensors online all shift: {Convert.ToString(online.Aggregate() & 0xF, 2).PadLeft(4, '0')}; " +
                         $"alarms raised: {Convert.ToString(raised.Aggregate() >> 4, 2).PadLeft(4, '0')}");
        output.WriteLine($"First half: sensors {Convert.ToString(online.Aggregate(0, 4) & 0xF, 2).PadLeft(4, '0')}, " +
                         $"alarms {Convert.ToString(raised.Aggregate(0, 4) >> 4, 2).PadLeft(4, '0')}");
    }

    private static void Blocks(TextWriter output)
    {
        // A checksum per data block. The XOR of a range changes if any one block in it changes, and XOR is its own
        // inverse, so the checksum of blocks [i, j) is also prefix(j) ^ prefix(i).
        uint[] checksums = [0x1F2E3D4C, 0x5A6B7C8D, 0x01234567, 0x89ABCDEF, 0x0F0F0F0F, 0x13579BDF];
        var blocks = new SegmentTree<uint, BitwiseXorMonoid<uint>>(checksums);
        uint before = blocks.Aggregate(1, 4);
        blocks[3] = 0x89ABCDEE;                                          // one bit of block 4 flips
        output.WriteLine($"Blocks 2-5 checksum {before:X8}, after the change {blocks.Aggregate(1, 4):X8}; " +
                         $"blocks 5-6 unchanged at {blocks.Aggregate(4, 2):X8}");
    }
}
