namespace Lacuna.Collections.Samples;

/// <summary>
/// A work queue: request threads enqueue jobs and worker threads take them, first in, first out, with no thread taking
/// a lock and no limit on how many jobs can wait.
/// </summary>
/// <remarks>
/// Under contention most of <c>ConcurrentQueue</c>'s compare-and-swaps fail and retry. Here each enqueue and each
/// dequeue takes its position with one fetch-and-add, which always succeeds, so many threads sharing one queue get
/// more done.
/// </remarks>
public static class LockFreeQueueExample
{
    public static void Run(TextWriter output)
    {
        // The rules first, on one thread.
        var queue = new LockFreeQueue<string>(["first", "second"]);
        queue.Enqueue("third");
        queue.TryPeek(out string? head);
        output.WriteLine($"Enqueued first, second, third: head is {head}, {queue.Count} items, head first: {string.Join(", ", queue)}");
        queue.TryDequeue(out string? taken);
        output.WriteLine($"TryDequeue gave {taken}; {queue.Count} left; empty? {queue.IsEmpty}");
        queue.Clear();
        output.WriteLine($"After Clear: TryDequeue succeeds? {queue.TryDequeue(out _)}");

        // A work queue: four request threads each enqueue 50,000 jobs while four workers run them. Each runs on a
        // thread of its own, since the workers wait for the requesters.
        var jobs = new LockFreeQueue<(int Requester, int Number)>();
        int requestersDone = 0;
        long run = 0;
        int outOfOrder = 0;
        Thread[] threads =
        [
            .. Enumerable.Range(0, 4).Select(requester => new Thread(() =>
            {
                for (int number = 0; number < 50_000; number++)
                {
                    jobs.Enqueue((requester, number));
                }

                Interlocked.Increment(ref requestersDone);
            })),
            .. Enumerable.Range(0, 4).Select(_ => new Thread(() =>
            {
                // A worker sees each requester's jobs in the order they were enqueued.
                int[] last = [-1, -1, -1, -1];
                while (true)
                {
                    if (jobs.TryDequeue(out (int Requester, int Number) job))
                    {
                        if (job.Number <= last[job.Requester])
                        {
                            Interlocked.Increment(ref outOfOrder);
                        }

                        last[job.Requester] = job.Number;
                        Interlocked.Increment(ref run);
                    }
                    else if (Volatile.Read(ref requestersDone) == 4 && jobs.IsEmpty)
                    {
                        return;
                    }
                }
            })),
        ];

        foreach (Thread thread in threads)
        {
            thread.Start();
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        output.WriteLine($"Ran {run} jobs of 200000; each requester's in order? {outOfOrder == 0}; queue empty? {jobs.IsEmpty}");
    }
}
