namespace Lacuna.Collections.Samples;

/// <summary>
/// An order-statistic tree from a monoid: exact latency percentiles over a sliding window of requests, from a
/// histogram that keeps a count per distinct latency.
/// </summary>
/// <remarks>
/// <para>
/// Keys are latencies in ms and values are how many requests took that long, with <see cref="SumMonoid{T}"/>. The
/// running total of the counts is a rank, and <see cref="OrderStatisticExtensions"/> names the queries that follow:
/// </para>
/// <list type="bullet">
///   <item><b>select</b>, the k-th smallest request: <c>GetKeyAtRank(k)</c>, which is
///   <c>GetKeyAtIndex(MaxRight(0, c =&gt; c &lt; k))</c>, in O(log n);</item>
///   <item><b>quantile</b>, the nearest-rank percentile: <c>GetQuantile(p)</c>, the ⌈p · N⌉-th smallest request;</item>
///   <item><b>rank</b>, how many requests took at most x ms: <c>WeightAtOrBelow(x)</c>, which is
///   <c>AggregateRange(0, UpperBound(x))</c>, in O(log n);</item>
///   <item><c>AddWeight</c> and <c>RemoveWeight</c> keep the counts, and remove a latency whose count reaches zero.</item>
/// </list>
/// <para>
/// n is the number of distinct latencies, not of requests, so a million requests at a few hundred distinct values
/// cost a few hundred entries. Adding or expiring a request changes one count in O(log n). For a plain multiset
/// without counts, <see cref="IndexableSkipList{T}"/> is already an order-statistic structure: its index is the rank.
/// The counts can be any weights, such as bytes or tonnes, which gives weighted percentiles and a weighted median.
/// </para>
/// </remarks>
public static class AggregatingSortedDictionaryPercentilesExample
{
    public static void Run(TextWriter output)
    {
        var latencies = new AggregatingSortedDictionary<int, long, SumMonoid<long>>
        {
            [20] = 120, [25] = 260, [30] = 300, [40] = 150, [60] = 80, [90] = 50, [150] = 25, [400] = 10, [1200] = 5,
        };

        // decimal fractions, so that p · N is exact and the ranks are the textbook ⌈p · N⌉.
        void Report(string when) =>
            output.WriteLine(
                $"{when}: {latencies.Aggregate()} requests, " +
                $"p50 {latencies.GetQuantile(0.50m)} ms, p95 {latencies.GetQuantile(0.95m)} ms, p99 {latencies.GetQuantile(0.99m)} ms");

        Report("Last minute");
        output.WriteLine($"Within the 100 ms target: {latencies.WeightAtOrBelow(100)} requests");

        // A burst of slow requests while a cache warms up.
        latencies.AddWeight(800, 200);
        Report("With a burst of 200 at 800 ms");

        // The window slides on: the oldest requests expire.
        latencies.RemoveWeight(20, 100);
        latencies.RemoveWeight(25, 200);
        Report("After the oldest 300 expire");
    }
}
