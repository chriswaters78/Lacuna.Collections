using System.Collections.Concurrent;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>A set or dictionary with <see cref="Payload"/> keys behind one interface.</summary>
internal abstract class KeyedTable
{
    public abstract object Subject { get; }

    /// <summary>The bytes of items one <see cref="Add"/> brings, and one <see cref="Overwrite"/>.</summary>
    public virtual (int Add, int Overwrite) ItemBytes => (Payload.Bytes, 0);

    public abstract bool Add(Payload key);

    /// <summary>Sets a present key's value; for a set, adds the key again, which does nothing.</summary>
    public abstract void Overwrite(Payload key);

    public abstract bool Remove(Payload key);

    public abstract bool Contains(Payload key);

    public abstract bool IsEmpty { get; }

    public abstract int Count { get; }

    /// <summary>An enumerator, moved to the first key and left open.</summary>
    public abstract object OpenEnumerator();

    public abstract int Enumerate();

    public abstract void Clear();

    /// <summary>For the lock-free types: tables from the current one to the newest, or 0.</summary>
    public virtual int TableChain => 0;

    /// <summary>For the lock-free types: the current table's slots, and how many a live or removed key has claimed.</summary>
    public virtual (int Slots, int Claimed) Occupancy => default;
}

/// <summary>The mixed workload for sets and dictionaries, and the candidates it runs on.</summary>
internal static class MixedTables
{
    private const int Threads = 8;
    private const int LivePerThread = 2_500;   // 20,000 in all
    private const int BurstPerThread = 12_500; // 100,000 in all
    private const int StepsPerThread = 50_000;

    public static readonly IReadOnlyList<(string Name, Func<KeyedTable> Create)> Candidates =
    [
        ("LockFreeHashSet", static () => new LockFreeSetTable()),
        ("ConcurrentDictionary<T, byte>", static () => new ConcurrentTable<byte>(static _ => 0, 0)),
        ("LockFreeDictionary, int values", static () => new LockFreeTable<int>(static k => (int)k.Sequence, 0)),
        ("ConcurrentDictionary, int values", static () => new ConcurrentTable<int>(static k => (int)k.Sequence, 0)),
        ("LockFreeDictionary, object values", static () => new LockFreeTable<PayloadValue>(static k => new PayloadValue(k.Sequence), PayloadValue.Bytes)),
        ("ConcurrentDictionary, object values", static () => new ConcurrentTable<PayloadValue>(static k => new PayloadValue(k.Sequence), PayloadValue.Bytes)),
    ];

    private enum Poll
    {
        None,
        IsEmpty,
        Count,
        Enumerate,
    }

    /// <summary>
    /// Every thread owns a sliding window of keys. A step looks up three of them and one absent key, sets two, adds
    /// a new key and removes the oldest, so the live size never changes and no key ever comes back: session ids, say.
    /// </summary>
    public static void Run(string name)
    {
        using var child = new MemoryChild(Threads);
        KeyedTable table = Candidates.Single(c => c.Name == name).Create();
        var windows = new Windows(child.Probe, Threads);
        child.Probe.Subject = table.Subject;
        child.Stop("new, empty", 0);

        Grow(child, table, windows, LivePerThread);
        child.Stop("filled", windows.Publish());

        for (int round = 1; round <= 4; round++)
        {
            WorkCost cost = Churn(child, table, windows, Poll.None);
            if (round is 1 or 4)
            {
                child.Stop($"churned, round {round}, no collection", windows.Publish(), collect: false, cost);
            }

            child.Stop($"churned, round {round}", windows.Publish(), work: round is 1 or 4 ? null : cost);
        }

        foreach (Poll poll in (Poll[])[Poll.IsEmpty, Poll.Count, Poll.Enumerate])
        {
            WorkCost cost = Churn(child, table, windows, poll);
            child.Stop($"churned, polling {poll}, no collection", windows.Publish(), collect: false, cost);
            child.Stop($"churned, polling {poll}", windows.Publish());
        }

        Grow(child, table, windows, BurstPerThread - LivePerThread);
        child.Stop("burst to 100,000", windows.Publish());
        Shrink(child, table, windows, BurstPerThread - LivePerThread);
        Thread.Sleep(200);
        child.Stop("idle after the burst, no collection", windows.Publish(), collect: false);
        child.Stop("idle after the burst", windows.Publish());

        Churn(child, table, windows, Poll.None);
        child.Stop("churned after the burst", windows.Publish());

        Shrink(child, table, windows, LivePerThread);
        child.Stop("drained", windows.Publish());

        Grow(child, table, windows, LivePerThread);
        table.Clear();
        child.Probe.Emptied = true;
        child.Stop("cleared", 0);
    }

    private static void Grow(MemoryChild child, KeyedTable table, Windows windows, int perThread) =>
        child.Run(perThread * Threads, 0, t =>
        {
            for (int i = 0; i < perThread; i++)
            {
                Require(table.Add(new Payload(t, windows.TakeHigh(t))));
            }
        });

    private static void Shrink(MemoryChild child, KeyedTable table, Windows windows, int perThread) =>
        child.Run(perThread * Threads, 0, t =>
        {
            var key = new Payload(t, 0);
            for (int i = 0; i < perThread; i++)
            {
                key.Sequence = windows.TakeLow(t);
                Require(table.Remove(key));
            }
        });

    private static WorkCost Churn(MemoryChild child, KeyedTable table, Windows windows, Poll poll)
    {
        const long Steps = (long)StepsPerThread * Threads;
        WorkCost cost = child.Run(8 * Steps, Steps * (table.ItemBytes.Add + (2 * table.ItemBytes.Overwrite)), t => Slide(table, windows, t, StepsPerThread, poll));
        return table.Count == windows.Publish() ? cost : throw new InvalidOperationException($"The table holds {table.Count} keys, not {windows.Publish()}.");
    }

    private static void Slide(KeyedTable table, Windows windows, int t, int steps, Poll poll)
    {
        uint random = (uint)(t + 1);
        var key = new Payload(t, 0);   // changed for each lookup: the tables never keep it
        for (int i = 0; i < steps; i++)
        {
            long low = windows.Low(t);
            int width = (int)(windows.High(t) - low);
            for (int j = 0; j < 5; j++)
            {
                random ^= random << 13;
                random ^= random >> 17;
                random ^= random << 5;
                key.Sequence = low + (random % width);
                if (j < 3)
                {
                    Require(table.Contains(key));
                }
                else
                {
                    table.Overwrite(key);
                }
            }

            key.Sequence = -1 - i;
            Require(!table.Contains(key));
            Require(table.Add(new Payload(t, windows.TakeHigh(t))));
            key.Sequence = windows.TakeLow(t);
            Require(table.Remove(key));

            switch (poll)
            {
                case Poll.IsEmpty when i % 8 == 0:
                    Require(!table.IsEmpty);
                    break;
                case Poll.Count when i % 64 == 0:
                    Require(table.Count > 0);
                    break;
                case Poll.Enumerate when i % 12_500 == 0:
                    Require(table.Enumerate() > 0);
                    break;
            }
        }
    }

    internal static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("The collection gave a wrong answer.");
        }
    }

    /// <summary>Each owner's window of present keys, kept in the probe where the parent reads it.</summary>
    internal sealed class Windows
    {
        private const int Stride = 16;   // a cache line apart
        private readonly MemoryProbe _probe;
        private readonly long[] _low;
        private readonly long[] _high;

        public Windows(MemoryProbe probe, int owners)
        {
            _probe = probe;
            _low = new long[(owners + 1) * Stride];
            _high = new long[(owners + 1) * Stride];
            _probe.Low = new long[owners];
            _probe.High = new long[owners];
        }

        /// <summary>Copies the windows to the probe for the parent to read. Returns how many keys are present.</summary>
        public long Publish()
        {
            long live = 0;
            for (int t = 0; t < _probe.Low.Length; t++)
            {
                _probe.Low[t] = Low(t);
                _probe.High[t] = High(t);
                live += High(t) - Low(t);
            }

            return live;
        }

        public long Low(int t) => _low[(t + 1) * Stride];

        public long High(int t) => _high[(t + 1) * Stride];

        public long TakeLow(int t) => _low[(t + 1) * Stride]++;

        public long TakeHigh(int t) => _high[(t + 1) * Stride]++;
    }

    internal sealed class LockFreeSetTable : KeyedTable
    {
        private readonly LockFreeHashSet<Payload> _set = new();

        public override object Subject => _set;

        public override bool Add(Payload key) => _set.Add(key);

        public override void Overwrite(Payload key) => _set.Add(key);

        public override bool Remove(Payload key) => _set.Remove(key);

        public override bool Contains(Payload key) => _set.Contains(key);

        public override bool IsEmpty => _set.IsEmpty;

        public override int Count => _set.Count;

        public override object OpenEnumerator()
        {
            IEnumerator<Payload> e = ((IEnumerable<Payload>)_set).GetEnumerator();
            e.MoveNext();
            return e;
        }

        public override int Enumerate()
        {
            int n = 0;
            foreach (Payload _ in _set) n++;
            return n;
        }

        public override void Clear() => _set.Clear();

        public override int TableChain => _set.TableChainLength();

        public override (int Slots, int Claimed) Occupancy => (_set.ProbeStatistics().Length, _set.ProbeStatistics().Entries);
    }

    internal sealed class LockFreeTable<TValue>(Func<Payload, TValue> value, int valueBytes) : KeyedTable
    {
        private readonly LockFreeDictionary<Payload, TValue> _table = new();

        public override object Subject => _table;

        public override (int Add, int Overwrite) ItemBytes => (Payload.Bytes + valueBytes, valueBytes);

        public override bool Add(Payload key) => _table.TryAdd(key, value(key));

        public override void Overwrite(Payload key) => _table[key] = value(key);

        public override bool Remove(Payload key) => _table.TryRemove(key, out _);

        public override bool Contains(Payload key) => _table.TryGetValue(key, out _);

        public override bool IsEmpty => _table.IsEmpty;

        public override int Count => _table.Count;

        public override object OpenEnumerator()
        {
            IEnumerator<KeyValuePair<Payload, TValue>> e = ((IEnumerable<KeyValuePair<Payload, TValue>>)_table).GetEnumerator();
            e.MoveNext();
            return e;
        }

        public override int Enumerate()
        {
            int n = 0;
            foreach (KeyValuePair<Payload, TValue> _ in _table) n++;
            return n;
        }

        public override void Clear() => _table.Clear();

        public override int TableChain => _table.TableChainLength();

        public override (int Slots, int Claimed) Occupancy => (_table.ProbeStatistics().Length, _table.ProbeStatistics().Entries);
    }

    internal sealed class ConcurrentTable<TValue>(Func<Payload, TValue> value, int valueBytes) : KeyedTable
    {
        private readonly ConcurrentDictionary<Payload, TValue> _table = new();

        public override object Subject => _table;

        public override (int Add, int Overwrite) ItemBytes => (Payload.Bytes + valueBytes, valueBytes);

        public override bool Add(Payload key) => _table.TryAdd(key, value(key));

        public override void Overwrite(Payload key) => _table[key] = value(key);

        public override bool Remove(Payload key) => _table.TryRemove(key, out _);

        public override bool Contains(Payload key) => _table.TryGetValue(key, out _);

        public override bool IsEmpty => _table.IsEmpty;

        public override int Count => _table.Count;

        public override object OpenEnumerator()
        {
            IEnumerator<KeyValuePair<Payload, TValue>> e = _table.GetEnumerator();
            e.MoveNext();
            return e;
        }

        public override int Enumerate()
        {
            int n = 0;
            foreach (KeyValuePair<Payload, TValue> _ in _table) n++;
            return n;
        }

        public override void Clear() => _table.Clear();
    }
}
