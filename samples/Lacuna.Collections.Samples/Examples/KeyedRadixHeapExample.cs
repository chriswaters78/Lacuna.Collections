namespace Lacuna.Collections.Samples;

/// <summary>The cheapest route for a picker across a warehouse floor plan, by Dijkstra's algorithm.</summary>
/// <remarks>
/// Dijkstra with non-negative integer costs is monotone: a newly found distance is never below the one
/// just settled. So a radix heap fits, with O(1) decrease-key. The keyed version uses the grid cell itself
/// as the key: <c>EnqueueOrDecrease(cell, cost)</c> adds the cell or lowers its cost, with no handle array
/// and no stale duplicate entries to skip. Compare <see cref="RadixHeapExample"/>, which keeps handles.
/// </remarks>
public static class KeyedRadixHeapExample
{
    public static void Run(TextWriter output)
    {
        // S start, E end, # shelving, ~ a congested aisle that costs 4 per step, . costs 1 per step.
        string[] floor =
        [
            "S...~~~..E",
            ".########.",
            "..........",
        ];
        int rows = floor.Length, cols = floor[0].Length;
        (int R, int C) start = (0, 0), end = (0, 9);

        var cost = new Dictionary<(int R, int C), int> { [start] = 0 };
        var cameFrom = new Dictionary<(int R, int C), (int R, int C)>();
        var frontier = new KeyedRadixHeap<(int R, int C), int>();
        frontier.Enqueue(start, 0);

        while (frontier.TryDequeue(out var cell, out int soFar))
        {
            if (cell == end) break;
            foreach (var (dr, dc) in (ValueTuple<int, int>[])[(-1, 0), (1, 0), (0, -1), (0, 1)])
            {
                (int R, int C) next = (cell.R + dr, cell.C + dc);
                if (next.R < 0 || next.R >= rows || next.C < 0 || next.C >= cols || floor[next.R][next.C] == '#') continue;

                int step = floor[next.R][next.C] == '~' ? 4 : 1;
                if (cost.TryGetValue(next, out int known) && known <= soFar + step) continue;

                cost[next] = soFar + step;
                cameFrom[next] = cell;
                frontier.EnqueueOrDecrease(next, soFar + step);   // add it, or lower its cost: O(1)
            }
        }

        // Draw the route back from the end.
        char[][] map = [.. floor.Select(line => line.ToCharArray())];
        for (var at = cameFrom[end]; at != start; at = cameFrom[at]) map[at.R][at.C] = '*';
        foreach (char[] line in map) output.WriteLine("  " + new string(line));
        output.WriteLine($"Cheapest route costs {cost[end]}: the long way round beats the congested aisle (18).");
    }
}
