using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>
/// Measures exactly what each concurrent collection keeps in memory during and after a mixed workload:
/// <c>-- memory-mixed [validate] [bags] [tables] [targets] [--runs 3] [--filter text]</c>, all four parts by default.
/// </summary>
/// <remarks>
/// <para>
/// Every candidate runs in a child process of its own, in which nothing else happens. At each checkpoint its threads
/// are parked and this process reads its heap with <see cref="HeapWalker"/>. The GC's own API can't do that: it gives
/// totals, not types or paths. It serves as a check instead, since what a walk adds up to has to match the growth in
/// the GC's live bytes, and it gives the collection counts and pauses.
/// </para>
/// <para>
/// A checkpoint marked "no collection" shows the heap as the workload left it, garbage included; before every other one,
/// a full collection leaves only what is reachable. Each figure is the median of the runs, with the range where they differ.
/// </para>
/// </remarks>
internal static class MixedMemory
{
    public const string Command = "memory-mixed";
    public const string ChildCommand = "memory-mixed-child";

    private sealed record Part(string Name, string Title, IReadOnlyList<(string Name, bool Alone, Action Run)> Cases);

    private sealed record Stopped(Checkpoint At, HeapReading Heap);

    private static readonly IReadOnlyList<Part> Parts =
    [
        new("validate", "Validation: cases with known answers", MemoryValidation.Cases),
        new("bags", "Queues and stacks: mixed workload", [.. MixedBags.Candidates.Select(c => (c.Name, true, (Action)(() => MixedBags.Run(c.Name))))]),
        new("tables", "Sets and dictionaries: mixed workload", [.. MixedTables.Candidates.Select(c => (c.Name, true, (Action)(() => MixedTables.Run(c.Name))))]),
        new("targets", "Single causes", MemoryTargets.Cases),
    ];

    /// <summary>Runs one case in this process, for the parent.</summary>
    public static int RunChild(string[] args)
    {
        Parts.Single(p => p.Name == args[0]).Cases.Single(c => c.Name == args[1]).Run();
        return 0;
    }

    public static int Run(string[] args)
    {
        int runs = 3;
        string filter = "";
        var chosen = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--runs" when i + 1 < args.Length:
                    runs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--filter" when i + 1 < args.Length:
                    filter = args[++i];
                    break;
                case string name when Parts.Any(p => p.Name == name):
                    chosen.Add(name);
                    break;
                default:
                    Console.Error.WriteLine($"Usage: {Command} [{string.Join("] [", Parts.Select(p => p.Name))}] [--runs 3] [--filter text]");
                    return 1;
            }
        }

        List<Part> parts = [.. Parts.Where(p => chosen.Count == 0 || chosen.Contains(p.Name))
            .Select(p => p with { Cases = [.. p.Cases.Where(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))] })
            .Where(p => p.Cases.Count > 0)];
        if (parts.Count == 0)
        {
            Console.Error.WriteLine($"No case has '{filter}' in its name.");
            return 1;
        }

        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine($"{Environment.ProcessorCount} processors, .NET {Environment.Version}, {(System.Runtime.GCSettings.IsServerGC ? "server" : "workstation")} GC, {runs} runs of each case");
        bool valid = true;
        foreach (Part part in parts)
        {
            var clock = Stopwatch.StartNew();
            Console.WriteLine();
            Console.WriteLine($"# {part.Title}");
            Dictionary<string, List<List<Stopped>>> measured = MeasureAll(part.Name, part.Cases, runs);
            foreach ((string name, _, _) in part.Cases)
            {
                List<List<Stopped>> results = measured[name];
                Console.WriteLine();
                Console.WriteLine($"## {name}");
                Console.WriteLine();
                valid &= part.Name != "validate" || Check(name, results);
                valid &= !results.SelectMany(r => r).Any(IsWrong);
                Report(results);
            }

            Console.WriteLine();
            Console.WriteLine($"({part.Name}: {clock.Elapsed.TotalSeconds:F0} s)");
        }

        return valid ? 0 : 1;
    }

    // ---- Measuring ----

    /// <summary>
    /// Runs every case the given number of times, up to four children at once. Those that must have the machine to
    /// themselves take turns: one works while the others are parked and have their heaps read, which takes a core each. The
    /// rest come afterwards and don't wait for each other: they have one thread and are judged by what they keep, which the
    /// machine's load can't change.
    /// </summary>
    private static Dictionary<string, List<List<Stopped>>> MeasureAll(string part, IReadOnlyList<(string Name, bool Alone, Action Run)> cases, int runs)
    {
        var results = cases.ToDictionary(c => c.Name, _ => new List<List<Stopped>>());
        var lanes = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4) };
        using var turn = new SemaphoreSlim(1);
        foreach (bool alone in (bool[])[true, false])
        {
            var names = Enumerable.Range(0, runs).SelectMany(_ => cases.Where(c => c.Alone == alone).Select(c => c.Name));
            Parallel.ForEach(Partitioner.Create(names, EnumerablePartitionerOptions.NoBuffering), lanes, name =>
            {
                List<Stopped> stops = Measure(part, name, alone ? turn : null);
                lock (results) results[name].Add(stops);
            });
        }

        return results;
    }

    /// <summary>Runs one case in a child process, which does its work only while it holds <paramref name="turn"/>, if given.</summary>
    private static List<Stopped> Measure(string part, string name, SemaphoreSlim? turn)
    {
        string host = Environment.ProcessPath!;
        var start = new ProcessStartInfo(host) { RedirectStandardInput = true, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        }

        start.ArgumentList.Add(ChildCommand);
        start.ArgumentList.Add(part);
        start.ArgumentList.Add(name);
        turn?.Wait();
        using Process child = Process.Start(start)!;
        try
        {
            var stops = new List<Stopped>();
            while (child.StandardOutput.ReadLine() is { } line)
            {
                if (line.StartsWith(MemoryChild.Prefix, StringComparison.Ordinal))
                {
                    var at = JsonSerializer.Deserialize<Checkpoint>(line[MemoryChild.Prefix.Length..])!;
                    turn?.Release();
                    stops.Add(new Stopped(at, HeapWalker.Read(child.Id)));
                    turn?.Wait();
                    child.StandardInput.WriteLine();
                }
            }

            child.WaitForExit();
            return child.ExitCode == 0 ? stops : throw new InvalidOperationException($"The child running '{name}' failed.");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }

            turn?.Release();
        }
    }

    private static bool Check(string name, List<List<Stopped>> results)
    {
        (long ownBytes, long live, long removed) = MemoryValidation.Expected(name);
        bool all = true;
        foreach (Stopped stop in results.Select(r => r.Single()))
        {
            HeapReading heap = stop.Heap;
            bool ok = (ownBytes == 0 || heap.OwnTotal.Bytes == ownBytes)
                && heap.LiveItems.Objects == live
                && heap.RemovedItems.Objects == removed
                && (stop.At.WeakAlive < 0 || stop.At.WeakAlive == removed)
                && Math.Abs(stop.At.GcBytes - heap.ReachableBytes) < 4096;
            all &= ok;
            Console.WriteLine($"- {(ok ? "PASS" : "FAIL")}: own bytes {heap.OwnTotal.Bytes:N0} (expected {(ownBytes == 0 ? "any" : ownBytes.ToString("N0"))}), "
                + $"live {heap.LiveItems.Objects:N0} ({live:N0}), removed but reachable {heap.RemovedItems.Objects:N0} ({removed:N0}), "
                + $"weak references alive {(stop.At.WeakAlive < 0 ? "not sampled" : stop.At.WeakAlive.ToString("N0"))}, "
                + $"GC live bytes less the walk's {stop.At.GcBytes - heap.ReachableBytes:N0}");
        }

        Console.WriteLine();
        return all;
    }

    // ---- Reporting ----

    private static void Report(List<List<Stopped>> results)
    {
        int stops = results[0].Count;
        Stopped[][] byStop = [.. Enumerable.Range(0, stops).Select(i => results.Select(r => r[i]).ToArray())];

        Stopped[][] collected = [.. byStop.Where(s => s[0].At.Collected)];
        Console.WriteLine("| After | Live | Own KB | Own bytes per live item | Removed items reachable | Extra values reachable | Own objects by kind | GC less walk, bytes |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: |");
        foreach (Stopped[] s in collected)
        {
            long live = s[0].At.Live;
            Console.WriteLine($"| {s[0].At.Phase} | {live:N0} | {Range(s, x => x.Heap.OwnTotal.Bytes / 1024.0, "N1")} | "
                + $"{(live == 0 ? "–" : Range(s, x => x.Heap.OwnTotal.Bytes / (double)live, "N1"))} | "
                + $"{Range(s, x => Removed(x))}{RemovedStrings(s[0])} | {(s.Any(x => x.Heap.Values.Objects > 0) ? Range(s, x => x.Heap.Values.Objects - live) : "–")} | "
                + $"{string.Join("; ", s[0].Heap.Own.Select(k => $"{k.Key} {k.Value.Objects:N0} ({Size(k.Value.Bytes)})"))} | {Range(s, x => x.At.GcBytes - x.Heap.ReachableBytes - ExtraBytes(x))} |");
        }

        Bullets("Paths to the removed items", results.SelectMany(r => r).SelectMany(s => s.Heap.RemovedPaths.Keys).Distinct());
        Bullets("Kept only by the second root", collected.Where(s => s[0].Heap.ExtraOnly.Count > 0).Select(s =>
            $"{s[0].At.Phase}: {Size(ExtraBytes(s[0]))}: {string.Join("; ", s[0].Heap.ExtraOnly.Select(k => $"{k.Key} {k.Value.Objects:N0} ({Size(k.Value.Bytes)})"))}"));
        Bullets("Of the collection's types, reachable from neither root after a full collection (shared static objects, or a local of the workload's own)", collected
            .Where(s => s[0].Heap.Unreached.Count > 0)
            .GroupBy(s => string.Join("; ", s[0].Heap.Unreached.Select(k => $"{k.Key} {k.Value.Objects:N0} ({Size(k.Value.Bytes)})")), s => s[0].At.Phase)
            .Select(g => $"{g.Key}: {(g.Count() > 2 ? $"{g.Count()} checkpoints" : string.Join(", ", g))}"));
        string[] wrong = [.. byStop.SelectMany(s => s).Where(IsWrong).Select(s => $"{s.At.Phase}: {s.Heap.LiveItems.Objects:N0} live items found, {s.At.Live:N0} expected").Distinct()];
        Bullets("**WRONG LIVE COUNT**", wrong);

        Stopped[][] worked = [.. byStop.Where(s => s[0].At.Work is not null)];
        if (worked.Length == 0)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine("| Work | Own bytes allocated per call | Gen 0 | Gen 1 | Gen 2 | Pause, ms | Time, ms | Peak heap, MB | Garbage left on the heap (first run) |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
        foreach (Stopped[] s in worked)
        {
            string garbage = s[0].At.Collected ? "–" : string.Join("; ", s[0].Heap.Unreached.Select(k => $"{k.Key} {k.Value.Objects:N0} ({Size(k.Value.Bytes)})"));
            Console.WriteLine($"| {s[0].At.Phase.Replace(", no collection", "", StringComparison.Ordinal)} | "
                + $"{Range(s, x => (x.At.Work!.AllocatedBytes - x.At.Work.ItemBytes) / (double)x.At.Work.Operations, "N1")} | "
                + $"{Range(s, x => x.At.Work!.Gen0)} | {Range(s, x => x.At.Work!.Gen1)} | {Range(s, x => x.At.Work!.Gen2)} | "
                + $"{Range(s, x => x.At.Work!.PauseMs)} | {Range(s, x => x.At.Work!.Ms)} | {Range(s, x => x.At.Work!.PeakBytes / 1048576.0)} | {garbage} |");
        }
    }

    /// <summary>Items removed but reachable. Strings carry no mark, so for them it is the number found less the number live.</summary>
    private static double Removed(Stopped s) =>
        s.Heap.Strings.Objects > 0 ? s.Heap.Strings.Objects - s.At.Live : s.Heap.RemovedItems.Objects;

    /// <summary>The size of the removed strings, which are large on purpose where there are any.</summary>
    private static string RemovedStrings(Stopped s) =>
        s.Heap.Strings.Objects > s.At.Live ? $", {Size(s.Heap.Strings.Bytes / s.Heap.Strings.Objects * (s.Heap.Strings.Objects - s.At.Live))}" : "";

    private static long ExtraBytes(Stopped s) => s.Heap.ExtraOnly.Values.Sum(static t => t.Bytes);

    /// <summary>Whether the walk found marked items, but not as many live ones as the workload left: a bug here or in the collection.</summary>
    private static bool IsWrong(Stopped s) =>
        s.Heap.LiveItems.Objects + s.Heap.RemovedItems.Objects > 0 && s.Heap.LiveItems.Objects != s.At.Live;

    private static void Bullets(string title, IEnumerable<string> lines)
    {
        string[] all = [.. lines];
        if (all.Length > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"{title}:");
            Console.WriteLine();
            foreach (string line in all)
            {
                Console.WriteLine($"- {line}");
            }
        }
    }

    /// <summary>The median, and the range if the runs differ.</summary>
    private static string Range(Stopped[] runs, Func<Stopped, double> value, string format = "N0")
    {
        double[] sorted = [.. runs.Select(value).Order()];
        string median = sorted[sorted.Length / 2].ToString(format);
        string low = sorted[0].ToString(format);
        string high = sorted[^1].ToString(format);
        return low == high ? median : $"{median} ({low}–{high})";
    }

    private static string Size(long bytes) => bytes < 10_240 ? $"{bytes:N0} B" : bytes < 10_485_760 ? $"{bytes / 1024.0:N0} KB" : $"{bytes / 1048576.0:N1} MB";
}
