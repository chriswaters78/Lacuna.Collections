namespace Lacuna.Collections.Benchmarks;

// The priority-queue benchmarks write each workload once, as a loop generic over a small struct adapter, and give
// every queue an adapter. Because the adapters are structs, the JIT compiles each loop separately for each queue and
// calls the queue directly, so a call can be inlined just as in hand-written code. A loop generic over the queue
// class itself would be compiled once for every reference type and reach each queue through interface dispatch.
// Dynamic PGO can then guess only one concrete type for that shared code, so whichever queue it profiled gets
// faster calls than the others.

/// <summary>Enqueue and dequeue: what every queue in the comparison can do.</summary>
public interface IQueueAdapter
{
    /// <summary>Adds an element. For a keyed queue the element must not be queued already.</summary>
    void Enqueue(int element, long priority);

    /// <summary>Removes the element with the lowest priority.</summary>
    bool TryDequeue(out int element, out long priority);
}

/// <summary>A queue that can lower a queued element's priority (Dijkstra's relax step).</summary>
public interface IDecreaseKeyAdapter : IQueueAdapter
{
    /// <summary>Adds the element, or lowers its priority if it is queued already.</summary>
    void EnqueueOrDecrease(int element, long priority);
}

/// <summary>A queue that can change a queued element's priority in either direction (a timer being rescheduled).</summary>
public interface IRescheduleAdapter : IQueueAdapter
{
    /// <summary>Changes the priority of an element that is queued.</summary>
    void Reschedule(int element, long priority);
}

/// <summary>
/// The BCL <see cref="PriorityQueue{TElement, TPriority}"/>. It has no decrease-key, so Dijkstra runs it with lazy
/// deletion, and a reschedule is <see cref="PriorityQueue{TElement, TPriority}.Remove"/> (a linear scan) and Enqueue.
/// </summary>
public readonly struct BclQueue(PriorityQueue<int, long> queue) : IRescheduleAdapter
{
    public void Enqueue(int element, long priority) => queue.Enqueue(element, priority);

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeue(out element, out priority);

    public void Reschedule(int element, long priority)
    {
        queue.Remove(element, out _, out _);
        queue.Enqueue(element, priority);
    }
}

/// <summary>
/// The BCL <see cref="PriorityQueue{TElement, TPriority}"/> with lazy deletion: a reschedule enqueues the element
/// again under a new version stamp, and dequeue skips entries whose stamp is out of date.
/// </summary>
public readonly struct BclLazyQueue(PriorityQueue<(int Element, int Version), long> queue, int[] versions) : IRescheduleAdapter
{
    public void Enqueue(int element, long priority) => queue.Enqueue((element, versions[element]), priority);

    public bool TryDequeue(out int element, out long priority)
    {
        while (queue.TryDequeue(out (int Element, int Version) entry, out priority))
        {
            if (entry.Version == versions[entry.Element])
            {
                element = entry.Element;
                return true;
            }
        }

        element = default;
        return false;
    }

    public void Reschedule(int element, long priority) => queue.Enqueue((element, ++versions[element]), priority);
}

/// <summary><see cref="IndexedPriorityQueue{TElement, TPriority}"/>, with an array of handles indexed by element when a workload needs them.</summary>
public readonly struct IndexedQueue(IndexedPriorityQueue<int, long> queue, PriorityQueueHandle[]? handles = null)
    : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority)
    {
        PriorityQueueHandle handle = queue.Enqueue(element, priority);
        if (handles is not null) handles[element] = handle;
    }

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeue(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority)
    {
        ref PriorityQueueHandle handle = ref handles![element];
        if (handle.IsDefault) handle = queue.Enqueue(element, priority);
        else queue.TryDecreasePriority(handle, priority);
    }

    public void Reschedule(int element, long priority) => queue.UpdatePriority(handles![element], priority);
}

/// <summary><see cref="IntervalHeap{TElement, TPriority}"/> used from its min end, with handles as for <see cref="IndexedQueue"/>.</summary>
public readonly struct IntervalHeapQueue(IntervalHeap<int, long> queue, PriorityQueueHandle[]? handles = null)
    : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority)
    {
        PriorityQueueHandle handle = queue.Enqueue(element, priority);
        if (handles is not null) handles[element] = handle;
    }

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeueMin(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority)
    {
        ref PriorityQueueHandle handle = ref handles![element];
        if (handle.IsDefault) handle = queue.Enqueue(element, priority);
        else queue.TryDecreasePriority(handle, priority);
    }

    public void Reschedule(int element, long priority) => queue.UpdatePriority(handles![element], priority);
}

/// <summary><see cref="RadixHeap{TElement, TPriority}"/>, with handles as for <see cref="IndexedQueue"/>.</summary>
public readonly struct RadixHeapQueue(RadixHeap<int, long> queue, PriorityQueueHandle[]? handles = null)
    : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority)
    {
        PriorityQueueHandle handle = queue.Enqueue(element, priority);
        if (handles is not null) handles[element] = handle;
    }

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeue(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority)
    {
        ref PriorityQueueHandle handle = ref handles![element];
        if (handle.IsDefault) handle = queue.Enqueue(element, priority);
        else queue.TryDecreasePriority(handle, priority);
    }

    public void Reschedule(int element, long priority) => queue.UpdatePriority(handles![element], priority);
}

/// <summary><see cref="KeyedPriorityQueue{TElement, TPriority}"/>: the queue finds an element itself, so no handles are kept.</summary>
public readonly struct KeyedQueue(KeyedPriorityQueue<int, long> queue) : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority) => queue.Enqueue(element, priority);

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeue(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority) => queue.EnqueueOrDecrease(element, priority);

    public void Reschedule(int element, long priority) => queue.UpdatePriority(element, priority);
}

/// <summary><see cref="KeyedIntervalHeap{TElement, TPriority}"/> used from its min end.</summary>
public readonly struct KeyedIntervalHeapQueue(KeyedIntervalHeap<int, long> queue) : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority) => queue.Enqueue(element, priority);

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeueMin(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority) => queue.EnqueueOrDecrease(element, priority);

    public void Reschedule(int element, long priority) => queue.UpdatePriority(element, priority);
}

/// <summary><see cref="KeyedRadixHeap{TElement, TPriority}"/>.</summary>
public readonly struct KeyedRadixHeapQueue(KeyedRadixHeap<int, long> queue) : IDecreaseKeyAdapter, IRescheduleAdapter
{
    public void Enqueue(int element, long priority) => queue.Enqueue(element, priority);

    public bool TryDequeue(out int element, out long priority) => queue.TryDequeue(out element, out priority);

    public void EnqueueOrDecrease(int element, long priority) => queue.EnqueueOrDecrease(element, priority);

    public void Reschedule(int element, long priority) => queue.UpdatePriority(element, priority);
}

/// <summary>A directed graph with integer edge weights in compressed sparse row form.</summary>
public sealed class DijkstraGraph
{
    private DijkstraGraph(int[] offsets, int[] targets, int[] weights)
    {
        Offsets = offsets;
        Targets = targets;
        Weights = weights;
    }

    /// <summary>Gets the number of vertices.</summary>
    public int VertexCount => Offsets.Length - 1;

    /// <summary>Gets the start of each vertex's edges in <see cref="Targets"/> and <see cref="Weights"/>; one extra entry marks the end.</summary>
    public int[] Offsets { get; }

    /// <summary>Gets the target vertex of each edge.</summary>
    public int[] Targets { get; }

    /// <summary>Gets the weight of each edge.</summary>
    public int[] Weights { get; }

    /// <summary>
    /// Creates a random sparse graph: each vertex has an edge to the next one (so every vertex is reachable from
    /// vertex 0) plus <paramref name="randomEdgesPerVertex"/> edges to random vertices. Weights are uniform in
    /// [0, <paramref name="maxWeight"/>].
    /// </summary>
    public static DijkstraGraph CreateRandom(int vertexCount, int randomEdgesPerVertex, int maxWeight)
    {
        Random random = BenchmarkData.NewRandom();
        int degree = randomEdgesPerVertex + 1;
        var offsets = new int[vertexCount + 1];
        var targets = new int[vertexCount * degree];
        var weights = new int[vertexCount * degree];
        int edge = 0;
        for (int v = 0; v < vertexCount; v++)
        {
            offsets[v] = edge;
            targets[edge] = (v + 1) % vertexCount;
            weights[edge++] = random.Next(maxWeight + 1);
            for (int i = 0; i < randomEdgesPerVertex; i++)
            {
                targets[edge] = random.Next(vertexCount);
                weights[edge++] = random.Next(maxWeight + 1);
            }
        }

        offsets[vertexCount] = edge;
        return new DijkstraGraph(offsets, targets, weights);
    }
}

/// <summary>The priority-queue workloads, each written once for any queue adapter.</summary>
public static class PriorityQueueWorkloads
{
    /// <summary>Enqueues every priority (element i gets priorities[i]), then dequeues until empty. Returns a checksum.</summary>
    public static long EnqueueThenDequeueAll<TQueue>(TQueue queue, int[] priorities)
        where TQueue : struct, IQueueAdapter
    {
        for (int i = 0; i < priorities.Length; i++)
        {
            queue.Enqueue(i, priorities[i]);
        }

        long checksum = 0;
        while (queue.TryDequeue(out int element, out _))
        {
            checksum = (checksum * 31) + element;
        }

        return checksum;
    }

    /// <summary>
    /// Dijkstra from <paramref name="source"/> for a queue without decrease-key: enqueue a vertex again whenever its
    /// distance drops, and skip entries that are out of date when they come out. Returns the sum of the distances.
    /// </summary>
    public static long DijkstraLazy<TQueue>(DijkstraGraph graph, int source, TQueue queue)
        where TQueue : struct, IQueueAdapter
    {
        long[] distances = NewDistances(graph, source);
        queue.Enqueue(source, 0);
        while (queue.TryDequeue(out int u, out long d))
        {
            if (d > distances[u])
            {
                continue;
            }

            for (int e = graph.Offsets[u], end = graph.Offsets[u + 1]; e < end; e++)
            {
                int v = graph.Targets[e];
                long candidate = d + graph.Weights[e];
                if (candidate < distances[v])
                {
                    distances[v] = candidate;
                    queue.Enqueue(v, candidate);
                }
            }
        }

        return Sum(distances);
    }

    /// <summary>
    /// Dijkstra from <paramref name="source"/> with decrease-key: a vertex is queued at most once, and the queue
    /// never holds more than one entry per vertex. Returns the sum of the distances.
    /// </summary>
    /// <remarks>
    /// Weights are non-negative, so a vertex that has been dequeued never gets a shorter distance and is never
    /// passed to <see cref="IDecreaseKeyAdapter.EnqueueOrDecrease"/> again.
    /// </remarks>
    public static long DijkstraDecreaseKey<TQueue>(DijkstraGraph graph, int source, TQueue queue)
        where TQueue : struct, IDecreaseKeyAdapter
    {
        long[] distances = NewDistances(graph, source);
        queue.EnqueueOrDecrease(source, 0);
        while (queue.TryDequeue(out int u, out long d))
        {
            for (int e = graph.Offsets[u], end = graph.Offsets[u + 1]; e < end; e++)
            {
                int v = graph.Targets[e];
                long candidate = d + graph.Weights[e];
                if (candidate < distances[v])
                {
                    distances[v] = candidate;
                    queue.EnqueueOrDecrease(v, candidate);
                }
            }
        }

        return Sum(distances);
    }

    /// <summary>
    /// A timer queue: arm timer i at <c>initial[i]</c>, then per step reschedule one timer to <c>now + delay</c> and
    /// fire the earliest (dequeue it, advance <c>now</c> to its time, and re-arm it). Returns the final time.
    /// </summary>
    /// <remarks>Times never go below the last one fired, so the monotone radix heaps can run it too.</remarks>
    public static long RescheduleTimers<TQueue>(TQueue queue, long[] initial, int[] rescheduled, long[] delays)
        where TQueue : struct, IRescheduleAdapter
    {
        for (int i = 0; i < initial.Length; i++)
        {
            queue.Enqueue(i, initial[i]);
        }

        long now = 0;
        for (int s = 0; s < rescheduled.Length; s++)
        {
            queue.Reschedule(rescheduled[s], now + delays[s]);
            queue.TryDequeue(out int fired, out now);
            queue.Enqueue(fired, now + delays[delays.Length - 1 - s]);
        }

        return now;
    }

    private static long[] NewDistances(DijkstraGraph graph, int source)
    {
        var distances = new long[graph.VertexCount];
        Array.Fill(distances, long.MaxValue);
        distances[source] = 0;
        return distances;
    }

    private static long Sum(long[] distances)
    {
        long sum = 0;
        foreach (long d in distances)
        {
            sum += d;
        }

        return sum;
    }
}
