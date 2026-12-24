using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>
/// Tells the worker threads of a throughput run when to stop, and collects the latencies they sample when the run
/// measures them.
/// </summary>
public sealed class StopFlag
{
    private readonly long[][]? _latencies;
    private volatile bool _set;

    internal StopFlag(int threads, bool sampleLatency)
    {
        if (sampleLatency)
        {
            _latencies = new long[threads][];
            for (int i = 0; i < threads; i++)
            {
                _latencies[i] = new long[LatencyHistogram.BucketCount];
            }
        }
    }

    /// <summary>Whether the run is over. Check it every few dozen operations, not every one.</summary>
    public bool IsSet => _set;

    /// <summary>
    /// Whether the run measures latency: if so, time one call per batch with <see cref="Stopwatch.GetTimestamp"/>
    /// and pass the difference to <see cref="RecordLatency"/>.
    /// </summary>
    public bool SampleLatency => _latencies is not null;

    /// <summary>Records one call's duration, in <see cref="Stopwatch"/> ticks, for the given thread.</summary>
    public void RecordLatency(int thread, long ticks) => _latencies![thread][LatencyHistogram.Bucket(ticks)]++;

    internal void Set() => _set = true;

    /// <summary>Adds every thread's histogram into <paramref name="total"/>.</summary>
    internal void AddLatenciesTo(long[] total)
    {
        foreach (long[] histogram in _latencies ?? [])
        {
            for (int i = 0; i < histogram.Length; i++)
            {
                total[i] += histogram[i];
            }
        }
    }
}

/// <summary>
/// One implementation in a scenario. <see cref="Prepare"/> builds a fresh object for one run on the given number
/// of threads and returns each thread's body, which runs operations until the flag is set and returns how many it
/// completed.
/// </summary>
public sealed record ThroughputCandidate(string Name, Func<int, Func<int, StopFlag, long>> Prepare);

/// <summary>A workload measured for several implementations at several thread counts.</summary>
/// <param name="Name">The scenario's name, which <c>--filter</c> matches.</param>
/// <param name="Unit">What one counted operation is, for the table's caption.</param>
/// <param name="Supports">Which thread counts the scenario can run at (a producer and a consumer need two).</param>
/// <param name="Candidates">The implementations; the first few are usually the baselines.</param>
public sealed record ThroughputScenario(string Name, string Unit, Func<int, bool> Supports, IReadOnlyList<ThroughputCandidate> Candidates);

/// <summary>
/// Measures multi-threaded throughput, which BenchmarkDotNet isn't built for: each candidate runs on 1, 2, 4, 8 and
/// 16 dedicated threads for a fixed time, five times, and the table shows the median operations per microsecond and
/// the bytes allocated per operation in that run.
/// </summary>
/// <remarks>
/// <para>
/// Usage: <c>dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- throughput
/// [--filter text] [--candidates text,text] [--threads 1,2,4,8,16] [--seconds 1] [--runs 5] [--latency]</c>.
/// </para>
/// <para>
/// With <c>--latency</c>, candidates that support it time one call in each batch and a second table shows the 99th
/// and 99.9th percentile of those calls' durations, over every counted run. The timer is
/// <see cref="Stopwatch.GetTimestamp"/>; its resolution (<see cref="Stopwatch.Frequency"/>, 100 ns on most Windows
/// machines) is printed, and durations below it show as 0. Timing adds two timer reads per batch, so throughput
/// figures from a latency run are slightly low; take throughput from a run without it.
/// </para>
/// <para>
/// Each run starts the threads, lets them spin until every one is ready, then releases them together. The clock
/// runs from the release to the stop signal. Allocation is <see cref="GC.GetTotalAllocatedBytes(bool)"/> across
/// the run, for the whole process, so it includes the runner's own few hundred bytes. A warm-up run, not counted,
/// comes first.
/// </para>
/// <para>
/// On a hybrid processor (performance and efficiency cores) the operating system decides which core each thread
/// gets, so figures past the number of performance cores reflect the hardware as much as the structure.
/// </para>
/// </remarks>
public static class ThroughputRunner
{
    public static int Run(string[] args, IReadOnlyList<ThroughputScenario> scenarios)
    {
        int[] threadCounts = [1, 2, 4, 8, 16];
        double seconds = 1;
        int runs = 5;
        string? filter = null;
        string[]? candidateFilter = null;
        bool latency = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--threads":
                    threadCounts = [.. args[++i].Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture))];
                    break;
                case "--seconds":
                    seconds = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--runs":
                    runs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--filter":
                    filter = args[++i];
                    break;
                case "--candidates":
                    candidateFilter = args[++i].Split(',');
                    break;
                case "--latency":
                    latency = true;
                    break;
                default:
                    Console.Error.WriteLine($"Unknown option '{args[i]}'. Options: --filter text, --candidates text,text, --threads 1,2,4,8,16, --seconds 1, --runs 5, --latency.");
                    return 1;
            }
        }

        Console.WriteLine($"Throughput: {runs} runs of {seconds} s each, median shown. {Environment.ProcessorCount} logical processors, .NET {Environment.Version}, {(GCSettings() ? "server" : "workstation")} GC.");
        if (latency)
        {
            Console.WriteLine($"Latency: one call per batch timed; timer resolution {1e9 / Stopwatch.Frequency:0.#} ns.");
        }

        foreach (ThroughputScenario scenario in scenarios)
        {
            if (filter is not null && !scenario.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int[] counts = [.. threadCounts.Where(scenario.Supports)];
            if (counts.Length == 0)
            {
                continue;   // e.g. the one-to-one scenario in an oversubscribed run
            }

            var table = new StringBuilder();
            table.AppendLine();
            table.AppendLine($"### {scenario.Name}");
            table.AppendLine();
            table.AppendLine($"Median {scenario.Unit} per µs, and bytes allocated per operation, by thread count.");
            table.AppendLine();
            table.AppendLine("| Implementation | " + string.Join(" | ", counts.Select(n => $"{n} thr")) + " |");
            table.AppendLine("| --- |" + string.Concat(counts.Select(_ => " ---: |")));
            Console.WriteLine(table.ToString().TrimEnd());

            var latencyRows = new List<string>();
            foreach (ThroughputCandidate candidate in scenario.Candidates)
            {
                if (candidateFilter is not null && !candidateFilter.Any(c => candidate.Name.Contains(c, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var cells = new List<string>();
                var latencyCells = new List<string>();
                foreach (int threads in counts)
                {
                    Measure(candidate, threads, TimeSpan.FromSeconds(Math.Min(seconds, 0.2)), null);   // warm-up
                    var results = new List<(double OpsPerMicrosecond, double BytesPerOp)>();
                    long[]? histogram = latency ? new long[LatencyHistogram.BucketCount] : null;
                    for (int run = 0; run < runs; run++)
                    {
                        results.Add(Measure(candidate, threads, TimeSpan.FromSeconds(seconds), histogram));
                    }

                    results.Sort((a, b) => a.OpsPerMicrosecond.CompareTo(b.OpsPerMicrosecond));
                    (double ops, double bytes) = results[results.Count / 2];
                    cells.Add(string.Create(CultureInfo.InvariantCulture, $"{FormatOps(ops)} · {FormatBytes(bytes)}"));
                    if (histogram is not null)
                    {
                        latencyCells.Add(FormatLatency(histogram));
                    }
                }

                Console.WriteLine($"| {candidate.Name} | {string.Join(" | ", cells)} |");
                if (latencyCells.Any(c => c != "–"))
                {
                    latencyRows.Add($"| {candidate.Name} | {string.Join(" | ", latencyCells)} |");
                }
            }

            if (latencyRows.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine($"Latency of one call, p99 / p99.9, in µs, over all {runs} runs, by thread count.");
                Console.WriteLine();
                Console.WriteLine("| Implementation | " + string.Join(" | ", counts.Select(n => $"{n} thr")) + " |");
                Console.WriteLine("| --- |" + string.Concat(counts.Select(_ => " ---: |")));
                foreach (string row in latencyRows)
                {
                    Console.WriteLine(row);
                }
            }
        }

        return 0;
    }

    private static bool GCSettings() => System.Runtime.GCSettings.IsServerGC;

    private static string FormatOps(double ops) => ops switch
    {
        >= 100 => ops.ToString("0", CultureInfo.InvariantCulture),
        >= 10 => ops.ToString("0.0", CultureInfo.InvariantCulture),
        _ => ops.ToString("0.00", CultureInfo.InvariantCulture),
    };

    private static string FormatLatency(long[] histogram)
    {
        double p99 = LatencyHistogram.PercentileNanoseconds(histogram, 0.99);
        double p999 = LatencyHistogram.PercentileNanoseconds(histogram, 0.999);
        return double.IsNaN(p99) ? "–" : string.Create(CultureInfo.InvariantCulture, $"{FormatMicroseconds(p99)} / {FormatMicroseconds(p999)}");
    }

    private static string FormatMicroseconds(double nanoseconds)
    {
        double us = nanoseconds / 1000;
        return us switch
        {
            >= 100 => us.ToString("0", CultureInfo.InvariantCulture),
            >= 10 => us.ToString("0.0", CultureInfo.InvariantCulture),
            _ => us.ToString("0.0#", CultureInfo.InvariantCulture),
        };
    }

    private static string FormatBytes(double bytes) => bytes < 0.05 ? "0 B" : bytes.ToString("0.0", CultureInfo.InvariantCulture) + " B";

    /// <summary>One run: returns operations per microsecond and bytes allocated per operation.</summary>
    private static (double OpsPerMicrosecond, double BytesPerOp) Measure(ThroughputCandidate candidate, int threads, TimeSpan duration, long[]? latencies)
    {
        Func<int, StopFlag, long> body = candidate.Prepare(threads);
        var stop = new StopFlag(threads, latencies is not null);
        long[] counts = new long[threads];
        int ready = 0;
        int go = 0;
        var workers = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            int index = i;
            workers[i] = new Thread(() =>
            {
                Interlocked.Increment(ref ready);
                while (Volatile.Read(ref go) == 0)
                {
                    Thread.SpinWait(20);
                }

                counts[index] = body(index, stop);
            })
            {
                IsBackground = true,
            };
            workers[i].Start();
        }

        while (Volatile.Read(ref ready) < threads)
        {
            Thread.Yield();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        long start = Stopwatch.GetTimestamp();
        Volatile.Write(ref go, 1);
        Thread.Sleep(duration);
        stop.Set();
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        foreach (Thread worker in workers)
        {
            worker.Join();
        }

        long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        if (latencies is not null)
        {
            stop.AddLatenciesTo(latencies);
        }

        long total = counts.Sum();
        return (total / (elapsed.TotalMilliseconds * 1000), total == 0 ? 0 : (double)allocated / total);
    }
}
