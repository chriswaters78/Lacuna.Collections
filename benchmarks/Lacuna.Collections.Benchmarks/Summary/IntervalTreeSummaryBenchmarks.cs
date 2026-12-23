using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 bookings, against a <see cref="List{T}"/> of them.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class IntervalTreeSummaryBenchmarks
{
    private const int N = 100_000;
    private (int Start, int End, int Id)[] _bookings = [];
    private int[] _probes = [];
    private int[] _picks = [];
    private int _next;   // walks through the random data, so that no two rounds repeat the same changes
    private readonly IntervalTree<int, int> _lacuna = new();
    private List<(int Start, int End, int Id)> _net = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _bookings = new (int, int, int)[N];
        for (int i = 0; i < N; i++)
        {
            int start = random.Next(20 * N);
            _bookings[i] = (start, start + random.Next(1, 20), i);
            _lacuna.Add(start, _bookings[i].End, i);
        }

        _net = [.. _bookings];
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, 20 * N);
        _picks = BenchmarkData.RandomInts(random, N, N);
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalTree")]
    [BenchmarkCategory("Check whether a booking clashes")]
    public int Lacuna1()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.AnyOverlapping(_probes[i], _probes[i] + 10)) found++;
        }

        return found;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "List")]
    [BenchmarkCategory("Check whether a booking clashes")]
    public int Net1()
    {
        int found = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach (var (start, end, _) in _net)
            {
                if (start < _probes[i] + 10 && _probes[i] < end)
                {
                    found++;
                    break;
                }
            }
        }

        return found;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalTree")]
    [BenchmarkCategory("Find everything on at one moment")]
    public long Lacuna2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            foreach ((_, int id) in _lacuna.EnumerateContaining(_probes[i])) sum += id;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "List")]
    [BenchmarkCategory("Find everything on at one moment")]
    public long Net2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach (var (start, end, id) in _net)
            {
                if (start <= _probes[i] && _probes[i] < end) sum += id;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IntervalTree")]
    [BenchmarkCategory("Remove a booking and add it back")]
    public int Lacuna3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            var (start, end, id) = _bookings[_picks[_next++ % N]];
            _lacuna.Remove(start, end, id);
            _lacuna.Add(start, end, id);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "List")]
    [BenchmarkCategory("Remove a booking and add it back")]
    public int Net3()
    {
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            var booking = _bookings[_picks[_next++ % N]];
            _net.Remove(booking);
            _net.Add(booking);
        }

        return _net.Count;
    }
}
