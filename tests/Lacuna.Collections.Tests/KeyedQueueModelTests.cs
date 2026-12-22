namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives every keyed queue through <see cref="IKeyedPriorityQueue{TElement, TPriority}"/> with the
/// same random operations as a dictionary model, checking that the element index always matches
/// what is queued and that dequeues come out in priority order.
/// </summary>
public class KeyedQueueModelTests
{
    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (string kind in new[] { "indexed", "interval", "radix" })
        {
            foreach (int seed in new[] { 1, 2, 3, 42 })
            {
                data.Add(kind, seed);
            }
        }

        return data;
    }

    private static IKeyedPriorityQueue<int, long> Create(string kind) => kind switch
    {
        "indexed" => new KeyedPriorityQueue<int, long>(),
        "interval" => new KeyedIntervalHeap<int, long>(),
        "radix" => new KeyedRadixHeap<int, long>(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static void CheckInvariants(IKeyedPriorityQueue<int, long> queue)
    {
        switch (queue)
        {
            case KeyedPriorityQueue<int, long> indexed:
                indexed.CheckInvariants();
                break;
            case KeyedIntervalHeap<int, long> interval:
                interval.CheckInvariants();
                break;
            case KeyedRadixHeap<int, long> radix:
                radix.CheckInvariants();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(queue));
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomOperations_MatchDictionaryModel(string kind, int seed)
    {
        var random = new Random(seed);
        IKeyedPriorityQueue<int, long> queue = Create(kind);
        var model = new Dictionary<int, long>();
        var handles = new Dictionary<int, PriorityQueueHandle>();
        var stale = new List<PriorityQueueHandle>();

        // The radix heap only accepts priorities at or above the last one dequeued, so every
        // priority is drawn from just above that floor. The other queues get the same values.
        long floor = 0;
        int keyRange = 300;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(keyRange);
            long priority = floor + random.Next(1_000);
            bool present = model.ContainsKey(key);

            switch (random.Next(12))
            {
                case 0 or 1:
                    if (present)
                    {
                        Assert.Throws<ArgumentException>("element", () => queue.Enqueue(key, priority));
                    }
                    else
                    {
                        handles[key] = queue.Enqueue(key, priority);
                        model[key] = priority;
                    }

                    break;

                case 2:
                {
                    PriorityQueueHandle h = queue.EnqueueOrUpdate(key, priority);
                    if (present)
                    {
                        Assert.Equal(handles[key], h);
                    }

                    handles[key] = h;
                    model[key] = priority;
                    break;
                }

                case 3 or 4:
                {
                    EnqueueResult expected = !present ? EnqueueResult.Added
                        : priority < model[key] ? EnqueueResult.Decreased
                        : EnqueueResult.Unchanged;
                    Assert.Equal(expected, queue.EnqueueOrDecrease(key, priority));
                    if (expected != EnqueueResult.Unchanged)
                    {
                        model[key] = priority;
                        Assert.True(queue.TryGetHandle(key, out PriorityQueueHandle h));
                        handles[key] = h;
                    }

                    break;
                }

                case 5 when present:
                    queue.UpdatePriority(key, priority);
                    model[key] = priority;
                    break;

                case 6:
                {
                    Assert.Equal(present, queue.Remove(key, out long removed));
                    if (present)
                    {
                        Assert.Equal(model[key], removed);
                        model.Remove(key);
                        stale.Add(handles[key]);
                        handles.Remove(key);
                    }

                    break;
                }

                case 7 when present:
                {
                    PriorityQueueHandle h = handles[key];
                    Assert.True(queue.Remove(h, out int element, out long removed));
                    Assert.Equal((key, model[key]), (element, removed));
                    Assert.False(queue.Contains(key));
                    model.Remove(key);
                    handles.Remove(key);
                    stale.Add(h);
                    break;
                }

                case 8 or 9:
                {
                    bool any = queue.TryDequeue(out int element, out long dequeued);
                    Assert.Equal(model.Count > 0, any);
                    if (any)
                    {
                        Assert.Equal(model.Values.Min(), dequeued);
                        Assert.Equal(model[element], dequeued);
                        Assert.False(queue.Contains(element));
                        model.Remove(element);
                        stale.Add(handles[element]);
                        handles.Remove(element);
                        floor = dequeued;
                    }

                    break;
                }

                case 10:
                {
                    Assert.Equal(present, queue.Contains(key));
                    Assert.Equal(present, queue.TryGetPriority(key, out long p));
                    if (present)
                    {
                        Assert.Equal(model[key], p);
                        Assert.Equal(key, queue.GetElement(handles[key]));
                    }

                    break;
                }

                case 11 when stale.Count > 0:
                {
                    PriorityQueueHandle h = stale[random.Next(stale.Count)];
                    Assert.False(queue.Contains(h));
                    Assert.False(queue.Remove(h));
                    break;
                }
            }

            Assert.Equal(model.Count, queue.Count);
            CheckInvariants(queue);
        }

        // Drain: every element comes out once, in priority order, and leaves the index.
        long last = long.MinValue;
        while (queue.TryDequeue(out int element, out long priority))
        {
            Assert.True(priority >= last);
            Assert.Equal(model[element], priority);
            Assert.True(model.Remove(element));
            last = priority;
            CheckInvariants(queue);
        }

        Assert.Empty(model);
        Assert.All(Enumerable.Range(0, keyRange), k => Assert.False(queue.Contains(k)));
    }
}
