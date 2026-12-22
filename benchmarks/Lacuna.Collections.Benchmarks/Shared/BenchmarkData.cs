using System.Numerics;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

/// <summary>
/// Inputs and helpers shared by every benchmark class. All random data comes from <see cref="NewRandom"/>, so a
/// run is repeatable and every contender in a class sees exactly the same input.
/// </summary>
public static class BenchmarkData
{
    /// <summary>The seed for every benchmark's random data.</summary>
    public const int Seed = 12345;

    /// <summary>How many probes a per-operation benchmark averages over (its <c>OperationsPerInvoke</c>).</summary>
    public const int Probes = 1_000;

    /// <summary>Probes for O(n)-per-query workarounds, so a run at N = 100,000 stays short. Times are still per query.</summary>
    public const int SlowProbes = 50;

    /// <summary>Creates the generator every benchmark draws its data from.</summary>
    public static Random NewRandom() => new(Seed);

    /// <summary>Returns <paramref name="count"/> values drawn uniformly from [0, <paramref name="maxExclusive"/>).</summary>
    public static int[] RandomInts(Random random, int count, int maxExclusive = int.MaxValue)
    {
        var values = new int[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = random.Next(maxExclusive);
        }

        return values;
    }

    /// <summary>Returns <paramref name="count"/> values drawn uniformly from [<paramref name="min"/>, <paramref name="maxExclusive"/>).</summary>
    public static long[] RandomLongs(Random random, int count, long min, long maxExclusive)
    {
        var values = new long[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = random.NextInt64(min, maxExclusive);
        }

        return values;
    }

    /// <summary>
    /// Returns the <paramref name="count"/> distinct even values 0, 2, …, 2(count − 1) in random order. Probes drawn
    /// from [0, 2 × count) then hit about half the time.
    /// </summary>
    public static int[] DistinctEvenShuffled(Random random, int count)
    {
        var values = new int[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = 2 * i;
        }

        random.Shuffle(values);
        return values;
    }

    /// <summary>The index of the first key ≥ <paramref name="key"/>: a hand-written lower bound, as you would write over <see cref="SortedList{TKey, TValue}.Keys"/>.</summary>
    public static int LowerBound(IList<int> sortedKeys, int key)
    {
        int low = 0;
        int high = sortedKeys.Count;
        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            if (sortedKeys[mid] < key)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    /// <summary>The index of the first string that is ordinally ≥ <paramref name="value"/> in an ordinally sorted array.</summary>
    public static int LowerBound(string[] sorted, ReadOnlySpan<char> value)
    {
        int low = 0;
        int high = sorted.Length;
        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            if (sorted[mid].AsSpan().SequenceCompareTo(value) < 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    /// <summary>Sums a span with <see cref="Vector{T}"/>: the fastest way to sum a range of a plain array.</summary>
    public static long VectorSum(ReadOnlySpan<long> span)
    {
        var total = Vector<long>.Zero;
        ReadOnlySpan<Vector<long>> vectors = MemoryMarshal.Cast<long, Vector<long>>(span);
        foreach (Vector<long> v in vectors)
        {
            total += v;
        }

        long sum = Vector.Sum(total);
        for (int i = vectors.Length * Vector<long>.Count; i < span.Length; i++)
        {
            sum += span[i];
        }

        return sum;
    }

    /// <summary>Finds the minimum of a span with <see cref="Vector{T}"/> (<see cref="long.MaxValue"/> if it is empty).</summary>
    public static long VectorMin(ReadOnlySpan<long> span)
    {
        var lowest = new Vector<long>(long.MaxValue);
        ReadOnlySpan<Vector<long>> vectors = MemoryMarshal.Cast<long, Vector<long>>(span);
        foreach (Vector<long> v in vectors)
        {
            lowest = Vector.Min(lowest, v);
        }

        long min = long.MaxValue;
        for (int i = 0; i < Vector<long>.Count; i++)
        {
            min = Math.Min(min, lowest[i]);
        }

        for (int i = vectors.Length * Vector<long>.Count; i < span.Length; i++)
        {
            min = Math.Min(min, span[i]);
        }

        return min;
    }

    /// <summary>Finds the maximum of a span with <see cref="Vector{T}"/> (<see cref="int.MinValue"/> if it is empty).</summary>
    public static int VectorMax(ReadOnlySpan<int> span)
    {
        var highest = new Vector<int>(int.MinValue);
        ReadOnlySpan<Vector<int>> vectors = MemoryMarshal.Cast<int, Vector<int>>(span);
        foreach (Vector<int> v in vectors)
        {
            highest = Vector.Max(highest, v);
        }

        int max = int.MinValue;
        for (int i = 0; i < Vector<int>.Count; i++)
        {
            max = Math.Max(max, highest[i]);
        }

        for (int i = vectors.Length * Vector<int>.Count; i < span.Length; i++)
        {
            max = Math.Max(max, span[i]);
        }

        return max;
    }

    /// <summary>Adds <paramref name="delta"/> to every element of a span with <see cref="Vector{T}"/>.</summary>
    public static void VectorAdd(Span<long> span, long delta)
    {
        var add = new Vector<long>(delta);
        Span<Vector<long>> vectors = MemoryMarshal.Cast<long, Vector<long>>(span);
        for (int i = 0; i < vectors.Length; i++)
        {
            vectors[i] += add;
        }

        for (int i = vectors.Length * Vector<long>.Count; i < span.Length; i++)
        {
            span[i] += delta;
        }
    }
}

/// <summary>
/// Shared data for the sorted-set and sorted-dictionary benchmarks: N distinct even keys in random order, key
/// probes of which about half hit, and index probes.
/// </summary>
public abstract class SortedKeysBenchmarkBase
{
    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected int[] Keys = [];
    protected int[] ProbeKeys = [];
    protected int[] ProbeIndexes = [];

    protected void CreateKeys()
    {
        Random random = BenchmarkData.NewRandom();
        Keys = BenchmarkData.DistinctEvenShuffled(random, N);
        ProbeKeys = BenchmarkData.RandomInts(random, BenchmarkData.Probes, 2 * N);
        ProbeIndexes = BenchmarkData.RandomInts(random, BenchmarkData.Probes, N);
    }

    protected List<int> SortedListOfKeys()
    {
        var list = new List<int>(Keys);
        list.Sort();
        return list;
    }
}
