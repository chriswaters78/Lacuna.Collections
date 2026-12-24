using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

// LockFreeDictionary<int, int> on one thread, the cost of an uncontended operation, against
// ConcurrentDictionary<int, int> (the baseline) and Dictionary<int, int> (not thread safe, for reference).
// Multi-threaded throughput is measured by the throughput runner (`-- throughput --filter Dictionary`), not here.

/// <summary>
/// Lookups that find their key and lookups that don't, replacing a present key's value, a remove and re-add, and
/// an AddOrUpdate increment, in dictionaries of <see cref="Size"/> random keys. Times are per operation.
/// </summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class LockFreeDictionarySingleThreadBenchmarks
{
    private const int Probes = 4096;

    [Params(1_000, 1_000_000)]
    public int Size { get; set; }

    private LockFreeDictionary<int, int> _lockFree = null!;
    private ConcurrentDictionary<int, int> _concurrent = null!;
    private Dictionary<int, int> _dictionary = null!;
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
        KeyValuePair<int, int>[] pairs = [.. all[..Size].Select(k => KeyValuePair.Create(k, k))];
        _lockFree = new LockFreeDictionary<int, int>(pairs);
        _concurrent = new ConcurrentDictionary<int, int>(pairs);
        _dictionary = new Dictionary<int, int>(pairs);
    }

    [Benchmark(Description = "TryGetValue, present: LockFreeDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int LockFreeHit()
    {
        int sum = 0;
        foreach (int key in _present)
        {
            _lockFree.TryGetValue(key, out int value);
            sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, Description = "TryGetValue, present: ConcurrentDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int ConcurrentHit()
    {
        int sum = 0;
        foreach (int key in _present)
        {
            _concurrent.TryGetValue(key, out int value);
            sum += value;
        }

        return sum;
    }

    [Benchmark(Description = "TryGetValue, present: Dictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Hit")]
    public int DictionaryHit()
    {
        int sum = 0;
        foreach (int key in _present)
        {
            _dictionary.TryGetValue(key, out int value);
            sum += value;
        }

        return sum;
    }

    [Benchmark(Description = "TryGetValue, absent: LockFreeDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int LockFreeMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _lockFree.TryGetValue(key, out _) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Baseline = true, Description = "TryGetValue, absent: ConcurrentDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int ConcurrentMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _concurrent.TryGetValue(key, out _) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "TryGetValue, absent: Dictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Miss")]
    public int DictionaryMiss()
    {
        int found = 0;
        foreach (int key in _absent)
        {
            found += _dictionary.TryGetValue(key, out _) ? 1 : 0;
        }

        return found;
    }

    [Benchmark(Description = "Set a present key: LockFreeDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Update")]
    public void LockFreeUpdate()
    {
        foreach (int key in _present)
        {
            _lockFree[key] = key;
        }
    }

    [Benchmark(Baseline = true, Description = "Set a present key: ConcurrentDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Update")]
    public void ConcurrentUpdate()
    {
        foreach (int key in _present)
        {
            _concurrent[key] = key;
        }
    }

    [Benchmark(Description = "Set a present key: Dictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Update")]
    public void DictionaryUpdate()
    {
        foreach (int key in _present)
        {
            _dictionary[key] = key;
        }
    }

    [Benchmark(Description = "AddOrUpdate +1: LockFreeDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Increment")]
    public void LockFreeIncrement()
    {
        foreach (int key in _present)
        {
            _lockFree.AddOrUpdate(key, 1, static (_, v) => v + 1);
        }
    }

    [Benchmark(Baseline = true, Description = "AddOrUpdate +1: ConcurrentDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Increment")]
    public void ConcurrentIncrement()
    {
        foreach (int key in _present)
        {
            _concurrent.AddOrUpdate(key, 1, static (_, v) => v + 1);
        }
    }

    [Benchmark(Description = "Remove + Add: LockFreeDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int LockFreeWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _lockFree.TryRemove(key, out int value) && _lockFree.TryAdd(key, value) ? 1 : 0;
        }

        return done;
    }

    [Benchmark(Baseline = true, Description = "Remove + Add: ConcurrentDictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int ConcurrentWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _concurrent.TryRemove(key, out int value) && _concurrent.TryAdd(key, value) ? 1 : 0;
        }

        return done;
    }

    [Benchmark(Description = "Remove + Add: Dictionary", OperationsPerInvoke = Probes)]
    [BenchmarkCategory("Write")]
    public int DictionaryWrite()
    {
        int done = 0;
        foreach (int key in _present)
        {
            done += _dictionary.Remove(key, out int value) && _dictionary.TryAdd(key, value) ? 1 : 0;
        }

        return done;
    }
}

/// <summary>Adds <see cref="Size"/> keys to an empty dictionary: growth and its allocations.</summary>
public class LockFreeDictionaryGrowthBenchmarks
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

    [Benchmark(Description = "TryAdd from empty: LockFreeDictionary")]
    public int LockFree()
    {
        var dictionary = new LockFreeDictionary<int, int>();
        foreach (int key in _keys)
        {
            dictionary.TryAdd(key, key);
        }

        return dictionary.Count;
    }

    [Benchmark(Baseline = true, Description = "TryAdd from empty: ConcurrentDictionary")]
    public int Concurrent()
    {
        var dictionary = new ConcurrentDictionary<int, int>();
        foreach (int key in _keys)
        {
            dictionary.TryAdd(key, key);
        }

        return dictionary.Count;
    }

    [Benchmark(Description = "TryAdd from empty: Dictionary")]
    public int Dictionary()
    {
        var dictionary = new Dictionary<int, int>();
        foreach (int key in _keys)
        {
            dictionary.TryAdd(key, key);
        }

        return dictionary.Count;
    }
}
