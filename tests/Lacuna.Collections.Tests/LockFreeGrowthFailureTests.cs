using System.Numerics;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// What happens to a hash table when the allocation of its next table fails. <see cref="ConcurrencyHooks"/> makes one
/// growth throw <see cref="OutOfMemoryException"/>; memory is then available again, so the table must carry on as if
/// nothing had happened, and the write that ran into it must say truthfully whether it took effect.
/// </summary>
public class LockFreeGrowthFailureTests(ITestOutputHelper output)
{
    /// <summary>The set, and each way to add a key to a dictionary with packed or boxed values.</summary>
    public enum Add
    {
        SetAdd,
        PackedTryAdd,
        PackedIndexer,
        PackedGetOrAdd,
        PackedAddOrUpdate,
        BoxedTryAdd,
        BoxedIndexer,
        BoxedGetOrAdd,
        BoxedAddOrUpdate,
    }

    public static TheoryData<Add> Adds => [.. Enum.GetValues<Add>()];

    /// <summary>
    /// A 4,096-slot table starts to grow when it is half full. The growth fails once. A further quarter of the table
    /// later, at three quarters full, it must have grown, as a table whose growth never failed has long before that.
    /// </summary>
    [Theory]
    [MemberData(nameof(Adds))]
    public void ATableWhoseGrowthFailedOnce_GrowsAtTheNextChance(Add add)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        IKeys unharmed = Create(add);
        IKeys keys = Create(add);
        int[] distinct = DistinctKeys(HashCluster.Length * 3 / 4);
        int failedAt = AddUntilAGrowthFails(keys, distinct);
        foreach (int key in distinct)
        {
            unharmed.Add(key);
            keys.Add(key);
        }

        output.WriteLine($"The growth failed at {failedAt} keys. With {distinct.Length}, the table has {keys.TableLength} slots; without a failure, {unharmed.TableLength}.");
        Assert.Equal(HashCluster.Length * 2, unharmed.TableLength);
        Assert.Equal(unharmed.TableLength, keys.TableLength);
        Assert.Equal(distinct.Length, keys.Count);
        Assert.All(distinct, key => Assert.True(keys.Contains(key)));
        keys.CheckInvariants();
    }

    /// <summary>
    /// An add may fail for want of memory, or succeed without growing the table, but it mustn't report failure for a key
    /// it added: the caller would think the key absent.
    /// </summary>
    [Theory]
    [MemberData(nameof(Adds))]
    public void AnAddThatRunsIntoAFailedGrowth_ReportsWhetherItsKeyWasAdded(Add add)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        IKeys keys = Create(add);
        int before = 0;
        foreach (int key in DistinctKeys(HashCluster.Length * 3 / 4))
        {
            bool threw = AddWithFailingGrowth(keys, key, out bool grew);
            if (grew)
            {
                output.WriteLine($"The growth failed while adding the {before + 1}th key. The add {(threw ? "threw" : "returned")}, and the key is {(keys.Contains(key) ? "present" : "absent")}.");
                Assert.Equal(!threw, keys.Contains(key));
                Assert.Equal(threw ? before : before + 1, keys.Count);
                keys.CheckInvariants();
                return;
            }

            Assert.False(threw);
            before++;
        }

        Assert.Fail("The table never tried to grow.");
    }

    /// <summary>
    /// The same for the other reason to grow: a probe path as long as it may be. The table can't hold the key without
    /// growing, so the add fails and must leave no trace, and the next add must succeed.
    /// </summary>
    [Theory]
    [InlineData(Add.SetAdd)]
    [InlineData(Add.PackedTryAdd)]
    [InlineData(Add.BoxedTryAdd)]
    public void AFailedGrowthAtTheReprobeLimit_LeavesTheKeyOut_AndTheNextAddGrows(Add add)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        IKeys keys = Create(add, new HashCluster.Comparer());
        int[] old = [.. HashCluster.OldKeys, -HashCluster.ReprobeLimit];   // the longest probe path there may be
        foreach (int key in old)
        {
            keys.Add(key);
        }

        const int Next = -1_001;
        Assert.Equal(HashCluster.Length, keys.TableLength);
        Assert.True(AddWithFailingGrowth(keys, Next, out bool grew));
        Assert.True(grew);
        Assert.False(keys.Contains(Next));
        Assert.Equal(old.Length, keys.Count);
        keys.CheckInvariants();

        keys.Add(Next);
        Assert.All([.. old, Next], key => Assert.True(keys.Contains(key)));
        Assert.Equal(old.Length + 1, keys.Count);
        keys.CheckInvariants();
    }

    /// <summary>
    /// A growth that fails inside a copy (see <see cref="HashCluster"/>): the copier has moved an entry on to the next
    /// table's generation, but has no room to place it and can't make any. No key may go missing, and later writes must
    /// finish the copy.
    /// </summary>
    [Theory]
    [InlineData(Add.SetAdd)]
    [InlineData(Add.PackedTryAdd)]
    [InlineData(Add.BoxedTryAdd)]
    public void AFailedGrowthInsideACopy_LosesNoKey_AndLaterWritesFinishTheCopy(Add add)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        IKeys keys = Create(add, new HashCluster.Comparer());
        List<int> present = [.. HashCluster.OldKeys];
        foreach (int key in present)
        {
            keys.Add(key);
        }

        keys.BeginMigration();
        int failures = 0;
        foreach (int key in HashCluster.NewKeys)
        {
            if (AddWithFailingGrowth(keys, key, out _))
            {
                failures++;
                Assert.False(keys.Contains(key));
            }
            else
            {
                present.Add(key);
            }

            Assert.All(present, k => Assert.True(keys.Contains(k)));
            Assert.Equal(present.Count, keys.Count);
        }

        Assert.Equal(1, failures);
        int[] later = [.. Enumerable.Range(1, 16)];
        foreach (int key in later)
        {
            keys.Add(key);
        }

        present.AddRange(later);
        Assert.All(present, k => Assert.True(keys.Contains(k)));
        Assert.Equal(present.Count, keys.Count);
        Assert.Equal(1, keys.TableChainLength);
        keys.CheckInvariants();
    }

    // ---- Helpers ----

    private bool HooksAreCompiledIn()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hook that makes a growth fail is compiled out: this test checks nothing. Run the tests in Debug.");
        }

        return ConcurrencyHooks.IsCompiledIn;
    }

    /// <summary>Different keys in a fixed random order: sequential ones would hardly collide.</summary>
    private static int[] DistinctKeys(int count)
    {
        int[] keys = [.. Enumerable.Range(1, count * 16)];
        new Random(20261222).Shuffle(keys);
        return keys[..count];
    }

    /// <summary>Adds keys until one runs into a failing growth. Returns how many were tried.</summary>
    private static int AddUntilAGrowthFails(IKeys keys, int[] candidates)
    {
        for (int i = 0; i < candidates.Length; i++)
        {
            AddWithFailingGrowth(keys, candidates[i], out bool grew);
            if (grew)
            {
                return i + 1;
            }
        }

        throw new InvalidOperationException("The table never tried to grow.");
    }

    /// <summary>
    /// Adds a key while the next growth is set to fail. Returns whether the add threw; <paramref name="grew"/> says
    /// whether it tried to grow the table.
    /// </summary>
    private static bool AddWithFailingGrowth(IKeys keys, int key, out bool grew)
    {
        ConcurrencyHooks.FailNextAllocationOnCurrentThread();
        try
        {
            keys.Add(key);
            return false;
        }
        catch (OutOfMemoryException)
        {
            return true;
        }
        finally
        {
            grew = !ConcurrencyHooks.IsAllocationFailurePendingOnCurrentThread;
            ConcurrencyHooks.FailNextAllocationOnCurrentThread(fail: false);
        }
    }

    private static IKeys Create(Add add, IEqualityComparer<int>? comparer = null) => add switch
    {
        Add.SetAdd => new SetKeys(comparer),
        < Add.BoxedTryAdd => new DictionaryKeys<int>(comparer, add - Add.PackedTryAdd),
        _ => new DictionaryKeys<long>(comparer, add - Add.BoxedTryAdd),
    };

    /// <summary>What these tests need of the set and the dictionary, on a table that starts with 4,096 slots.</summary>
    private interface IKeys
    {
        int Count { get; }

        int TableLength { get; }

        int TableChainLength { get; }

        /// <summary>Adds a key, which may be present already.</summary>
        void Add(int key);

        bool Contains(int key);

        void BeginMigration();

        void CheckInvariants();
    }

    private sealed class SetKeys(IEqualityComparer<int>? comparer) : IKeys
    {
        private readonly LockFreeHashSet<int> _set = new(HashCluster.Capacity, comparer);

        public int Count => _set.Count;

        public int TableLength => _set.ProbeStatistics().Length;

        public int TableChainLength => _set.TableChainLength();

        public void Add(int key) => _set.Add(key);

        public bool Contains(int key) => _set.Contains(key);

        public void BeginMigration() => _set.BeginMigration(grow: false);

        public void CheckInvariants() => _set.CheckInvariants();
    }

    private sealed class DictionaryKeys<TValue>(IEqualityComparer<int>? comparer, int add) : IKeys
        where TValue : INumber<TValue>
    {
        private readonly LockFreeDictionary<int, TValue> _dictionary = new(HashCluster.Capacity, comparer);

        public int Count => _dictionary.Count;

        public int TableLength => _dictionary.ProbeStatistics().Length;

        public int TableChainLength => _dictionary.TableChainLength();

        public void Add(int key)
        {
            TValue value = TValue.CreateChecked(key);
            switch (add)
            {
                case 0:
                    _dictionary.TryAdd(key, value);
                    break;
                case 1:
                    _dictionary[key] = value;
                    break;
                case 2:
                    _dictionary.GetOrAdd(key, value);
                    break;
                default:
                    _dictionary.AddOrUpdate(key, value, static (_, current) => current);
                    break;
            }
        }

        public bool Contains(int key) => _dictionary.TryGetValue(key, out TValue? value) && value == TValue.CreateChecked(key);

        public void BeginMigration() => _dictionary.BeginMigration(grow: false);

        public void CheckInvariants() => _dictionary.CheckInvariants();
    }
}
