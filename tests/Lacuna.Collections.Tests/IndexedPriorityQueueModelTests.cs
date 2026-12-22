namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the indexed queue and a simple list model with the same random operations, comparing
/// results and checking the structural invariants as it goes. Elements are unique ints, so the
/// model can tell exactly which entry the queue returned.
/// </summary>
public class IndexedPriorityQueueModelTests
{
    public static TheoryData<int, bool> Seeds()
    {
        var data = new TheoryData<int, bool>();
        foreach (int seed in new[] { 1, 2, 3, 42, 1234, 98765 })
        {
            data.Add(seed, true);
            data.Add(seed, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_MatchListModel(int seed, bool stable)
    {
        var random = new Random(seed);
        var queue = new IndexedPriorityQueue<int, int>(stable: stable);
        var model = new Model(stable);
        var stale = new List<PriorityQueueHandle>();
        int priorityRange = 200; // small enough to produce plenty of ties

        for (int step = 0; step < 20_000; step++)
        {
            int priority = random.Next(priorityRange);
            switch (random.Next(20))
            {
                case 0 or 1 or 2 or 3:
                {
                    int element = model.NextElement();
                    PriorityQueueHandle handle = queue.Enqueue(element, priority);
                    model.Add(element, priority, handle);
                    break;
                }

                case 4 or 5:
                {
                    bool any = queue.TryDequeue(out int element, out int dequeued);
                    Assert.Equal(model.Count > 0, any);
                    if (any)
                    {
                        stale.Add(model.TakeMin(element, dequeued));
                    }

                    break;
                }

                case 6:
                {
                    bool any = queue.TryPeek(out int element, out int peeked);
                    Assert.Equal(model.Count > 0, any);
                    if (any)
                    {
                        model.CheckMin(element, peeked);
                        Assert.Equal(element, queue.GetElement(queue.PeekHandle()));
                    }

                    break;
                }

                case 7 or 8 when model.TryPickKnown(random, out Entry? entry):
                    queue.UpdatePriority(entry.Handle, priority);
                    entry.Priority = priority;
                    break;

                case 9 when model.TryPickKnown(random, out Entry? entry):
                    Assert.Equal(priority < entry.Priority, queue.TryDecreasePriority(entry.Handle, priority));
                    entry.Priority = Math.Min(entry.Priority, priority);
                    break;

                case 10 when model.TryPickKnown(random, out Entry? entry):
                    Assert.True(queue.Remove(entry.Handle, out int removedElement, out int removedPriority));
                    Assert.Equal(entry.Element, removedElement);
                    Assert.Equal(entry.Priority, removedPriority);
                    model.Remove(entry);
                    stale.Add(entry.Handle);
                    break;

                case 11 when model.TryPickKnown(random, out Entry? entry):
                    Assert.True(queue.Contains(entry.Handle));
                    Assert.Equal(entry.Element, queue.GetElement(entry.Handle));
                    Assert.Equal(entry.Priority, queue.GetPriority(entry.Handle));
                    break;

                case 12 when stale.Count > 0:
                {
                    PriorityQueueHandle handle = stale[random.Next(stale.Count)];
                    Assert.False(queue.Contains(handle));
                    Assert.False(queue.TryGetPriority(handle, out _));
                    Assert.False(queue.Remove(handle));
                    Assert.Throws<ArgumentException>(() => queue.UpdatePriority(handle, 0));
                    break;
                }

                case 13:
                {
                    int element = model.NextElement();
                    int result = queue.EnqueueDequeue(element, priority);
                    if (result == element)
                    {
                        Assert.False(model.Count > 0 && model.RootPrecedes(priority));
                    }
                    else
                    {
                        Assert.True(model.RootPrecedes(priority));
                        stale.Add(model.TakeMin(result, model.PriorityOf(result)));
                        model.Add(element, priority, default);
                    }

                    break;
                }

                case 14 when model.Count > 0:
                {
                    int element = model.NextElement();
                    int result = queue.DequeueEnqueue(element, priority);
                    stale.Add(model.TakeMin(result, model.PriorityOf(result)));
                    model.Add(element, priority, default);
                    break;
                }

                case 15 when random.Next(10) == 0:
                {
                    var batch = new List<(int, int)>();
                    int size = random.Next(1, random.Next(2) == 0 ? 5 : 300);
                    for (int i = 0; i < size; i++)
                    {
                        int element = model.NextElement();
                        int p = random.Next(priorityRange);
                        batch.Add((element, p));
                        model.Add(element, p, default);
                    }

                    queue.EnqueueRange(batch);
                    break;
                }

                case 16 when random.Next(30) == 0:
                {
                    int modulus = random.Next(2, 7);
                    int removed = queue.RemoveAll((e, _) => e % modulus == 0);
                    Assert.Equal(model.RemoveAll(e => e % modulus == 0, stale), removed);
                    break;
                }

                case 17 when random.Next(10) == 0:
                    model.CheckOrder(queue.EnumerateOrdered().ToList());
                    break;

                case 18 when random.Next(200) == 0:
                    queue.Clear();
                    model.Clear(stale);
                    break;

                case 19 when random.Next(100) == 0:
                    queue.TrimExcess();
                    break;
            }

            Assert.Equal(model.Count, queue.Count);
            if (step % 97 == 0)
            {
                queue.CheckInvariants();
            }
        }

        queue.CheckInvariants();
        model.CheckOrder(queue.EnumerateOrdered().ToList());

        // Drain completely: the dequeue order must agree with the model throughout.
        while (queue.TryDequeue(out int element, out int priority))
        {
            stale.Add(model.TakeMin(element, priority));
        }

        Assert.Equal(0, model.Count);
        Assert.All(stale, h => Assert.False(queue.Contains(h)));
    }

    private sealed class Entry(int element, int priority, long sequence, PriorityQueueHandle handle)
    {
        public int Element { get; } = element;

        public int Priority { get; set; } = priority;

        public long Sequence { get; } = sequence;

        /// <summary>default when the entry came from a call that returns no handle.</summary>
        public PriorityQueueHandle Handle { get; } = handle;
    }

    private sealed class Model(bool stable)
    {
        private readonly List<Entry> _entries = [];
        private readonly Dictionary<int, Entry> _byElement = [];
        private int _nextElement;
        private long _nextSequence;

        public int Count => _entries.Count;

        public int NextElement() => _nextElement++;

        public void Add(int element, int priority, PriorityQueueHandle handle)
        {
            var entry = new Entry(element, priority, _nextSequence++, handle);
            _entries.Add(entry);
            _byElement.Add(element, entry);
        }

        public int PriorityOf(int element) => _byElement[element].Priority;

        public bool TryPickKnown(Random random, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Entry? entry)
        {
            entry = null;
            for (int attempt = 0; attempt < 4 && _entries.Count > 0; attempt++)
            {
                Entry candidate = _entries[random.Next(_entries.Count)];
                if (!candidate.Handle.IsDefault)
                {
                    entry = candidate;
                    return true;
                }
            }

            return false;
        }

        public bool RootPrecedes(int priority)
        {
            int min = _entries.Min(e => e.Priority);
            return stable ? min <= priority : min < priority;
        }

        /// <summary>Checks that (element, priority) is a valid minimum and returns the dequeued entry's handle.</summary>
        public PriorityQueueHandle TakeMin(int element, int priority)
        {
            Entry entry = CheckMin(element, priority);
            Remove(entry);
            return entry.Handle;
        }

        public Entry CheckMin(int element, int priority)
        {
            Entry entry = _byElement[element];
            Assert.Equal(entry.Priority, priority);
            int min = _entries.Min(e => e.Priority);
            Assert.Equal(min, priority);
            if (stable)
            {
                long first = _entries.Where(e => e.Priority == min).Min(e => e.Sequence);
                Assert.Equal(first, entry.Sequence);
            }

            return entry;
        }

        public void Remove(Entry entry)
        {
            _entries.Remove(entry);
            _byElement.Remove(entry.Element);
        }

        public int RemoveAll(Func<int, bool> match, List<PriorityQueueHandle> stale)
        {
            List<Entry> removed = _entries.Where(e => match(e.Element)).ToList();
            foreach (Entry entry in removed)
            {
                Remove(entry);
                stale.Add(entry.Handle);
            }

            return removed.Count;
        }

        public void Clear(List<PriorityQueueHandle> stale)
        {
            stale.AddRange(_entries.Select(e => e.Handle));
            _entries.Clear();
            _byElement.Clear();
        }

        public void CheckOrder(List<(int Element, int Priority)> actual)
        {
            Assert.Equal(_entries.Count, actual.Count);
            List<Entry> expected = _entries.OrderBy(e => e.Priority).ThenBy(e => e.Sequence).ToList();
            Assert.Equal(expected.Select(e => e.Priority), actual.Select(a => a.Priority));
            if (stable)
            {
                Assert.Equal(expected.Select(e => e.Element), actual.Select(a => a.Element));
            }
            else
            {
                Assert.Equal(expected.Select(e => e.Element).Order(), actual.Select(a => a.Element).Order());
                Assert.All(actual, a => Assert.Equal(_byElement[a.Element].Priority, a.Priority));
            }
        }
    }
}
