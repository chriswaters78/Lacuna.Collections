using System.Globalization;
using Lacuna.Collections.Samples;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Runs every example in samples/Lacuna.Collections.Samples and checks the lines that show its result,
/// so an example can't silently go out of date when the library changes.
/// </summary>
public class SamplesSmokeTests
{
    // The lines that carry each example's point. If an example changes on purpose, update its lines here.
    private static readonly Dictionary<string, string[]> KeyOutput = new()
    {
        ["IndexableSkipList"] =
        [
            "+900 ms  window [95, 120, 130, 900]  median 130  mean 311",
            "+125 ms  window [98, 101, 105, 125, 140]  median 105  mean 114",
            "3 of the last 5 requests took 120 ms or less.",
        ],
        ["DisjointSet"] =
        [
            "7 sign-ups, 3 merges by shared email: 4 people.",
            "S5 and S1 are the same person? True",
            "After Carol links S7: 3 people; Carol has 2 sign-ups.",
            "  S4, S7",
        ],
        ["BacktrackingDisjointSet"] =
        [
            "  Office B - Office C  cost 3",
            "  Office A - Office C  cost 5",
            "Cheapest valid network costs 16",
            "every union is undone: 5 separate offices",
        ],
        ["DoublyLinkedList"] =
        [
            "hit   alice@example.com  -> Alice Example",
            "miss  dan@example.com    -> loaded Dan Example, evicted bob@example.com",
            "most recent first: bob@example.com, dan@example.com, carol@example.com",
        ],
        ["Deque"] =
        [
            "10:07  210 requests  peak of the last 5 minutes 210 at 10:07",
            "10:11   35 requests  peak of the last 5 minutes 210 at 10:07",
            "10:12   20 requests  peak of the last 5 minutes  50 at 10:08",
            "10:13   45 requests  peak of the last 5 minutes  45 at 10:13",
            "14 minutes added once each; 11 dropped as beaten, 2 expired, 1 left in the deque.",
        ],
        ["DequeUndoHistory"] =
        [
            "edit  add '!'         -> Hello World!  (forgot: type 'Hello')",
            "undo  type ' world'   -> Hello",
            "undo  nothing to undo: the history keeps the last 3 edits",
            "edit  add '?'         -> Hello world?  (2 redo steps discarded)",
            "Final text: Hello world?",
        ],
        ["CircularBuffer"] =
        [
            "t =  4.0 s  REJECTED, retry at 10.0 s  log: 0.0, 1.0, 2.0, 2.5, 3.0",
            "t = 10.0 s  allowed                    log: 1.0, 2.0, 2.5, 3.0, 10.0",
            "t = 10.5 s  REJECTED, retry at 11.0 s  log: 1.0, 2.0, 2.5, 3.0, 10.0",
            "t = 25.0 s  allowed                    log: 2.5, 3.0, 10.0, 12.0, 25.0",
        ],
        ["FenwickTree"] =
        [
            "Month to date (days 1-14): 125 orders",
            "After corrections, days 1-14: 128 orders; day 4 now 4, day 9 now 16",
            "The month reached 100 orders on day 10 (running total 101).",
            "Day 15 so far: 6; month to date: 134",
        ],
        ["RangeFenwickTree"] =
        [
            "Fri 11 Jun   8 ########",
            "Room-nights in week 1: 28",
            "Room-nights in week 2: 10",
        ],
        ["SegmentTree"] =
        [
            "Peak 09:00-17:00:          74%",
            "After correcting 11:00 to 93%, the 09:00-17:00 peak is 93%",
            "From 00:00 the first hour at 70% or more is 09:00 (71%)",
            "Hours at 70% or more, 09:00-17:00: 09:00 (71%), 11:00 (93%), 14:00 (74%), 15:00 (70%)",
            "Last hour of the day at 70% or more: 15:00",
            "Lowest load between 00:00 and 06:00: 8%",
            "Hours at 10% or less: 01:00, 02:00, 03:00, 04:00",
        ],
        ["SegmentTreeCustomMonoid"] =
        [
            "Fortnight: total 265, best run 305",
            "Week 1 then week 2: best run 305; week 2 then week 1 would give 335",
            "After correcting day 4 to -60, the fortnight's best run is 410",
            "Counting from day 1, a run first reaches 250 on day 7",
        ],
        ["SegmentTreeBuiltInMonoids"] =
        [
            "Takings: week 1 3230, week 2 3290",
            "With a late payment on day 10, week 2 3350",
            "Price change over weeks 2-5: ×0.9981",
            "Largest pack size for days 1-4: 6; for days 4-7: 3",
            "Cheapest hour from 00:00 to 06:00: 03:00 at 14.1p",
            "Lowest price 14.1p, in 2 hours",
            "Week 1 in one query: total 3230, best day 720",
            "Largest pack size for every order: 3",
        ],
        ["SegmentTreeFlags"] =
        [
            "Free for nights 5-8? True; nights 8-11? False",
            "From night 5, the room is free for 5 nights",
            "Conference night in 1-6? False; in 5-8? True",
            "Conference nights: 7, 13, 14; the next from night 8 is night 13",
            "Sensors online all shift: 1010; alarms raised: 0101",
            "First half: sensors 1011, alarms 0001",
            "Blocks 2-5 checksum DDECFB0A, after the change DDECFB0B; blocks 5-6 unchanged at 1C5894D0",
        ],
        ["SegmentTreeLastKnown"] =
        [
            "07:50: Fault, until 07:58 (Running)",
            "10:00: Running, until 12:15 (Idle)",
            "13:59: Idle, no further change this shift",
            "Changes from 07:00 to 08:00: 2",
            "After a late report of a fault at 13:20: 13:59 is Fault",
        ],
        ["LazySegmentTree"] =
        [
            "Row A: 28.80 28.80 28.80 36.00 49.50 49.50 49.50 49.50 36.00 36.00 36.00 36.00",
            "Seats 3-6: total 163.80, cheapest 28.80",
            "Seats 1-12: total 464.40, cheapest 28.80",
        ],
        ["LazySegmentTreeRangePolicies"] =
        [
            "REFUSED Riverside Carriers 09:00-11:00: no dock free all the way through",
            "Free docks: 06h=3 07h=3 08h=2 09h=1 10h=0 11h=0 12h=1 13h=2 14h=3 15h=3 16h=3 17h=3",
            "A booking starting 07:00 could run until 10:00",
            "Staffing one dock all day costs 251.50",
            "North Freight's booking (08:00-11:00) costs 55.50 in labour",
        ],
        ["IntervalTree"] =
        [
            "BOOKED  Bob Example    10:00-11:30",
            "REFUSED Carol Example  11:00-12:00: clashes with Bob Example 10:00-11:30",
            "At 10:00 Room A is held by: Bob Example",
            "12:30-13:00 free: True",
        ],
        ["DictionaryExtensions"] =
        [
            "23 words read, 14 distinct.",
            "  example    3  (lines 1, 2)",
            "Merged 'widget' into 'widgets': True, now 3; 'gadgets' added? False",
        ],
        ["IndexableSortedDictionary"] =
        [
            "Ordered 2026-02-10: 10.00 (since 2026-01-01), next change 2026-03-15 to 10.50",
            "First price 10.00 on 2026-01-01; latest 12.00 on 2027-01-01",
            "History page 2: 2026-06-01=9.99, 2026-09-01=11.25",
            "Pruned 2 old changes; history now starts 2026-06-01 with 4 entries",
        ],
        ["AggregatingSortedDictionary"] =
        [
            "Total: 450",
            "1-7 March: 200",
            "1-7 March with the late entry: 230",
            "Takings went over 300 on 9 March",
            "1-7 March: 200 from 5 orders, 40 on average",
        ],
        ["AggregatingSortedDictionaryWeather"] =
        [
            "06:00-12:00: 1.6 to 7.9 °C; strongest gust 41 km/h, reached 3 times",
            "  06:00-08:00: 1.6 to 2.1 °C, warming -0.16 °C/h",
            "  08:00-10:00: 2.6 to 5.0 °C, warming +1.58 °C/h",
            "Whole morning: warming 1.16 °C/h, correlation 0.975; the line gives 9.0 °C at 13:00",
            "After the late 07:15 reading: strongest gust 45 km/h, reached 1 time",
        ],
        ["AggregatingSortedDictionaryPercentiles"] =
        [
            "Last minute: 1000 requests, p50 30 ms, p95 90 ms, p99 400 ms",
            "Within the 100 ms target: 960 requests",
            "With a burst of 200 at 800 ms: 1200 requests, p50 30 ms, p95 800 ms, p99 800 ms",
            "After the oldest 300 expire: 900 requests, p50 40 ms, p95 800 ms, p99 800 ms",
        ],
        ["SortedBag"] =
        [
            "1470 games, 7 distinct scores: median 55, 90th percentile 80",
            "A new score of 75 beats 1260 of 1470 games (86%)",
            "200 games scored 60: positions 801 to 1000, counting up from the lowest",
            "The 100th best score is 80; the nearest to 65 are 60 and 70",
            "Removed 15 flagged games at 100 and 500 practice games below 50:",
            "956 games, 6 distinct scores: median 60, 90th percentile 80",
            "55×300, 60×200, 70×260, 75×1, 80×150, 90×45",
        ],
        ["AggregatingSortedDictionaryThresholds"] =
        [
            "At or above the 2.50 m alert level: first at 09:00, last at 11:30",
            "Back at the alert level after 10:15: 11:30",
            "Last at the alert level up to 11:00: 10:00",
            "At the alert level after 12:00: none",
            "Peak 2.70 m at 09:30; back to the 2.20 m normal level at 13:00; last at or below 2.00 m before the peak at 07:00",
            "After the late 12:45 reading: at the alert level after 12:00 at 12:45, last at 12:45",
            "At or above the alert level from 09:00 to 17:00: 09:00 2.55 m, 09:30 2.70 m, 10:00 2.65 m, 11:30 2.52 m, 12:45 2.58 m",
        ],
        ["AggregatingSortedDictionaryStatistics"] =
        [
            "Morning: 16 readings, mean 3.76 °C, standard deviation 0.69",
            "  09:00 mean 4.42, sd 0.62, warmest 5.2 °C at 09:45",
            "  10:00 mean 4.20, sd 0.49, warmest 4.9 °C at 10:00",
            "With the late 09:50 reading: 09:00 mean 4.66, sd 0.73, warmest 5.6 °C at 09:50",
            "10:30 O 253.00 H 254.50 L 251.00 C 253.75 (4), mean 253.063, VWAP 252.550",
            "Whole session O 250.00 H 254.50 L 249.00 C 249.00 (12), mean 251.54, VWAP 251.06 over 140 t",
            "After correcting 10:47 to 252.50: 10:30 O 253.00 H 253.75 L 251.00 C 253.75 (4), mean 252.563, VWAP 252.283",
        ],
        ["SortedMultiMap"] =
        [
            "8 sessions in 5 time slots:",
            "  10:00  Intro to caching (Room A) | Data modelling (Room B) | Accessibility clinic (Room C)",
            "At 11:15 the next slot is 11:30: Hands-on lab (Room A)",
            "After the cancellation 13:00 has 1 session(s); afternoon total 2",
        ],
        ["IndexedPriorityQueue"] =
        [
            "Reminder cancelled; handle still valid? False",
            "minute 15: Heartbeat",
            "minute 38: Expire session for alice@example.com",
            "Timers left: 0",
        ],
        ["KeyedPriorityQueue"] =
        [
            "Duplicate T-103 added? False. Open tickets: 3",
            "Agent takes T-104 Checkout page slow",
            "Agent takes T-102 Password reset for bob@example.com   severity 2, opened 10:15",
        ],
        ["IntervalHeap"] =
        [
            "Supplier D at  1400: rejected: not below the price to beat",
            "Supplier E at  1020: shortlisted, replacing Supplier A (1250)",
            "Supplier G at  1020: rejected: not below the price to beat",
            "  Supplier B 980\n  Supplier F 990\n  Supplier E 1020",
        ],
        ["KeyedIntervalHeap"] =
        [
            "Bob Example    350: not a personal best",
            "Dan Example    395: on the board, 3rd out",
            "Alice Example  560: personal best",
            "Erin Example   300: turned away",
            "Bob still listed? False",
            "  Alice Example  560\n  Carol Example  520",
        ],
        ["RadixHeap"] =
        [
            "  300 ms  report-1 finishes; timeout cancelled",
            "  750 ms  report-3 TIMED OUT after 600 ms",
            "  950 ms  report-3 finishes, but the client had already given up",
            "Simulation ended at 1100 ms with 0 events left.",
        ],
        ["KeyedRadixHeap"] =
        [
            "  S...~~~..E\n  *########*\n  **********",
            "Cheapest route costs 13",
        ],
        ["RadixTree"] =
        [
            "/products/featured/summer  -> /products/featured/  Featured products",
            "/blog/news                 -> /                    Home page",
            "Typed 'lap': 3 matches: laptop (12), laptop bag (30), laptop stand (8)",
            "Did you mean, for 'labtop': laptop (distance 1)",
            "Did you mean, for 'lamb': lamp (distance 1), clamp (distance 2)",
            "Removed 2 discontinued products; 7 remain.",
        ],
        ["LockFreeBoundedQueue"] =
        [
            "TryEnqueue(\"ready\"): accepted",
            "TryEnqueue(\"overflow\"): refused, queue full",
            "TryDequeueRange took 3: started, listening, ready; empty now? True",
            "4 threads offered 20000 events: every event written or counted as dropped? True",
            "Each thread's events written in the order it logged them? True",
            "The queue never held more than 256 events; at the end it holds 0.",
        ],
        ["LockFreeHashSet"] =
        [
            "Add(\"alpha\"): True, again: False",
            "Remove(\"alpha\"): True, Contains(\"alpha\"): False",
            "Crawled 5000 pages; every page visited exactly once? True",
            "Interned 8 distinct words out of 12; 'the' maps to one shared string: the",
        ],
        ["LockFreeDictionary"] =
        [
            "TryAdd(\"apples\", 5): True, again: False",
            "TryUpdate(\"apples\", 4, expected 5): True, expected 5 again: False",
            "AddOrUpdate(\"pears\", 1, +1): 1, again: 2",
            "TryRemove(\"apples\") returned 4; 1 key left",
            "50 pages, 200000 hits counted for 200000 requests: none lost? True",
            "/page/7 has 4000 hits; its cached title: Title of /page/7",
        ],
        ["LockFreeStack"] =
        [
            "Pushed 1, then 2, 3, 4 at once: top is 4, 4 items, top first: 4, 3, 2, 1",
            "TryPopRange took 2: 4, 3; then TryPop gave 2; 1 left",
            "Served 200000 requests; buffers made: at most 8? True; all back in the pool? True",
        ],
        ["LockFreeQueue"] =
        [
            "Enqueued first, second, third: head is first, 3 items, head first: first, second, third",
            "TryDequeue gave first; 2 left; empty? False",
            "After Clear: TryDequeue succeeds? False",
            "Ran 200000 jobs of 200000; each requester's in order? True; queue empty? True",
        ],
    };

    public static TheoryData<string> ExampleNames() => [.. Examples.All.Select(e => e.Name)];

    [Theory]
    [MemberData(nameof(ExampleNames))]
    public void Example_RunsAndPrintsItsKeyResults(string name)
    {
        Example example = Examples.Find(name)!;
        Assert.True(KeyOutput.TryGetValue(name, out string[]? expected), $"Add the key output of the '{name}' example to {nameof(KeyOutput)}.");

        string output = Run(example).ReplaceLineEndings("\n");

        foreach (string line in expected)
        {
            Assert.Contains(line, output);
        }
    }

    [Fact]
    public void EveryPublicStructure_HasAnExample()
    {
        // Every public top-level class is a structure (or DictionaryExtensions) and needs its own example,
        // apart from these helpers, which are shown inside their structure's example (OrderStatisticExtensions in
        // AggregatingSortedDictionaryPercentiles, ThresholdSearchExtensions in AggregatingSortedDictionaryThresholds,
        // Monoid in SegmentTreeBuiltInMonoids).
        Type[] helpers =
        [
            typeof(DoublyLinkedListNode<>), typeof(IndexableSortedDictionaryMarshal), typeof(OrderStatisticExtensions),
            typeof(ThresholdSearchExtensions), typeof(Monoid),
        ];
        string[] structures =
        [
            .. typeof(IndexableSkipList<>).Assembly.GetExportedTypes()
                .Where(t => t.IsClass && t.DeclaringType is null && !helpers.Contains(t))
                .Select(t => t.Name.Split('`')[0])
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(28, structures.Length);
        string[] names = [.. Examples.All.Select(e => e.Name)];
        Assert.All(structures, structure => Assert.Contains(structure, names));

        // A structure may have further examples, named after it (SegmentTreeCustomMonoid), which run
        // right after its main one.
        Assert.All(names.Except(structures), name =>
        {
            string? structure = structures.Where(s => name.StartsWith(s, StringComparison.Ordinal)).MaxBy(s => s.Length);
            Assert.True(structure is not null, $"Example '{name}' should be named after the structure it shows.");
            Assert.True(
                Array.IndexOf(names, name) > Array.IndexOf(names, structure),
                $"Example '{name}' should come after the '{structure}' example.");
        });
    }

    [Fact]
    public void ExampleNames_AreUnique_AndFoundIgnoringCase()
    {
        Assert.Equal(Examples.All.Count, Examples.All.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Same(Examples.Find("RadixHeap"), Examples.Find("radixheap"));
        Assert.Null(Examples.Find("NoSuchExample"));
    }

    private static string Run(Example example)
    {
        // The samples program runs in the invariant culture; do the same so dates and decimals match.
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            example.Run(writer);
            return writer.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
