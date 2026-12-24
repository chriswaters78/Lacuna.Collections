using System.Collections.Concurrent;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Retained bytes per key of a set or dictionary filled from empty: <c>-- memory</c>. Measures the live heap after a full, compacting
/// collection with the set alive, minus the same before it was built (the keys are made beforehand, so only the
/// set's own objects count). A hash table's size depends on where its last growth left it, so several sizes are
/// shown.
/// </summary>
internal static class MemoryPerEntry
{
    private static readonly int[] Sizes = [1_000, 100_000, 600_000, 1_000_000];

    public static int Run()
    {
        Console.WriteLine("Retained bytes per key, filled from empty with distinct random keys (dictionaries map each key to itself).");
        Console.WriteLine();
        Console.WriteLine("| Collection | Key | " + string.Join(" | ", Sizes.Select(s => $"{s:N0} keys")) + " |");
        Console.WriteLine("| --- | --- | " + string.Join(" | ", Sizes.Select(_ => "---:")) + " |");

        Row("ConcurrentDictionary<T, byte>", "int", Ints, keys =>
        {
            var d = new ConcurrentDictionary<int, byte>();
            foreach (int k in keys) d.TryAdd(k, 0);
            return d;
        });
        Row("HashSet<T>", "int", Ints, keys =>
        {
            var s = new HashSet<int>();
            foreach (int k in keys) s.Add(k);
            return s;
        });
        Row("LockFreeHashSet<T>", "int", Ints, keys =>
        {
            var s = new LockFreeHashSet<int>();
            foreach (int k in keys) s.Add(k);
            return s;
        });
        Row("ConcurrentDictionary<T, byte>", "string", Strings, keys =>
        {
            var d = new ConcurrentDictionary<string, byte>();
            foreach (string k in keys) d.TryAdd(k, 0);
            return d;
        });
        Row("HashSet<T>", "string", Strings, keys =>
        {
            var s = new HashSet<string>();
            foreach (string k in keys) s.Add(k);
            return s;
        });
        Row("LockFreeHashSet<T>", "string", Strings, keys =>
        {
            var s = new LockFreeHashSet<string>();
            foreach (string k in keys) s.Add(k);
            return s;
        });
        Row("ConcurrentDictionary<T, int>", "int", Ints, keys =>
        {
            var d = new ConcurrentDictionary<int, int>();
            foreach (int k in keys) d.TryAdd(k, k);
            return d;
        });
        Row("Dictionary<T, int>", "int", Ints, keys =>
        {
            var d = new Dictionary<int, int>();
            foreach (int k in keys) d.TryAdd(k, k);
            return d;
        });
        Row("LockFreeDictionary<T, int>", "int", Ints, keys =>
        {
            var d = new LockFreeDictionary<int, int>();
            foreach (int k in keys) d.TryAdd(k, k);
            return d;
        });
        return 0;
    }

    private static int[] Ints(int n)
    {
        var random = new Random(n);
        var keys = new HashSet<int>();
        while (keys.Count < n)
        {
            keys.Add(random.Next());
        }

        return [.. keys];
    }

    private static string[] Strings(int n) => [.. Ints(n).Select(i => i.ToString("x8"))];

    private static object? s_keys;
    private static object? s_set;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MakeKeys<TKey>(Func<int, TKey[]> keysOf, int size) => s_keys = keysOf(size);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Build<TKey>(Func<TKey[], object> build) => s_set = build((TKey[])s_keys!);

    /// <summary>The bytes of live objects after a full, compacting, blocking collection.</summary>
    private static long LiveBytes()
    {
        for (int i = 0; i < 2; i++)
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;   // tables are large objects
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        GCMemoryInfo info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
    }

    private static void Row<TKey>(string name, string keyName, Func<int, TKey[]> keysOf, Func<TKey[], object> build)
    {
        var cells = new List<string>();
        foreach (int size in Sizes)
        {
            // The keys and the set live only in static fields, made in methods of their own, so no local of this
            // method (which may run unoptimized, keeping every local alive) holds on to them.
            // The smallest of three: a collection now and then leaves a little garbage counted as live.
            long best = long.MaxValue;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                MakeKeys(keysOf, size);
                long without = LiveBytes();
                Build(build);
                long with = LiveBytes();
                s_set = null;
                s_keys = null;
                best = Math.Min(best, with - without);
            }

            cells.Add($"{best / (double)size:F1}");
        }

        Console.WriteLine($"| {name} | {keyName} | {string.Join(" | ", cells)} |");
    }
}
