using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// Deque<int> against what a .NET developer would otherwise use: LinkedList<int> where both ends are needed (the BCL's
// only double-ended type), and Queue<int> or List<int> where those already do the job at one end or by index.

/// <summary>Shared data: N random values and Probes random indexes and coin flips.</summary>
public abstract class DequeBenchmarkBase
{
    protected const int Probes = BenchmarkData.Probes;

    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected int[] Values = [];
    protected int[] RandomIndexes = [];
    protected bool[] Coins = [];

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        Values = BenchmarkData.RandomInts(random, N);
        RandomIndexes = BenchmarkData.RandomInts(random, Probes, N);
        Coins = [.. Enumerable.Range(0, 2 * Probes).Select(_ => random.Next(2) == 0)];
    }
}

/// <summary>Sliding-window maximum (window 100) over N values with a monotonic deque. Total for the stream.</summary>
public class DequeSlidingWindowMaxBenchmarks : DequeBenchmarkBase
{
    private const int Window = 100;

    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "Deque")]
    public long Deque()
    {
        int[] values = Values;
        var candidates = new Deque<int>();
        long sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            while (candidates.TryPeekLast(out int last) && values[last] <= values[i]) candidates.RemoveLast();
            candidates.AddLast(i);
            if (candidates.PeekFirst() <= i - Window) candidates.RemoveFirst();
            sum += values[candidates.PeekFirst()];
        }

        return sum;
    }

    [Benchmark(Baseline = true, Description = "LinkedList")]
    public long Linked()
    {
        int[] values = Values;
        var candidates = new LinkedList<int>();
        long sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            while (candidates.Last is { } last && values[last.Value] <= values[i]) candidates.RemoveLast();
            candidates.AddLast(i);
            if (candidates.First!.Value <= i - Window) candidates.RemoveFirst();
            sum += values[candidates.First.Value];
        }

        return sum;
    }

    [Benchmark(Description = "Rescan the window (vectorized)")]
    public long Rescan()
    {
        int[] values = Values;
        long sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int start = Math.Max(0, i - Window + 1);
            sum += BenchmarkData.VectorMax(values.AsSpan(start, i - start + 1));
        }

        return sum;
    }
}

/// <summary>N elements; each probe adds at a random end and removes from a random end, so the size stays N.</summary>
public class DequeBothEndsBenchmarks : DequeBenchmarkBase
{
    private Deque<int> _deque = null!;
    private LinkedList<int> _linked = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _deque = new Deque<int>(Values);
        _linked = new LinkedList<int>(Values);
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Deque")]
    public int Deque()
    {
        int sum = 0;
        for (int i = 0; i < Probes; i++)
        {
            if (Coins[2 * i]) _deque.AddFirst(i); else _deque.AddLast(i);
            sum += Coins[(2 * i) + 1] ? _deque.RemoveFirst() : _deque.RemoveLast();
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "LinkedList")]
    public int Linked()
    {
        int sum = 0;
        for (int i = 0; i < Probes; i++)
        {
            if (Coins[2 * i]) _linked.AddFirst(i); else _linked.AddLast(i);
            LinkedListNode<int> node = Coins[(2 * i) + 1] ? _linked.First! : _linked.Last!;
            sum += node.Value;
            _linked.Remove(node);
        }

        return sum;
    }
}

/// <summary>Used as a plain FIFO queue: N elements, each probe adds at the back and removes from the front.</summary>
public class DequeQueueBenchmarks : DequeBenchmarkBase
{
    private Deque<int> _deque = null!;
    private Queue<int> _queue = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _deque = new Deque<int>(Values);
        _queue = new Queue<int>(Values);
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Deque AddLast + RemoveFirst")]
    public int Deque()
    {
        int sum = 0;
        for (int i = 0; i < Probes; i++)
        {
            _deque.AddLast(i);
            sum += _deque.RemoveFirst();
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Queue Enqueue + Dequeue")]
    public int Queue()
    {
        int sum = 0;
        for (int i = 0; i < Probes; i++)
        {
            _queue.Enqueue(i);
            sum += _queue.Dequeue();
        }

        return sum;
    }
}

/// <summary>Building a collection of N values by adding each at the front. Total.</summary>
public class DequeAddFirstBenchmarks : DequeBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "Deque.AddFirst")]
    public Deque<int> Deque()
    {
        var deque = new Deque<int>();
        foreach (int value in Values) deque.AddFirst(value);
        return deque;
    }

    [Benchmark(Baseline = true, Description = "LinkedList.AddFirst")]
    public LinkedList<int> Linked()
    {
        var list = new LinkedList<int>();
        foreach (int value in Values) list.AddFirst(value);
        return list;
    }
}

/// <summary>Where in the collection the inserts and removals of <see cref="DequeInsertRemoveBenchmarks"/> happen.</summary>
public enum InsertPosition
{
    /// <summary>Anywhere, uniformly.</summary>
    Random,

    /// <summary>Among the first 16 elements.</summary>
    NearFront,
}

/// <summary>N elements; each probe inserts at one index and removes at another, so the size stays N.</summary>
public class DequeInsertRemoveBenchmarks : DequeBenchmarkBase
{
    private Deque<int> _deque = null!;
    private List<int> _list = null!;
    private int[] _insertAt = [];
    private int[] _removeAt = [];

    [Params(InsertPosition.Random, InsertPosition.NearFront)]
    public InsertPosition Position { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _deque = new Deque<int>(Values);
        _list = [.. Values];
        Random random = BenchmarkData.NewRandom();
        int limit = Position == InsertPosition.Random ? N : 16;
        _insertAt = BenchmarkData.RandomInts(random, Probes, limit);
        _removeAt = BenchmarkData.RandomInts(random, Probes, limit);
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Deque Insert + RemoveAt")]
    public void Deque()
    {
        for (int i = 0; i < Probes; i++)
        {
            _deque.Insert(_insertAt[i], i);
            _deque.RemoveAt(_removeAt[i]);
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "List Insert + RemoveAt")]
    public void List()
    {
        for (int i = 0; i < Probes; i++)
        {
            _list.Insert(_insertAt[i], i);
            _list.RemoveAt(_removeAt[i]);
        }
    }
}

/// <summary>Reading elements at random indexes.</summary>
public class DequeIndexerBenchmarks : DequeBenchmarkBase
{
    private Deque<int> _deque = null!;
    private List<int> _list = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();

        // Start the deque part way through its array, so reads cross the wrap as they would in use.
        _deque = new Deque<int>(N);
        for (int i = 0; i < N / 2; i++) _deque.AddLast(0);
        for (int i = 0; i < N / 2; i++) _deque.RemoveFirst();
        _deque.AddRange(Values);
        _list = [.. Values];
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Deque[i]")]
    public int Deque()
    {
        int sum = 0;
        foreach (int i in RandomIndexes) sum += _deque[i];
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "List[i]")]
    public int List()
    {
        int sum = 0;
        foreach (int i in RandomIndexes) sum += _list[i];
        return sum;
    }
}

/// <summary>Summing every element with foreach.</summary>
public class DequeEnumerationBenchmarks : DequeBenchmarkBase
{
    private Deque<int> _deque = null!;
    private List<int> _list = null!;
    private LinkedList<int> _linked = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _deque = new Deque<int>(Values);
        _list = [.. Values];
        _linked = new LinkedList<int>(Values);
    }

    [Benchmark(Description = "Deque foreach")]
    public long Deque()
    {
        long sum = 0;
        foreach (int value in _deque) sum += value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "LinkedList foreach")]
    public long Linked()
    {
        long sum = 0;
        foreach (int value in _linked) sum += value;
        return sum;
    }

    [Benchmark(Description = "List foreach")]
    public long List()
    {
        long sum = 0;
        foreach (int value in _list) sum += value;
        return sum;
    }
}
