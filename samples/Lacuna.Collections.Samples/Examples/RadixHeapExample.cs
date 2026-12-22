namespace Lacuna.Collections.Samples;

/// <summary>
/// A discrete-event simulation of a single-worker job server, in integer milliseconds, where each job's
/// client timeout is cancelled if the job finishes first.
/// </summary>
/// <remarks>
/// A simulation only ever schedules events at or after the current time, which is the monotone rule a radix
/// heap needs. In return it enqueues and reschedules in O(1) and dequeues with cheap bit operations rather
/// than a chain of comparisons. The handle from <c>Enqueue</c> cancels a pending timeout in O(1); after the
/// timeout has fired, the handle is stale and <c>Remove</c> just returns false.
/// Compare <see cref="KeyedRadixHeapExample"/>, where elements are their own keys.
/// </remarks>
public static class RadixHeapExample
{
    private enum Kind { Arrive, Finish, Timeout }

    public static void Run(TextWriter output)
    {
        (string Job, long ArrivesAt, long Duration)[] jobs =
        [
            ("report-1", 0, 300), ("report-2", 100, 250), ("report-3", 150, 400), ("report-4", 1000, 100),
        ];
        const long TimeoutMs = 600;

        var events = new RadixHeap<(Kind Kind, int Job), long>();   // priority: simulated time in ms
        var timeouts = new PriorityQueueHandle[jobs.Length];
        for (int j = 0; j < jobs.Length; j++)
        {
            events.Enqueue((Kind.Arrive, j), jobs[j].ArrivesAt);
        }

        long workerFreeAt = 0;
        while (events.TryDequeue(out var e, out long now))   // events come out in time order
        {
            string job = jobs[e.Job].Job;
            switch (e.Kind)
            {
                case Kind.Arrive:
                    timeouts[e.Job] = events.Enqueue((Kind.Timeout, e.Job), now + TimeoutMs);
                    workerFreeAt = Math.Max(now, workerFreeAt) + jobs[e.Job].Duration;   // queue behind earlier jobs
                    events.Enqueue((Kind.Finish, e.Job), workerFreeAt);                  // never earlier than now
                    output.WriteLine($"{now,5} ms  {job} arrives; will finish at {workerFreeAt} ms");
                    break;
                case Kind.Finish:
                    bool cancelled = events.Remove(timeouts[e.Job]);   // false if the timeout already fired
                    output.WriteLine($"{now,5} ms  {job} finishes{(cancelled ? "; timeout cancelled" : ", but the client had already given up")}");
                    break;
                case Kind.Timeout:
                    output.WriteLine($"{now,5} ms  {job} TIMED OUT after {TimeoutMs} ms");
                    break;
            }
        }

        output.WriteLine($"Simulation ended at {events.LastDequeuedPriority} ms with {events.Count} events left.");
    }
}
