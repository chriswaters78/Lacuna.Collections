namespace Lacuna.Collections.Samples;

/// <summary>One runnable example: the structure it shows, the problem it solves, and the code.</summary>
/// <param name="Name">The structure's name, which is also the command-line argument that runs it.</param>
/// <param name="Scenario">A one-line description of the problem the example solves.</param>
/// <param name="Run">Runs the example, writing its output to the given writer.</param>
public sealed record Example(string Name, string Scenario, Action<TextWriter> Run);

/// <summary>Every example, grouped by structure.</summary>
public static class Examples
{
    public static IReadOnlyList<Example> All { get; } =
    [
        new("IndexableSkipList", "Rolling median of request latencies", IndexableSkipListExample.Run),
        new("DisjointSet", "Merge sign-ups that share an email address into one person", DisjointSetExample.Run),
        new("BacktrackingDisjointSet", "Cheapest office network under a shared-duct rule, by backtracking search", BacktrackingDisjointSetExample.Run),
        new("DoublyLinkedList", "An LRU cache with O(1) move-to-front", DoublyLinkedListExample.Run),
        new("Deque", "The busiest minute of the last five, as counts stream in (sliding-window maximum)", DequeExample.Run),
        new("DequeUndoHistory", "An editor's undo history that keeps only the last three edits", DequeUndoHistoryExample.Run),
        new("CircularBuffer", "A rate limiter: at most five requests in any ten seconds (sliding log)", CircularBufferExample.Run),
        new("FenwickTree", "Month-to-date order totals with late corrections", FenwickTreeExample.Run),
        new("RangeFenwickTree", "Hotel occupancy: each booking adds to a range of nights", RangeFenwickTreeExample.Run),
        new("SegmentTree", "Peak CPU in any time window, and the first hour over a threshold", SegmentTreeExample.Run),
        new("SegmentTreeCustomMonoid", "Best run of trading days in any date range (custom, order-dependent IMonoid)", SegmentTreeCustomMonoidExample.Run),
        new("SegmentTreeBuiltInMonoids", "Takings, compound price changes, pack sizes, the cheapest hour (Sum, Product, Gcd, ArgMin, MinCount, Pair)", SegmentTreeBuiltInMonoidsExample.Run),
        new("SegmentTreeFlags", "Free hotel nights, sensors online, alarms raised, block checksums (All, Any, bitwise AND, OR, XOR)", SegmentTreeFlagsExample.Run),
        new("SegmentTreeLastKnown", "A machine's last known status at any minute, and its next change (FirstLast)", SegmentTreeLastKnownExample.Run),
        new("LazySegmentTree", "Seat pricing with range discounts and surcharges (custom IMonoidAction)", LazySegmentTreeExample.Run),
        new("LazySegmentTreeRangePolicies", "Loading-dock bookings and labour cost (RangeAddMin, RangeAssignSum)", LazySegmentTreeRangePoliciesExample.Run),
        new("IntervalTree", "Meeting-room booking with clash detection", IntervalTreeExample.Run),
        new("DictionaryExtensions", "Word counts and a line index from spans, without a string per word", DictionaryExtensionsExample.Run),
        new("IndexableSortedDictionary", "Effective-dated price list: price as of a date, history paging, pruning", IndexableSortedDictionaryExample.Run),
        new("AggregatingSortedDictionary", "A shop's takings: the total for any range of dates, late entries, and when the total went over a limit", AggregatingSortedDictionaryExample.Run),
        new("AggregatingSortedDictionaryStatistics", "Cold-room mean, spread and warmest moment; price candles and VWAP from trades (statistics monoids)", AggregatingSortedDictionaryStatisticsExample.Run),
        new("AggregatingSortedDictionaryWeather", "Temperature range, strongest gust and how often, warming rate (MinMax, MaxCount, Regression)", AggregatingSortedDictionaryWeatherExample.Run),
        new("AggregatingSortedDictionaryPercentiles", "Exact latency percentiles over a sliding window: an order-statistic tree from counts", AggregatingSortedDictionaryPercentilesExample.Run),
        new("AggregatingSortedDictionaryThresholds", "A river gauge: when the flood-alert level was first and last reached, and when it fell back, from any time, and every reading at the alert level in a window (Max and Min threshold searches)", AggregatingSortedDictionaryThresholdsExample.Run),
        new("SortedBag", "A puzzle game's daily scores: median, percentiles, ranks and ties when hundreds of games share each score", SortedBagExample.Run),
        new("SortedMultiMap", "A conference timeline with parallel sessions grouped by start time", SortedMultiMapExample.Run),
        new("IndexedPriorityQueue", "Timers that can be rescheduled and cancelled by handle", IndexedPriorityQueueExample.Run),
        new("KeyedPriorityQueue", "Support-ticket triage: escalate and close tickets by id", KeyedPriorityQueueExample.Run),
        new("IntervalHeap", "Keep the three cheapest quotes and the price to beat", IntervalHeapExample.Run),
        new("KeyedIntervalHeap", "A live top-3 leaderboard updated by player", KeyedIntervalHeapExample.Run),
        new("RadixHeap", "Discrete-event simulation of a job server with cancellable timeouts", RadixHeapExample.Run),
        new("KeyedRadixHeap", "Dijkstra across a warehouse floor plan", KeyedRadixHeapExample.Run),
        new("RadixTree", "URL routing by longest prefix, autocomplete and did-you-mean", RadixTreeExample.Run),
        new("LockFreeBoundedQueue", "A log pipeline: request threads hand events to one writer without blocking", LockFreeBoundedQueueExample.Run),
        new("LockFreeHashSet", "A crawler's seen set: Add decides which thread visits each page, without a lock", LockFreeHashSetExample.Run),
        new("LockFreeDictionary", "Hit counters: request threads count per page with AddOrUpdate while a dashboard reads", LockFreeDictionaryExample.Run),
        new("LockFreeStack", "A buffer pool: request threads rent and return buffers, and collisions pair up without touching the top", LockFreeStackExample.Run),
        new("LockFreeQueue", "A work queue: request threads enqueue jobs while workers take them, first in, first out", LockFreeQueueExample.Run),
    ];

    /// <summary>Finds an example by name, ignoring case.</summary>
    public static Example? Find(string name) =>
        All.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
}
