namespace Lacuna.Collections.Benchmarks;


/// <summary>
/// Groups of items as you might keep them without a disjoint set: a dictionary from each item to the list of its group.
/// Merging moves the smaller group into the larger one, so an item moves at most log₂ n times.
/// </summary>
internal static class SummaryGroups
{
    public static Dictionary<int, List<int>> Create(int count)
    {
        var groups = new Dictionary<int, List<int>>(count);
        for (int i = 0; i < count; i++) groups.Add(i, [i]);
        return groups;
    }

    public static void Merge(Dictionary<int, List<int>> groups, int a, int b)
    {
        List<int> larger = groups[a], smaller = groups[b];
        if (larger == smaller) return;
        if (larger.Count < smaller.Count) (larger, smaller) = (smaller, larger);
        larger.AddRange(smaller);
        foreach (int item in smaller) groups[item] = larger;
    }

    public static Dictionary<int, List<int>> Copy(Dictionary<int, List<int>> groups)
    {
        var copy = new Dictionary<int, List<int>>(groups.Count);
        foreach ((int item, List<int> group) in groups)
        {
            if (group[0] != item) continue;
            List<int> members = [.. group];
            foreach (int member in members) copy.Add(member, members);
        }

        return copy;
    }
}
