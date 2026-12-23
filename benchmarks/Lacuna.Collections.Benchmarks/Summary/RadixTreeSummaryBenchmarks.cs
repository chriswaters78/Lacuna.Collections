using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>100,000 words, against <see cref="Dictionary{TKey, TValue}"/>.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class RadixTreeSummaryBenchmarks
{
    private const int N = 100_000;
    private string[] _hits = [];
    private string[] _prefixes = [];
    private string[] _texts = [];
    private RadixTree<int> _lacuna = [];
    private Dictionary<string, int> _net = [];

    [GlobalSetup]
    public void Setup()
    {
        string[] syllables = ["ka", "ri", "mo", "to", "na", "shi", "ru", "te", "ra", "ko", "su", "mi", "ne", "ha", "lo", "ve"];
        Random random = BenchmarkData.NewRandom();
        while (_net.Count < N)
        {
            string word = string.Concat(Enumerable.Range(0, random.Next(2, 7)).Select(_ => syllables[random.Next(syllables.Length)]));
            if (_net.TryAdd(word, _net.Count)) _lacuna.Add(word, _net.Count - 1);
        }

        string[] words = [.. _net.Keys];
        _hits = [.. BenchmarkData.RandomInts(random, BenchmarkData.Probes, N).Select(i => new string(words[i]))];
        _prefixes = [.. _hits.Select(w => w[..Math.Min(6, w.Length)])];
        _texts = [.. _hits.Select(w => w + "kamoto")];
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixTree")]
    [BenchmarkCategory("Look up a word")]
    public long Lacuna1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_lacuna.TryGetValue(_hits[i], out int value)) sum += value;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Dictionary")]
    [BenchmarkCategory("Look up a word")]
    public long Net1()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (_net.TryGetValue(_hits[i], out int value)) sum += value;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixTree")]
    [BenchmarkCategory("Remove a word and add it back")]
    public int Lacuna2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _lacuna.Remove(_hits[i]);
            _lacuna.Add(_hits[i], i);
        }

        return _lacuna.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Dictionary")]
    [BenchmarkCategory("Remove a word and add it back")]
    public int Net2()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _net.Remove(_hits[i]);
            _net.Add(_hits[i], i);
        }

        return _net.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixTree")]
    [BenchmarkCategory("List the words that start with six letters")]
    public long Lacuna3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            foreach ((string word, _) in _lacuna.EnumeratePrefix(_prefixes[i])) sum += word.Length;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Dictionary")]
    [BenchmarkCategory("List the words that start with six letters")]
    public long Net3()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach ((string word, _) in _net)
            {
                if (word.StartsWith(_prefixes[i], StringComparison.Ordinal)) sum += word.Length;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "RadixTree")]
    [BenchmarkCategory("Count the words that start with six letters")]
    public long Lacuna4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lacuna.CountPrefix(_prefixes[i]);
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.SlowProbes, Description = "Dictionary")]
    [BenchmarkCategory("Count the words that start with six letters")]
    public long Net4()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.SlowProbes; i++)
        {
            foreach (string word in _net.Keys)
            {
                if (word.StartsWith(_prefixes[i], StringComparison.Ordinal)) sum++;
            }
        }

        return sum;
    }
}
