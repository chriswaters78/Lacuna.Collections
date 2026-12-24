namespace Lacuna.Collections.Samples;

/// <summary>
/// A log pipeline: request threads hand log events to one writer thread through a bounded queue, which never
/// blocks them and never grows past its capacity.
/// </summary>
/// <remarks>
/// Logging is the usual many-producers, one-consumer case. The request threads must never wait for the disk, so
/// they use <c>TryEnqueue</c> and decide for themselves what to do when the queue is full (here: count the event as
/// dropped, which is what a logger under overload should do). The writer drains in batches with
/// <c>TryDequeueRange</c>, one compare-and-swap per batch. The fixed capacity bounds the memory the backlog can
/// take, which <c>ConcurrentQueue</c> doesn't, and unlike <c>Channel.CreateBounded</c> no lock is taken on either
/// side. When the writer has nothing to do it sleeps briefly; waiting without polling is what a
/// <c>Channel</c> is for.
/// </remarks>
public static class LockFreeBoundedQueueExample
{
    private readonly record struct LogEvent(int Thread, int Sequence, string Message);

    public static void Run(TextWriter output)
    {
        // The rules first, on one thread: a full queue refuses, and a batch takes from the front.
        var small = new LockFreeBoundedQueue<string>(capacity: 3);
        foreach (string message in new[] { "started", "listening", "ready", "overflow" })
        {
            bool accepted = small.TryEnqueue(message);   // false when full: nothing waits
            output.WriteLine($"TryEnqueue(\"{message}\"): {(accepted ? "accepted" : "refused, queue full")}");
        }

        Span<string> batch = new string[10];
        int taken = small.TryDequeueRange(batch);        // up to batch.Length items, in one step
        output.WriteLine($"TryDequeueRange took {taken}: {string.Join(", ", batch[..taken].ToArray())}; empty now? {small.IsEmpty}");

        // Then the pipeline: four request threads, one writer, a queue of 256 events.
        const int Producers = 4;
        const int EventsEach = 5_000;
        var queue = new LockFreeBoundedQueue<LogEvent>(capacity: 256);
        int dropped = 0;
        var written = new List<LogEvent>();
        bool producersDone = false;

        var writer = new Thread(() =>
        {
            var buffer = new LogEvent[64];
            while (true)
            {
                bool finished = Volatile.Read(ref producersDone);   // read before draining, so nothing is missed
                int count = queue.TryDequeueRange(buffer);
                if (count > 0)
                {
                    written.AddRange(buffer.AsSpan(0, count));      // a real logger would write to disk here
                }
                else if (finished)
                {
                    return;
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        });
        writer.Start();

        Parallel.For(0, Producers, thread =>
        {
            for (int i = 0; i < EventsEach; i++)
            {
                if (!queue.TryEnqueue(new LogEvent(thread, i, $"request {i} handled")))
                {
                    Interlocked.Increment(ref dropped);           // shed load rather than block a request
                }
            }
        });

        Volatile.Write(ref producersDone, true);
        writer.Join();

        bool inOrder = written
            .GroupBy(e => e.Thread)
            .All(g => g.Select(e => e.Sequence).Order().SequenceEqual(g.Select(e => e.Sequence)));
        output.WriteLine($"{Producers} threads offered {Producers * EventsEach} events: every event written or counted as dropped? {written.Count + dropped == Producers * EventsEach}");
        output.WriteLine($"Each thread's events written in the order it logged them? {inOrder}");
        output.WriteLine($"The queue never held more than {queue.Capacity} events; at the end it holds {queue.Count}.");
    }
}
