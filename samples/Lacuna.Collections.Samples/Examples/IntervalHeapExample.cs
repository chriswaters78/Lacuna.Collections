namespace Lacuna.Collections.Samples;

/// <summary>Keep the three cheapest supplier quotes from a stream, and always know the price to beat.</summary>
/// <remarks>
/// Keeping the best N needs both ends of a queue: the cheapest to award the contract, the dearest of the
/// kept quotes to compare each new quote with and to drop. A min-heap can't see its dearest entry, and two
/// heaps kept in step need lazy deletion. An interval heap has both ends in O(1), and with
/// <c>maxCount</c> it does the evicting itself: a new quote gets in only if it beats the dearest kept one.
/// </remarks>
public static class IntervalHeapExample
{
    public static void Run(TextWriter output)
    {
        (string Supplier, decimal Price)[] quotes =
        [
            ("Supplier A", 1250m), ("Supplier B", 980m), ("Supplier C", 1100m), ("Supplier D", 1400m),
            ("Supplier E", 1020m), ("Supplier F", 990m), ("Supplier G", 1020m),
        ];

        // Bounded to three; stable, so of two equal prices the earlier quote is kept.
        var shortlist = new IntervalHeap<string, decimal>(stable: true, maxCount: 3);

        foreach (var (supplier, price) in quotes)
        {
            string outcome = shortlist.EnqueueAndEvict(supplier, price, out _, out string? dropped, out decimal droppedPrice) switch
            {
                EnqueueResult.Added => "shortlisted",
                EnqueueResult.Replaced => $"shortlisted, replacing {dropped} ({droppedPrice})",
                _ => "rejected: not below the price to beat",   // EnqueueResult.Rejected
            };
            shortlist.TryPeekMax(out _, out decimal toBeat);   // O(1): the dearest quote still kept
            output.WriteLine($"{supplier} at {price,5}: {outcome,-44} price to beat {toBeat}");
        }

        // Award in order, cheapest first, from the min end.
        output.WriteLine("Shortlist, cheapest first:");
        while (shortlist.TryDequeueMin(out string? supplier, out decimal price))
        {
            output.WriteLine($"  {supplier} {price}");
        }
    }
}
