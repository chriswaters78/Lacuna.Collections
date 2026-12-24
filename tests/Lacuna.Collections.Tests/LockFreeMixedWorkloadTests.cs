using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Every lock-free type under the workload an application gives it: reference items, with writers, readers and
/// observers calling the whole public API at once. The other stress tests mostly store integers, and mostly race a few
/// members at a time; these look for what falls between those: a cleared slot read as an item, a copy sized by one
/// member and filled by another.
/// </summary>
/// <remarks>
/// <para>
/// In the queues and the stack, every item is one object that knows its producer, its sequence number and how often it
/// was taken. So a null, an item returned twice, a lost item and a broken order each fail on their own. In the hash
/// types, only key objects that were passed to an add are marked as offered, and a dictionary's values name their key.
/// </para>
/// <para>
/// A copy made with LINQ or a <see cref="List{T}"/> constructor gets a test case of its own, so that a failure names
/// the copy, and doesn't hide what the rest of the mix would have found.
/// </para>
/// </remarks>
public class LockFreeMixedWorkloadTests(ITestOutputHelper output)
{
    // ---- Queues and the stack ----

    [Theory]
    [InlineData(1, 1, false, false)]
    [InlineData(3, 3, false, false)]
    [InlineData(3, 3, true, false)]
    [InlineData(3, 3, false, true)]
    public void Queue_MixedWorkload_KeepsEveryItemOnce_AndEachProducersOrder(int producers, int consumers, bool hooks, bool clears)
    {
        const int Limit = 2_000;   // producers pause above this, so the snapshots stay short and frequent
        var queue = new LockFreeQueue<Item>();
        IProducerConsumerCollection<Item> collection = queue;
        RunItemMix(
            "Queue", producers, consumers, hooks, clears, firstInFirstOut: true,
            add: (random, items) =>
            {
                if (queue.Count > Limit)
                {
                    return 0;
                }

                foreach (Item item in items)
                {
                    if (random.Next(4) == 0)
                    {
                        Assert.True(collection.TryAdd(item));
                    }
                    else
                    {
                        queue.Enqueue(item);
                    }
                }

                return items.Count;
            },
            take: (random, destination) =>
                (random.Next(4) == 0 ? collection.TryTake(out destination[0]) : queue.TryDequeue(out destination[0])) ? 1 : 0,
            observe: (random, checks) =>
            {
                switch (random.Next(10))
                {
                    case 0:
                        checks.Snapshot(queue.ToArray(), "ToArray()");
                        break;
                    case 1:
                        checks.Snapshot(queue, "Enumeration");
                        break;
                    case 2:
                        checks.Snapshot(queue.ToList(), "ToList()");
                        break;
                    case 3:
                        checks.Snapshot(new List<Item>(queue), "new List<T>(queue)");
                        break;
                    case 4:
                        checks.NoNulls(queue.OrderBy(SequenceOf), "OrderBy()");
                        break;
                    case 5:
                        Assert.True(queue.Count >= 0, "Count was negative.");
                        break;
                    case 6:
                        _ = queue.IsEmpty;
                        break;
                    default:
                        for (int i = 0; i < 100; i++)
                        {
                            checks.Peek(queue.TryPeek(out Item? item), item);
                        }

                        break;
                }
            },
            clear: queue.Clear,
            count: () => queue.Count,
            isEmpty: () => queue.IsEmpty,
            checkInvariants: queue.CheckInvariants);
    }

    [Theory]
    [InlineData(1, 1, false, false)]
    [InlineData(3, 3, false, false)]
    [InlineData(3, 3, true, false)]
    [InlineData(3, 3, false, true)]
    public void Stack_MixedWorkload_KeepsEveryItemOnce_AndSnapshotsInOrder(int producers, int consumers, bool hooks, bool clears)
    {
        const int Limit = 2_000;
        var stack = new LockFreeStack<Item>();
        IProducerConsumerCollection<Item> collection = stack;
        RunItemMix(
            "Stack", producers, consumers, hooks, clears, firstInFirstOut: false,
            add: (random, items) =>
            {
                // Count walks the stack, so producers look at it only now and then.
                if (random.Next(16) == 0 && stack.Count > Limit)
                {
                    return 0;
                }

                switch (random.Next(4))
                {
                    case 0:
                        stack.PushRange(items);
                        return items.Count;
                    case 1:
                        Assert.True(collection.TryAdd(items[0]));
                        return 1;
                    default:
                        stack.Push(items[0]);
                        return 1;
                }
            },
            take: (random, destination) => random.Next(4) switch
            {
                0 => stack.TryPopRange(destination!, 0, random.Next(1, destination.Length + 1)),
                1 => collection.TryTake(out destination[0]) ? 1 : 0,
                _ => stack.TryPop(out destination[0]) ? 1 : 0,
            },
            observe: (random, checks) =>
            {
                switch (random.Next(10))
                {
                    case 0:
                        checks.Snapshot(stack.ToArray(), "ToArray()");
                        break;
                    case 1:
                        checks.Snapshot(stack, "Enumeration");
                        break;
                    case 2:
                        checks.Snapshot(stack.ToList(), "ToList()");
                        break;
                    case 3:
                        checks.Snapshot(new List<Item>(stack), "new List<T>(stack)");
                        break;
                    case 4:
                        checks.NoNulls(stack.OrderBy(SequenceOf), "OrderBy()");
                        break;
                    case 5:
                        Assert.True(stack.Count >= 0, "Count was negative.");
                        break;
                    case 6:
                        _ = stack.IsEmpty;
                        break;
                    default:
                        for (int i = 0; i < 100; i++)
                        {
                            checks.Peek(stack.TryPeek(out Item? item), item);
                        }

                        break;
                }
            },
            clear: stack.Clear,
            count: () => stack.Count,
            isEmpty: () => stack.IsEmpty,
            checkInvariants: stack.CheckInvariants);
    }

    public static TheoryData<QueueMode, int, bool, bool> BoundedQueueCases() => new()
    {
        // mode, capacity, hooks, observers peek
        { QueueMode.Multi, 1, false, true },
        { QueueMode.Multi, 16, false, true },
        { QueueMode.Multi, 16, true, true },
        { QueueMode.SingleProducerSingleConsumer, 1, false, true },
        { QueueMode.SingleProducerSingleConsumer, 16, false, true },
        { QueueMode.SingleProducerSingleConsumer, 16, true, true },

        // Without peeks, so that a wrong peek doesn't hide the rest.
        { QueueMode.SingleProducerSingleConsumer, 1, false, false },
        { QueueMode.SingleProducerSingleConsumer, 16, false, false },
        { QueueMode.SingleProducerSingleConsumer, 16, true, false },
    };

    /// <summary>
    /// In one-producer mode, one thread enqueues and one dequeues, as promised; the observers only peek and read.
    /// </summary>
    [Theory]
    [MemberData(nameof(BoundedQueueCases))]
    public void BoundedQueue_MixedWorkload_KeepsEveryItemOnce_AndEachProducersOrder(QueueMode mode, int capacity, bool hooks, bool peeks)
    {
        LockFreeBoundedQueue<Item> queue = mode.Create<Item>(capacity);
        int side = mode == QueueMode.Multi ? 3 : 1;
        RunItemMix(
            $"Bounded queue, {mode}, capacity {capacity}", side, side, hooks, clears: false, firstInFirstOut: true,
            add: (_, items) =>
            {
                int added = 0;
                while (added < items.Count && queue.TryEnqueue(items[added]))
                {
                    added++;
                }

                return added;
            },
            take: (random, destination) =>
                random.Next(4) == 0
                    ? queue.TryDequeueRange(destination.AsSpan(0, random.Next(1, destination.Length + 1))!)
                    : queue.TryDequeue(out destination[0]) ? 1 : 0,
            observe: (random, checks) =>
            {
                Assert.InRange(queue.Count, 0, queue.Capacity);
                _ = queue.IsEmpty;
                for (int i = 0; peeks && i < 100; i++)
                {
                    checks.Peek(queue.TryPeek(out Item? item), item);
                }
            },
            clear: null,
            count: () => queue.Count,
            isEmpty: () => queue.IsEmpty,
            checkInvariants: queue.CheckInvariants);
    }

    /// <summary>
    /// A peek must return an item whole, never one that a dequeue is clearing. The item here is a struct of 32
    /// references, which takes long enough to clear that peeks land in the middle all the time.
    /// </summary>
    [Theory]
    [InlineData(QueueMode.Multi)]
    [InlineData(QueueMode.SingleProducerSingleConsumer)]
    public void BoundedQueue_Peek_NeverReturnsAnItemADequeueIsClearing(QueueMode mode)
    {
        LockFreeBoundedQueue<WideItem> queue = mode.Create<WideItem>(4);
        long peeks = 0;
        bool peeked = false;
        StressRunner.Run(
            output,
            $"Bounded queue, {mode}, peeks at wide items",
            4,
            worker =>
            {
                switch (worker.Index)
                {
                    case 0:
                        var next = new object();
                        while (worker.KeepRunning)
                        {
                            if (queue.TryEnqueue(WideItem.Of(next)))
                            {
                                next = new object();
                            }
                        }

                        break;
                    case 1:
                        while (worker.KeepRunning)
                        {
                            Require(!queue.TryDequeue(out WideItem taken) || taken.IsWhole, "TryDequeue returned part of an item");
                        }

                        break;
                    default:
                        long found = 0;
                        while (worker.KeepRunning)
                        {
                            if (queue.TryPeek(out WideItem item))
                            {
                                Require(item.IsWhole, "TryPeek returned an item that was being cleared");
                                if (found++ == 0)
                                {
                                    Volatile.Write(ref peeked, true);
                                }
                            }
                        }

                        Interlocked.Add(ref peeks, found);
                        break;
                }
            },
            () =>
            {
                Assert.True(peeks > 0, "No peek found an item.");
                output.WriteLine($"{peeks:N0} peeks found an item.");
            },
            until: () => Volatile.Read(ref peeked));
    }

    /// <summary>One object, 32 times over.</summary>
    [InlineArray(32)]
    private struct WideItem
    {
        private object? _element;

        public static WideItem Of(object value)
        {
            WideItem item = default;
            ((Span<object?>)item).Fill(value);
            return item;
        }

        /// <summary>Whether every element is the same object.</summary>
        public readonly bool IsWhole
        {
            get
            {
                foreach (object? element in this)
                {
                    if (element is null || !ReferenceEquals(element, this[0]))
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    /// <summary>
    /// Runs the mix on one collection of items: producers add numbered items in batches of up to four, consumers take
    /// them, and two observers read. Then takes what is left and balances the books.
    /// </summary>
    /// <param name="name">The collection, for messages.</param>
    /// <param name="producers">Threads that add.</param>
    /// <param name="consumers">Threads that take.</param>
    /// <param name="hooks">Whether to turn on the concurrency hooks.</param>
    /// <param name="clears">Whether the observers also clear. Items can then go missing, but still not come twice.</param>
    /// <param name="firstInFirstOut">Whether each producer's items come out in order, or else top first.</param>
    /// <param name="add">Adds items from the front of a batch and returns how many.</param>
    /// <param name="take">Takes items into an array and returns how many.</param>
    /// <param name="observe">One observation.</param>
    /// <param name="clear">Clears the collection, if it can be.</param>
    /// <param name="count">The collection's count.</param>
    /// <param name="isEmpty">The collection's emptiness.</param>
    /// <param name="checkInvariants">The collection's own check, once quiet.</param>
    private void RunItemMix(
        string name,
        int producers,
        int consumers,
        bool hooks,
        bool clears,
        bool firstInFirstOut,
        Func<Random, ArraySegment<Item>, int> add,
        Func<Random, Item?[], int> take,
        Action<Random, ItemChecks> observe,
        Action? clear,
        Func<int> count,
        Func<bool> isEmpty,
        Action checkInvariants)
    {
        const int Observers = 2;
        const int MaxTake = 6;
        long[] added = new long[producers];
        long observations = 0;
        ItemChecks[] takers = [.. Enumerable.Range(0, consumers + 1).Select(_ => new ItemChecks(producers, firstInFirstOut))];

        StressRunner.Run(
            output,
            $"{name} mix, {producers}P/{consumers}C/{Observers} observers{(clears ? ", clears" : "")}",
            producers + consumers + Observers,
            worker =>
            {
                Random random = worker.Random;
                int index = worker.Index;
                if (index < producers)
                {
                    long sequence = 0;
                    while (worker.KeepRunning)
                    {
                        var batch = new Item[random.Next(1, 5)];
                        for (int i = 0; i < batch.Length; i++)
                        {
                            batch[i] = new Item(index, ++sequence);
                        }

                        // A refused item is offered again, so one that went in all the same is taken twice.
                        int done = 0;
                        while (done < batch.Length && worker.KeepRunning)
                        {
                            int now = add(random, new ArraySegment<Item>(batch, done, batch.Length - done));
                            done += now;
                            added[index] += now;
                            if (now == 0)
                            {
                                Thread.Yield();
                            }
                        }
                    }
                }
                else if (index < producers + consumers)
                {
                    ItemChecks mine = takers[index - producers];
                    var destination = new Item?[MaxTake];
                    while (worker.KeepRunning)
                    {
                        mine.Taken(destination, take(random, destination));
                    }
                }
                else
                {
                    // One observer always runs at full speed: with hooks on, a busy machine leaves the other few looks.
                    if (index == producers + consumers)
                    {
                        ConcurrencyHooks.DisableForCurrentThread();
                    }

                    var checks = new ItemChecks(producers, firstInFirstOut);
                    while (worker.KeepRunning)
                    {
                        observe(random, checks);
                        if (clears && random.Next(32) == 0)
                        {
                            clear!();
                        }

                        Interlocked.Increment(ref observations);
                    }
                }
            },
            () =>
            {
                checkInvariants();
                int left = count();
                Assert.Equal(left == 0, isEmpty());

                ItemChecks last = takers[^1];
                var random = new Random(0);
                var destination = new Item?[MaxTake];
                int taken;
                int drained = 0;
                while ((taken = take(random, destination)) > 0)
                {
                    last.Taken(destination, taken);
                    drained += taken;
                }

                Assert.Equal(left, drained);
                Assert.Equal(0, count());
                Assert.True(isEmpty());
                checkInvariants();

                // Nothing is taken twice (Taken checks that), so equal totals mean that nothing was lost either.
                for (int producer = 0; producer < producers; producer++)
                {
                    long total = takers.Sum(t => t.Total[producer]);
                    if (clears)
                    {
                        Assert.InRange(total, 0, added[producer]);
                    }
                    else
                    {
                        Assert.Equal(added[producer], total);
                    }
                }

                Assert.True(observations > 0, "No observation finished.");
                output.WriteLine($"{added.Sum():N0} items; {drained} left at the end; {observations:N0} observations.");
            },
            hooks: hooks,
            until: () => Volatile.Read(ref observations) > 0);
    }

    private static long SequenceOf(Item? item) => item?.Sequence ?? -1;

    /// <summary>An item: who added it, its place in that producer's sequence (from 1), and how often it was taken.</summary>
    private sealed class Item(int producer, long sequence)
    {
        public readonly int Producer = producer;
        public readonly long Sequence = sequence;
        public int TimesTaken;

        public override string ToString() => $"item {Sequence} of producer {Producer}";
    }

    /// <summary>One thread's view of the items: what it has taken, peeked and copied, each checked as it comes.</summary>
    private sealed class ItemChecks(int producers, bool firstInFirstOut)
    {
        private readonly long[] _lastTaken = new long[producers];
        private readonly long[] _lastPeeked = new long[producers];
        private readonly long[] _lastInSnapshot = new long[producers];

        /// <summary>The items taken, by producer.</summary>
        public long[] Total { get; } = new long[producers];

        public void Taken(Item?[] items, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Item item = items[i] ?? throw new InvalidOperationException("A null item was taken.");
                if (Interlocked.Increment(ref item.TimesTaken) != 1)
                {
                    throw new InvalidOperationException($"{item} was taken twice.");
                }

                if (firstInFirstOut && item.Sequence <= _lastTaken[item.Producer])
                {
                    throw new InvalidOperationException($"{item} was taken after item {_lastTaken[item.Producer]}.");
                }

                _lastTaken[item.Producer] = item.Sequence;
                Total[item.Producer]++;
                items[i] = null;
            }
        }

        /// <summary>Checks one peek. The front of a queue only moves on, so a thread never sees an earlier item later.</summary>
        public void Peek(bool found, Item? item)
        {
            if (found != item is not null)
            {
                throw new InvalidOperationException($"TryPeek returned {found} with {item?.ToString() ?? "null"}.");
            }

            if (item is null || !firstInFirstOut)
            {
                return;
            }

            if (item.Sequence < _lastPeeked[item.Producer])
            {
                throw new InvalidOperationException($"TryPeek returned {item} after item {_lastPeeked[item.Producer]}.");
            }

            _lastPeeked[item.Producer] = item.Sequence;
        }

        /// <summary>Checks a copy: no null, and each producer's items in the collection's order, which rules out repeats.</summary>
        public void Snapshot(IEnumerable<Item?> items, string member)
        {
            Array.Fill(_lastInSnapshot, firstInFirstOut ? 0 : long.MaxValue);
            foreach (Item? item in items)
            {
                if (item is null)
                {
                    throw new InvalidOperationException($"{member} returned a null item.");
                }

                long last = _lastInSnapshot[item.Producer];
                if (firstInFirstOut ? item.Sequence <= last : item.Sequence >= last)
                {
                    throw new InvalidOperationException($"{member} returned {item} after item {last}.");
                }

                _lastInSnapshot[item.Producer] = item.Sequence;
            }
        }

        public void NoNulls(IEnumerable<Item?> items, string member)
        {
            if (items.Contains(null))
            {
                throw new InvalidOperationException($"{member} returned a null item.");
            }
        }
    }

    // ---- Hash types ----

    private const int Writers = 4;
    private const int Observers = 2;

    /// <summary>Keys 1 to this are added and removed by every writer.</summary>
    private const int SharedKeys = 2_000;

    /// <summary>Keys −1 to −this are there from the start and never removed.</summary>
    private const int StableKeys = 200;

    /// <summary>How many keys of its own each writer keeps. It adds new ones all the time, so the table keeps being copied.</summary>
    private const int OwnKeys = 200;

    /// <summary>The copy an observer makes besides reading through the set's or dictionary's own members.</summary>
    public enum LinqCopy
    {
        None,
        ToList,
        NewList,
        OrderBy,
    }

    public static TheoryData<LinqCopy, bool, bool> SetCases() => new()
    {
        // copy, hooks, clears
        { LinqCopy.None, false, false },
        { LinqCopy.None, true, false },
        { LinqCopy.None, false, true },
        { LinqCopy.ToList, false, false },
        { LinqCopy.NewList, false, false },
        { LinqCopy.OrderBy, false, false },
    };

    [Theory]
    [MemberData(nameof(SetCases))]
    public void HashSet_MixedWorkload_FindsStableItems_AndNeverReturnsOneThatWasNotAdded(LinqCopy copy, bool hooks, bool clears)
    {
        var set = new LockFreeHashSet<Key>();
        Key[] stable = [.. Enumerable.Range(1, StableKeys).Select(i => Key.ToAdd(-i))];
        foreach (Key key in stable)
        {
            Assert.True(set.Add(key));
        }

        int[] net = new int[SharedKeys + 1];
        var own = new Queue<int>[Writers];
        long copies = 0;

        StressRunner.Run(
            output,
            $"Hash set mix, copy {copy}{(clears ? ", clears" : "")}",
            Writers + Observers + (clears ? 1 : 0),
            worker =>
            {
                Random random = worker.Random;
                if (worker.Index < Writers)
                {
                    Queue<int> mine = own[worker.Index] = new Queue<int>();
                    int fresh = SharedKeys + 1 + worker.Index;
                    while (worker.KeepRunning)
                    {
                        int id = random.Next(1, SharedKeys + 1);
                        switch (random.Next(6))
                        {
                            case 0 or 1:
                                if (set.Add(Key.ToAdd(id)))
                                {
                                    Interlocked.Increment(ref net[id]);
                                }

                                break;
                            case 2 or 3:
                                if (set.Remove(Key.ToFind(id)))
                                {
                                    Interlocked.Decrement(ref net[id]);
                                }

                                break;
                            case 4:
                                if (set.TryGetValue(Key.ToFind(id), out Key? actual) ? actual is not { Offered: true } || actual.Id != id : actual is not null)
                                {
                                    throw new InvalidOperationException($"TryGetValue returned {actual?.ToString() ?? "null"} for key {id}.");
                                }

                                break;
                            default:
                                // Keys no other thread writes: every answer is known, unless Clear runs.
                                Require(set.Add(Key.ToAdd(fresh)) || clears, "Add found a new item already present");
                                Require(set.Contains(Key.ToFind(fresh)) || clears, "Contains missed an item just added");
                                mine.Enqueue(fresh);
                                fresh += Writers;
                                if (mine.Count > OwnKeys)
                                {
                                    int oldest = mine.Dequeue();
                                    Require(set.Remove(Key.ToFind(oldest)) || clears, "Remove missed an item that was present");
                                    Require(!set.Contains(Key.ToFind(oldest)), "Contains found an item just removed");
                                }

                                break;
                        }
                    }
                }
                else if (worker.Index < Writers + Observers)
                {
                    var buffer = new Key?[100_000];
                    while (worker.KeepRunning)
                    {
                        switch (random.Next(copy == LinqCopy.None ? 6 : 12))
                        {
                            case 0:
                                CheckKeys(set.ToArray(), "ToArray()", stable, clears);
                                break;
                            case 1:
                                CheckKeys(Enumerate(set), "Enumeration", stable, clears);
                                break;
                            case 2:
                                Array.Clear(buffer);
                                set.CopyTo(buffer!, 0);
                                CheckKeys(buffer.Take(Math.Max(0, Array.IndexOf(buffer, null))), "CopyTo()", stable, clears);
                                break;
                            case 3:
                                Require(set.Count >= 0, "Count was negative");
                                _ = set.IsEmpty;
                                break;
                            case 4 when !clears:
                                Require(set.Overlaps(stable), "Overlaps() was false for stable items");
                                Require(set.IsSupersetOf(stable), "IsSupersetOf() was false for stable items");
                                Require(set.IsProperSupersetOf(stable[1..]), "IsProperSupersetOf() was false for stable items");
                                Require(!set.IsSubsetOf(stable[1..]), "IsSubsetOf() missed a stable item");
                                Require(!set.IsProperSubsetOf(stable[1..]), "IsProperSubsetOf() missed a stable item");
                                Require(!set.SetEquals(stable[1..]), "SetEquals() missed a stable item");
                                break;
                            case 5 when !clears:
                                foreach (Key key in stable)
                                {
                                    Require(set.TryGetValue(Key.ToFind(key.Id), out Key? actual) && ReferenceEquals(key, actual), "TryGetValue missed a stable item");
                                }

                                break;
                            case > 5:
                                CheckKeys(
                                    copy switch
                                    {
                                        LinqCopy.ToList => set.ToList(),
                                        LinqCopy.NewList => new List<Key>(set),
                                        _ => set.OrderBy(key => key?.Id ?? 0),
                                    },
                                    $"The copy {copy}",
                                    stable,
                                    clears);
                                Interlocked.Increment(ref copies);
                                break;
                        }
                    }
                }
                else
                {
                    while (worker.KeepRunning)
                    {
                        set.Clear();
                        Thread.Sleep(1);
                    }
                }
            },
            () =>
            {
                set.CheckInvariants();
                Key[] items = set.ToArray();
                CheckKeys(items, "ToArray() at rest", stable, clears);
                Assert.Equal(items.Length, set.Count);
                Assert.Equal(items.Length == 0, set.IsEmpty);
                Assert.True(set.IsSupersetOf(items));
                if (!clears)
                {
                    var present = items.Select(key => key.Id).ToHashSet();
                    for (int id = 1; id <= SharedKeys; id++)
                    {
                        Assert.InRange(net[id], 0, 1);
                        Assert.Equal(net[id] == 1, present.Contains(id));
                    }

                    Assert.Equal(StableKeys + net.Sum() + own.Sum(o => o.Count), items.Length);
                    Assert.All(own.SelectMany(o => o), id => Assert.Contains(id, present));
                }

                output.WriteLine($"{items.Length:N0} items at the end; {copies:N0} copies.");
            },
            hooks: hooks);
    }

    public static TheoryData<LinqCopy, bool, bool> DictionaryCases() => new()
    {
        // copy, hooks, clears
        { LinqCopy.None, false, false },
        { LinqCopy.None, true, false },
        { LinqCopy.None, false, true },

        // Only ToList(): whether OrderBy() and new List<T>(dictionary) must work while others write isn't decided.
        // ConcurrentDictionary has the same hazard there: LINQ reads ICollection<T>.Count, then calls CopyTo, and
        // the dictionary can change in between.
        { LinqCopy.ToList, false, false },
    };

    /// <summary>Values of 4 bytes, which the dictionary packs into its entries.</summary>
    [Theory]
    [MemberData(nameof(DictionaryCases))]
    public void Dictionary_WithPackedValues_MixedWorkload_FindsStableKeys_AndKeepsEachKeysValue(LinqCopy copy, bool hooks, bool clears)
    {
        Assert.True(LockFreeDictionary<Key, int>.PacksValues);
        RunDictionaryMix("packed", copy, hooks, clears, (id, version) => (id << 4) | (version & 15), value => value >> 4);
    }

    /// <summary>Reference values, which the dictionary keeps in state objects.</summary>
    [Theory]
    [MemberData(nameof(DictionaryCases))]
    public void Dictionary_WithBoxedValues_MixedWorkload_FindsStableKeys_AndKeepsEachKeysValue(LinqCopy copy, bool hooks, bool clears)
    {
        Assert.False(LockFreeDictionary<Key, Value>.PacksValues);
        RunDictionaryMix("boxed", copy, hooks, clears, (id, version) => new Value(id, version), value => value?.Id ?? 0);
    }

    /// <summary>
    /// Runs the mix on a dictionary. Every value names its key's number, which is never 0, so a default value, or
    /// another key's, shows up in whatever returned it.
    /// </summary>
    private void RunDictionaryMix<TValue>(string name, LinqCopy copy, bool hooks, bool clears, Func<int, int, TValue> make, Func<TValue?, int> idOf)
    {
        var dictionary = new LockFreeDictionary<Key, TValue>();
        Key[] stable = [.. Enumerable.Range(1, StableKeys).Select(i => Key.ToAdd(-i))];
        foreach (Key key in stable)
        {
            Assert.True(dictionary.TryAdd(key, make(key.Id, 0)));
        }

        int[] net = new int[SharedKeys + 1];
        var own = new Queue<int>[Writers];
        long copies = 0;

        void CheckValue(int id, TValue? value, string member) =>
            Require(idOf(value) == id, $"{member} returned the value of key {idOf(value)} for key {id}");

        void CheckPairs(IEnumerable<KeyValuePair<Key, TValue>> pairs, string member)
        {
            KeyValuePair<Key, TValue>[] all = [.. pairs.Select(pair => pair)];
            CheckKeys(all.Select(pair => pair.Key), member, stable, clears);
            foreach (KeyValuePair<Key, TValue> pair in all)
            {
                CheckValue(pair.Key.Id, pair.Value, member);
            }
        }

        void WriteOwnKeys(Random random, Queue<int> mine, int id)
        {
            // Keys no other thread writes: every answer is known, unless Clear runs.
            TValue first = make(id, 1);
            TValue result = first;
            switch (random.Next(5))
            {
                case 0:
                    Require(dictionary.TryAdd(Key.ToAdd(id), first) || clears, "TryAdd found a new key already present");
                    break;
                case 1:
                    result = dictionary.GetOrAdd(Key.ToAdd(id), first);
                    break;
                case 2:
                    result = dictionary.GetOrAdd(Key.ToAdd(id), key => make(key.Id, 1));
                    break;
                case 3:
                    result = dictionary.AddOrUpdate(Key.ToAdd(id), key => make(key.Id, 1), (key, _) => make(key.Id, 2));
                    break;
                default:
                    dictionary[Key.ToAdd(id)] = first;
                    break;
            }

            CheckValue(id, result, "Adding");
            TValue updated = dictionary.AddOrUpdate(Key.ToAdd(id), key => make(key.Id, 1), (key, _) => make(key.Id, 2));
            CheckValue(id, updated, "AddOrUpdate");
            Require(dictionary.TryUpdate(Key.ToFind(id), make(id, 3), updated) || clears, "TryUpdate didn't find the value just written");
            Require(dictionary.ContainsKey(Key.ToFind(id)) || clears, "ContainsKey missed a key just added");
            mine.Enqueue(id);
            if (mine.Count <= OwnKeys)
            {
                return;
            }

            int oldest = mine.Dequeue();
            if (random.Next(2) == 0)
            {
                bool removed = dictionary.TryRemove(Key.ToFind(oldest), out TValue? value);
                Require(removed || clears, "TryRemove missed a key that was present");
                CheckValue(removed ? oldest : 0, value, "TryRemove");
            }
            else if (dictionary.TryGetValue(Key.ToFind(oldest), out TValue? value))
            {
                CheckValue(oldest, value, "TryGetValue");
                Require(dictionary.TryRemove(KeyValuePair.Create(Key.ToFind(oldest), value)) || clears, "TryRemove(pair) missed a pair that was present");
            }
            else
            {
                Require(clears, "TryGetValue missed a key that was present");
            }

            Require(!dictionary.ContainsKey(Key.ToFind(oldest)), "ContainsKey found a key just removed");
        }

        StressRunner.Run(
            output,
            $"Dictionary mix, {name} values, copy {copy}{(clears ? ", clears" : "")}",
            Writers + Observers + (clears ? 1 : 0),
            worker =>
            {
                Random random = worker.Random;
                if (worker.Index < Writers)
                {
                    Queue<int> mine = own[worker.Index] = new Queue<int>();
                    int fresh = SharedKeys + 1 + worker.Index;
                    while (worker.KeepRunning)
                    {
                        int id = random.Next(1, SharedKeys + 1);
                        int version = random.Next(16);
                        switch (random.Next(7))
                        {
                            case 0 or 1:
                                if (dictionary.TryAdd(Key.ToAdd(id), make(id, version)))
                                {
                                    Interlocked.Increment(ref net[id]);
                                }

                                break;
                            case 2 or 3:
                                if (dictionary.TryRemove(Key.ToFind(id), out TValue? removed))
                                {
                                    Interlocked.Decrement(ref net[id]);
                                    CheckValue(id, removed, "TryRemove");
                                }

                                break;
                            case 4:
                                if (dictionary.TryGetValue(Key.ToFind(id), out TValue? current))
                                {
                                    CheckValue(id, current, "TryGetValue");
                                    dictionary.TryUpdate(Key.ToFind(id), make(id, version), current);
                                }

                                break;
                            case 5:
                                if (!clears)
                                {
                                    int stableId = -random.Next(1, StableKeys + 1);
                                    dictionary[Key.ToFind(stableId)] = make(stableId, version);
                                }

                                break;
                            default:
                                WriteOwnKeys(random, mine, fresh);
                                fresh += Writers;
                                break;
                        }
                    }
                }
                else if (worker.Index < Writers + Observers)
                {
                    while (worker.KeepRunning)
                    {
                        switch (random.Next(copy == LinqCopy.None ? 6 : 12))
                        {
                            case 0:
                                CheckPairs(dictionary.ToArray(), "ToArray()");
                                break;
                            case 1:
                                CheckPairs(Enumerate(dictionary), "Enumeration");
                                break;
                            case 2:
                                CheckKeys(dictionary.Keys, "Keys", stable, clears);
                                break;
                            case 3:
                                Require(dictionary.Values.All(value => idOf(value) != 0), "Values held a default value");
                                break;
                            case 4:
                                Require(dictionary.Count >= 0, "Count was negative");
                                _ = dictionary.IsEmpty;
                                break;
                            case 5 when !clears:
                                foreach (Key key in stable)
                                {
                                    CheckValue(key.Id, dictionary[Key.ToFind(key.Id)], "The indexer");
                                }

                                break;
                            case > 5:
                                CheckPairs(dictionary.ToList(), "ToList()");
                                Interlocked.Increment(ref copies);
                                break;
                        }
                    }
                }
                else
                {
                    while (worker.KeepRunning)
                    {
                        dictionary.Clear();
                        Thread.Sleep(1);
                    }
                }
            },
            () =>
            {
                dictionary.CheckInvariants();
                KeyValuePair<Key, TValue>[] pairs = dictionary.ToArray();
                CheckPairs(pairs, "ToArray() at rest");
                Assert.Equal(pairs.Length, dictionary.Count);
                Assert.Equal(pairs.Length == 0, dictionary.IsEmpty);
                Assert.All(pairs, pair => Assert.Equal(pair.Value, dictionary[pair.Key]));
                if (!clears)
                {
                    var present = pairs.Select(pair => pair.Key.Id).ToHashSet();
                    for (int id = 1; id <= SharedKeys; id++)
                    {
                        Assert.InRange(net[id], 0, 1);
                        Assert.Equal(net[id] == 1, present.Contains(id));
                    }

                    Assert.Equal(StableKeys + net.Sum() + own.Sum(o => o.Count), pairs.Length);
                    Assert.All(own.SelectMany(o => o), id => Assert.Contains(id, present));
                }

                output.WriteLine($"{pairs.Length:N0} keys at the end; {copies:N0} copies.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// Checks a copy of a hash type's keys: none null, none that was only ever looked for, none twice, and every
    /// stable one, unless the run clears.
    /// </summary>
    private static void CheckKeys(IEnumerable<Key?> keys, string member, Key[] stable, bool clears)
    {
        var seen = new HashSet<Key>();
        foreach (Key? key in keys)
        {
            if (key is null)
            {
                throw new InvalidOperationException($"{member} returned a null key.");
            }

            Require(key.Offered, $"{member} returned {key}, which was never added");
            Require(seen.Add(key), $"{member} returned {key} twice");
        }

        if (!clears)
        {
            foreach (Key key in stable)
            {
                Require(seen.Contains(key), $"{member} missed {key}, which was there all along");
            }
        }
    }

    /// <summary>The items <c>foreach</c> gives, copied one by one: nothing here asks for a count first.</summary>
    private static List<Key?> Enumerate(LockFreeHashSet<Key> set)
    {
        var items = new List<Key?>();
        foreach (Key item in set)
        {
            items.Add(item);
        }

        return items;
    }

    private static List<KeyValuePair<Key, TValue>> Enumerate<TValue>(LockFreeDictionary<Key, TValue> dictionary)
    {
        var pairs = new List<KeyValuePair<Key, TValue>>();
        foreach (KeyValuePair<Key, TValue> pair in dictionary)
        {
            pairs.Add(pair);
        }

        return pairs;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message + ".");
        }
    }

    /// <summary>A key, equal to any other with its number. Only one made to be added may ever come back out.</summary>
    private sealed class Key : IEquatable<Key>
    {
        private Key(int id, bool offered)
        {
            Id = id;
            Offered = offered;
        }

        public int Id { get; }

        public bool Offered { get; }

        public static Key ToAdd(int id) => new(id, offered: true);

        public static Key ToFind(int id) => new(id, offered: false);

        public bool Equals(Key? other) => other is not null && other.Id == Id;

        public override bool Equals(object? obj) => Equals(obj as Key);

        public override int GetHashCode() => Id;

        public override string ToString() => $"key {Id}";
    }

    /// <summary>A dictionary value that names its key.</summary>
    private sealed class Value(int id, int version)
    {
        public int Id => id;

        public override string ToString() => $"version {version} of key {id}";
    }
}
