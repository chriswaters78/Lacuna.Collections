using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// The size of a <see cref="LockFreeHashSet{T}"/> or <see cref="LockFreeDictionary{TKey, TValue}"/> that holds a few
/// keys while many pass through it.
/// </summary>
public class LockFreeSmallTableConcurrencyTests(ITestOutputHelper output)
{
    /// <summary>The most slots a table with a few dozen live keys may have. The load rule alone stops at 128.</summary>
    private const int MostSlots = 1_024;

    /// <summary>
    /// Eight threads keep two keys each in a set, replacing them with new ones all the time. Whenever the thread that
    /// starts a copy is held up, the others fill the table. That must lead to another copy, not to a larger table.
    /// </summary>
    [Fact]
    public void Set_WithFewKeysAndManyWriters_StaysSmall()
    {
        var set = new LockFreeHashSet<long>();
        ReplaceKeys(8, 2, 400_000, key => Assert.True(set.Add(key)), key => Assert.True(set.Remove(key)));
        int length = set.ProbeStatistics().Length;
        output.WriteLine($"{length:N0} slots at the end.");
        Assert.Equal(16, set.Count);
        set.CheckInvariants();
        Assert.True(length <= MostSlots, $"The table grew to {length:N0} slots for 16 keys.");
    }

    [Fact]
    public void Dictionary_WithFewKeysAndManyWriters_StaysSmall()
    {
        Check(static key => (int)key);        // packed values
        Check(static key => key.ToString());  // boxed values

        void Check<TValue>(Func<long, TValue> valueOf)
        {
            var dictionary = new LockFreeDictionary<long, TValue>();
            ReplaceKeys(8, 2, 200_000, key => Assert.True(dictionary.TryAdd(key, valueOf(key))), key => Assert.True(dictionary.TryRemove(key, out _)));
            int length = dictionary.ProbeStatistics().Length;
            output.WriteLine($"{length:N0} slots at the end.");
            Assert.Equal(16, dictionary.Count);
            dictionary.CheckInvariants();
            Assert.True(length <= MostSlots, $"The table grew to {length:N0} slots for 16 keys.");
        }
    }

    /// <summary>
    /// Four threads per processor, half of which only add keys and half only remove them. A thread that is descheduled
    /// while it sums the counter can then see a count far above the number of keys there ever were. That is rare, and
    /// rarely does harm: <see cref="ACountThatIsFarTooHigh_DoesNotGrowTheTable"/> covers it every time.
    /// </summary>
    [Fact]
    public void Set_WithMoreWritersThanProcessors_StaysSmall()
    {
        const int MostKeys = 64;
        int pairs = Environment.ProcessorCount * 2;
        int keysEach = 1_500_000 / pairs;
        var set = new LockFreeHashSet<long>();
        long[] held = new long[MostKeys];   // a key in the set, 0 for none, or -1 while a thread is changing it
        int adders = pairs;
        using Watchdog watchdog = Watchdog.Start($"{pairs * 2} threads", seed: 0);
        Thread[] workers = [.. Enumerable.Range(0, pairs * 2).Select(index => watchdog.Worker($"worker {index}", () =>
        {
            var random = new Random(index);
            if (index % 2 == 0)
            {
                long key = (long)(index + 1) << 40;
                for (int added = 0; added < keysEach && !watchdog.Expired;)
                {
                    int slot = random.Next(MostKeys);
                    if (Volatile.Read(ref held[slot]) == 0 && Interlocked.CompareExchange(ref held[slot], -1, 0) == 0)
                    {
                        Assert.True(set.Add(++key));
                        Volatile.Write(ref held[slot], key);
                        added++;
                    }
                }

                Interlocked.Decrement(ref adders);
                return;
            }

            while (Volatile.Read(ref adders) > 0 && !watchdog.Expired)
            {
                int slot = random.Next(MostKeys);
                long key = Volatile.Read(ref held[slot]);
                if (key > 0 && Interlocked.CompareExchange(ref held[slot], -1, key) == key)
                {
                    Assert.True(set.Remove(key));
                    Volatile.Write(ref held[slot], 0);
                }
            }
        }))];
        foreach (Thread worker in workers)
        {
            worker.Start();
        }

        watchdog.Join(workers);
        int length = set.ProbeStatistics().Length;
        output.WriteLine($"{length:N0} slots at the end.");
        Assert.Equal(held.Count(key => key > 0), set.Count);
        set.CheckInvariants();
        Assert.True(length <= MostSlots, $"The table grew to {length:N0} slots for at most {MostKeys} keys.");
    }

    /// <summary>
    /// The same mistake without the luck: the counter is a million too high when a table with 4 live keys is half full
    /// of removed ones. The table must be copied at its own size.
    /// </summary>
    [Theory]
    [InlineData(16)]       // every slot is looked at
    [InlineData(4_096)]    // a sample of them
    public void ACountThatIsFarTooHigh_DoesNotGrowTheTable(int capacity)
    {
        const int Live = 4;
        var table = new LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>(capacity, null);
        LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>.Table first = table.Root;
        table.Counter.Add(1_000_000);
        int next = 0;
        while (ReferenceEquals(table.Root, first))
        {
            Assert.True(next < first.Length * 2, "The table was never copied.");
            var match = table.Match(next++);
            var add = new AddKey();
            Assert.Equal(LockFreeHashWrite.Created, table.Write(ref match, ref add, out _));
            if (next > Live)
            {
                var old = table.Match(next - Live - 1);
                var remove = new RemoveKey();
                Assert.Equal(LockFreeHashWrite.Updated, table.Write(ref old, ref remove, out _));
            }
        }

        table.Counter.Add(-1_000_000);
        Assert.Equal(first.Length, table.Root.Length);
        table.CheckInvariants("The table", Live, null);
    }

    /// <summary>
    /// With one hash code for every key, each table fills at its reprobe limit, far below the load trigger, and nearly
    /// all of what fills it has been removed. That needs a copy too, on one thread as on several.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Set_WhoseKeysShareOneHashCode_StaysSmallToo(int threads)
    {
        const int Live = 16;
        var set = new LockFreeHashSet<long>(new OneHashCode());
        ReplaceKeys(threads, Live / threads, 40_000 / threads, key => Assert.True(set.Add(key)), key => Assert.True(set.Remove(key)));
        int length = set.ProbeStatistics().Length;
        output.WriteLine($"{length:N0} slots at the end.");
        Assert.Equal(Live, set.Count);
        set.CheckInvariants();
        Assert.True(length <= MostSlots, $"The table grew to {length:N0} slots for {Live} keys.");
    }

    /// <summary>
    /// Writes leave a chunk another thread has claimed to that thread for a while. If it has stalled, they copy the
    /// chunk after all: here every chunk of a table is claimed by threads that never copy. If a copier is known to
    /// have failed, they don't wait.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChunksWhoseCopiersStalled_AreCopiedByLaterWrites(bool failed)
    {
        var table = new LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>(2_048, null);
        int next = 0;
        while (next < 1_000)
        {
            Add();
        }

        table.BeginMigration(grow: false);
        LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>.Table old = table.Root;
        Assert.Equal(4, old.ChunkCount);
        old.CopyCursor = old.ChunkCount;
        old.CopyFailed = failed;

        for (int i = 0; !failed && i < LockFreeHashTable<int, int, LockFreeHashSet<int>.SetPolicy>.CopyGrace; i++)
        {
            Add();
        }

        Assert.Equal(0, old.ChunksDone);
        for (int i = 0; i < old.ChunkCount; i++)
        {
            Add();
        }

        Assert.Equal(old.ChunkCount, old.ChunksDone);
        Assert.NotSame(old, table.Root);
        Assert.Equal(1, table.TableChainLength());
        table.CheckInvariants("The table", next, null);

        void Add()
        {
            var match = table.Match(next++);
            var add = new AddKey();
            Assert.Equal(LockFreeHashWrite.Created, table.Write(ref match, ref add, out _));
        }
    }

    /// <summary>Each thread adds <paramref name="keys"/> new keys of its own and keeps the last <paramref name="live"/> of them.</summary>
    private static void ReplaceKeys(int threads, int live, int keys, Action<long> add, Action<long> remove)
    {
        using Watchdog watchdog = Watchdog.Start($"{threads} threads", seed: 0);
        using var barrier = new Barrier(threads);
        Thread[] workers = [.. Enumerable.Range(0, threads).Select(index => watchdog.Worker($"worker {index}", () =>
        {
            watchdog.Wait(barrier);
            long first = (long)index << 40;
            for (long i = 0; i < keys && !watchdog.Expired; i++)
            {
                add(first + i);
                if (i >= live)
                {
                    remove(first + i - live);
                }
            }
        }))];
        foreach (Thread worker in workers)
        {
            worker.Start();
        }

        watchdog.Join(workers);
    }

    private struct AddKey : ILockFreeHashUpdate<int>
    {
        public readonly bool TryCreate(int generation, out int state)
        {
            state = LockFreeHashSet<int>.SetPolicy.WithGeneration(LockFreeHashSet<int>.SetPolicy.PresentBit, generation);
            return true;
        }

        public readonly bool TryUpdate(int current, out int next)
        {
            next = current;
            return false;
        }
    }

    private struct RemoveKey : ILockFreeHashUpdate<int>
    {
        public readonly bool TryCreate(int generation, out int state)
        {
            state = 0;
            return false;
        }

        public readonly bool TryUpdate(int current, out int next)
        {
            next = current & ~LockFreeHashSet<int>.SetPolicy.PresentBit;
            return true;
        }
    }

    private sealed class OneHashCode : IEqualityComparer<long>
    {
        public bool Equals(long x, long y) => x == y;

        public int GetHashCode(long obj) => 1;
    }
}
