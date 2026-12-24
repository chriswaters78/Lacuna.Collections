using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Allocations that a lock-free collection makes for speed, not because it has to, some of them after a call has
/// already taken effect. When one fails, the call must succeed all the same: an <see cref="OutOfMemoryException"/>
/// would tell the caller that nothing happened. <see cref="LockFreeGrowthFailureTests"/> covers a hash table's growth.
/// </summary>
public class LockFreeAllocationFailureTests(ITestOutputHelper output)
{
    // ---- The queue's next segment ----

    /// <summary>
    /// Every allocation in turn fails. The enqueue at the middle of a segment links the next one early, after it has
    /// added its item, so it mustn't throw. An enqueue that finds the segment full needs a new one: it throws, and
    /// leaves its item out.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(32)]
    [InlineData(1_024)]
    public void Queue_AnEnqueueThatThrows_HasNotAddedItsItem_AndOneThatReturnsHas(int maxSegmentSize)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        var queue = new LockFreeQueue<int>(maxSegmentSize);
        var expected = new List<int>();
        int failures = 0;
        int threw = 0;
        for (int item = 0; item < 5_000; item++)
        {
            bool added = true;
            ConcurrencyHooks.FailNextAllocationOnCurrentThread();
            try
            {
                queue.Enqueue(item);
            }
            catch (OutOfMemoryException)
            {
                added = false;
                threw++;
            }
            finally
            {
                failures += ConcurrencyHooks.IsAllocationFailurePendingOnCurrentThread ? 0 : 1;
                ConcurrencyHooks.FailNextAllocationOnCurrentThread(fail: false);
            }

            if (added)
            {
                expected.Add(item);
            }
            else
            {
                Assert.Equal(expected.Count, queue.Count);
                queue.CheckInvariants();
                queue.Enqueue(-item);       // memory is available again
                expected.Add(-item);
            }
        }

        output.WriteLine($"{failures} allocations failed; {threw} enqueues threw.");
        Assert.True(threw > 0, "No enqueue ran into a failure it couldn't do without.");
        Assert.True(failures > threw, "No enqueue carried on without its allocation.");
        Assert.Equal(expected, queue.ToArray());
        queue.CheckInvariants();
        Assert.All(expected, item => Assert.True(queue.TryDequeue(out int taken) && taken == item));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void Queue_AnEnqueueThatCannotLinkTheNextSegmentEarly_SaysItAddedItsItem()
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        var queue = new LockFreeQueue<string>();
        for (int i = 0; i < 16; i++)
        {
            queue.Enqueue($"item {i}");
        }

        // The first segment has 32 cells, so this is its middle one.
        ConcurrencyHooks.FailNextAllocationOnCurrentThread();
        try
        {
            queue.Enqueue("the middle");
            Assert.False(ConcurrencyHooks.IsAllocationFailurePendingOnCurrentThread, "The enqueue allocated nothing.");
        }
        finally
        {
            ConcurrencyHooks.FailNextAllocationOnCurrentThread(fail: false);
        }

        Assert.Equal(17, queue.Count);
        Assert.Equal(1, queue.SegmentCount);
        for (int i = 17; i < 100; i++)
        {
            queue.Enqueue($"item {i}");
        }

        Assert.True(queue.SegmentCount > 1);
        Assert.Equal(100, queue.Count);
        Assert.Equal("the middle", queue.ToArray()[16]);
        queue.CheckInvariants();
    }

    // ---- The striped counter's cells ----

    [Fact]
    public void StripedCounter_CountsOnWithoutCells_AndMakesThemAtTheNextCollision()
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        var counter = new StripedCounter();
        counter.Add(5);
        AddWithCollision(counter, 1, failAllocation: true);
        AddWithCollision(counter, -2, failAllocation: true);
        Assert.Equal(0, counter.CellsInUse);
        Assert.Equal(5 + 1 + 100 - 2 + 100, counter.Sum());

        AddWithCollision(counter, 3, failAllocation: false);
        Assert.Equal(204 + 3 + 100, counter.Sum());
        Assert.True(counter.CellsInUse > 0);
        counter.Decrement();
        Assert.Equal(306, counter.Sum());
    }

    /// <summary>Adds to a counter while another add of 100 gets in between its two steps.</summary>
    private static void AddWithCollision(StripedCounter counter, long delta, bool failAllocation)
    {
        ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            counter.Add(100);
        });
        ConcurrencyHooks.FailNextAllocationOnCurrentThread(failAllocation);
        try
        {
            counter.Add(delta);
            Assert.False(ConcurrencyHooks.IsAllocationFailurePendingOnCurrentThread, "The adds didn't collide.");
        }
        finally
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            ConcurrencyHooks.FailNextAllocationOnCurrentThread(fail: false);
        }
    }

    /// <summary>Each kind of write that changes a hash type's count.</summary>
    public enum Write
    {
        SetAdd,
        SetAddAgain,
        SetRemove,
        SetClear,
        PackedTryAdd,
        PackedIndexer,
        PackedGetOrAdd,
        PackedAddOrUpdate,
        PackedTryRemove,
        PackedClear,
        BoxedTryAdd,
        BoxedIndexer,
        BoxedGetOrAdd,
        BoxedAddOrUpdate,
        BoxedTryRemove,
        BoxedClear,
    }

    /// <summary>
    /// Every write counts its key, and claims a slot if the key is new, on counters that allocate their cells at the
    /// first collision. Both collide here, and either allocation fails.
    /// </summary>
    public static TheoryData<Write, int> Writes()
    {
        var data = new TheoryData<Write, int>();
        foreach (Write write in Enum.GetValues<Write>())
        {
            data.Add(write, 0);
            if (write is not (Write.SetAddAgain or Write.SetRemove or Write.SetClear or Write.PackedTryRemove or Write.PackedClear or Write.BoxedTryRemove or Write.BoxedClear))
            {
                data.Add(write, 1);     // a new key's second allocation, of the cells that count claimed slots
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public void HashTypes_AWriteWhoseCounterCannotSpread_SaysItSucceeded_AndCountStaysRight(Write write, int skip)
    {
        if (!HooksAreCompiledIn())
        {
            return;
        }

        const int Key = -1;
        const int Capacity = 4_096;
        if (write <= Write.SetClear)
        {
            var set = new LockFreeHashSet<int>(Capacity);
            if (write != Write.SetAdd)
            {
                set.Add(Key);
            }

            if (write == Write.SetAddAgain)
            {
                set.Remove(Key);
            }

            Collide(
                () => Assert.True(write switch
                {
                    Write.SetRemove => set.Remove(Key),
                    Write.SetClear => Clear(set.Clear),
                    _ => set.Add(Key),
                }),
                other =>
                {
                    // Any write helps Clear's copy along, and would remove the key itself: wait until Clear has.
                    if (write != Write.SetClear || !set.Contains(Key))
                    {
                        set.Add(other);
                    }
                },
                skip);
            Assert.Equal(write is Write.SetAdd or Write.SetAddAgain, set.Contains(Key));
            Assert.Equal(set.ToArray().Length, set.Count);
            set.CheckInvariants();
        }
        else if (write <= Write.PackedClear)
        {
            CheckDictionary(new LockFreeDictionary<int, int>(Capacity), Key, 7, write, skip);
        }
        else
        {
            CheckDictionary(new LockFreeDictionary<int, string>(Capacity), Key, "seven", write - Write.BoxedTryAdd + Write.PackedTryAdd, skip);
        }
    }

    private static void CheckDictionary<TValue>(LockFreeDictionary<int, TValue> dictionary, int key, TValue value, Write write, int skip)
    {
        bool removes = write is Write.PackedTryRemove or Write.PackedClear;
        if (removes)
        {
            dictionary[key] = value;
        }

        Collide(
            () =>
            {
                switch (write)
                {
                    case Write.PackedTryAdd:
                        Assert.True(dictionary.TryAdd(key, value));
                        break;
                    case Write.PackedIndexer:
                        dictionary[key] = value;
                        break;
                    case Write.PackedGetOrAdd:
                        Assert.Equal(value, dictionary.GetOrAdd(key, value));
                        break;
                    case Write.PackedAddOrUpdate:
                        Assert.Equal(value, dictionary.AddOrUpdate(key, value, (_, _) => throw new InvalidOperationException("The key was there.")));
                        break;
                    case Write.PackedTryRemove:
                        Assert.True(dictionary.TryRemove(key, out TValue? removed));
                        Assert.Equal(value, removed);
                        break;
                    default:
                        dictionary.Clear();
                        break;
                }
            },
            other =>
            {
                if (write != Write.PackedClear || !dictionary.ContainsKey(key))     // as for the set
                {
                    dictionary.TryAdd(other, value);
                }
            },
            skip);
        Assert.Equal(!removes, dictionary.ContainsKey(key));
        Assert.Equal(dictionary.ToArray().Length, dictionary.Count);
        dictionary.CheckInvariants();
    }

    private static bool Clear(Action clear)
    {
        clear();
        return true;
    }

    /// <summary>
    /// Runs a write while an allocation is set to fail, with another write that adds a new key at each of its hook
    /// points: the write then finds that each counter has changed under it, and allocates cells.
    /// </summary>
    private static void Collide(Action write, Action<int> addOther, int skip)
    {
        int others = 0;
        bool inside = false;
        ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
        {
            if (!inside)
            {
                inside = true;
                addOther(++others);
                inside = false;
            }
        });
        ConcurrencyHooks.FailNextAllocationOnCurrentThread(skip: skip);
        try
        {
            write();
            Assert.False(ConcurrencyHooks.IsAllocationFailurePendingOnCurrentThread, "Nothing was allocated: the counters didn't collide.");
        }
        finally
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            ConcurrencyHooks.FailNextAllocationOnCurrentThread(fail: false);
        }
    }

    private bool HooksAreCompiledIn()
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine("The library is a Release build, so the hook that makes an allocation fail is compiled out: this test checks nothing. Run the tests in Debug.");
        }

        return ConcurrencyHooks.IsCompiledIn;
    }
}
