using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// DoublyLinkedList<int> against LinkedList<int> (the baseline), and against List<int> or Queue<int> where those
// would do the same job.

/// <summary>Shared data: N random values and random node indexes.</summary>
public abstract class DoublyLinkedListBenchmarkBase
{
    protected const int Operations = 1_000;

    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected int[] Values = [];
    protected int[] RandomIndexes = [];

    protected void CreateData()
    {
        Random random = BenchmarkData.NewRandom();
        Values = BenchmarkData.RandomInts(random, N);
        RandomIndexes = BenchmarkData.RandomInts(random, Operations, N);
    }
}

/// <summary>Appending N values.</summary>
public class DoublyLinkedListAddBenchmarks : DoublyLinkedListBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateData();

    [Benchmark(Description = "DoublyLinkedList.AddLast")]
    public DoublyLinkedList<int> Doubly()
    {
        var list = new DoublyLinkedList<int>();
        foreach (int value in Values) list.AddLast(value);
        return list;
    }

    [Benchmark(Baseline = true, Description = "LinkedList.AddLast")]
    public LinkedList<int> Bcl()
    {
        var list = new LinkedList<int>();
        foreach (int value in Values) list.AddLast(value);
        return list;
    }

    [Benchmark(Description = "List.Add")]
    public List<int> List()
    {
        var list = new List<int>();
        foreach (int value in Values) list.Add(value);
        return list;
    }
}

/// <summary>Summing every element with foreach.</summary>
public class DoublyLinkedListEnumerationBenchmarks : DoublyLinkedListBenchmarkBase
{
    private DoublyLinkedList<int> _doubly = null!;
    private LinkedList<int> _bcl = null!;
    private List<int> _list = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _doubly = new DoublyLinkedList<int>(Values);
        _bcl = new LinkedList<int>(Values);
        _list = [.. Values];
    }

    [Benchmark(Description = "DoublyLinkedList foreach")]
    public long Doubly()
    {
        long sum = 0;
        foreach (int value in _doubly) sum += value;
        return sum;
    }

    [Benchmark(Baseline = true, Description = "LinkedList foreach")]
    public long Bcl()
    {
        long sum = 0;
        foreach (int value in _bcl) sum += value;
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

/// <summary>Move-to-front, as in an LRU cache: Operations moves of random nodes to the front.</summary>
public class DoublyLinkedListMoveToFrontBenchmarks : DoublyLinkedListBenchmarkBase
{
    private DoublyLinkedList<int> _doubly = null!;
    private DoublyLinkedListNode<int>[] _doublyNodes = [];
    private LinkedList<int> _bcl = null!;
    private LinkedListNode<int>[] _bclNodes = [];

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _doubly = new DoublyLinkedList<int>();
        _doublyNodes = Values.Select(v => _doubly.AddLast(v)).ToArray();
        _bcl = new LinkedList<int>();
        _bclNodes = Values.Select(v => _bcl.AddLast(v)).ToArray();
    }

    [Benchmark(OperationsPerInvoke = Operations, Description = "DoublyLinkedList.MoveFirst")]
    public void Doubly()
    {
        foreach (int i in RandomIndexes) _doubly.MoveFirst(_doublyNodes[i]);
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Operations, Description = "LinkedList Remove + AddFirst")]
    public void Bcl()
    {
        foreach (int i in RandomIndexes)
        {
            LinkedListNode<int> node = _bclNodes[i];
            _bcl.Remove(node);
            _bcl.AddFirst(node);
        }
    }
}

/// <summary>Round robin: Operations turns, each moving the current item to the back.</summary>
public class DoublyLinkedListRoundRobinBenchmarks : DoublyLinkedListBenchmarkBase
{
    private DoublyLinkedList<int> _doubly = null!;
    private LinkedList<int> _bcl = null!;
    private Queue<int> _queue = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _doubly = new DoublyLinkedList<int>(Values) { IsCircular = true };
        _bcl = new LinkedList<int>(Values);
        _queue = new Queue<int>(Values);
    }

    [Benchmark(OperationsPerInvoke = Operations, Description = "DoublyLinkedList.Rotate(1)")]
    public void Doubly()
    {
        for (int i = 0; i < Operations; i++) _doubly.Rotate(1);
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Operations, Description = "LinkedList RemoveFirst + AddLast(node)")]
    public void Bcl()
    {
        for (int i = 0; i < Operations; i++)
        {
            LinkedListNode<int> node = _bcl.First!;
            _bcl.RemoveFirst();
            _bcl.AddLast(node);
        }
    }

    [Benchmark(OperationsPerInvoke = Operations, Description = "Queue Dequeue + Enqueue")]
    public void Queue()
    {
        for (int i = 0; i < Operations; i++) _queue.Enqueue(_queue.Dequeue());
    }
}

/// <summary>Concatenating two lists of N / 2 elements and splitting them apart again.</summary>
public class DoublyLinkedListSpliceBenchmarks : DoublyLinkedListBenchmarkBase
{
    private DoublyLinkedList<int> _doublyA = null!, _doublyB = null!;
    private DoublyLinkedListNode<int> _doublyMiddle = null!;
    private LinkedList<int> _bclA = null!, _bclB = null!;
    private LinkedListNode<int> _bclMiddle = null!;

    [GlobalSetup]
    public void Setup()
    {
        CreateData();
        _doublyA = new DoublyLinkedList<int>(Values.Take(N / 2));
        _doublyB = new DoublyLinkedList<int>(Values.Skip(N / 2));
        _doublyMiddle = _doublyA.Last!;
        _bclA = new LinkedList<int>(Values.Take(N / 2));
        _bclB = new LinkedList<int>(Values.Skip(N / 2));
        _bclMiddle = _bclA.Last!;
    }

    [Benchmark(Description = "DoublyLinkedList SpliceLast + SplitAfter")]
    public DoublyLinkedList<int> Doubly()
    {
        _doublyA.SpliceLast(_doublyB);
        _doublyB = _doublyA.SplitAfter(_doublyMiddle);
        return _doublyB;
    }

    [Benchmark(Baseline = true, Description = "LinkedList move node by node, both ways")]
    public LinkedList<int> Bcl()
    {
        while (_bclB.First is { } node)
        {
            _bclB.RemoveFirst();
            _bclA.AddLast(node);
        }

        while (_bclMiddle.Next is { } node)
        {
            _bclA.Remove(node);
            _bclB.AddLast(node);
        }

        return _bclB;
    }
}

/// <summary>Sorting N random values in a linked list.</summary>
public class DoublyLinkedListSortBenchmarks : DoublyLinkedListBenchmarkBase
{
    private DoublyLinkedList<int> _doubly = null!;
    private LinkedList<int> _bcl = null!;

    [GlobalSetup]
    public void Setup() => CreateData();

    [IterationSetup]
    public void Reset()
    {
        _doubly = new DoublyLinkedList<int>(Values);
        _bcl = new LinkedList<int>(Values);
    }

    [Benchmark(Description = "DoublyLinkedList.Sort")]
    public void Doubly() => _doubly.Sort();

    [Benchmark(Baseline = true, Description = "LinkedList: copy out, Array.Sort, write values back")]
    public void Bcl()
    {
        int[] values = new int[_bcl.Count];
        _bcl.CopyTo(values, 0);
        Array.Sort(values);
        int i = 0;
        for (LinkedListNode<int>? node = _bcl.First; node is not null; node = node.Next) node.Value = values[i++];
    }
}
