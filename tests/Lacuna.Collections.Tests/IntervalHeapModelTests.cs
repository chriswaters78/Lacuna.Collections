namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives an <see cref="IntervalHeap{TElement, TPriority}"/> and a simple list model with the same random
/// operations (both ends, handles, updates, removals, bulk adds, bounded eviction), comparing results and
/// checking the structural invariants after every step.
/// </summary>
/// <remarks>
/// Elements are unique ids, so the test can tell which entry an operation touched. Priorities come from a
/// small range so ties are common. Without stable mode the queue may pick any of several tied entries, so
/// the model only checks the priority there; with stable mode it checks the exact entry.
/// </remarks>
public class IntervalHeapModelTests
{
    private const int PriorityRange = 40;

    public static TheoryData<int, bool, int> Cases()
    {
        var data = new TheoryData<int, bool, int>();
        foreach (int seed in new[] { 1, 2, 3, 42, 1234, 98765 })
        {
            foreach (bool stable in new[] { false, true })
            {
                data.Add(seed, stable, 0);    // unbounded
                data.Add(seed, stable, 1);    // bounded to a single entry
                data.Add(seed, stable, 37);   // bounded, odd
                data.Add(seed, stable, 64);   // bounded, even
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomOperations_MatchListModel(int seed, bool stable, int maxCount)
    {
        var random = new Random(seed);
        IntervalHeap<int, int> queue = maxCount == 0
            ? new IntervalHeap<int, int>(random.Next(3) * 5, null, stable)
            : new IntervalHeap<int, int>(stable: stable, maxCount: maxCount);
        var model = new Model(stable, maxCount == 0 ? int.MaxValue : maxCount);

        // Every handle ever issued, live or stale, plus handles from another queue.
        var handles = new List<PriorityQueueHandle> { default };
        var foreign = new IntervalHeap<int, int>();
        var foreignHandles = Enumerable.Range(0, 20).Select(i => foreign.Enqueue(-i, i)).ToList();
        int nextId = 0;
        int softLimit = maxCount == 0 ? 300 : maxCount + 10;

        for (int step = 0; step < 15_000; step++)
        {
            int priority = random.Next(PriorityRange);
            int op = random.Next(25);
            if (op < 6 && model.Count > softLimit)
            {
                op = 10; // keep an unbounded queue from growing without limit
            }

            switch (op)
            {
                case 0 or 1 or 2:
                {
                    int id = nextId++;
                    PriorityQueueHandle handle = queue.Enqueue(id, priority);
                    CheckEnqueue(model, id, priority, handle, evicted: null);
                    handles.Add(handle);
                    break;
                }

                case 3 or 4 or 5:
                {
                    int id = nextId++;
                    EnqueueResult expected = model.Count < model.MaxCount ? EnqueueResult.Added
                        : priority >= model.Max().Priority ? EnqueueResult.Rejected
                        : EnqueueResult.Replaced;
                    EnqueueResult result = queue.EnqueueAndEvict(id, priority, out PriorityQueueHandle handle, out int evictedId, out int evictedPriority);
                    Assert.Equal(expected, result);
                    if (result != EnqueueResult.Replaced)
                    {
                        Assert.Equal((0, 0), (evictedId, evictedPriority));
                    }

                    CheckEnqueue(model, id, priority, handle, result == EnqueueResult.Replaced ? (evictedId, evictedPriority) : null);
                    handles.Add(handle);
                    break;
                }

                case 6 or 7:
                    CheckRemoveEnd(model, queue, min: true, random.Next(2) == 0);
                    break;

                case 8 or 9:
                    CheckRemoveEnd(model, queue, min: false, random.Next(2) == 0);
                    break;

                case 10:
                {
                    PriorityQueueHandle handle = handles[random.Next(handles.Count)];
                    Model.Entry? entry = model.Find(handle);
                    if (random.Next(2) == 0)
                    {
                        Assert.Equal(entry is not null, queue.Remove(handle));
                    }
                    else
                    {
                        Assert.Equal(entry is not null, queue.Remove(handle, out int element, out int removedPriority));
                        Assert.Equal(entry?.Id ?? 0, element);
                        Assert.Equal(entry?.Priority ?? 0, removedPriority);
                    }

                    if (entry is not null)
                    {
                        model.Remove(entry);
                    }

                    break;
                }

                case 11 or 12:
                {
                    PriorityQueueHandle handle = handles[random.Next(handles.Count)];
                    Model.Entry? entry = model.Find(handle);
                    if (entry is null)
                    {
                        Assert.Throws<ArgumentException>("handle", () => queue.UpdatePriority(handle, priority));
                    }
                    else
                    {
                        queue.UpdatePriority(handle, priority);
                        entry.Priority = priority;
                    }

                    break;
                }

                case 13:
                {
                    PriorityQueueHandle handle = handles[random.Next(handles.Count)];
                    Model.Entry? entry = model.Find(handle);
                    if (entry is null)
                    {
                        Assert.Throws<ArgumentException>("handle", () => queue.TryDecreasePriority(handle, priority));
                    }
                    else
                    {
                        bool lower = priority < entry.Priority;
                        Assert.Equal(lower, queue.TryDecreasePriority(handle, priority));
                        if (lower)
                        {
                            entry.Priority = priority;
                        }
                    }

                    break;
                }

                case 14 or 15:
                {
                    PriorityQueueHandle handle = random.Next(8) == 0
                        ? foreignHandles[random.Next(foreignHandles.Count)]
                        : handles[random.Next(handles.Count)];
                    Model.Entry? entry = model.Find(handle);
                    Assert.Equal(entry is not null, queue.Contains(handle));
                    Assert.Equal(entry is not null, queue.TryGetPriority(handle, out int found));
                    Assert.Equal(entry?.Priority ?? 0, found);
                    if (entry is null)
                    {
                        Assert.Throws<ArgumentException>("handle", () => queue.GetElement(handle));
                        Assert.Throws<ArgumentException>("handle", () => queue.GetPriority(handle));
                    }
                    else
                    {
                        Assert.Equal(entry.Id, queue.GetElement(handle));
                        Assert.Equal(entry.Priority, queue.GetPriority(handle));
                    }

                    break;
                }

                case 16:
                    CheckPeek(model, queue);
                    break;

                case 17 when random.Next(10) == 0:
                {
                    var batch = Enumerable.Range(0, random.Next(random.Next(2) == 0 ? 5 : 150))
                        .Select(_ => (nextId++, random.Next(PriorityRange)))
                        .ToList();
                    if (random.Next(2) == 0)
                    {
                        queue.EnqueueRange(batch);
                    }
                    else
                    {
                        queue.EnqueueRange(batch.Select(item => item));    // not an ICollection
                    }

                    model.AddRange(batch, queue);
                    break;
                }

                case 18 when random.Next(10) == 0:
                {
                    int shared = random.Next(PriorityRange);
                    var batch = Enumerable.Range(0, random.Next(60)).Select(_ => (nextId++, shared)).ToList();
                    queue.EnqueueRange(batch.Select(item => item.Item1).ToArray(), shared);
                    model.AddRange(batch, queue);
                    break;
                }

                case 19 when random.Next(100) == 0:
                    queue.Clear();
                    model.Clear();
                    break;

                case 20 when random.Next(20) == 0:
                    queue.TrimExcess();
                    break;

                case 21 when random.Next(20) == 0:
                    Assert.True(queue.EnsureCapacity(model.Count + random.Next(50)) >= model.Count);
                    break;

                case 22 when random.Next(20) == 0:
                    Assert.Equal(
                        model.Entries.Select(e => (e.Id, e.Priority)).Order(),
                        queue.UnorderedItems.Select(item => (item.Element, item.Priority)).Order());
                    break;

                case 24 when random.Next(30) == 0:
                {
                    int modulus = random.Next(2, 9);
                    int expected = model.Entries.RemoveAll(e => (e.Id + e.Priority) % modulus == 0);
                    Assert.Equal(expected, queue.RemoveAll((id, p) => (id + p) % modulus == 0));
                    break;
                }

                case 23 when random.Next(200) == 0:
                {
                    // Rebuild from the current contents through the bulk constructor.
                    var items = queue.UnorderedItems.ToList();
                    var rebuilt = maxCount == 0
                        ? new IntervalHeap<int, int>(items, stable: stable)
                        : new IntervalHeap<int, int>(items, stable: stable, maxCount: maxCount);
                    rebuilt.CheckInvariants();
                    Assert.Equal(items.Count, rebuilt.Count);
                    break;
                }
            }

            Assert.Equal(model.Count, queue.Count);
            queue.CheckInvariants();
        }

        // Drain from alternating ends: priorities must come out in order.
        while (model.Count > 0)
        {
            CheckRemoveEnd(model, queue, min: random.Next(2) == 0, useTry: false);
            queue.CheckInvariants();
        }

        Assert.False(queue.TryDequeueMin(out _, out _));
        Assert.All(handles, h => Assert.False(queue.Contains(h)));

        void CheckEnqueue(Model m, int id, int priority, PriorityQueueHandle handle, (int Id, int Priority)? evicted)
        {
            bool full = m.Count == m.MaxCount;
            if (!full)
            {
                Assert.False(handle.IsDefault);
                Assert.Null(evicted);
                m.Add(id, priority, handle);
                return;
            }

            Model.Entry max = m.Max();
            if (priority >= max.Priority)
            {
                Assert.True(handle.IsDefault);
                if (evicted is { } rejected)
                {
                    Assert.Equal((id, priority), rejected);
                }

                return;
            }

            Assert.False(handle.IsDefault);
            if (evicted is { } removed)
            {
                Model.Entry victim = m.Entries.Single(e => e.Id == removed.Id);
                Assert.Equal(victim.Priority, removed.Priority);
                Assert.Equal(max.Priority, victim.Priority);
                if (m.Stable)
                {
                    Assert.Same(max, victim);
                }

                m.Remove(victim);
            }
            else
            {
                // Plain Enqueue does not say which tied maximum went; find the one missing from the queue.
                var present = queue.UnorderedItems.Select(item => item.Element).ToHashSet();
                Model.Entry victim = m.Entries.Single(e => !present.Contains(e.Id));
                Assert.Equal(max.Priority, victim.Priority);
                m.Remove(victim);
            }

            m.Add(id, priority, handle);
        }
    }

    private static void CheckRemoveEnd(Model model, IntervalHeap<int, int> queue, bool min, bool useTry)
    {
        if (model.Count == 0)
        {
            if (useTry)
            {
                Assert.False(min ? queue.TryDequeueMin(out _, out _) : queue.TryDequeueMax(out _, out _));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => min ? queue.DequeueMin() : queue.DequeueMax());
            }

            return;
        }

        Model.Entry expected = min ? model.Min() : model.Max();
        int id;
        if (useTry)
        {
            Assert.True(min ? queue.TryDequeueMin(out id, out int priority) : queue.TryDequeueMax(out id, out priority));
            Assert.Equal(expected.Priority, priority);
        }
        else
        {
            id = min ? queue.DequeueMin() : queue.DequeueMax();
        }

        Model.Entry actual = model.Entries.Single(e => e.Id == id);
        Assert.Equal(expected.Priority, actual.Priority);
        if (model.Stable)
        {
            Assert.Same(expected, actual);
        }

        model.Remove(actual);
        Assert.False(queue.Contains(actual.Handle));
    }

    private static void CheckPeek(Model model, IntervalHeap<int, int> queue)
    {
        if (model.Count == 0)
        {
            Assert.False(queue.TryPeekMin(out _, out _));
            Assert.False(queue.TryPeekMax(out _, out _));
            Assert.Throws<InvalidOperationException>(() => queue.PeekMin());
            Assert.Throws<InvalidOperationException>(() => queue.PeekMax());
            return;
        }

        foreach (bool min in new[] { true, false })
        {
            Model.Entry expected = min ? model.Min() : model.Max();
            Assert.True(min ? queue.TryPeekMin(out int id, out int priority) : queue.TryPeekMax(out id, out priority));
            Assert.Equal(expected.Priority, priority);
            Assert.Equal(id, min ? queue.PeekMin() : queue.PeekMax());
            Assert.True(min ? queue.TryPeekMinHandle(out PriorityQueueHandle handle) : queue.TryPeekMaxHandle(out handle));
            Assert.Equal(min ? queue.PeekMinHandle() : queue.PeekMaxHandle(), handle);
            Assert.Equal(id, queue.GetElement(handle));
            Model.Entry actual = model.Entries.Single(e => e.Id == id);
            Assert.Equal(expected.Priority, actual.Priority);
            if (model.Stable)
            {
                Assert.Same(expected, actual);
            }
        }
    }

    /// <summary>The reference model: an unordered list of entries, searched linearly.</summary>
    private sealed class Model(bool stable, int maxCount)
    {
        private long _nextSequence;

        public bool Stable { get; } = stable;

        public int MaxCount { get; } = maxCount;

        public List<Entry> Entries { get; } = [];

        public int Count => Entries.Count;

        public void Add(int id, int priority, PriorityQueueHandle handle)
            => Entries.Add(new Entry { Id = id, Priority = priority, Handle = handle, Sequence = _nextSequence++ });

        public void Remove(Entry entry) => Assert.True(Entries.Remove(entry));

        public void Clear() => Entries.Clear();

        public Entry? Find(PriorityQueueHandle handle)
            => handle.IsDefault ? null : Entries.FirstOrDefault(e => e.Handle == handle);

        // Entries rank by (priority, sequence); without stable mode the sequence only breaks ties in the
        // model, and the checks above compare priorities alone.
        public Entry Min() => Entries.MinBy(e => (e.Priority, e.Sequence))!;

        public Entry Max() => Entries.MaxBy(e => (e.Priority, e.Sequence))!;

        /// <summary>Applies a bulk add, which returns no handles, then reconciles with the queue.</summary>
        public void AddRange(List<(int Id, int Priority)> batch, IntervalHeap<int, int> queue)
        {
            List<Entry> before = [.. Entries];

            // Simulate one enqueue at a time; the expected multiset of priorities is the same
            // whichever of several tied maximums a non-stable queue evicts.
            foreach ((int id, int priority) in batch)
            {
                if (Count < MaxCount)
                {
                    Add(id, priority, default);
                }
                else if (priority < Max().Priority)
                {
                    Remove(Max());
                    Add(id, priority, default);
                }
            }

            var actual = queue.UnorderedItems.ToDictionary(item => item.Element, item => item.Priority);
            Assert.Equal(Entries.Select(e => e.Priority).Order(), actual.Values.Order());
            if (Stable)
            {
                Assert.Equal(Entries.Select(e => e.Id).Order(), actual.Keys.Order());
                return;
            }

            // Which tied entries survived is unspecified: adopt the queue's choice. Every survivor must be
            // an entry the model knows (an old one, or one from the batch).
            List<Entry> all = before;
            foreach ((int id, int priority) in batch)
            {
                all.Add(new Entry { Id = id, Priority = priority, Handle = default, Sequence = _nextSequence++ });
            }

            Entries.Clear();
            foreach (Entry entry in all)
            {
                if (actual.TryGetValue(entry.Id, out int priority))
                {
                    Assert.Equal(entry.Priority, priority);
                    Entries.Add(entry);
                }
            }

            Assert.Equal(actual.Count, Entries.Count);
        }

        public sealed class Entry
        {
            public int Id { get; init; }

            public int Priority { get; set; }

            public PriorityQueueHandle Handle { get; init; }

            public long Sequence { get; init; }
        }
    }
}
