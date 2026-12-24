using System.Runtime;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>What a child process reports when it stops at a checkpoint.</summary>
/// <param name="Phase">What has just happened.</param>
/// <param name="Live">How many items the workload expects the collection to hold.</param>
/// <param name="Collected">Whether a full collection ran before the checkpoint, so that only reachable objects are left.</param>
/// <param name="GcBytes">The GC's own count of live bytes, less the count before the collection was built; 0 when not collected.</param>
/// <param name="WeakAlive">How many sampled removed items the GC still finds alive, by weak reference; -1 when none were sampled.</param>
/// <param name="Work">What the phase cost.</param>
internal sealed record Checkpoint(string Phase, long Live, bool Collected, long GcBytes, int WeakAlive, WorkCost? Work);

/// <summary>What the garbage collector did while a phase ran.</summary>
/// <param name="Operations">Calls made on the collection.</param>
/// <param name="AllocatedBytes">All bytes allocated.</param>
/// <param name="ItemBytes">Of those, the workload's own items.</param>
/// <param name="Gen0">Collections of generation 0 only.</param>
/// <param name="Gen1">Collections of generation 1.</param>
/// <param name="Gen2">Collections of generation 2.</param>
/// <param name="PauseMs">The total pause.</param>
/// <param name="Ms">The phase's duration.</param>
/// <param name="PeakBytes">The largest heap seen while it ran, garbage included.</param>
internal sealed record WorkCost(long Operations, long AllocatedBytes, long ItemBytes, int Gen0, int Gen1, int Gen2, double PauseMs, double Ms, long PeakBytes);

/// <summary>
/// The child's side of a measurement: a <see cref="MemoryProbe"/>, a fixed set of worker threads that are parked
/// whenever the heap is read, and the conversation with the parent over standard input and output.
/// </summary>
internal sealed class MemoryChild : IDisposable
{
    public const string Prefix = "@checkpoint ";

    private readonly MemoryProbe _probe = new();
    private readonly Thread[] _workers;
    private readonly Barrier _barrier;
    private readonly WeakReference[] _samples = new WeakReference[1000];
    private int _sampled;
    private Action<int>? _work;
    private Exception? _failure;
    private long _baseline;

    public MemoryChild(int threads)
    {
        Threads = threads;
        _barrier = new Barrier(threads + 1);
        _workers = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            int index = i;
            _workers[i] = new Thread(() => WorkerLoop(index)) { IsBackground = true };
            _workers[i].Start();
        }

        for (int i = 0; i < _samples.Length; i++)
        {
            _samples[i] = new WeakReference(null);
        }

        // One full round of the machinery before the baseline, so what it allocates once isn't put down to the collection.
        Run(threads, 0, static _ => { });
        JsonSerializer.Serialize(new Checkpoint("", 0, true, 0, 0, new WorkCost(0, 0, 0, 0, 0, 0, 0, 0, 0)));
        _baseline = LiveBytes();
        _baseline = LiveBytes();
    }

    public int Threads { get; }

    public MemoryProbe Probe => _probe;

    /// <summary>Runs one phase on every worker thread and measures what it cost.</summary>
    public WorkCost Run(long operations, long itemBytes, Action<int> work)
    {
        using var sampler = new PeakSampler();
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        TimeSpan pause = GC.GetTotalPauseDuration();
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _work = work;
        _barrier.SignalAndWait();
        _barrier.SignalAndWait();
        _work = null;
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        pause = GC.GetTotalPauseDuration() - pause;

        // CollectionCount(n) counts every collection of generation n or older.
        gen0 = GC.CollectionCount(0) - gen0;
        gen1 = GC.CollectionCount(1) - gen1;
        gen2 = GC.CollectionCount(2) - gen2;
        if (_failure is not null)
        {
            throw new InvalidOperationException("A worker failed.", _failure);
        }

        return new WorkCost(operations, allocated, itemBytes, gen0 - gen1, gen1 - gen2, gen2, pause.TotalMilliseconds, ms, sampler.Stop());
    }

    /// <summary>Remembers a removed item by weak reference, up to 1,000 of them, for <see cref="Checkpoint.WeakAlive"/>.</summary>
    public void Sample(object item)
    {
        int i = Interlocked.Increment(ref _sampled) - 1;
        if (i < _samples.Length)
        {
            _samples[i].Target = item;
        }
    }

    /// <summary>
    /// Stops here until the parent has read the heap. With <paramref name="collect"/>, a full collection runs first.
    /// </summary>
    public void Stop(string phase, long live, bool collect = true, WorkCost? work = null)
    {
        long bytes = collect ? LiveBytes() - _baseline : 0;
        int alive = -1;
        if (collect && _sampled > 0)
        {
            alive = _samples.Count(static s => s.IsAlive);
        }

        Console.Out.WriteLine(Prefix + JsonSerializer.Serialize(new Checkpoint(phase, live, collect, bytes, alive, work)));
        Console.Out.Flush();
        if (Console.In.ReadLine() is null)
        {
            Environment.Exit(1);   // the parent has gone
        }
    }

    /// <summary>The bytes of live objects after a full, compacting, blocking collection.</summary>
    public static long LiveBytes()
    {
        for (int i = 0; i < 2; i++)
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        GCMemoryInfo info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
    }

    public void Dispose()
    {
        // The workers are background threads parked at the barrier; the process is about to end.
        GC.KeepAlive(_probe);
    }

    private void WorkerLoop(int index)
    {
        while (true)
        {
            _barrier.SignalAndWait();
            RunOne(index);
            _barrier.SignalAndWait();
        }
    }

    /// <summary>In a method of its own, so a parked worker's frame holds none of the phase's objects.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RunOne(int index)
    {
        try
        {
            _work!(index);
        }
        catch (Exception e)
        {
            _failure = e;
        }
    }

    /// <summary>Watches the size of the heap from a thread of its own, without allocating.</summary>
    private sealed class PeakSampler : IDisposable
    {
        private readonly Thread _thread;
        private volatile bool _stop;
        private long _peak;

        public PeakSampler()
        {
            _thread = new Thread(() =>
            {
                while (!_stop)
                {
                    _peak = Math.Max(_peak, GC.GetTotalMemory(false));
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true };
            _thread.Start();
        }

        public long Stop()
        {
            _stop = true;
            _thread.Join();
            return _peak;
        }

        public void Dispose() => _stop = true;
    }
}
