using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// What <c>Count</c> and <c>IsEmpty</c> of the hash types may say while others write. They read a counter that is
/// spread over many cells, one cell after another, so a reader that loses its processor halfway adds up old cells and
/// new ones. <c>IsEmpty</c> must still never be true while the collection holds an item all along, and <c>Count</c>
/// must stay within what the table can hold.
/// </summary>
public class LockFreeCountTests(ITestOutputHelper output)
{
    /// <summary>The key that is present throughout.</summary>
    private const int Stable = 1;

    /// <summary>The key that comes and goes.</summary>
    private const int Other = 2;

    /// <summary>How often <see cref="Other"/> comes and goes each time the reader is interrupted.</summary>
    private const int Rounds = 1_000;

    public enum HashType
    {
        Set,
        PackedDictionary,
        BoxedDictionary,
    }

    /// <summary>
    /// Each hash type, with the additions counted in the first of the counter's cells and the removals in the second, so
    /// that a reader between them sees only removals; and the other way round.
    /// </summary>
    public static TheoryData<HashType, bool> Cases()
    {
        var data = new TheoryData<HashType, bool>();
        foreach (HashType type in Enum.GetValues<HashType>())
        {
            data.Add(type, true);
            data.Add(type, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsEmpty_IsFalse_WhenAnItemIsPresentThroughout(HashType type, bool addsFirst)
    {
        if (CannotInterrupt())
        {
            return;
        }

        IKeys keys = Create(type);
        long empty = 0;
        Interrupted(keys, addsFirst, () => empty += keys.IsEmpty ? 1 : 0);
        Assert.Equal(0, empty);
        Assert.False(keys.IsEmpty);
        keys.Remove(Stable);
        Assert.True(keys.IsEmpty);
        keys.CheckInvariants();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Count_StaysWithinTheTable_AndIsNot0_WhenAnItemIsPresentThroughout(HashType type, bool addsFirst)
    {
        if (CannotInterrupt())
        {
            return;
        }

        IKeys keys = Create(type);
        int count = -1;
        Interrupted(keys, addsFirst, () => count = keys.Count);
        output.WriteLine($"Count was {count}, for 1 or 2 items in a table of {keys.TableLength} slots.");
        Assert.InRange(count, 1, keys.TableLength);
        Assert.Equal(1, keys.Count);
        keys.CheckInvariants();
    }

    /// <summary>
    /// A write that is held up between its steps mustn't upset the count of other keys. If a key were live before it was
    /// counted, another thread could remove it meanwhile, and that removal would cancel out some other key: one that is
    /// present, and whose add returned long ago.
    /// </summary>
    [Theory]
    [InlineData(HashType.Set, false)]
    [InlineData(HashType.Set, true)]
    [InlineData(HashType.PackedDictionary, false)]
    [InlineData(HashType.PackedDictionary, true)]
    [InlineData(HashType.BoxedDictionary, false)]
    [InlineData(HashType.BoxedDictionary, true)]
    public void AKeyIsCountedBeforeItIsPresent_SoAWriteHeldUpHidesNoOtherKey(HashType type, bool addAgain)
    {
        if (CannotInterrupt())
        {
            return;
        }

        const int HeldUp = 3;
        IKeys keys = Create(type);
        if (addAgain)
        {
            keys.Add(HeldUp);
            keys.Remove(HeldUp);
        }

        keys.Remove(Stable);
        Assert.True(keys.IsEmpty);
        var wrong = new List<string>();
        Interrupt(
            () =>
            {
                keys.Add(Other);
                keys.Remove(HeldUp);
                if (keys.IsEmpty || keys.Count == 0)
                {
                    wrong.Add($"IsEmpty was {keys.IsEmpty} and Count {keys.Count} with a key present.");
                }

                keys.Remove(Other);
            },
            () => keys.Add(HeldUp));
        Assert.Empty(wrong);
        keys.CheckInvariants();
    }

    /// <summary>A copy makes room for <c>Count</c> items first, so a wild count would take memory to match.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Copies_DoNotAllocateForAWildCount(HashType type, bool addsFirst)
    {
        if (CannotInterrupt())
        {
            return;
        }

        IKeys keys = Create(type);
        foreach ((string name, Action copy) in keys.Copies())
        {
            copy();     // whatever a first call allocates
            long bytes = 0;
            Interrupted(keys, addsFirst, () => bytes = -GC.GetAllocatedBytesForCurrentThread(), copy, () => bytes += GC.GetAllocatedBytesForCurrentThread(), n => bytes -= n);
            output.WriteLine($"{name} allocated {bytes:N0} bytes.");
            Assert.InRange(bytes, 1, 1_000);
        }
    }

    /// <summary>
    /// The same without hooks, so in Release too: many writers, more threads than processors, and one item that nobody
    /// removes.
    /// </summary>
    [Theory]
    [InlineData(HashType.Set)]
    [InlineData(HashType.PackedDictionary)]
    [InlineData(HashType.BoxedDictionary)]
    public void ManyWriters_IsEmptyIsNeverTrue_AndCountStaysWithinTheTable(HashType type)
    {
        const int Keys = 2_000;
        const int Observers = 4;
        IKeys keys = Create(type);
        long looks = 0;
        long empty = 0;
        long zero = 0;
        int largest = 0;
        StressRunner.Run(
            output,
            $"{type}, Count and IsEmpty under many writers",
            Observers + (2 * Environment.ProcessorCount),
            worker =>
            {
                Random random = worker.Random;
                long mine = 0;
                while (worker.KeepRunning)
                {
                    if (worker.Index >= Observers)
                    {
                        int key = random.Next(Other, Keys);
                        if (worker.Index % 2 == 0)
                        {
                            keys.Add(key);
                        }
                        else
                        {
                            keys.Remove(key);
                        }

                        continue;
                    }

                    mine++;
                    if (keys.IsEmpty)
                    {
                        Interlocked.Increment(ref empty);
                    }

                    int count = keys.Count;
                    if (count == 0)
                    {
                        Interlocked.Increment(ref zero);
                    }

                    if (count > Volatile.Read(ref largest))
                    {
                        Volatile.Write(ref largest, count);
                    }
                }

                Interlocked.Add(ref looks, mine);
            },
            () =>
            {
                output.WriteLine($"{looks:N0} looks: IsEmpty was true {empty:N0} times and Count was 0 {zero:N0} times. The largest Count was {largest:N0}, for at most {Keys:N0} items in a table that ended with {keys.TableLength:N0} slots.");
                Assert.Equal(0, empty);
                Assert.Equal(0, zero);

                // A table never gets smaller, and while it is copied its keys may be in the next one too.
                Assert.InRange(largest, 1, 4L * keys.TableLength);
                keys.CheckInvariants();
            },
            TimeSpan.FromSeconds(1));
    }

    // ---- The counter itself ----

    /// <summary>
    /// The bound holds whatever happens between two reads: it is never less than the value the counter had at one instant
    /// during the call. The sum isn't: this is why there are two.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StripedCounter_UpperBound_IsNeverBelowTheValue(bool addsFirst)
    {
        if (CannotInterrupt())
        {
            return;
        }

        var counter = new StripedCounter();
        counter.Add(7);
        Spread(() => counter.Increment(), () => counter.Increment());
        Assert.True(counter.CellsInUse > 1);
        long value = counter.Sum();
        Assert.Equal(value, counter.UpperBound());

        long bound = 0;
        long sum = 0;
        Interrupt(
            () =>
            {
                for (int i = 0; i < Rounds; i++)
                {
                    On(addsFirst ? 0 : 1, counter.Increment);
                    On(addsFirst ? 1 : 0, counter.Decrement);
                }
            },
            () =>
            {
                bound = counter.UpperBound();
                sum = counter.Sum();
            });
        output.WriteLine($"The value was {value} or {value + 1} throughout; the bound was {bound} and the sum {sum}.");
        Assert.True(bound >= value);
        Assert.Equal(value, counter.Sum());
        Assert.Equal(value, counter.UpperBound());
    }

    // ---- Helpers ----

    /// <summary>
    /// Whether the tests that interrupt a reader can't run: the hooks are compiled out, or the machine has one processor,
    /// and so a counter only one cell.
    /// </summary>
    private bool CannotInterrupt()
    {
        if (ConcurrencyHooks.IsCompiledIn && StripedCounter.MaxCells > 1)
        {
            return false;
        }

        output.WriteLine("This test interrupts a reader with a hook that only Debug builds have, and needs a counter with two cells. Here it checks nothing.");
        return true;
    }

    private static void Interrupted(IKeys keys, bool addsFirst, Action read) =>
        Interrupted(keys, addsFirst, static () => { }, read, static () => { }, static _ => { });

    /// <summary>
    /// Reads while, at each step of the read, another key comes and goes <see cref="Rounds"/> times. The number of keys
    /// never changes by more than one.
    /// </summary>
    private static void Interrupted(IKeys keys, bool addsFirst, Action before, Action read, Action after, Action<long> allocated)
    {
        Interrupt(
            () =>
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < Rounds; i++)
                {
                    On(addsFirst ? 0 : 1, () => keys.Add(Other));
                    On(addsFirst ? 1 : 0, () => keys.Remove(Other));
                }

                allocated(GC.GetAllocatedBytesForCurrentThread() - bytes);
            },
            () =>
            {
                before();
                read();
                after();
            });
    }

    /// <summary>Runs <paramref name="body"/> with <paramref name="interruption"/> at each of its hook points.</summary>
    private static void Interrupt(Action interruption, Action body)
    {
        bool inside = false;
        int times = 0;
        ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
        {
            if (!inside)
            {
                inside = true;
                times++;
                interruption();
                inside = false;
            }
        });
        try
        {
            body();
        }
        finally
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
        }

        Assert.True(times > 1, "It was never interrupted between two of the counter's cells.");
    }

    /// <summary>Makes two writes collide, so that the counter starts to use its cells.</summary>
    private static void Spread(Action write, Action other)
    {
        ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
            other();
        });
        try
        {
            write();
        }
        finally
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(null);
        }
    }

    private static void On(int processor, Action write)
    {
        ConcurrencyHooks.PretendProcessorOnCurrentThread(processor);
        try
        {
            write();
        }
        finally
        {
            ConcurrencyHooks.PretendProcessorOnCurrentThread(null);
        }
    }

    /// <summary>A collection that holds <see cref="Stable"/>, whose counter uses its cells.</summary>
    private static IKeys Create(HashType type)
    {
        IKeys keys = type switch
        {
            HashType.Set => new SetKeys(),
            HashType.PackedDictionary => new DictionaryKeys<int>(1),
            _ => new DictionaryKeys<string>("one"),
        };
        keys.Add(Stable);
        if (ConcurrencyHooks.IsCompiledIn)
        {
            // Another key comes or goes at every step of a write, the one between the counter's two steps included.
            bool present = false;
            Interrupt(
                () =>
                {
                    present = !present;
                    if (present)
                    {
                        keys.Add(Other);
                    }
                    else
                    {
                        keys.Remove(Other);
                    }
                },
                () =>
                {
                    keys.Remove(Stable);
                    keys.Add(Stable);
                });
            keys.Remove(Other);
        }

        Assert.Equal(1, keys.Count);
        return keys;
    }

    private interface IKeys
    {
        int Count { get; }

        bool IsEmpty { get; }

        int TableLength { get; }

        void Add(int key);

        void Remove(int key);

        IEnumerable<(string Name, Action Copy)> Copies();

        void CheckInvariants();
    }

    private sealed class SetKeys : IKeys
    {
        private readonly LockFreeHashSet<int> _set = [];

        public int Count => _set.Count;

        public bool IsEmpty => _set.IsEmpty;

        public int TableLength => _set.ProbeStatistics().Length;

        public void Add(int key) => _set.Add(key);

        public void Remove(int key) => _set.Remove(key);

        public IEnumerable<(string Name, Action Copy)> Copies() => [("ToArray()", () => _set.ToArray())];

        public void CheckInvariants() => _set.CheckInvariants();
    }

    private sealed class DictionaryKeys<TValue>(TValue value) : IKeys
    {
        private readonly LockFreeDictionary<int, TValue> _dictionary = [];

        public int Count => _dictionary.Count;

        public bool IsEmpty => _dictionary.IsEmpty;

        public int TableLength => _dictionary.ProbeStatistics().Length;

        public void Add(int key) => _dictionary.TryAdd(key, value);

        public void Remove(int key) => _dictionary.TryRemove(key, out _);

        public IEnumerable<(string Name, Action Copy)> Copies() =>
        [
            ("ToArray()", () => _dictionary.ToArray()),
            ("Keys", () => _ = _dictionary.Keys),
            ("Values", () => _ = _dictionary.Values),
        ];

        public void CheckInvariants() => _dictionary.CheckInvariants();
    }
}
