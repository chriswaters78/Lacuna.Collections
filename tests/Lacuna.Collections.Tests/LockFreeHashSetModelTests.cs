namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the set and a <see cref="HashSet{T}"/> through the same random single-threaded operations, comparing
/// every result and checking the invariants as it goes: growth from the smallest table, tombstone-heavy key spaces,
/// migrations left part-way, struct and reference items, and a custom comparer.
/// </summary>
public class LockFreeHashSetModelTests
{
    public static TheoryData<int, int, int> IntCases()
    {
        // key space, initial capacity, seed
        var data = new TheoryData<int, int, int>();
        foreach ((int keys, int capacity) in new[] { (4, 0), (16, 0), (300, 0), (5_000, 0), (5_000, 2_000), (1_000_000, 0) })
        {
            foreach (int seed in new[] { 1, 2, 42 })
            {
                data.Add(keys, capacity, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(IntCases))]
    public void RandomOperations_MatchModel_Int(int keySpace, int capacity, int seed)
    {
        var random = new Random(seed);
        Run(random, new LockFreeHashSet<int>(capacity), new HashSet<int>(), () => random.Next(keySpace), partialMigrations: false);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomOperations_MatchModel_DuringPartialMigrations(int seed)
    {
        // Large enough to have several 1,024-slot chunks, so a write copies only part of the table and later
        // operations meet frozen, copied and untouched slots.
        var random = new Random(seed);
        Run(random, new LockFreeHashSet<int>(3_000), new HashSet<int>(), () => random.Next(4_000), partialMigrations: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void RandomOperations_MatchModel_StringsWithACustomComparer(int seed)
    {
        var random = new Random(seed);
        string[] words = [.. Enumerable.Range(0, 400).Select(i => $"Key{i}")];
        Run(
            random,
            new LockFreeHashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            () =>
            {
                string word = words[random.Next(words.Length)];
                return random.Next(2) == 0 ? word.ToUpperInvariant() : word;
            },
            partialMigrations: false);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void RandomOperations_MatchModel_StructItems(int seed)
    {
        var random = new Random(seed);
        Run(random, new LockFreeHashSet<(int, string)>(), new HashSet<(int, string)>(), () => (random.Next(200), random.Next(3).ToString()), partialMigrations: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void RandomOperations_MatchModel_WithNull(int seed)
    {
        var random = new Random(seed);
        Run(random, new LockFreeHashSet<string?>(), new HashSet<string?>(), () => random.Next(30) is int k && k == 0 ? null : $"s{k}", partialMigrations: false);
    }

    private static void Run<T>(Random random, LockFreeHashSet<T> set, HashSet<T> model, Func<T> nextKey, bool partialMigrations)
    {
        for (int step = 0; step < 30_000; step++)
        {
            // Lean towards adds or removes in long stretches, so the set grows, shrinks and fills with tombstones.
            bool grow = (step / 3_000) % 2 == 0;
            T key = nextKey();
            switch (random.Next(20))
            {
                case < 6:
                case < 9 when grow:
                    Assert.Equal(model.Add(key), set.Add(key));
                    break;

                case < 13:
                    Assert.Equal(model.Remove(key), set.Remove(key));
                    break;

                case < 16:
                    Assert.Equal(model.Contains(key), set.Contains(key));
                    break;

                case 16:
                {
                    // Equal under the comparer, not always the same instance: unlike HashSet<T>, re-adding a removed item
                    // keeps the instance its slot already holds until the table is next copied.
                    Assert.Equal(model.TryGetValue(key, out T? expected), set.TryGetValue(key, out T? actual));
                    Assert.True(model.Comparer.Equals(expected, actual), $"TryGetValue returned {actual}, expected {expected}.");
                    break;
                }

                case 17:
                    Assert.Equal(model.Count, set.Count);
                    Assert.Equal(model.Count == 0, set.IsEmpty);
                    break;

                case 18 when partialMigrations && random.Next(20) == 0 && set.TableChainLength() == 1:
                    set.BeginMigration(grow: random.Next(2) == 0);
                    for (int i = random.Next(50); i > 0; i--)
                    {
                        set.CopySlot(random.Next());
                    }

                    break;

                case 19 when random.Next(1_000) == 0:
                    model.Clear();
                    set.Clear();
                    break;

                default:
                    break;
            }

            if (step % 2_500 == 0)
            {
                set.CheckInvariants();
                Assert.True(model.SetEquals(set.ToArray()));
            }
        }

        set.CheckInvariants();
        Assert.Equal(model.Count, set.Count);
        T[] items = set.ToArray();
        Assert.Equal(model.Count, items.Length);
        Assert.True(model.SetEquals(items));
    }
}
