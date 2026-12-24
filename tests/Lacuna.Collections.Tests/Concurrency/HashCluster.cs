using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// A setup that makes a hash table's migration run into the reprobe limit while it places old entries. Negative keys
/// all hash to one home slot in the last chunk of a 4,096-slot table and fill it to one short of the limit. A
/// same-size migration then starts, and each of the next three writes copies one of the first three chunks and adds a
/// new colliding key to the new table. The fourth write copies the last chunk, whose entries no longer fit within the
/// limit in the new table: the last two move on to a third table, from inside the copy.
/// </summary>
internal static class HashCluster
{
    /// <summary>The capacity that gives a table of 4,096 slots, four chunks.</summary>
    public const int Capacity = 2_048;

    public const int Length = 4_096;

    /// <summary>The reprobe limit of a 4,096-slot table: 16 + 4,096 / 8.</summary>
    public const int ReprobeLimit = 528;

    /// <summary>The old keys: −1 to −527, filling the probe path to one short of the limit.</summary>
    public static IEnumerable<int> OldKeys => Enumerable.Range(1, ReprobeLimit - 1).Select(i => -i);

    /// <summary>The keys added after the migration starts.</summary>
    public static IEnumerable<int> NewKeys => Enumerable.Range(1_001, 4).Select(i => -i);

    /// <summary>
    /// The hash every negative key gets: one whose home in a 4,096-slot table is in the last chunk, with the whole
    /// cluster before the end of the array.
    /// </summary>
    public static readonly int CollidingHash = FindHash();

    private static int FindHash()
    {
        int shift = HashMixer.ShiftFor(Length);
        for (int hash = 1; ; hash++)
        {
            int home = HashMixer.Index(hash, shift);
            if (home >= 3 * LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>.ChunkSize && home + ReprobeLimit < Length)
            {
                return hash;
            }
        }
    }

    public sealed class Comparer : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;

        public int GetHashCode(int obj) => obj < 0 ? CollidingHash : obj;
    }
}
