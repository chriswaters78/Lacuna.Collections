using Xunit.Abstractions;
using Change = Lacuna.Collections.Tests.Models.HashPrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// A few calls to the lock-free hash table on a memory that reorders whatever <see cref="Volatile"/> and
/// <see cref="Interlocked"/> don't forbid (see <see cref="WeakMemory"/>). Checks that nothing is read before it was written,
/// that no table is left for one that isn't there, that every write replaces the key's own state, and that a thread
/// finds what it has added or found before.
/// </summary>
public class HashWeakMemoryTests(ITestOutputHelper output)
{
    /// <param name="calls">
    /// A word for each thread, a letter for each call. Key 0: A add, R remove, F find, P find, which must find it, N find,
    /// which must not, T find it twice, B add another key first on the path. C copy any slot, G install a next table, X clear.
    /// Only one thread may use G or X: a table's fields have one place here, where in the code each thread makes its own table.
    /// </param>
    /// <param name="tables">How many tables.</param>
    /// <param name="slots">The slots in each.</param>
    [Theory]
    [InlineData("AP G C", 2, 1)]
    [InlineData("A G C T", 2, 1)]
    [InlineData("AP G C C", 2, 1)]
    [InlineData("ARN G C", 2, 1)]
    [InlineData("AXN C", 2, 1)]
    [InlineData("AXN C C", 3, 1)]
    [InlineData("A A G C", 2, 1)]
    [InlineData("AP GG CC", 3, 1)]
    [InlineData("A BG T", 2, 2)]
    public void AFewCalls_AreRight(string calls, int tables, int slots)
    {
        string? failure = Run(HashDesign.Current, calls, tables, slots, Change.None, out int states);
        output.WriteLine($"{states:N0} states.");
        Assert.True(failure is null, failure);
    }

    /// <summary>With plain reads of slots, states and next tables, something is read before it was written.</summary>
    [Theory]
    [InlineData("A F")]
    [InlineData("A G F")]
    public void PlainReads_AreFound(string calls)
    {
        string? failure = Run(HashDesign.Current, calls, 2, 1, Change.PlainReads, out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    internal static string? Run(HashDesign design, string calls, int tables, int slots, Change change, out int states)
    {
        int[] keys = [.. calls.Where(call => call is 'A' or 'B').Select(call => call == 'A' ? 0 : 1)];
        var programs = new HashPrograms(design, new HashShape(tables, slots, keys.Contains(1) ? 2 : 1), change, ownKeys: keys);
        int own = 0;
        var threads = new List<Instruction[][]>();
        foreach (string thread in calls.Split(' '))
        {
            threads.Add([.. thread.Select(call => (call switch
            {
                'A' => programs.Write(0, HashKind.Add, own++),
                'B' => programs.Write(1, HashKind.Add, own++),
                'R' => programs.Write(0, HashKind.Remove),
                'F' => programs.Find(0),
                'P' => programs.Find(0, expected: true),
                'N' => programs.Find(0, expected: false),
                'T' => programs.Find(0, twice: true),
                'C' => programs.Copy(),
                'G' => programs.Grow(),
                _ => programs.Clear(),
            }).Steps)]);
        }

        return WeakMemory.Run(programs.InitialMemory(), default, [.. threads], out states);
    }
}
