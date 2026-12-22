namespace Lacuna.Collections.Samples;

/// <summary>
/// The cheapest set of cable links that connects five offices, when two of the links share a duct and only
/// one cable can be pulled through it.
/// </summary>
/// <remarks>
/// Without the duct rule, Kruskal's algorithm and an ordinary union-find would do. The rule breaks the
/// greedy choice, so this is a branch-and-bound search: try a link, explore, then take it back. Each try is a
/// union that must be undone on the way back out. Ordinary union-find can't undo a union; this set can, in
/// O(1), by rolling back to a checkpoint.
/// </remarks>
public static class BacktrackingDisjointSetExample
{
    private sealed record Link(string From, string To, int Cost, string? Duct = null);

    public static void Run(TextWriter output)
    {
        string[] offices = ["Office A", "Office B", "Office C", "Office D", "Office E"];
        Link[] links =
        [
            new("Office C", "Office D", 2),
            new("Office B", "Office C", 3, Duct: "North duct"),
            new("Office A", "Office B", 4, Duct: "North duct"),
            new("Office A", "Office C", 5),
            new("Office D", "Office E", 6),
            new("Office B", "Office E", 7),
            new("Office A", "Office E", 9),
        ];   // cheapest first, so good plans are found early and prune the rest

        var network = new BacktrackingDisjointSet<string>(offices);
        var chosen = new List<Link>();
        List<Link> best = [];
        int bestCost = int.MaxValue, explored = 0;

        void Search(int next, int cost)
        {
            explored++;
            if (cost >= bestCost) return;                                             // can't beat the best plan
            if (network.SetCount == 1) { (best, bestCost) = ([.. chosen], cost); return; }   // all connected
            if (next == links.Length) return;

            Link link = links[next];
            bool ductFree = link.Duct is null || !chosen.Exists(c => c.Duct == link.Duct);
            if (ductFree && !network.AreConnected(link.From, link.To))
            {
                int checkpoint = network.Checkpoint();
                network.Union(link.From, link.To);   // build it...
                chosen.Add(link);
                Search(next + 1, cost + link.Cost);
                chosen.RemoveAt(chosen.Count - 1);
                network.RollbackTo(checkpoint);      // ...and take it back, O(1)
            }

            Search(next + 1, cost);                  // or don't build it
        }

        Search(0, 0);

        output.WriteLine("Kruskal would pick C-D, B-C, A-B, D-E for 15, but B-C and A-B share the North duct.");
        foreach (Link link in best)
        {
            output.WriteLine($"  {link.From} - {link.To}  cost {link.Cost}");
        }

        output.WriteLine($"Cheapest valid network costs {bestCost} ({explored} search steps).");
        output.WriteLine($"After the search every union is undone: {network.SetCount} separate offices.");
    }
}
