using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Enumerators of <see cref="LockFreeHashSet{T}"/> and <see cref="LockFreeDictionary{TKey, TValue}"/> left open while
/// other keys pass through the table: what they return, and what they keep in memory.
/// </summary>
public class LockFreeOpenEnumeratorTests
{
    /// <summary>
    /// Keys added and removed while an enumerator is open are collected, although many tables have been replaced since
    /// it was opened. It may keep the tables it walks: the current one, and those that one was being copied into.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void OpenEnumerator_KeepsNoLaterTable(int tablesAtTheStart)
    {
        AssertKeepsNoLaterTable(new SetTable(), tablesAtTheStart);
        AssertKeepsNoLaterTable(new DictionaryTable<int>(static id => id), tablesAtTheStart);
        AssertKeepsNoLaterTable(new DictionaryTable<string>(static id => id.ToString()), tablesAtTheStart);
    }

    /// <summary>
    /// An enumerator left open while many tables are replaced still returns every key that stayed, once, and no key
    /// twice, whichever of its tables holds the key.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void OpenEnumerator_StillReturnsEveryKeyThatStayed_Once(int tablesAtTheStart)
    {
        Check(new SetTable());
        Check(new DictionaryTable<int>(static id => id));
        Check(new DictionaryTable<string>(static id => id.ToString()));

        void Check(KeyedTable table)
        {
            const int Kept = 300;
            for (int id = 0; id < Kept; id++)
            {
                table.Add(new Key(id));
            }

            Slide(table, Kept, 100);
            StartMigrations(table, tablesAtTheStart);
            using IEnumerator<Key> keys = table.Keys().GetEnumerator();
            var seen = new HashSet<int>();
            Assert.True(keys.MoveNext());
            Assert.True(seen.Add(keys.Current.Id));
            Slide(table, 1_000_000, 20 * table.Length);
            while (keys.MoveNext())
            {
                Assert.True(seen.Add(keys.Current.Id), $"Key {keys.Current.Id} was returned twice.");
            }

            Assert.False(keys.MoveNext());
            Assert.Superset(new HashSet<int>(Enumerable.Range(0, Kept)), seen);
            table.CheckInvariants();
        }
    }

    /// <summary>
    /// A key removed and added again as another, equal object is returned as the object that is there now, even when
    /// the enumerator meets the removed one's entry first, in a table that is being copied.
    /// </summary>
    [Fact]
    public void Enumeration_ReturnsTheKeyObjectPresentNow_NotARemovedEqualOne()
    {
        const int FourChunks = 2_048;   // the capacity: 4,096 slots, so one write's help doesn't finish the copy
        Check(new SetTable(FourChunks));
        Check(new DictionaryTable<int>(static id => id, FourChunks));
        Check(new DictionaryTable<string>(static id => id.ToString(), FourChunks));

        static void Check(KeyedTable table)
        {
            const int Keys = 100;
            for (int id = 0; id < Keys; id++)
            {
                table.Add(new Key(id));
            }

            for (int id = 0; id < Keys; id++)
            {
                table.Remove(new Key(id));
            }

            // Copy every slot, but leave the migration unfinished: the walk starts at the old table.
            table.BeginMigration();
            for (int slot = 0; slot < table.Length; slot++)
            {
                table.CopySlot(slot);
            }

            Key[] now = [.. Enumerable.Range(0, Keys).Select(id => new Key(id))];
            table.Add(now[0]);
            Assert.Equal(2, table.ChainLength);
            Assert.Same(now[0], Assert.Single(table.Keys()));

            // The same when the keys are replaced after the walk has started.
            using IEnumerator<Key> keys = table.Keys().GetEnumerator();
            Assert.True(keys.MoveNext());
            Assert.Same(now[0], keys.Current);
            foreach (Key key in now.Skip(1))
            {
                table.Add(key);
            }

            while (keys.MoveNext())
            {
                Assert.Same(now[keys.Current.Id], keys.Current);
            }

            table.CheckInvariants();
        }
    }

    // ---- Helpers ----

    private static void AssertKeepsNoLaterTable(KeyedTable table, int tablesAtTheStart)
    {
        for (int id = 0; id < 100; id++)
        {
            table.Add(new Key(id));   // these stay
        }

        Slide(table, 100, 500);
        StartMigrations(table, tablesAtTheStart);
        IEnumerator<Key> keys = table.Keys().GetEnumerator();
        Assert.True(keys.MoveNext());

        // The enumerator's own tables may take some of the first keys. They are full long before the ones tracked.
        Slide(table, 1_000_000, 4 * table.Length);
        List<WeakReference> passed = Slide(table, 2_000_000, 20 * table.Length);
        table.Clear();   // the current table keeps removed keys until its next copy, as documented: not what is tested
        AssertAllCollected(passed, "keys added and removed since the enumerator was opened");
        GC.KeepAlive(table);
        Assert.False(keys.MoveNext());   // everything it had yet to return is gone
        keys.Dispose();
    }

    /// <summary>Starts migrations, copying nothing, until the table and those it is being copied into number <paramref name="tables"/>.</summary>
    private static void StartMigrations(KeyedTable table, int tables)
    {
        while (table.ChainLength < tables)
        {
            table.BeginMigration();
        }

        Assert.Equal(tables, table.ChainLength);
    }

    /// <summary>Adds <paramref name="count"/> new keys, removing each 50 keys later (the last 50 at the end).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> Slide(KeyedTable table, int firstId, int count)
    {
        const int Window = 50;
        var keys = new List<WeakReference>(count);
        for (int i = 0; i < count + Window; i++)
        {
            if (i < count)
            {
                var key = new Key(firstId + i);
                table.Add(key);
                keys.Add(new WeakReference(key));
            }

            if (i >= Window && i - Window < count)
            {
                table.Remove(new Key(firstId + i - Window));
            }
        }

        return keys;
    }

    private static void AssertAllCollected(List<WeakReference> references, string what)
    {
        for (int i = 0; i < 3 && references.Exists(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        int alive = references.Count(r => r.IsAlive);
        Assert.True(alive == 0, $"{alive:N0} of {references.Count:N0} {what} are still in memory.");
    }

    private sealed record Key(int Id);

    /// <summary>A set or dictionary with <see cref="Key"/> keys, and its table's test hooks.</summary>
    private abstract class KeyedTable
    {
        public abstract int Length { get; }

        public abstract int ChainLength { get; }

        public abstract void Add(Key key);

        public abstract void Remove(Key key);

        public abstract void Clear();

        /// <summary>The keys, through the collection's own enumerator: opened by <c>GetEnumerator</c>, not by the first step.</summary>
        public abstract IEnumerable<Key> Keys();

        public abstract void BeginMigration();

        public abstract void CopySlot(int index);

        public abstract void CheckInvariants();
    }

    private sealed class SetTable(int capacity = 0) : KeyedTable
    {
        private readonly LockFreeHashSet<Key> _set = new(capacity);

        public override int Length => _set.ProbeStatistics().Length;

        public override int ChainLength => _set.TableChainLength();

        public override void Add(Key key) => Assert.True(_set.Add(key));

        public override void Remove(Key key) => Assert.True(_set.Remove(key));

        public override void Clear() => _set.Clear();

        public override IEnumerable<Key> Keys() => _set;

        public override void BeginMigration() => _set.BeginMigration(grow: false);

        public override void CopySlot(int index) => _set.CopySlot(index);

        public override void CheckInvariants() => _set.CheckInvariants();
    }

    private sealed class DictionaryTable<TValue>(Func<int, TValue> valueOf, int capacity = 0) : KeyedTable
    {
        private readonly LockFreeDictionary<Key, TValue> _dictionary = new(capacity);

        public override int Length => _dictionary.ProbeStatistics().Length;

        public override int ChainLength => _dictionary.TableChainLength();

        public override void Add(Key key) => Assert.True(_dictionary.TryAdd(key, valueOf(key.Id)));

        public override void Remove(Key key) => Assert.True(_dictionary.TryRemove(key, out _));

        public override void Clear() => _dictionary.Clear();

        public override IEnumerable<Key> Keys() => new Opened(_dictionary, valueOf);

        public override void BeginMigration() => _dictionary.BeginMigration(grow: false);

        public override void CopySlot(int index) => _dictionary.CopySlot(index);

        public override void CheckInvariants() => _dictionary.CheckInvariants();

        private sealed class Opened(LockFreeDictionary<Key, TValue> dictionary, Func<int, TValue> valueOf) : IEnumerable<Key>
        {
            public IEnumerator<Key> GetEnumerator() => Read(dictionary.GetEnumerator(), valueOf);

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

            private static IEnumerator<Key> Read(LockFreeDictionary<Key, TValue>.Enumerator pairs, Func<int, TValue> valueOf)
            {
                while (pairs.MoveNext())
                {
                    Assert.Equal(valueOf(pairs.Current.Key.Id), pairs.Current.Value);
                    yield return pairs.Current.Key;
                }
            }
        }
    }
}
