using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Multi-threaded scenarios for <see cref="LockFreeDictionary{TKey, TValue}"/> against
/// <c>ConcurrentDictionary&lt;int, int&gt;</c> and a <see cref="Dictionary{TKey, TValue}"/> behind a
/// <see cref="Lock"/>. Keys are <see cref="int"/>s drawn at random from 2²⁰, with half of them present at the start,
/// so the tables are bigger than the caches. "Set" is the indexer: it adds the key or replaces its value. With
/// <c>--latency</c>, each thread times the first operation of every batch.
/// </summary>
internal static class DictionaryScenarios
{
    private const int KeyBits = 20;
    private const int KeyMask = (1 << KeyBits) - 1;

    /// <summary>Keys one growth round adds (across all threads) before a fresh, empty dictionary replaces it.</summary>
    private const int GrowthRound = 1 << 20;

    public static IEnumerable<ThroughputScenario> All()
    {
        yield return new("Dictionary: 90% TryGetValue, 9% set, 1% TryRemove", "operations", _ => true, Candidates(Mix.ReadMostly));
        yield return new("Dictionary: 50% TryGetValue, 25% set, 25% TryRemove", "operations", _ => true, Candidates(Mix.Even));
        yield return new(
            "Dictionary: 50% TryGetValue, 25% set, 25% TryRemove, and one more thread polling Count",
            "operations (not counting Count)",
            n => n >= 2,
            Candidates(Mix.EvenWithCount));
        yield return new("Dictionary: 50% TryGetValue, 50% AddOrUpdate(+1) (counting)", "operations", _ => true, Candidates(Mix.Counting));
        yield return new(
            "Dictionary: growth from empty, every thread adds new keys with TryAdd (a fresh dictionary every 2^20 keys)",
            "adds",
            _ => true,
            Candidates(Mix.Growth));
    }

    private enum Mix
    {
        ReadMostly,
        Even,
        EvenWithCount,
        Counting,
        Growth,
    }

    private static ThroughputCandidate[] Candidates(Mix mix) =>
    [
        Candidate("ConcurrentDictionary<int, int> (baseline)", () => new ConcurrentDictionaryAdapter(new ConcurrentDictionary<int, int>()), mix),
        Candidate("lock + Dictionary<int, int>", () => new LockedDictionaryAdapter(new Dictionary<int, int>(), new Lock()), mix),
        Candidate("LockFreeDictionary<int, int>", () => new LockFreeAdapter(new LockFreeDictionary<int, int>()), mix),
        Candidate("LockFreeDictionary<int, long> (values in state objects)", () => new LockFreeBoxedAdapter(new LockFreeDictionary<int, long>()), mix),
    ];

    /// <summary>A candidate for one mix. <typeparamref name="TMap"/> is a struct, so each loop is compiled for its dictionary.</summary>
    private static ThroughputCandidate Candidate<TMap>(string name, Func<TMap> create, Mix mix)
        where TMap : struct, IMapAdapter => new(name, threads =>
    {
        if (mix == Mix.Growth)
        {
            var current = new GrowthState<TMap> { Box = new Holder<TMap>(create()) };
            return (index, stop) => Grow(current, create, stop, index, threads);
        }

        TMap map = create();
        var random = new XorShift(12345);
        for (int i = 0; i < 1 << (KeyBits - 1); i++)
        {
            int key = (int)random.Next() & KeyMask;
            map.Set(key, key);
        }

        return (index, stop) => mix switch
        {
            Mix.EvenWithCount when index == 0 => PollCount(map, stop),
            Mix.Counting => Operate(map, stop, index, 50u, 100u, counting: true),
            Mix.ReadMostly => Operate(map, stop, index, 90u, 99u, counting: false),
            _ => Operate(map, stop, index, 50u, 75u, counting: false),
        };
    });

    /// <summary>
    /// TryGetValue below <paramref name="readBelow"/>%, then set (or AddOrUpdate when counting) below
    /// <paramref name="writeBelow"/>%, TryRemove above.
    /// </summary>
    private static long Operate<TMap>(TMap map, StopFlag stop, int thread, uint readBelow, uint writeBelow, bool counting)
        where TMap : struct, IMapAdapter
    {
        var random = new XorShift((ulong)(thread + 1) * 0x9E3779B97F4A7C15);
        bool sample = stop.SampleLatency;
        long operations = 0;
        while (!stop.IsSet)
        {
            for (int i = 0; i < ThroughputScenarios.Batch; i++)
            {
                ulong r = random.Next();
                int key = (int)r & KeyMask;
                uint percent = (uint)(r >> 32) % 100;
                long start = sample && i == 0 ? Stopwatch.GetTimestamp() : 0;
                if (percent < readBelow)
                {
                    map.TryGetValue(key, out _);
                }
                else if (percent < writeBelow)
                {
                    if (counting)
                    {
                        map.Increment(key);
                    }
                    else
                    {
                        map.Set(key, (int)percent);
                    }
                }
                else
                {
                    map.TryRemove(key);
                }

                if (sample && i == 0)
                {
                    stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                }
            }

            operations += ThroughputScenarios.Batch;
        }

        return operations;
    }

    private static long PollCount<TMap>(TMap map, StopFlag stop)
        where TMap : struct, IMapAdapter
    {
        long total = 0;
        while (!stop.IsSet)
        {
            total += map.Count;
        }

        return total == long.MinValue ? 1 : 0;   // only the other threads' operations count
    }

    /// <summary>
    /// Adds keys no other thread adds. Once a thread has added its share of a round, it swaps in a fresh, empty
    /// dictionary; threads still adding to the old one finish their batch there (those adds count too).
    /// </summary>
    private static long Grow<TMap>(GrowthState<TMap> current, Func<TMap> create, StopFlag stop, int thread, int threads)
        where TMap : struct, IMapAdapter
    {
        int share = GrowthRound / threads;
        bool sample = stop.SampleLatency;
        long adds = 0;
        int key = thread;
        int inRound = 0;
        while (!stop.IsSet)
        {
            Holder<TMap> holder = Volatile.Read(ref current.Box);
            TMap set = holder.Set;
            for (int i = 0; i < ThroughputScenarios.Batch; i++)
            {
                long start = sample && i == 0 ? Stopwatch.GetTimestamp() : 0;
                set.TryAdd(key, key);
                if (sample && i == 0)
                {
                    stop.RecordLatency(thread, Stopwatch.GetTimestamp() - start);
                }

                key += threads;
            }

            adds += ThroughputScenarios.Batch;
            inRound += ThroughputScenarios.Batch;
            if (inRound >= share)
            {
                // A new round: the first thread to finish its share replaces the dictionary; the others pick it up.
                inRound = 0;
                key = thread;
                if (Volatile.Read(ref current.Box) == holder)
                {
                    Interlocked.CompareExchange(ref current.Box, new Holder<TMap>(create()), holder);
                }
            }
        }

        return adds;
    }

    /// <summary>An xorshift64 generator: cheap enough not to hide the set's cost.</summary>
    private struct XorShift(ulong seed)
    {
        private ulong _state = seed | 1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong Next()
        {
            ulong x = _state;
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            _state = x;
            return x;
        }
    }

    private interface IMapAdapter
    {
        int Count { get; }

        bool TryGetValue(int key, out int value);

        void Set(int key, int value);

        bool TryAdd(int key, int value);

        bool TryRemove(int key);

        void Increment(int key);
    }

    private sealed class Holder<TMap>(TMap set)
    {
        public readonly TMap Set = set;
    }

    private sealed class GrowthState<TMap>
    {
        public Holder<TMap> Box = null!;
    }

    private readonly struct LockFreeAdapter(LockFreeDictionary<int, int> dictionary) : IMapAdapter
    {
        public int Count => dictionary.Count;

        public bool TryGetValue(int key, out int value) => dictionary.TryGetValue(key, out value);

        public void Set(int key, int value) => dictionary[key] = value;

        public bool TryAdd(int key, int value) => dictionary.TryAdd(key, value);

        public bool TryRemove(int key) => dictionary.TryRemove(key, out _);

        public void Increment(int key) => dictionary.AddOrUpdate(key, 1, static (_, v) => v + 1);
    }

    /// <summary>Values too big to pack into a state: each write allocates a state object.</summary>
    private readonly struct LockFreeBoxedAdapter(LockFreeDictionary<int, long> dictionary) : IMapAdapter
    {
        public int Count => dictionary.Count;

        public bool TryGetValue(int key, out int value)
        {
            bool found = dictionary.TryGetValue(key, out long stored);
            value = (int)stored;
            return found;
        }

        public void Set(int key, int value) => dictionary[key] = value;

        public bool TryAdd(int key, int value) => dictionary.TryAdd(key, value);

        public bool TryRemove(int key) => dictionary.TryRemove(key, out _);

        public void Increment(int key) => dictionary.AddOrUpdate(key, 1, static (_, v) => v + 1);
    }

    private readonly struct ConcurrentDictionaryAdapter(ConcurrentDictionary<int, int> dictionary) : IMapAdapter
    {
        public int Count => dictionary.Count;

        public bool TryGetValue(int key, out int value) => dictionary.TryGetValue(key, out value);

        public void Set(int key, int value) => dictionary[key] = value;

        public bool TryAdd(int key, int value) => dictionary.TryAdd(key, value);

        public bool TryRemove(int key) => dictionary.TryRemove(key, out _);

        public void Increment(int key) => dictionary.AddOrUpdate(key, 1, static (_, v) => v + 1);
    }

    private readonly struct LockedDictionaryAdapter(Dictionary<int, int> dictionary, Lock gate) : IMapAdapter
    {
        public int Count
        {
            get
            {
                lock (gate)
                {
                    return dictionary.Count;
                }
            }
        }

        public bool TryGetValue(int key, out int value)
        {
            lock (gate)
            {
                return dictionary.TryGetValue(key, out value);
            }
        }

        public void Set(int key, int value)
        {
            lock (gate)
            {
                dictionary[key] = value;
            }
        }

        public bool TryAdd(int key, int value)
        {
            lock (gate)
            {
                return dictionary.TryAdd(key, value);
            }
        }

        public bool TryRemove(int key)
        {
            lock (gate)
            {
                return dictionary.Remove(key);
            }
        }

        public void Increment(int key)
        {
            lock (gate)
            {
                ref int value = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out _);
                value++;
            }
        }
    }
}
