using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

/// <summary>
/// A steady-state double-ended workload: a queue of N entries, then rounds of
/// "enqueue, dequeue min, enqueue, dequeue max", so the size stays at N.
/// </summary>
/// <remarks>
/// Compared with the two things you would otherwise build: a pair of BCL priority queues (one per end)
/// with lazy deletion, and a <see cref="SortedSet{T}"/> of (priority, id) pairs. The keyed heap shows what
/// finding entries by element adds.
/// </remarks>
public class IntervalHeapDoubleEndedBenchmarks
{
    private const int Rounds = 10_000;

    private int[] _initial = [];
    private int[] _incoming = [];

    [Params(1_000, 100_000)]
    public int N { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _initial = BenchmarkData.RandomInts(random, N);
        _incoming = BenchmarkData.RandomInts(random, 2 * Rounds);
    }

    [Benchmark(Description = "IntervalHeap")]
    public long IntervalHeap()
    {
        var queue = new IntervalHeap<int, int>(N + 1);
        for (int i = 0; i < _initial.Length; i++)
        {
            queue.Enqueue(i, _initial[i]);
        }

        long checksum = 0;
        int id = _initial.Length;
        for (int r = 0; r < Rounds; r++)
        {
            queue.Enqueue(id++, _incoming[2 * r]);
            checksum += queue.DequeueMin();
            queue.Enqueue(id++, _incoming[(2 * r) + 1]);
            checksum += queue.DequeueMax();
        }

        return checksum;
    }

    [Benchmark(Description = "KeyedIntervalHeap")]
    public long KeyedIntervalHeap()
    {
        var queue = new KeyedIntervalHeap<int, int>(N + 1);
        for (int i = 0; i < _initial.Length; i++)
        {
            queue.Enqueue(i, _initial[i]);
        }

        long checksum = 0;
        int id = _initial.Length;
        for (int r = 0; r < Rounds; r++)
        {
            queue.Enqueue(id++, _incoming[2 * r]);
            checksum += queue.DequeueMin();
            queue.Enqueue(id++, _incoming[(2 * r) + 1]);
            checksum += queue.DequeueMax();
        }

        return checksum;
    }

    [Benchmark(Baseline = true, Description = "2 × PriorityQueue, lazy deletion")]
    public long TwoPriorityQueues()
    {
        var min = new PriorityQueue<int, int>(N + 1);
        var max = new PriorityQueue<int, int>(N + 1, Comparer<int>.Create((a, b) => b.CompareTo(a)));
        var removed = new bool[_initial.Length + (2 * Rounds)];
        for (int i = 0; i < _initial.Length; i++)
        {
            min.Enqueue(i, _initial[i]);
            max.Enqueue(i, _initial[i]);
        }

        long checksum = 0;
        int id = _initial.Length;
        for (int r = 0; r < Rounds; r++)
        {
            min.Enqueue(id, _incoming[2 * r]);
            max.Enqueue(id, _incoming[2 * r]);
            id++;
            checksum += Pop(min, removed);

            min.Enqueue(id, _incoming[(2 * r) + 1]);
            max.Enqueue(id, _incoming[(2 * r) + 1]);
            id++;
            checksum += Pop(max, removed);
        }

        return checksum;

        static int Pop(PriorityQueue<int, int> queue, bool[] removed)
        {
            while (true)
            {
                int candidate = queue.Dequeue();
                if (!removed[candidate])
                {
                    removed[candidate] = true;
                    return candidate;
                }
            }
        }
    }

    [Benchmark(Description = "SortedSet<(priority, id)>")]
    public long SortedSet()
    {
        var set = new SortedSet<(int Priority, int Id)>();
        for (int i = 0; i < _initial.Length; i++)
        {
            set.Add((_initial[i], i));
        }

        long checksum = 0;
        int id = _initial.Length;
        for (int r = 0; r < Rounds; r++)
        {
            set.Add((_incoming[2 * r], id++));
            (int _, int minId) = set.Min;
            set.Remove(set.Min);
            checksum += minId;

            set.Add((_incoming[(2 * r) + 1], id++));
            (int _, int maxId) = set.Max;
            set.Remove(set.Max);
            checksum += maxId;
        }

        return checksum;
    }
}

/// <summary>
/// Bounded top-k: stream 1,000,000 random values and keep the K smallest, then read them in order.
/// </summary>
/// <remarks>
/// A single BCL max-heap of size K is the usual tool when only one end is needed; it is included as the
/// floor to beat. The interval heap's bounded mode also keeps the min end available.
/// </remarks>
public class IntervalHeapTopKBenchmarks
{
    private const int StreamLength = 1_000_000;

    private int[] _stream = [];

    [Params(100, 10_000)]
    public int K { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _stream = BenchmarkData.RandomInts(BenchmarkData.NewRandom(), StreamLength);
    }

    [Benchmark(Description = "IntervalHeap (maxCount: K)")]
    public long IntervalHeapBounded()
    {
        var queue = new IntervalHeap<int, int>(maxCount: K);
        foreach (int value in _stream)
        {
            queue.Enqueue(value, value);
        }

        long checksum = 0;
        while (queue.TryDequeueMin(out int value, out _))
        {
            checksum = (checksum * 31) + value;
        }

        return checksum;
    }

    [Benchmark(Baseline = true, Description = "PriorityQueue max-heap of K")]
    public long PriorityQueueMaxHeap()
    {
        var queue = new PriorityQueue<int, int>(K, Comparer<int>.Create((a, b) => b.CompareTo(a)));
        foreach (int value in _stream)
        {
            if (queue.Count < K)
            {
                queue.Enqueue(value, value);
            }
            else if (value < queue.Peek())
            {
                queue.DequeueEnqueue(value, value);
            }
        }

        // The max-heap yields the K smallest largest-first; reverse to read them in order.
        var buffer = new int[queue.Count];
        for (int i = buffer.Length - 1; i >= 0; i--)
        {
            buffer[i] = queue.Dequeue();
        }

        long checksum = 0;
        foreach (int value in buffer)
        {
            checksum = (checksum * 31) + value;
        }

        return checksum;
    }

    [Benchmark(Description = "SortedSet<(value, index)> of K")]
    public long SortedSetBounded()
    {
        var set = new SortedSet<(int Value, int Index)>();
        for (int i = 0; i < _stream.Length; i++)
        {
            int value = _stream[i];
            if (set.Count < K)
            {
                set.Add((value, i));
            }
            else if (value < set.Max.Value)
            {
                set.Remove(set.Max);
                set.Add((value, i));
            }
        }

        long checksum = 0;
        foreach ((int value, int _) in set)
        {
            checksum = (checksum * 31) + value;
        }

        return checksum;
    }
}
