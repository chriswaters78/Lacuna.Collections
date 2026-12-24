using System.Collections.Concurrent;
using static Lacuna.Collections.Benchmarks.Memory.MixedTables;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>
/// Short, repeatable cases, each aimed at one way of keeping memory: the worst moment in a table's cycle, a table that
/// goes idle, an open enumerator, a collection the garbage collector promotes, and so on. One thread unless it says.
/// </summary>
internal static class MemoryTargets
{
    public static readonly IReadOnlyList<(string Name, bool Alone, Action Run)> Cases =
    [
        ("worst moment, LockFreeHashSet", false, static () => WorstMoment(new LockFreeSetTable())),
        ("worst moment, ConcurrentDictionary<T, byte>", false, static () => WorstMoment(new ConcurrentTable<byte>(static _ => 0, 0))),
        ("big table, few keys, LockFreeHashSet", false, static () => FewKeys(new LockFreeSetTable())),
        ("big table, few keys, ConcurrentDictionary<T, byte>", false, static () => FewKeys(new ConcurrentTable<byte>(static _ => 0, 0))),
        ("large string keys, LockFreeHashSet", false, static () =>
        {
            var set = new LockFreeHashSet<string>();
            LargeStrings(set, k => set.Add(k), k => set.Remove(k));
        }),
        ("large string keys, LockFreeDictionary<string, int>", false, static () =>
        {
            var table = new LockFreeDictionary<string, int>();
            LargeStrings(table, k => table.TryAdd(k, 1), k => table.TryRemove(k, out _));
        }),
        ("large string keys, ConcurrentDictionary<string, byte>", false, static () =>
        {
            var table = new ConcurrentDictionary<string, byte>();
            LargeStrings(table, k => table.TryAdd(k, 1), k => table.TryRemove(k, out _));
        }),
        ("open enumerator, LockFreeHashSet", false, static () => OpenEnumerator(new LockFreeSetTable())),
        ("open enumerator, LockFreeDictionary, object values", false, static () => OpenEnumerator(new LockFreeTable<PayloadValue>(static k => new PayloadValue(k.Sequence), PayloadValue.Bytes))),
        ("open enumerator, ConcurrentDictionary<T, byte>", false, static () => OpenEnumerator(new ConcurrentTable<byte>(static _ => 0, 0))),
        ("growth cut short, LockFreeHashSet", false, GrowthCutShort),
        ("old segment, LockFreeQueue", true, static () =>
        {
            var queue = new LockFreeQueue<Payload>();
            OldSegment(queue, queue.Enqueue, () => queue.TryDequeue(out Payload? item) ? item : null, () => queue.IsEmpty);
        }),
        ("old segment, ConcurrentQueue", true, static () =>
        {
            var queue = new ConcurrentQueue<Payload>();
            OldSegment(queue, queue.Enqueue, () => queue.TryDequeue(out Payload? item) ? item : null, () => queue.IsEmpty);
        }),
        ("small, LockFreeQueue", true, static () =>
        {
            var queue = new LockFreeQueue<Payload>();
            Small(queue, queue.Enqueue, () => queue.TryDequeue(out _));
        }),
        ("small, ConcurrentQueue", true, static () =>
        {
            var queue = new ConcurrentQueue<Payload>();
            Small(queue, queue.Enqueue, () => queue.TryDequeue(out _));
        }),
        ("small, LockFreeStack", true, static () =>
        {
            var stack = new LockFreeStack<Payload>();
            Small(stack, stack.Push, () => stack.TryPop(out _));
        }),
        ("small, ConcurrentStack", true, static () =>
        {
            var stack = new ConcurrentStack<Payload>();
            Small(stack, stack.Push, () => stack.TryPop(out _));
        }),
        ("16 keys, 8 writers, LockFreeHashSet", true, static () => FewKeysManyWriters(new LockFreeSetTable())),
        ("16 keys, 8 writers, LockFreeDictionary, int values", true, static () => FewKeysManyWriters(new LockFreeTable<int>(static _ => 0, 0))),
        ("16 keys, 8 writers, ConcurrentDictionary<T, byte>", true, static () => FewKeysManyWriters(new ConcurrentTable<byte>(static _ => 0, 0))),
        ("many copies, LockFreeDictionary, object values", false, ManyCopies),
        ("struct items, LockFreeQueue", true, static () => StructItems<LockFreeQueue<Block64>, Block64>(static () => new(), static (q, i) => q.Enqueue(i), static q => q.TryDequeue(out _), "64")),
        ("struct items, ConcurrentQueue", true, static () => StructItems<ConcurrentQueue<Block64>, Block64>(static () => new(), static (q, i) => q.Enqueue(i), static q => q.TryDequeue(out _), "64")),
        ("larger struct items, LockFreeQueue", true, static () => StructItems<LockFreeQueue<Block80>, Block80>(static () => new(), static (q, i) => q.Enqueue(i), static q => q.TryDequeue(out _), "80")),
        ("larger struct items, ConcurrentQueue", true, static () => StructItems<ConcurrentQueue<Block80>, Block80>(static () => new(), static (q, i) => q.Enqueue(i), static q => q.TryDequeue(out _), "80")),
    ];

    /// <summary>
    /// Slides a window of keys at several live sizes until the table's size has settled, then stops just before the
    /// next copy, when a lock-free table holds the most removed keys it ever will at that live size.
    /// </summary>
    private static void WorstMoment(KeyedTable first)
    {
        using var child = new MemoryChild(1);
        KeyedTable table = first;
        foreach (int live in (int[])[16_300, 16_400, 25_000, 32_500])
        {
            var windows = new Windows(child.Probe, 1);
            table.Clear();
            child.Probe.Subject = table.Subject;
            Add(table, windows, live);
            for (int cycle = 0; cycle < 3; cycle++)
            {
                SlideToCopy(table, windows, live);
            }

            SlideToFull(table, windows);
            child.Stop($"{live:N0} live, just before a copy", windows.Publish());
        }
    }

    /// <summary>Fills to 100,000 keys, drains to 1,000, then slides on at 1,000: a service after its busy hour.</summary>
    private static void FewKeys(KeyedTable table)
    {
        using var child = new MemoryChild(1);
        var windows = new Windows(child.Probe, 1);
        child.Probe.Subject = table.Subject;
        Add(table, windows, 100_000);
        Remove(table, windows, 99_000);
        child.Stop("100,000 keys drained to 1,000", windows.Publish());
        SlideToCopy(table, windows, 100_000);
        child.Stop("1,000 live, just after a copy", windows.Publish());
        SlideToFull(table, windows);
        child.Stop("1,000 live, just before the next copy", windows.Publish());
    }

    /// <summary>Adds 50,000 strings of 1,000 characters, removes them all and goes idle.</summary>
    private static void LargeStrings(object subject, Func<string, bool> add, Func<string, bool> remove)
    {
        const int Keys = 50_000;
        using var child = new MemoryChild(1);
        child.Probe.Subject = subject;
        for (int i = 0; i < Keys; i++)
        {
            Require(add(LargeKey(i)));
        }

        child.Stop("50,000 keys of 2 KB", Keys);
        for (int i = 0; i < Keys; i++)
        {
            Require(remove(LargeKey(i)));
        }

        child.Stop("all removed, then idle", 0);
    }

    private static string LargeKey(int i) => i.ToString("d8") + new string('x', 992);

    /// <summary>
    /// Opens an enumerator, reads one key, and leaves it open while the window slides on at 10,000 keys: a slow
    /// consumer, or an enumerator in a field.
    /// </summary>
    private static void OpenEnumerator(KeyedTable table)
    {
        const int Live = 10_000;
        using var child = new MemoryChild(1);
        var windows = new Windows(child.Probe, 1);
        child.Probe.Subject = table.Subject;
        Add(table, windows, Live);
        Slide(table, windows, 10 * Live);
        child.Probe.Extra = table.OpenEnumerator();
        child.Stop("enumerator just opened", windows.Publish());
        int done = 0;
        foreach (int slides in (int[])[50_000, 100_000, 200_000, 400_000])
        {
            Slide(table, windows, slides - done);
            done = slides;
            child.Stop($"{slides:N0} keys later", windows.Publish());
        }

        child.Probe.Extra = null;
        child.Stop("enumerator let go", windows.Publish());
    }

    /// <summary>Adds until a copy into a larger table starts, and stops there: writes would finish it, reads don't.</summary>
    private static void GrowthCutShort()
    {
        using var child = new MemoryChild(1);
        KeyedTable table = new LockFreeSetTable();
        var windows = new Windows(child.Probe, 1);
        child.Probe.Subject = table.Subject;
        Add(table, windows, 100_000);
        while (table.TableChain == 1)
        {
            Add(table, windows, 1);
        }

        child.Stop("growing when the writes stopped", windows.Publish());
        var key = new Payload(0, 0);
        for (int i = 0; i < 1_000_000; i++)
        {
            key.Sequence = i % windows.High(0);
            Require(table.Contains(key));
        }

        child.Stop("after 1,000,000 lookups", windows.Publish());
        while (table.TableChain > 1)
        {
            Add(table, windows, 1);
        }

        child.Stop("after enough writes to finish", windows.Publish());
    }

    /// <summary>
    /// Lets the garbage collector promote a queue to generation 2, then keeps 1,000 items flowing through it with only
    /// young collections. A dead segment in generation 2 still refers to the next one, so the young collections must keep
    /// that one too, and so on down the chain, until a full collection.
    /// </summary>
    private static void OldSegment(object subject, Action<Payload> add, Func<Payload?> take, Func<bool> isEmpty)
    {
        using var child = new MemoryChild(1);
        child.Probe.Subject = subject;
        foreach (bool poll in (bool[])[false, true])
        {
            for (int i = 0; i < 1_000; i++)
            {
                add(new Payload(Payload.Marked, i));
            }

            MemoryChild.LiveBytes();   // now everything is in generation 2
            string how = poll ? ", polling IsEmpty" : "";
            foreach (int pairs in (int[])[500_000, 500_000, 1_000_000, 2_000_000])
            {
                WorkCost cost = child.Run(2L * pairs, (long)pairs * Payload.Bytes, _ =>
                {
                    for (int i = 0; i < pairs; i++)
                    {
                        add(new Payload(Payload.Marked, i));
                        take()!.Removed = 1;
                        if (poll && i % 32 == 0)
                        {
                            Require(!isEmpty());
                        }
                    }
                });
                child.Stop($"{pairs:N0} more pairs{how}, no collection", 1_000, collect: false, cost);
            }

            child.Stop($"after a full collection{how}", 1_000);
            while (take() is { } item)
            {
                item.Removed = 1;
            }
        }
    }

    /// <summary>Two threads keep at most 16 items in a queue or stack for a while, and leave it empty.</summary>
    private static void Small(object subject, Action<Payload> add, Func<bool> take)
    {
        using var child = new MemoryChild(2);
        child.Probe.Subject = subject;
        child.Stop("new", 0);
        child.Run(0, 0, _ =>
        {
            for (int i = 0; i < 100_000; i++)
            {
                for (int j = 0; j < 8; j++) add(new Payload(Payload.Marked, i));
                for (int j = 0; j < 8; j++) Require(take());
            }
        });
        child.Probe.Emptied = true;
        child.Stop("empty, after 800,000 items a thread, at most 16 at once", 0);
    }

    /// <summary>
    /// Eight threads keep two keys each in a table while new keys replace old ones for a long time: requests in flight,
    /// say. The live size never passes 24, so the table has no reason to pass 128 slots.
    /// </summary>
    private static void FewKeysManyWriters(KeyedTable table)
    {
        const int Writers = 8;
        using var child = new MemoryChild(Writers);
        var windows = new Windows(child.Probe, Writers);
        child.Probe.Subject = table.Subject;
        child.Stop("new", 0);
        int done = 0;
        foreach (int keys in (int[])[1_000_000, 4_000_000, 16_000_000])
        {
            int each = (keys - done) / Writers;
            child.Run(0, 0, t =>
            {
                var key = new Payload(t, 0);
                for (int i = 0; i < each; i++)
                {
                    Require(table.Add(new Payload(t, windows.TakeHigh(t))));
                    if (windows.High(t) - windows.Low(t) > 2)
                    {
                        key.Sequence = windows.TakeLow(t);
                        Require(table.Remove(key));
                    }
                }
            });
            done = keys;
            child.Stop($"{keys:N0} keys", windows.Publish());
        }
    }

    /// <summary>
    /// Slides 1,000 keys through many copies of the table, stopping just before a copy each time. A removed key shares its
    /// state object with the others only for the table's first 64 generations.
    /// </summary>
    private static void ManyCopies()
    {
        using var child = new MemoryChild(1);
        KeyedTable table = new LockFreeTable<PayloadValue>(static k => new PayloadValue(k.Sequence), PayloadValue.Bytes);
        var windows = new Windows(child.Probe, 1);
        child.Probe.Subject = table.Subject;
        Add(table, windows, 1_000);
        int copies = 0;
        foreach (int until in (int[])[10, 50, 80])
        {
            for (; copies < until; copies++) SlideToCopy(table, windows, 0);
            SlideToFull(table, windows);
            child.Stop($"{until} copies", windows.Publish());
        }
    }

    /// <summary>
    /// Eight threads pass large structs through a queue. An array of 85,000 bytes or more goes on the large object
    /// heap, which only full collections clean up; 1,024 cells pass that size between the two structs.
    /// </summary>
    private static void StructItems<TQueue, TItem>(Func<TQueue> create, Action<TQueue, TItem> add, Func<TQueue, bool> take, string bytes)
        where TQueue : class
        where TItem : struct
    {
        const int Pairs = 4_000_000;
        using var child = new MemoryChild(8);
        TQueue queue = create();
        child.Probe.Subject = queue;
        child.Run(0, 0, t =>
        {
            for (int i = 0; t == 0 && i < 1_000; i++) add(queue, default);
        });
        WorkCost cost = child.Run(2 * Pairs, 0, _ =>
        {
            for (int i = 0; i < Pairs / 8; i++)
            {
                add(queue, default);
                while (!take(queue)) Thread.SpinWait(20);
            }
        });
        child.Stop($"4,000,000 structs of {bytes} bytes, no collection", 1_000, collect: false, cost);
        child.Stop($"4,000,000 structs of {bytes} bytes", 1_000);
    }

    // ---- Sliding a window of keys on one thread ----

    private static void Add(KeyedTable table, Windows windows, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Require(table.Add(new Payload(0, windows.TakeHigh(0))));
        }
    }

    private static void Remove(KeyedTable table, Windows windows, int count)
    {
        var key = new Payload(0, 0);
        for (int i = 0; i < count; i++)
        {
            key.Sequence = windows.TakeLow(0);
            Require(table.Remove(key));
        }
    }

    private static void Slide(KeyedTable table, Windows windows, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Add(table, windows, 1);
            Remove(table, windows, 1);
        }
    }

    /// <summary>Slides until a copy has started and finished; <paramref name="otherwise"/> keys for a table that never copies.</summary>
    private static void SlideToCopy(KeyedTable table, Windows windows, int otherwise)
    {
        if (table.TableChain == 0)
        {
            Slide(table, windows, otherwise);
            return;
        }

        while (table.TableChain == 1) Slide(table, windows, 1);
        while (table.TableChain > 1) Slide(table, windows, 1);
    }

    /// <summary>Slides until the table has a few unclaimed slots left before it must be copied.</summary>
    private static void SlideToFull(KeyedTable table, Windows windows)
    {
        (int slots, int claimed) = table.Occupancy;
        Slide(table, windows, Math.Max(0, (slots / 2) - claimed - 8));
        Require(table.TableChain <= 1);
    }

    [System.Runtime.CompilerServices.InlineArray(8)]
    private struct Block64
    {
        private long _first;
    }

    [System.Runtime.CompilerServices.InlineArray(10)]
    private struct Block80
    {
        private long _first;
    }
}
