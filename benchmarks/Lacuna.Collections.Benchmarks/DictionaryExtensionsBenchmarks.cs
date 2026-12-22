using System.Runtime.InteropServices;
using System.Text;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

/// <summary>Shared data: <see cref="Operations"/> random keys drawn from <see cref="Distinct"/> distinct values.</summary>
public abstract class DictionaryExtensionsBenchmarkBase
{
    protected const int Operations = 100_000;

    [Params(1_000, 100_000)]
    public int Distinct { get; set; }

    protected int[] Keys = [];

    protected void CreateKeys()
    {
        Random random = BenchmarkData.NewRandom();
        int[] pool = BenchmarkData.RandomInts(random, Distinct);
        Keys = BenchmarkData.RandomInts(random, Operations, Distinct).Select(i => pool[i]).ToArray();
    }
}

/// <summary>Counting occurrences: the two-lookup pattern against <c>AddOrUpdate</c>.</summary>
public class DictionaryExtensionsCountBenchmarks : DictionaryExtensionsBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateKeys();

    [Benchmark(Baseline = true, Description = "TryGetValue, then set")]
    public int TryGetValueThenSet()
    {
        var counts = new Dictionary<int, int>();
        foreach (int key in Keys)
        {
            counts[key] = counts.TryGetValue(key, out int count) ? count + 1 : 1;
        }

        return counts.Count;
    }

    [Benchmark(Description = "AddOrUpdate")]
    public int AddOrUpdate()
    {
        var counts = new Dictionary<int, int>();
        foreach (int key in Keys)
        {
            counts.AddOrUpdate(key, 1, static (_, count) => count + 1);
        }

        return counts.Count;
    }

    [Benchmark(Description = "CollectionsMarshal ref ++")]
    public int CollectionsMarshalRef()
    {
        var counts = new Dictionary<int, int>();
        foreach (int key in Keys)
        {
            CollectionsMarshal.GetValueRefOrAddDefault(counts, key, out _)++;
        }

        return counts.Count;
    }
}

/// <summary>Grouping values into lists: the two-lookup pattern against <c>GetOrAdd</c> with a factory.</summary>
public class DictionaryExtensionsGroupBenchmarks : DictionaryExtensionsBenchmarkBase
{
    [GlobalSetup]
    public void Setup() => CreateKeys();

    [Benchmark(Baseline = true, Description = "TryGetValue, then Add")]
    public int TryGetValueThenAdd()
    {
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < Keys.Length; i++)
        {
            if (!groups.TryGetValue(Keys[i], out List<int>? list))
            {
                list = [];
                groups.Add(Keys[i], list);
            }

            list.Add(i);
        }

        return groups.Count;
    }

    [Benchmark(Description = "GetOrAdd(factory)")]
    public int GetOrAddFactory()
    {
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < Keys.Length; i++)
        {
            groups.GetOrAdd(Keys[i], static _ => []).Add(i);
        }

        return groups.Count;
    }
}

/// <summary>Counting words in text: a string per word against span lookups through an alternate lookup.</summary>
public class DictionaryExtensionsWordCountBenchmarks : DictionaryExtensionsBenchmarkBase
{
    private string _text = "";

    [GlobalSetup]
    public void Setup()
    {
        CreateKeys();
        var builder = new StringBuilder(Operations * 10);
        foreach (int key in Keys)
        {
            builder.Append('w').Append(key).Append(' ');
        }

        _text = builder.ToString();
    }

    [Benchmark(Baseline = true, Description = "ToString, TryGetValue, then set")]
    public int StringPerWord()
    {
        var counts = new Dictionary<string, int>();
        ReadOnlySpan<char> text = _text;
        foreach (Range range in text.Split(' '))
        {
            if (range.End.Value == range.Start.Value) continue;
            string word = text[range].ToString();
            counts[word] = counts.TryGetValue(word, out int count) ? count + 1 : 1;
        }

        return counts.Count;
    }

    [Benchmark(Description = "Span: TryGetValue, then set")]
    public int SpanTwoLookups()
    {
        var counts = new Dictionary<string, int>();
        var lookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ReadOnlySpan<char> text = _text;
        foreach (Range range in text.Split(' '))
        {
            if (range.End.Value == range.Start.Value) continue;
            ReadOnlySpan<char> word = text[range];
            lookup[word] = lookup.TryGetValue(word, out int count) ? count + 1 : 1;
        }

        return counts.Count;
    }

    [Benchmark(Description = "Span: AddOrUpdate")]
    public int SpanAddOrUpdate()
    {
        var counts = new Dictionary<string, int>();
        var lookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ReadOnlySpan<char> text = _text;
        foreach (Range range in text.Split(' '))
        {
            if (range.End.Value == range.Start.Value) continue;
            lookup.AddOrUpdate(text[range], 1, static (_, count) => count + 1);
        }

        return counts.Count;
    }
}
