using BenchmarkDotNet.Attributes;

namespace Lacuna.Collections.Benchmarks;

/// <summary>
/// Shared data for the Fenwick and segment tree benchmarks: N random <see cref="long"/> values and a stream of
/// <see cref="BenchmarkData.Probes"/> operations. Each operation is an update (of one index or of a range,
/// depending on the benchmark) or a range query. Ranges are uniformly random, so one covers N / 3 values on average.
/// Benchmarks that change the data leave it changed, which doesn't alter the cost of the next invocation.
/// </summary>
public abstract class RangeQueryBenchmarkBase
{
    [Params(1_000, 100_000)]
    public int N { get; set; }

    protected long[] Values = [];
    protected RangeOperation[] Operations = [];

    /// <summary>Creates the values and the operations, of which <paramref name="updatePercent"/>% are updates.</summary>
    protected void CreateData(int updatePercent)
    {
        Random random = BenchmarkData.NewRandom();
        Values = BenchmarkData.RandomLongs(random, N, -1_000_000, 1_000_000);
        Operations = new RangeOperation[BenchmarkData.Probes];
        for (int k = 0; k < Operations.Length; k++)
        {
            int a = random.Next(N + 1);
            int b = random.Next(N + 1);
            Operations[k] = new RangeOperation(
                IsUpdate: random.Next(100) < updatePercent,
                Index: random.Next(N),
                Start: Math.Min(a, b),
                Count: Math.Abs(a - b),
                Amount: random.NextInt64(-1_000, 1_000));
        }
    }

    /// <summary>Returns prefix sums of <see cref="Values"/>: element i is the sum of the first i values.</summary>
    protected long[] PrefixSums()
    {
        var prefix = new long[Values.Length + 1];
        for (int i = 0; i < Values.Length; i++)
        {
            prefix[i + 1] = prefix[i] + Values[i];
        }

        return prefix;
    }
}

/// <summary>
/// One operation of a <see cref="RangeQueryBenchmarkBase"/> stream. A point update uses <see cref="Index"/>; a range
/// update and a query use <see cref="Start"/> and <see cref="Count"/>.
/// </summary>
public readonly record struct RangeOperation(bool IsUpdate, int Index, int Start, int Count, long Amount);
