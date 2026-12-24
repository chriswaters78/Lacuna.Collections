using System.Diagnostics;
using System.Numerics;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// A log-linear histogram of durations in <see cref="Stopwatch"/> ticks: exact below 1,024 ticks, then 16 buckets per
/// doubling (within about 6%). Fixed size, so recording never allocates, and one per thread, so recording never
/// contends.
/// </summary>
internal static class LatencyHistogram
{
    private const int LinearBuckets = 1024;
    private const int LinearShift = 10;
    private const int SubBucketShift = 4;

    /// <summary>Buckets needed for any non-negative <see cref="long"/>.</summary>
    public const int BucketCount = LinearBuckets + ((63 - LinearShift) << SubBucketShift);

    public static int Bucket(long ticks)
    {
        if (ticks < LinearBuckets)
        {
            return ticks < 0 ? 0 : (int)ticks;
        }

        int octave = BitOperations.Log2((ulong)ticks);
        int sub = (int)(ticks >> (octave - SubBucketShift)) & ((1 << SubBucketShift) - 1);
        return LinearBuckets + ((octave - LinearShift) << SubBucketShift) + sub;
    }

    /// <summary>The smallest duration a bucket holds.</summary>
    public static long LowerBound(int bucket)
    {
        if (bucket < LinearBuckets)
        {
            return bucket;
        }

        int octave = ((bucket - LinearBuckets) >> SubBucketShift) + LinearShift;
        int sub = (bucket - LinearBuckets) & ((1 << SubBucketShift) - 1);
        return (1L << octave) + ((long)sub << (octave - SubBucketShift));
    }

    /// <summary>The duration below which <paramref name="fraction"/> of the recorded ones fall, in nanoseconds.</summary>
    public static double PercentileNanoseconds(long[] histogram, double fraction)
    {
        long total = histogram.Sum();
        if (total == 0)
        {
            return double.NaN;
        }

        long rank = (long)Math.Ceiling(fraction * total);
        long seen = 0;
        for (int bucket = 0; bucket < histogram.Length; bucket++)
        {
            seen += histogram[bucket];
            if (seen >= rank)
            {
                return LowerBound(bucket) * 1e9 / Stopwatch.Frequency;
            }
        }

        return double.NaN;
    }
}
