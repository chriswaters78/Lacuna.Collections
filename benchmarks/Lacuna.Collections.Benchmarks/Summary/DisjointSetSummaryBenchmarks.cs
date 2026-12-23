using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 items, against a <see cref="Dictionary{TKey, TValue}"/> from each item to the list of its group.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class DisjointSetSummaryBenchmarks
{
    private const int N = 100_000;
    private int[] _a = [];
    private int[] _b = [];
    private DisjointSet<int> _lacuna = null!;
    private Dictionary<int, List<int>> _net = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _a = BenchmarkData.RandomInts(random, N, N);
        _b = BenchmarkData.RandomInts(random, N, N);
        _lacuna = new(Enumerable.Range(0, N));
        _net = SummaryGroups.Create(N);
        for (int i = 0; i < N / 2; i++)
        {
            _lacuna.Union(_a[i], _b[i]);
            SummaryGroups.Merge(_net, _a[i], _b[i]);
        }
    }

    [Benchmark(Description = "DisjointSet")]
    [BenchmarkCategory("Add 100,000 items and merge 100,000 pairs")]
    public int Lacuna1()
    {
        var groups = new DisjointSet<int>(Enumerable.Range(0, N));
        for (int i = 0; i < N; i++) groups.Union(_a[i], _b[i]);
        return groups.SizeOf(0);
    }

    [Benchmark(Baseline = true, Description = "Dictionary of groups")]
    [BenchmarkCategory("Add 100,000 items and merge 100,000 pairs")]
    public int Net1()
    {
        Dictionary<int, List<int>> groups = SummaryGroups.Create(N);
        for (int i = 0; i < N; i++) SummaryGroups.Merge(groups, _a[i], _b[i]);
        return groups[0].Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "DisjointSet")]
    [BenchmarkCategory("Check whether two items are in the same group")]
    public int Lacuna2()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.AreConnected(_a[^(i + 1)], _b[^(i + 1)])) found++;
        }

        return found;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Dictionary of groups")]
    [BenchmarkCategory("Check whether two items are in the same group")]
    public int Net2()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_net[_a[^(i + 1)]] == _net[_b[^(i + 1)]]) found++;
        }

        return found;
    }
}
