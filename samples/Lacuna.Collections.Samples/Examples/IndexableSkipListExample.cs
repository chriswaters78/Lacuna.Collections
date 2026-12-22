namespace Lacuna.Collections.Samples;

/// <summary>A rolling median over the last five request latencies.</summary>
/// <remarks>
/// The window has to stay sorted to read a median, and it changes by one add and one remove per request.
/// A sorted <see cref="List{T}"/> pays O(n) to shift elements for each; <see cref="SortedSet{T}"/> rejects
/// two equal latencies and can't give you "the 3rd smallest" without walking the set. IndexableSkipList
/// keeps duplicates and does the add, the remove and the lookup by rank in O(log n) each.
/// </remarks>
public static class IndexableSkipListExample
{
    public static void Run(TextWriter output)
    {
        // Response times in milliseconds, with one slow outlier (900 ms).
        int[] latencies = [120, 95, 130, 900, 110, 105, 140, 98, 101, 125];
        const int WindowSize = 5;

        var window = new IndexableSkipList<int>();   // duplicates allowed by default
        var arrivalOrder = new Queue<int>();          // which value leaves the window next

        foreach (int ms in latencies)
        {
            window.Add(ms);
            arrivalOrder.Enqueue(ms);
            if (arrivalOrder.Count > WindowSize)
            {
                window.Remove(arrivalOrder.Dequeue());   // removes one copy, O(log n)
            }

            // Select by rank: the median is the middle element. Unlike the mean, one 900 ms outlier
            // barely moves it.
            int median = window[window.Count / 2];
            output.WriteLine($"+{ms,3} ms  window [{string.Join(", ", window)}]  median {median}  mean {window.Average():0}");
        }

        // Rank queries answer "how many?" without a scan: the count at or below a target is UpperBound.
        int withinTarget = window.UpperBound(120);
        output.WriteLine($"{withinTarget} of the last {window.Count} requests took 120 ms or less.");
        output.WriteLine($"Fastest {window.Min} ms, slowest {window.Max} ms.");
    }
}
