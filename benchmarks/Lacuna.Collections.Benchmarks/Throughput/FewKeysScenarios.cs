using System.Collections.Concurrent;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Sets and dictionaries that hold few keys while many pass through them, as a table of requests in flight does. Each
/// thread adds new keys of its own and removes its oldest, so the live size never changes, and a lock-free table spends
/// its time clearing removed keys out by copying itself. The table's size decides how often: compare figures at the
/// same live size only.
/// </summary>
internal static class FewKeysScenarios
{
    public static IEnumerable<ThroughputScenario> All()
    {
        foreach (int live in (int[])[16, 1_000, 20_000])
        {
            yield return new(
                $"Few keys: {live:N0} live, every thread adds a new key and removes its oldest",
                "keys replaced",
                n => n <= live,
                [
                    Candidate("ConcurrentDictionary<int, byte> (baseline)", live, static () => new ConcurrentDictionaryAdapter(new())),
                    Candidate("LockFreeHashSet<int>", live, static () => new LockFreeSetAdapter(new())),
                    Candidate("LockFreeDictionary<int, int>", live, static () => new LockFreeDictionaryAdapter(new())),
                ]);
        }
    }

    private static ThroughputCandidate Candidate<TTable>(string name, int live, Func<TTable> create)
        where TTable : struct, ITableAdapter => new(name, threads =>
    {
        TTable table = create();
        int mine = live / threads;
        for (int thread = 0; thread < threads; thread++)
        {
            for (int i = 0; i < mine; i++)
            {
                table.Add(Key(thread, i));
            }
        }

        return (thread, stop) =>
        {
            long replaced = 0;
            while (!stop.IsSet)
            {
                for (int i = 0; i < ThroughputScenarios.Batch; i++, replaced++)
                {
                    table.Add(Key(thread, replaced + mine));
                    table.Remove(Key(thread, replaced));
                }
            }

            return replaced;
        };
    });

    /// <summary>The thread's number in the top 6 bits, and its own sequence, which may wrap, in the rest.</summary>
    private static int Key(int thread, long sequence) => (thread << 26) | (int)(sequence & ((1 << 26) - 1));

    private interface ITableAdapter
    {
        void Add(int key);

        void Remove(int key);
    }

    private readonly struct ConcurrentDictionaryAdapter(ConcurrentDictionary<int, byte> dictionary) : ITableAdapter
    {
        public void Add(int key) => dictionary.TryAdd(key, 0);

        public void Remove(int key) => dictionary.TryRemove(key, out _);
    }

    private readonly struct LockFreeSetAdapter(LockFreeHashSet<int> set) : ITableAdapter
    {
        public void Add(int key) => set.Add(key);

        public void Remove(int key) => set.Remove(key);
    }

    private readonly struct LockFreeDictionaryAdapter(LockFreeDictionary<int, int> dictionary) : ITableAdapter
    {
        public void Add(int key) => dictionary.TryAdd(key, key);

        public void Remove(int key) => dictionary.TryRemove(key, out _);
    }
}
