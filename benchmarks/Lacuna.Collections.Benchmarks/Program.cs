using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Lacuna.Collections.Benchmarks.Memory;
using Lacuna.Collections.Benchmarks.Throughput;

namespace Lacuna.Collections.Benchmarks;

public static class Program
{
    public static int Main(string[] args)
    {
        // Multi-threaded throughput has its own runner: `-- throughput [--filter text] [--threads 1,2,4,8,16]`.
        if (args.Length > 0 && string.Equals(args[0], "throughput", StringComparison.OrdinalIgnoreCase))
        {
            return ThroughputRunner.Run(args[1..], ThroughputScenarios.All);
        }

        // Retained memory per key of the hash sets and dictionaries: `-- memory`.
        if (args.Length > 0 && string.Equals(args[0], "memory", StringComparison.OrdinalIgnoreCase))
        {
            return MemoryPerEntry.Run();
        }

        // Exactly what the concurrent collections keep during and after a mixed workload, by walking the heap of a
        // child process: `-- memory-mixed [validate] [bags] [tables] [targets] [--runs 3] [--filter text]`.
        if (args.Length > 0 && string.Equals(args[0], MixedMemory.Command, StringComparison.OrdinalIgnoreCase))
        {
            return MixedMemory.Run(args[1..]);
        }

        if (args.Length > 0 && string.Equals(args[0], MixedMemory.ChildCommand, StringComparison.Ordinal))
        {
            return MixedMemory.RunChild(args[1..]);
        }

        // BenchmarkDotNet 0.15.x cannot yet build a separate net11.0 host process, so benchmarks run
        // in-process. A moderate job keeps the full suite to minutes rather than hours.
        Job job = Job.Default
            .WithToolchain(InProcessEmitToolchain.Instance)
            .WithWarmupCount(3)
            .WithIterationCount(10)
            .WithLaunchCount(1)
            .AsDefault();

        // Every class reports allocations, so the diagnoser is set here rather than per class. Each class marks
        // the alternative a .NET developer would otherwise use (usually a BCL type) as its baseline, so a Ratio
        // below 1 means the Lacuna structure is faster. Summaries are not joined: a joined summary groups
        // benchmarks from different classes that share parameter values, so their ratios use the wrong baseline.
        IConfig config = DefaultConfig.Instance
            .AddJob(job)
            .AddDiagnoser(MemoryDiagnoser.Default);

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
        return 0;
    }
}
