using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Multi-threaded scenarios for <see cref="LockFreeHashSet{T}"/> against what .NET offers for a concurrent set:
/// <c>ConcurrentDictionary&lt;int, byte&gt;</c> and a <see cref="HashSet{T}"/> behind a <see cref="Lock"/>. Keys are
/// <see cref="int"/>s drawn at random from 2²⁰, with half of them present at the start, so the tables are bigger
/// than the caches, as a large shared set's would be. With <c>--latency</c>, each thread times the first operation
/// of every batch.
/// </summary>
internal static class HashSetScenarios
{
    private const int KeyBits = 20;
    private const int KeyMask = (1 << KeyBits) - 1;

    /// <summary>Keys one growth round adds (across all threads) before a fresh, empty set replaces it.</summary>
    private const int GrowthRound = 1 << 20;

    public static IEnumerable<ThroughputScenario> All()
    {
        yield return new("Hash set: 90% Contains, 9% Add, 1% Remove", "operations", _ => true, Candidates(Mix.ReadMostly));
        yield return new("Hash set: 50% Contains, 25% Add, 25% Remove", "operations", _ => true, Candidates(Mix.Even));
        yield return new(
            "Hash set: 50% Contains, 25% Add, 25% Remove, and one more thread polling Count",
            "operations (not counting Count)",
            n => n >= 2,
            Candidates(Mix.EvenWithCount));
        yield return new(
            "Hash set: growth from empty, every thread adds new keys (a fresh set every 2^20 keys)",
            "adds",
            _ => true,
            Candidates(Mix.Growth));
    }

    private enum Mix
    {
        ReadMostly,
        Even,
        EvenWithCount,
        Growth,
    }

    private static ThroughputCandidate[] Candidates(Mix mix) =>
    [
        Candidate("ConcurrentDictionary<int, byte> (baseline)", () => new ConcurrentDictionaryAdapter(new ConcurrentDictionary<int, byte>()), mix),
        Candidate("lock + HashSet<int>", () => new LockedHashSetAdapter(new HashSet<int>(), new Lock()), mix),
        Candidate("LockFreeHashSet<int>", () => new LockFreeAdapter(new LockFreeHashSet<int>()), mix),
    ];

    /// <summary>A candidate for one mix. <typeparamref name="TSet"/> is a struct, so each loop is compiled for its set.</summary>
    private static ThroughputCandidate Candidate<TSet>(string name, Func<TSet> create, Mix mix)
        where TSet : struct, ISetAdapter => new(name, threads =>
    {
        if (mix == Mix.Growth)
        {
            var current = new GrowthState<TSet> { Box = new Holder<TSet>(create()) };
            return (index, stop) => Grow(current, create, stop, index, threads);
        }

        TSet set = create();
        var random = new XorShift(12345);
        for (int i = 0; i < 1 << (KeyBits - 1); i++)
        {
            set.Add((int)random.Next() & KeyMask);
        }

        return (index, stop) => mix == Mix.EvenWithCount && index == 0
            ? PollCount(set, stop)
            : Operate(set, stop, index, mix == Mix.ReadMostly ? 90u : 50u, mix == Mix.ReadMostly ? 99u : 75u);
    });

    /// <summary>Contains below <paramref name="readBelow"/>%, Add below <paramref name="addBelow"/>%, Remove above.</summary>
    private static long Operate<TSet>(TSet set, StopFlag stop, int thread, uint readBelow, uint addBelow)
        where TSet : struct, ISetAdapter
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
                    set.Contains(key);
                }
                else if (percent < addBelow)
                {
                    set.Add(key);
                }
                else
                {
                    set.Remove(key);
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

    private static long PollCount<TSet>(TSet set, StopFlag stop)
        where TSet : struct, ISetAdapter
    {
        long total = 0;
        while (!stop.IsSet)
        {
            total += set.Count;
        }

        return total == long.MinValue ? 1 : 0;   // only the other threads' operations count
    }

    /// <summary>
    /// Adds keys no other thread adds. Once a thread has added its share of a round, it swaps in a fresh, empty
    /// set; threads still adding to the old one finish their batch there (those adds count too).
    /// </summary>
    private static long Grow<TSet>(GrowthState<TSet> current, Func<TSet> create, StopFlag stop, int thread, int threads)
        where TSet : struct, ISetAdapter
    {
        int share = GrowthRound / threads;
        bool sample = stop.SampleLatency;
        long adds = 0;
        int key = thread;
        int inRound = 0;
        while (!stop.IsSet)
        {
            Holder<TSet> holder = Volatile.Read(ref current.Box);
            TSet set = holder.Set;
            for (int i = 0; i < ThroughputScenarios.Batch; i++)
            {
                long start = sample && i == 0 ? Stopwatch.GetTimestamp() : 0;
                set.Add(key);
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
                // A new round: the first thread to finish its share replaces the set; the others pick it up.
                inRound = 0;
                key = thread;
                if (Volatile.Read(ref current.Box) == holder)
                {
                    Interlocked.CompareExchange(ref current.Box, new Holder<TSet>(create()), holder);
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

    private interface ISetAdapter
    {
        int Count { get; }

        bool Add(int key);

        bool Remove(int key);

        bool Contains(int key);
    }

    private sealed class Holder<TSet>(TSet set)
    {
        public readonly TSet Set = set;
    }

    private sealed class GrowthState<TSet>
    {
        public Holder<TSet> Box = null!;
    }

    private readonly struct LockFreeAdapter(LockFreeHashSet<int> set) : ISetAdapter
    {
        public int Count => set.Count;

        public bool Add(int key) => set.Add(key);

        public bool Remove(int key) => set.Remove(key);

        public bool Contains(int key) => set.Contains(key);
    }

    private readonly struct ConcurrentDictionaryAdapter(ConcurrentDictionary<int, byte> dictionary) : ISetAdapter
    {
        public int Count => dictionary.Count;

        public bool Add(int key) => dictionary.TryAdd(key, 0);

        public bool Remove(int key) => dictionary.TryRemove(key, out _);

        public bool Contains(int key) => dictionary.ContainsKey(key);
    }

    private readonly struct LockedHashSetAdapter(HashSet<int> set, Lock gate) : ISetAdapter
    {
        public int Count
        {
            get
            {
                lock (gate)
                {
                    return set.Count;
                }
            }
        }

        public bool Add(int key)
        {
            lock (gate)
            {
                return set.Add(key);
            }
        }

        public bool Remove(int key)
        {
            lock (gate)
            {
                return set.Remove(key);
            }
        }

        public bool Contains(int key)
        {
            lock (gate)
            {
                return set.Contains(key);
            }
        }
    }
}
