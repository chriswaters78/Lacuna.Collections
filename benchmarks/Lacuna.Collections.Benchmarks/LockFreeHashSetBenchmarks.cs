using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// LockFreeHashSet<int> on one thread, the cost of an uncontended operation, against ConcurrentDictionary<int, byte>
// (the usual stand-in for a concurrent set, the baseline) and HashSet<int> (not thread safe, for reference).
// Multi-threaded throughput is measured by the throughput runner (`-- throughput --filter "Hash set"`), not here.

/// <summary>
/// Lookups that find their key and lookups that don't, then a remove and re-add of a present key, in sets of
/// <see cref="Size"/> random keys. Times are per operation.
/// </summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class LockFreeHashSetSingleThreadBenchmarks
{
    private const int Probes = 4096;

    [Params(1_000, 1_000_000)]
    public int Size { get; set; }

    private LockFreeHashSet<int> _lockFree = null!;
    private ConcurrentDictionary<int, byte> _concurrent = null!;
    private HashSet<int> _hashSet = null!;
    private int[] _present = null!;
    private int[] _absent = null!;

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var keys = new HashSet<int>();
        while (keys.Count < Size + Probes)
        {
            keys.Add(random.Next());
        }

        int[] all = [.. keys];
        _absent = all[Size..];
        _present = [.. Enumerable.Range(0, Probes).Select(_ => all[random.Next(Size)])];   // Probes lookups, repeats allowed
        _lockFree = new LockFreeHashSet<int>(all[..Size]);
        _concurrent = new ConcurrentDictionary<int, byte>(all[..Size].Select(k => new KeyValuePair<int, byte>(k, 0)));
        _hashSet = new HashSet<int>(all[..Size]);
    }

    [Benchmark(Description = "Contains, present: LockFreeHashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int LockFreeHit()
    {
        int found = 0;
        foreach (int key in _present)
        {
            found += _lockFree.Contains(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Baseline = true, Description = "Contains, present: ConcurrentDictionary.ContainsKey", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int ConcurrentHit()
    {
        int found = 0;
        foreach (int key in _present)
        {
            found += _concurrent.ContainsKey(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "Contains, present: HashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int HashSetHit()
    {
        int found = 0;
        foreach (int key in _present)
        {
            found += _hashSet.Contains(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "Contains, absent: LockFreeHashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int LockFreeMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _lockFree.Contains(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Baseline = true, Description = "Contains, absent: ConcurrentDictionary.ContainsKey", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int ConcurrentMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _concurrent.ContainsKey(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "Contains, absent: HashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int HashSetMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _hashSet.Contains(key) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "Remove + Add: LockFreeHashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int LockFreeWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _lockFree.Remove(key) && _lockFree.Add(key) ? 1 : 0;
        }

        return done;
    }

    [Benchmark(Baseline = true, Description = "Remove + Add: ConcurrentDictionary TryRemove + TryAdd", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int ConcurrentWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _concurrent.TryRemove(key, out _) && _concurrent.TryAdd(key, 0) ? 1 : 0;
        }

        return done;
    }

    [Benchmark(Description = "Remove + Add: HashSet", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int HashSetWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _hashSet.Remove(key) && _hashSet.Add(key) ? 1 : 0;
        }

        return done;
    }
}

/// <summary>Adds <see cref="Size"/> keys to an empty set: growth and its allocations. Times are per add.</summary>
public class LockFreeHashSetGrowthBenchmarks
{
    [Params(1_000, 1_000_000)]
    public int Size { get; set; }

    private int[] _keys = null!;

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        _keys = [.. Enumerable.Range(0, Size).Select(_ => random.Next())];
    }

    [Benchmark(Description = "Add from empty: LockFreeHashSet")]
    public int LockFree()
    {
        var set = new LockFreeHashSet<int>();
        foreach (int key in _keys)
        {
            set.Add(key);
        }

        return set.Count;
    }

    [Benchmark(Baseline = true, Description = "Add from empty: ConcurrentDictionary.TryAdd")]
    public int Concurrent()
    {
        var dictionary = new ConcurrentDictionary<int, byte>();
        foreach (int key in _keys)
        {
            dictionary.TryAdd(key, 0);
        }

        return dictionary.Count;
    }

    [Benchmark(Description = "Add from empty: HashSet")]
    public int HashSet()
    {
        var set = new HashSet<int>();
        foreach (int key in _keys)
        {
            set.Add(key);
        }

        return set.Count;
    }
}
