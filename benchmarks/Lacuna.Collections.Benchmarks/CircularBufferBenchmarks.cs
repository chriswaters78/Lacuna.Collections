using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// CircularBuffer<long> against Queue<long> kept at a fixed size (the baseline: what a .NET developer would otherwise
// use for "the last N items"), and against Deque<long> used the same way.

/// <summary>Shared data: a full buffer of N random values.</summary>
public abstract class CircularBufferBenchmarkBase
{
    protected const int Probes = BenchmarkData.Probes;

    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected long[] Values = [];
    protected int[] RandomIndexes = [];

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        Values = BenchmarkData.RandomLongs(random, N, 0, 1_000_000);
        RandomIndexes = BenchmarkData.RandomInts(random, Probes, N);
    }
}

/// <summary>Adding to a full buffer of N, so each add drops the oldest element.</summary>
public class CircularBufferAddBenchmarks : CircularBufferBenchmarkBase
{
    private CircularBuffer<long> _buffer = null!;
    private Queue<long> _queue = null!;
    private Deque<long> _deque = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _buffer = new CircularBuffer<long>(N, Values);
        _queue = new Queue<long>(Values);
        _deque = new Deque<long>(Values);
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "CircularBuffer.AddLast (overwrites)")]
    public void Buffer()
    {
        for (int i = 0; i < Probes; i++) _buffer.AddLast(i);
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Probes, Description = "Queue Dequeue + Enqueue")]
    public void Queue()
    {
        for (int i = 0; i < Probes; i++)
        {
            _queue.Dequeue();
            _queue.Enqueue(i);
        }
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "Deque RemoveFirst + AddLast")]
    public void Deque()
    {
        for (int i = 0; i < Probes; i++)
        {
            _deque.RemoveFirst();
            _deque.AddLast(i);
        }
    }
}

/// <summary>Summing the contents of a full, wrapped buffer of N, as a moving average would. Total.</summary>
public class CircularBufferSumBenchmarks : CircularBufferBenchmarkBase
{
    private CircularBuffer<long> _buffer = null!;
    private Queue<long> _queue = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();

        // Add N / 2 more values, so the contents wrap half way through the storage.
        _buffer = new CircularBuffer<long>(N, Values);
        _queue = new Queue<long>(Values);
        for (int i = 0; i < N / 2; i++)
        {
            _buffer.AddLast(Values[i]);
            _queue.Dequeue();
            _queue.Enqueue(Values[i]);
        }
    }

    [Benchmark(Description = "CircularBuffer GetSpans + vector sum")]
    public long Spans()
    {
        _buffer.GetSpans(out ReadOnlySpan<long> first, out ReadOnlySpan<long> second);
        return BenchmarkData.VectorSum(first) + BenchmarkData.VectorSum(second);
    }

    [Benchmark(Description = "CircularBuffer foreach")]
    public long Foreach()
    {
        long sum = 0;
        foreach (long value in _buffer) sum += value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "Queue foreach")]
    public long Queue()
    {
        long sum = 0;
        foreach (long value in _queue) sum += value;
        return sum;
    }
}

/// <summary>Reading the element at a random position, such as "the 10th most recent".</summary>
public class CircularBufferIndexBenchmarks : CircularBufferBenchmarkBase
{
    private CircularBuffer<long> _buffer = null!;
    private Queue<long> _queue = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _buffer = new CircularBuffer<long>(N, Values);
        _queue = new Queue<long>(Values);
        for (int i = 0; i < N / 2; i++)
        {
            _buffer.AddLast(i);
            _queue.Dequeue();
            _queue.Enqueue(i);
        }
    }

    [Benchmark(OperationsPerInvoke = Probes, Description = "CircularBuffer[i]")]
    public long Buffer()
    {
        long sum = 0;
        foreach (int i in RandomIndexes) sum += _buffer[i];
        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Queue.ElementAt(i)")]
    public long Queue()
    {
        long sum = 0;
        for (int p = 0; p < BenchmarkData.SlowProbes; p++) sum += _queue.ElementAt(RandomIndexes[p]);
        return sum;
    }
}
