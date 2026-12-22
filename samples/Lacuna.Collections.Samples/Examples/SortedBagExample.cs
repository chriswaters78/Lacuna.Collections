namespace Lacuna.Collections.Samples;

/// <summary>
/// A puzzle game's daily scores, where hundreds of games share each score: the median and 90th percentile,
/// where a new score ranks, how many games tie, the 100th best score, and removing flagged and practice games.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="SortedBag{T}"/> keeps each distinct score once with a count of its games, so the order statistics
/// cost O(log d) for d distinct scores, however many games there are. Positions count every game:
/// </para>
/// <list type="bullet">
///   <item><c>GetQuantile(p)</c> is the ⌈p · N⌉-th lowest game, and <c>GetMedian()</c> the ⌈N / 2⌉-th;</item>
///   <item><c>CountBelow(x)</c> is how many games scored less than x, which is also the position of x's first
///   game, and <c>CountAtOrBelow(x)</c> is one past its last;</item>
///   <item><c>GetAt(i)</c> is the game at position i, counting up from the lowest;</item>
///   <item><c>Remove(x, n)</c> and <c>RemoveBetween(a, b)</c> take games out, and a score goes when its count is zero.</item>
/// </list>
/// <para>
/// Enumerating the bag gives each distinct score with its count. When each copy must be kept as it was added, use an
/// <see cref="IndexableSkipList{T}"/>; for weights that are not whole counts, an
/// <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> with <see cref="OrderStatisticExtensions"/>.
/// </para>
/// </remarks>
public static class SortedBagExample
{
    public static void Run(TextWriter output)
    {
        var scores = new SortedBag<int>();
        scores.Add(40, 500);
        scores.Add(55, 300);
        scores.Add(60, 200);
        scores.Add(70, 260);
        scores.Add(80, 150);
        scores.Add(90, 45);
        scores.Add(100, 15);

        // decimal fractions, so that p · N is exact and the ranks are the textbook ⌈p · N⌉.
        void Report() =>
            output.WriteLine(
                $"{scores.TotalCount} games, {scores.Count} distinct scores: " +
                $"median {scores.GetMedian()}, 90th percentile {scores.GetQuantile(0.90m)}");

        Report();

        long beaten = scores.CountBelow(75);
        output.WriteLine($"A new score of 75 beats {beaten} of {scores.TotalCount} games ({100.0 * beaten / scores.TotalCount:0}%)");
        scores.Add(75);

        output.WriteLine(
            $"{scores.CountOf(60)} games scored 60: positions {scores.CountBelow(60) + 1} to {scores.CountAtOrBelow(60)}, " +
            "counting up from the lowest");

        scores.TryGetFloor(65, out int below);
        scores.TryGetCeiling(65, out int above);
        output.WriteLine($"The 100th best score is {scores.GetAt(scores.TotalCount - 100)}; the nearest to 65 are {below} and {above}");

        long flagged = scores.Remove(100, 15);
        long practice = scores.RemoveBetween(0, 49);
        output.WriteLine($"Removed {flagged} flagged games at 100 and {practice} practice games below 50:");
        Report();
        output.WriteLine(string.Join(", ", scores.Select(entry => $"{entry.Key}×{entry.Value}")));
    }
}
