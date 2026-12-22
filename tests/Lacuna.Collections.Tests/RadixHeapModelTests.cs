using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the radix heap and a simple list-based model with the same random operations, comparing
/// results and checking the structural invariants as it goes. The model dequeues the lowest priority,
/// breaking ties by insertion order, which is what the heap promises.
/// </summary>
public class RadixHeapModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234, 98765];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_UInt64_MatchModel(int seed) => Run<ulong>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_UInt32_MatchModel(int seed) => Run<uint>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Byte_MatchModel(int seed) => Run<byte>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Int32_MatchModel(int seed) => Run<int>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Int64_MatchModel(int seed) => Run<long>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_SByte_MatchModel(int seed) => Run<sbyte>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_UInt128_MatchModel(int seed) => Run<UInt128>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Int128_MatchModel(int seed) => Run<Int128>(seed);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_NUInt_MatchModel(int seed) => Run<nuint>(seed);

    private static void Run<TPriority>(int seed)
        where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
    {
        var random = new Random(seed);
        var queue = new RadixHeap<int, TPriority>();
        var model = new Model<TPriority>();
        var dead = new List<PriorityQueueHandle>();
        int nextElement = 0;

        for (int step = 0; step < 20_000; step++)
        {
            switch (random.Next(20))
            {
                case 0 or 1 or 2 or 3 or 4:
                {
                    TPriority priority = NextPriority(random, model.Floor);
                    int element = nextElement++;
                    PriorityQueueHandle handle = queue.Enqueue(element, priority);
                    Assert.False(handle.IsDefault);
                    model.Add(handle, element, priority);
                    break;
                }

                case 5 or 6:
                {
                    bool any = model.Count > 0;
                    Assert.Equal(any, queue.TryDequeue(out int element, out TPriority? priority));
                    if (any)
                    {
                        Entry<TPriority> expected = model.RemoveMin();
                        Assert.Equal(expected.Element, element);
                        Assert.Equal(expected.Priority, priority);
                        dead.Add(expected.Handle);
                    }

                    break;
                }

                case 7:
                {
                    bool any = model.Count > 0;
                    Assert.Equal(any, queue.TryPeek(out int element, out TPriority? priority));
                    if (any)
                    {
                        Entry<TPriority> expected = model.Min();
                        Assert.Equal(expected.Element, element);
                        Assert.Equal(expected.Priority, priority);
                        Assert.Equal(expected.Element, queue.Peek());
                        Assert.True(queue.TryPeekHandle(out PriorityQueueHandle peeked));
                        Assert.Equal(peeked, queue.PeekHandle());
                        Assert.Equal(expected.Element, queue.GetElement(peeked));
                        if (!expected.Handle.IsDefault)
                        {
                            Assert.Equal(expected.Handle, peeked);
                        }
                    }
                    else
                    {
                        Assert.False(queue.TryPeekHandle(out PriorityQueueHandle peeked));
                        Assert.True(peeked.IsDefault);
                    }

                    break;
                }

                case 8 when model.TryPickWithHandle(random, out Entry<TPriority>? entry):
                {
                    TPriority priority = NextPriority(random, model.Floor);
                    queue.UpdatePriority(entry.Handle, priority);
                    model.Update(entry, priority);
                    break;
                }

                case 9 or 10 when model.TryPickWithHandle(random, out Entry<TPriority>? entry):
                {
                    // Candidates both below and above the current priority.
                    TPriority priority = random.Next(4) == 0 ? NextPriority(random, model.Floor) : Between(random, model.Floor, entry.Priority);
                    bool lower = priority < entry.Priority;
                    Assert.Equal(lower, queue.TryDecreasePriority(entry.Handle, priority));
                    if (lower)
                    {
                        model.Update(entry, priority);
                    }

                    Assert.Equal(entry.Priority, queue.GetPriority(entry.Handle));
                    break;
                }

                case 11 when model.TryPickWithHandle(random, out Entry<TPriority>? entry):
                {
                    Assert.True(queue.Contains(entry.Handle));
                    Assert.Equal(entry.Element, queue.GetElement(entry.Handle));
                    Assert.True(queue.Remove(entry.Handle, out int element, out TPriority? priority));
                    Assert.Equal(entry.Element, element);
                    Assert.Equal(entry.Priority, priority);
                    model.Remove(entry);
                    dead.Add(entry.Handle);
                    break;
                }

                case 12 when dead.Count > 0:
                {
                    PriorityQueueHandle handle = dead[random.Next(dead.Count)];
                    Assert.False(queue.Contains(handle));
                    Assert.False(queue.TryGetPriority(handle, out _));
                    Assert.False(queue.Remove(handle));
                    Assert.Throws<ArgumentException>("handle", () => queue.GetPriority(handle));
                    Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(handle, model.Floor));
                    break;
                }

                case 13:
                {
                    TPriority priority = NextPriority(random, model.Floor);
                    int element = nextElement++;
                    model.Add(default, element, priority);
                    Entry<TPriority> expected = model.RemoveMin();
                    Assert.Equal(expected.Element, queue.EnqueueDequeue(element, priority));
                    if (expected.Element != element)
                    {
                        dead.Add(expected.Handle);
                    }

                    break;
                }

                case 14:
                {
                    TPriority priority = NextPriority(random, model.Floor);
                    int element = nextElement++;
                    if (model.Count == 0)
                    {
                        Assert.Throws<InvalidOperationException>(() => queue.DequeueEnqueue(element, priority));
                    }
                    else if (priority < model.Min().Priority)
                    {
                        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.DequeueEnqueue(element, priority));
                    }
                    else
                    {
                        Entry<TPriority> expected = model.RemoveMin();
                        dead.Add(expected.Handle);
                        model.Add(default, element, priority);
                        Assert.Equal(expected.Element, queue.DequeueEnqueue(element, priority));
                    }

                    break;
                }

                case 15 when model.Floor > TPriority.MinValue:
                {
                    // Below the floor: rejected, and nothing changes.
                    TPriority priority = Between(random, TPriority.MinValue, model.Floor - TPriority.One);
                    Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.Enqueue(-1, priority));
                    if (model.TryPickWithHandle(random, out Entry<TPriority>? entry))
                    {
                        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.UpdatePriority(entry.Handle, priority));
                        Assert.Throws<ArgumentOutOfRangeException>("priority", () => queue.TryDecreasePriority(entry.Handle, priority));
                    }

                    break;
                }

                case 16 when random.Next(10) == 0:
                {
                    var batch = new List<(int, TPriority)>();
                    int size = random.Next(1, 50);
                    for (int i = 0; i < size; i++)
                    {
                        batch.Add((nextElement, NextPriority(random, model.Floor)));
                        model.Add(default, nextElement++, batch[^1].Item2);
                    }

                    queue.EnqueueRange(batch);
                    break;
                }

                case 17 when random.Next(10) == 0:
                    Assert.Equal(model.Count, queue.UnorderedItems.Count);
                    Assert.Equal(
                        model.Entries.Select(e => (e.Element, e.Priority)).OrderBy(e => e.Element),
                        queue.UnorderedItems.OrderBy(e => e.Element));
                    break;

                case 18 when random.Next(20) == 0:
                    queue.TrimExcess();
                    Assert.True(queue.Capacity >= queue.Count);
                    Assert.True(queue.EnsureCapacity(queue.Count + 10) >= queue.Count + 10);
                    break;

                case 19 when random.Next(300) == 0:
                    queue.Clear();
                    dead.AddRange(model.Entries.Where(e => !e.Handle.IsDefault).Select(e => e.Handle));
                    model.Clear();
                    break;
            }

            Assert.Equal(model.Count, queue.Count);
            Assert.Equal(model.Floor, queue.LastDequeuedPriority);
            if (step % 250 == 0)
            {
                queue.CheckInvariants();
                Assert.Equal(
                    model.Entries.OrderBy(e => e.Priority).ThenBy(e => e.Sequence).Select(e => (e.Element, e.Priority)),
                    queue.ToOrderedArray());
            }

            if (step % 1_000 == 999)
            {
                // RemoveAll: a slice of the entries, chosen by element.
                int divisor = random.Next(2, 6);
                List<Entry<TPriority>> doomed = [.. model.Entries.Where(e => e.Element % divisor == 0)];
                Assert.Equal(doomed.Count, queue.RemoveAll((element, _) => element % divisor == 0));
                foreach (Entry<TPriority> entry in doomed)
                {
                    model.Remove(entry);
                    if (!entry.Handle.IsDefault)
                    {
                        dead.Add(entry.Handle);
                    }
                }
            }

            if (dead.Count > 1_000)
            {
                dead.RemoveRange(0, 500);
            }
        }

        queue.CheckInvariants();

        // Drain: everything comes out in model order.
        while (model.Count > 0)
        {
            Entry<TPriority> expected = model.RemoveMin();
            Assert.True(queue.TryDequeue(out int element, out TPriority? priority));
            Assert.Equal((expected.Element, expected.Priority), (element, priority));
        }

        Assert.Equal(0, queue.Count);
        queue.CheckInvariants();
    }

    /// <summary>A priority at or above the floor: often equal or close to it (many ties), sometimes far above.</summary>
    private static TPriority NextPriority<TPriority>(Random random, TPriority floor)
        where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
    {
        TPriority offset = random.Next(10) switch
        {
            < 4 => TPriority.CreateTruncating(random.Next(4)),
            < 8 => TPriority.CreateTruncating(random.Next(1_000)),
            < 9 => TPriority.CreateTruncating(random.NextInt64()),
            _ => TPriority.CreateTruncating(new UInt128((ulong)random.NextInt64(), (ulong)random.NextInt64())),
        };

        if (offset < TPriority.Zero)
        {
            offset = TPriority.MaxValue & offset; // clear the sign bit
        }

        TPriority result = floor + offset;
        return result < floor ? TPriority.MaxValue : result; // saturate instead of wrapping
    }

    /// <summary>A priority in [low, high].</summary>
    private static TPriority Between<TPriority>(Random random, TPriority low, TPriority high)
        where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
    {
        TPriority result = low + TPriority.CreateTruncating(random.Next(5));
        return result < low || result > high ? low : result;
    }

    private sealed class Entry<TPriority>(PriorityQueueHandle handle, int element, TPriority priority, long sequence)
    {
        public PriorityQueueHandle Handle { get; } = handle;

        public int Element { get; } = element;

        public TPriority Priority { get; set; } = priority;

        public long Sequence { get; set; } = sequence;
    }

    /// <summary>Obviously-correct reference: a list scanned for the lowest (priority, insertion sequence).</summary>
    private sealed class Model<TPriority>
        where TPriority : IBinaryInteger<TPriority>, IMinMaxValue<TPriority>
    {
        private long _sequence;

        public List<Entry<TPriority>> Entries { get; } = [];

        public int Count => Entries.Count;

        public TPriority Floor { get; private set; } = TPriority.MinValue;

        public void Add(PriorityQueueHandle handle, int element, TPriority priority) =>
            Entries.Add(new Entry<TPriority>(handle, element, priority, _sequence++));

        public Entry<TPriority> Min()
        {
            Entry<TPriority> best = Entries[0];
            foreach (Entry<TPriority> entry in Entries)
            {
                if (entry.Priority < best.Priority || (entry.Priority == best.Priority && entry.Sequence < best.Sequence))
                {
                    best = entry;
                }
            }

            return best;
        }

        public Entry<TPriority> RemoveMin()
        {
            Entry<TPriority> best = Min();
            Entries.Remove(best);
            Floor = best.Priority;
            return best;
        }

        public void Update(Entry<TPriority> entry, TPriority priority)
        {
            if (priority != entry.Priority)
            {
                entry.Priority = priority;
                entry.Sequence = _sequence++;
            }
        }

        public void Remove(Entry<TPriority> entry) => Entries.Remove(entry);

        public void Clear()
        {
            Entries.Clear();
            Floor = TPriority.MinValue;
        }

        public bool TryPickWithHandle(Random random, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Entry<TPriority>? entry)
        {
            entry = null;
            if (Entries.Count == 0)
            {
                return false;
            }

            Entry<TPriority> candidate = Entries[random.Next(Entries.Count)];
            if (candidate.Handle.IsDefault)
            {
                return false;
            }

            entry = candidate;
            return true;
        }
    }
}
