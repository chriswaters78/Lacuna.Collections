namespace Lacuna.Collections.Samples;

/// <summary>Merging sign-ups that share an email address, so each person is counted once.</summary>
/// <remarks>
/// "Share an email" is transitive through other records: S1 and S5 have no address in common, but both share
/// one with S3, so all three are the same person. Union-find handles that chain: union each sign-up with the
/// first sign-up that used the same address, then everything with the same representative is one person.
/// Nothing is ever un-merged, so this is the plain <see cref="DisjointSet{T}"/>: path compression keeps
/// every operation near O(1) with a third of the per-node state that
/// <see cref="BacktrackingDisjointSet{T}"/> needs for its undo (compare its example, a search that does undo).
/// </remarks>
public static class DisjointSetExample
{
    public static void Run(TextWriter output)
    {
        (string Id, string[] Emails)[] signUps =
        [
            ("S1", ["alice@example.com", "alice.w@example.com"]),
            ("S2", ["bob@example.com"]),
            ("S3", ["alice.w@example.com", "ali@example.com"]),
            ("S4", ["carol@example.com"]),
            ("S5", ["ali@example.com"]),
            ("S6", ["bob@example.com", "bobby@example.com"]),
            ("S7", ["carol.example@example.com"]),
        ];

        var people = new DisjointSet<string>(signUps.Select(s => s.Id));   // each sign-up starts as its own person
        var firstUserOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int merges = 0;

        foreach (var (id, emails) in signUps)
        {
            foreach (string email in emails)
            {
                if (!firstUserOf.TryAdd(email, id) && people.Union(id, firstUserOf[email]))   // false if already merged
                {
                    merges++;
                }
            }
        }

        output.WriteLine($"{signUps.Length} sign-ups, {merges} merges by shared email: {people.SetCount} people.");
        PrintPeople();

        output.WriteLine($"S5 and S1 are the same person? {people.AreConnected("S5", "S1")}");   // linked only through S3
        output.WriteLine($"S4 and S7 are the same person? {people.AreConnected("S4", "S7")}");

        // Carol confirms that S7 is her second address. One union merges the two people.
        people.Union("S4", "S7");
        output.WriteLine($"After Carol links S7: {people.SetCount} people; Carol has {people.SizeOf("S4")} sign-ups.");
        PrintPeople();

        void PrintPeople()
        {
            // Group by representative, keeping the sign-ups in their original order.
            foreach (var person in signUps.Select(s => s.Id).GroupBy(people.Find))
            {
                output.WriteLine($"  {string.Join(", ", person)}");
            }
        }
    }
}
