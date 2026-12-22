using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

// SortedBag<int>: a sliding-window percentile. Each step removes the oldest observation, adds a new one, and reads the
// 95th percentile (nearest rank). The window holds W observations drawn uniformly from D distinct values. Compared with
// SortedDictionary<int, long> of counts and a walk over the counts to the rank (the baseline: what is usually written
// with the BCL), and with IndexableSkipList<int> holding every copy, whose index is the rank. Times are per step.

/// <summary>Sliding-window 95th percentile: remove the oldest, add a new observation, read p95.</summary>
public class SortedBagBenchmarks
{
    /// <summary>Observations in the window.</summary>
    [Params(10_000, 1_000_000)]
    public int W { get; set; }

    /// <summary>Distinct values the observations are drawn from.</summary>
    [Params(100, 10_000)]
    public int D { get; set; }

    private int[] _window = [];
    private int[] _incoming = [];
    private int _position;
    private int _next;

    private SortedBag<int> _bag = null!;
    private SortedDictionary<int, long> _counts = null!;
    private IndexableSkipList<int> _copies = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _window = BenchmarkData.RandomInts(random, W, D);
        _incoming = BenchmarkData.RandomInts(random, 1 << 16, D);
        _position = 0;
        _next = 0;

        _bag = new SortedBag<int>(_window);
        _counts = [];
        foreach (int value in _window)
        {
            _counts[value] = _counts.GetValueOrDefault(value) + 1;
        }

        _copies = new IndexableSkipList<int>(_window);
    }

    /// <summary>The observation that leaves the window and the one that joins it, in the same order for every contender.</summary>
    private (int Old, int New) Slide()
    {
        int old = _window[_position];
        int fresh = _incoming[_next];
        _window[_position] = fresh;
        _position = _position + 1 == _window.Length ? 0 : _position + 1;
        _next = (_next + 1) & (_incoming.Length - 1);
        return (old, fresh);
    }

    /// <summary>⌈0.95 · n⌉, the 1-based nearest rank of the 95th percentile.</summary>
    private static long Rank95(long n) => (95 * n + 99) / 100;

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedBag: Remove + Add + GetQuantile")]
    public long SortedBag()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            (int old, int fresh) = Slide();
            _bag.Remove(old);
            _bag.Add(fresh);
            sum += _bag.GetQuantile(0.95m);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "IndexableSkipList of every copy: Remove + Add + this[rank]")]
    public long IndexableSkipListOfCopies()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            (int old, int fresh) = Slide();
            _copies.Remove(old);
            _copies.Add(fresh);
            sum += _copies[(int)Rank95(_copies.Count) - 1];
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "SortedDictionary of counts: update + walk to the rank")]
    public long SortedDictionaryOfCounts()
    {
        long sum = 0;
        long total = W;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            (int old, int fresh) = Slide();
            long left = _counts[old] - 1;
            if (left == 0)
            {
                _counts.Remove(old);
            }
            else
            {
                _counts[old] = left;
            }

            _counts[fresh] = _counts.GetValueOrDefault(fresh) + 1;

            long rank = Rank95(total);
            long running = 0;
            foreach (KeyValuePair<int, long> entry in _counts)
            {
                running += entry.Value;
                if (running >= rank)
                {
                    sum += entry.Key;
                    break;
                }
            }
        }

        return sum;
    }
}
