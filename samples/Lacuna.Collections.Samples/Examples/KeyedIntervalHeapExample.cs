namespace Lacuna.Collections.Samples;

/// <summary>A live top-3 leaderboard: each player's best score, updated by player name.</summary>
/// <remarks>
/// Like <see cref="IntervalHeapExample"/>, this keeps the best N with both ends in view: the leader at one
/// end and the score to beat at the other. The difference is that scores arrive by player, and a player
/// must appear once with their best score. With <see cref="IntervalHeap{TElement, TPriority}"/> you would
/// keep a dictionary of handles and follow every eviction. KeyedIntervalHeap does that itself:
/// <c>EnqueueOrDecrease</c> adds a new player or improves an existing one, says which it did (or why it
/// did neither), and an evicted player is simply no longer <c>Contains</c>.
/// </remarks>
public static class KeyedIntervalHeapExample
{
    public static void Run(TextWriter output)
    {
        // Higher scores are better, so reverse the comparer: the "min" end is the leader.
        var highestFirst = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var top3 = new KeyedIntervalHeap<string, int>(highestFirst, stable: true, maxCount: 3);

        (string Player, int Score)[] results =
        [
            ("Alice Example", 410), ("Bob Example", 380), ("Carol Example", 520),
            ("Bob Example", 350),    // worse than Bob's best: ignored
            ("Dan Example", 395),    // beats Bob, who drops out
            ("Alice Example", 560),  // Alice improves and takes the lead
            ("Erin Example", 300),   // doesn't beat the 3rd place: turned away
        ];

        foreach (var (player, score) in results)
        {
            // "Decrease" means "move towards the front", which with this comparer is a higher score.
            string outcome = top3.EnqueueOrDecrease(player, score) switch
            {
                EnqueueResult.Added => "on the board",
                EnqueueResult.Replaced => "on the board, 3rd out",   // the old 3rd place was evicted
                EnqueueResult.Decreased => "personal best",
                EnqueueResult.Unchanged => "not a personal best",
                _ => "turned away",                                   // EnqueueResult.Rejected
            };
            top3.TryPeekMax(out _, out int third);   // O(1): third place, the score a newcomer must beat
            string toBeat = top3.Count < top3.MaxCount ? "places still open" : $"score to beat {third}";
            output.WriteLine($"{player,-14} {score}: {outcome,-21} leader {top3.PeekMin()}, {toBeat}");
        }

        output.WriteLine($"Bob still listed? {top3.Contains("Bob Example")}");

        // Dan is disqualified: remove by name, no handle needed.
        top3.Remove("Dan Example");

        output.WriteLine("Leaderboard after Dan's disqualification:");
        foreach (var (player, score) in top3.ToOrderedArray())
        {
            output.WriteLine($"  {player,-14} {score}");
        }
    }
}
