using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

namespace Lacuna.Collections.Benchmarks;

public static class Program
{
    public static void Main(string[] args)
    {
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
    }
}
