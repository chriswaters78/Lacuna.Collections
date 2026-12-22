namespace Lacuna.Collections.Samples;

/// <summary>An effective-dated price list: the price as of any date, the next change, paging and pruning.</summary>
/// <remarks>
/// "What did this cost on the order date?" is a floor query: the latest change on or before a date.
/// <see cref="SortedDictionary{TKey, TValue}"/> can only answer it by scanning, and
/// <see cref="SortedList{TKey, TValue}"/> has no floor and pays O(n) to insert. IndexableSortedDictionary
/// answers floor, ceiling, rank and paging in O(log n) and keeps inserts O(log n).
/// </remarks>
public static class IndexableSortedDictionaryExample
{
    public static void Run(TextWriter output)
    {
        // Price changes for one product in the Example Shop: effective date -> unit price.
        var prices = new IndexableSortedDictionary<DateOnly, decimal>
        {
            [new(2026, 1, 1)] = 10.00m, [new(2026, 3, 15)] = 10.50m, [new(2026, 6, 1)] = 9.99m,
            [new(2026, 9, 1)] = 11.25m, [new(2026, 11, 20)] = 11.75m, [new(2027, 1, 1)] = 12.00m,
        };

        foreach (DateOnly orderDate in (DateOnly[])[new(2026, 2, 10), new(2026, 6, 1), new(2026, 12, 24)])
        {
            prices.TryGetFloor(orderDate, out var current);   // the change in force on that date
            string next = prices.TryGetSuccessor(orderDate, out var change)
                ? $"next change {change.Key:yyyy-MM-dd} to {change.Value:0.00}"
                : "no later change";
            output.WriteLine($"Ordered {orderDate:yyyy-MM-dd}: {current.Value:0.00} (since {current.Key:yyyy-MM-dd}), {next}");
        }

        output.WriteLine($"First price {prices.Min.Value:0.00} on {prices.Min.Key:yyyy-MM-dd}; latest {prices.Max.Value:0.00} on {prices.Max.Key:yyyy-MM-dd}");
        output.WriteLine($"Changes during 2026: {prices.CountBetween(new(2026, 1, 1), new(2026, 12, 31))}");
        output.WriteLine($"The 2026-09-01 change was change number {prices.IndexOfKey(new(2026, 9, 1)) + 1} of {prices.Count}");

        // Paging through the history by position: page 2 of 2-per-page, without walking page 1.
        const int PageSize = 2;
        output.WriteLine("History page 2: " + string.Join(", ",
            prices.EnumerateRange(1 * PageSize, PageSize).Select(p => $"{p.Key:yyyy-MM-dd}={p.Value:0.00}")));

        // Keep only the last year of history, but keep the price that was in force at the cutoff.
        var cutoff = new DateOnly(2026, 7, 1);
        prices.TryGetFloor(cutoff, out var inForceAtCutoff);
        int removed = prices.RemoveBetween(prices.Min.Key, inForceAtCutoff.Key.AddDays(-1));
        output.WriteLine($"Pruned {removed} old changes; history now starts {prices.Min.Key:yyyy-MM-dd} with {prices.Count} entries");
    }
}
