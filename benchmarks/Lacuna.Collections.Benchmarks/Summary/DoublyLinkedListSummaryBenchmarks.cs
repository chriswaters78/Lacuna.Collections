using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 items, against <see cref="LinkedList{T}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class DoublyLinkedListSummaryBenchmarks
{
    private const int N = 100_000;
    private DoublyLinkedList<int> _lacuna = [];
    private LinkedList<int> _net = [];
    private DoublyLinkedListNode<int>[] _lacunaNodes = [];
    private LinkedListNode<int>[] _netNodes = [];
    private readonly DoublyLinkedList<int> _front = new(Enumerable.Range(0, N / 2)), _back = new(Enumerable.Range(0, N / 2));
    private readonly LinkedList<int> _netFront = new(Enumerable.Range(0, N / 2)), _netBack = new(Enumerable.Range(0, N / 2));

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _lacuna = new(Enumerable.Range(0, N));
        _net = new(Enumerable.Range(0, N));
        int[] picks = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
        var lacunaNodes = new DoublyLinkedListNode<int>[N];
        var netNodes = new LinkedListNode<int>[N];
        int index = 0;
        for (var node = _lacuna.First; node is not null; node = node.Next) lacunaNodes[index++] = node;
        index = 0;
        for (var node = _net.First; node is not null; node = node.Next) netNodes[index++] = node;
        _lacunaNodes = [.. picks.Select(p => lacunaNodes[p])];
        _netNodes = [.. picks.Select(p => netNodes[p])];
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "DoublyLinkedList")]
    [BenchmarkCategory("Add to the end and remove from the front")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _front.AddLast(i);
            _front.RemoveFirst();
        }

        return _front.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "LinkedList")]
    [BenchmarkCategory("Add to the end and remove from the front")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _netFront.AddLast(i);
            _netFront.RemoveFirst();
        }

        return _netFront.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "DoublyLinkedList")]
    [BenchmarkCategory("Move an item to the front")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.MoveFirst(_lacunaNodes[i]);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "LinkedList")]
    [BenchmarkCategory("Move an item to the front")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Remove(_netNodes[i]);
            _net.AddFirst(_netNodes[i]);
        }

        return _net.Count;
    }

    [Benchmark(Description = "DoublyLinkedList")]
    [BenchmarkCategory("Join two lists of 50,000 items and split them again")]
    public int Lacuna3()
    {
        DoublyLinkedListNode<int> last = _front.Last!;
        _front.SpliceLast(_back);
        _back.SpliceLast(_front.SplitAfter(last));
        return _back.Count;
    }

    [Benchmark(Baseline = true, Description = "LinkedList")]
    [BenchmarkCategory("Join two lists of 50,000 items and split them again")]
    public int Net3()
    {
        for (int i = 0; i < N / 2; i++)
        {
            LinkedListNode<int> node = _netBack.First!;
            _netBack.RemoveFirst();
            _netFront.AddLast(node);
        }

        for (int i = 0; i < N / 2; i++)
        {
            LinkedListNode<int> node = _netFront.Last!;
            _netFront.RemoveLast();
            _netBack.AddFirst(node);
        }

        return _netBack.Count;
    }
}
