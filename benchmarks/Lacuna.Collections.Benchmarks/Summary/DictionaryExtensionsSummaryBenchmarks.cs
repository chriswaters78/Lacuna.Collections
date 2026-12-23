using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Lacuna.Collections.Benchmarks;

/// <summary>A dictionary of 1,000 keys, against looking a key up and then setting it.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[IterationTime(100)]
public class DictionaryExtensionsSummaryBenchmarks
{
    private const int N = 1_000;
    private int[] _probes = [];
    private string _text = "";
    private Range[] _words = [];
    private readonly Dictionary<int, int> _counts = [];
    private readonly Dictionary<int, List<int>> _lists = [];
    private readonly Dictionary<string, int> _wordCounts = [];

    [GlobalSetup]
    public void Setup()
    {
        Random random = BenchmarkData.NewRandom();
        _probes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
        _words = new Range[BenchmarkData.Probes];
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < _words.Length; i++)
        {
            int start = text.Length;
            text.Append("word").Append(_probes[i]);
            _words[i] = start..text.Length;
        }

        _text = text.ToString();
        for (int i = 0; i < N; i++)
        {
            _counts.Add(i, 0);
            _lists.Add(i, []);
            _wordCounts.Add("word" + i, 0);
        }
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AddOrUpdate")]
    [BenchmarkCategory("Add one to a count")]
    public int Lacuna1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _counts.AddOrUpdate(_probes[i], 1, static (_, count) => count + 1);
        }

        return _counts.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "TryGetValue, then set")]
    [BenchmarkCategory("Add one to a count")]
    public int Net1()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            _counts.TryGetValue(_probes[i], out int count);
            _counts[_probes[i]] = count + 1;
        }

        return _counts.Count;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "GetOrAdd")]
    [BenchmarkCategory("Get the list for a key")]
    public long Lacuna2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            sum += _lists.GetOrAdd(_probes[i], static _ => []).Count;
        }

        return sum;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "TryGetValue, then Add")]
    [BenchmarkCategory("Get the list for a key")]
    public long Net2()
    {
        long sum = 0;
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            if (!_lists.TryGetValue(_probes[i], out List<int>? list)) _lists.Add(_probes[i], list = []);
            sum += list.Count;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BenchmarkData.Probes, Description = "AddOrUpdate by span")]
    [BenchmarkCategory("Count a word in some text")]
    public int Lacuna3()
    {
        var lookup = _wordCounts.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            lookup.AddOrUpdate(_text.AsSpan(_words[i]), 1, static (_, count) => count + 1);
        }

        return _wordCounts.Count;
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BenchmarkData.Probes, Description = "Substring, TryGetValue, then set")]
    [BenchmarkCategory("Count a word in some text")]
    public int Net3()
    {
        for (int i = 0; i < BenchmarkData.Probes; i++)
        {
            string word = _text[_words[i]];
            _wordCounts.TryGetValue(word, out int count);
            _wordCounts[word] = count + 1;
        }

        return _wordCounts.Count;
    }
}
