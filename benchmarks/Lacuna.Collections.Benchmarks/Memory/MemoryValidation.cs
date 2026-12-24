using System.Collections.Concurrent;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>Cases with known answers, which show that the measurements can be believed before they are.</summary>
internal static class MemoryValidation
{
    public static readonly IReadOnlyList<(string Name, bool Alone, Action Run)> Cases =
    [
        ("array of 100,000 items", false, static () =>
        {
            using var child = new MemoryChild(1);
            child.Probe.Subject = Enumerable.Range(0, 100_000).Select(static i => new Payload(Payload.Marked, i)).ToArray();
            child.Stop("built", 100_000);
        }),
        ("List<long> of 50,000, capacity 65,536", false, static () =>
        {
            using var child = new MemoryChild(1);
            var list = new List<long>(65_536);
            for (int i = 0; i < 50_000; i++) list.Add(i);
            child.Probe.Subject = list;
            child.Stop("built", 0);
        }),
        ("queue that secretly keeps 1 item in 100", false, static () => Leak(100)),
        ("the same queue, keeping none", false, static () => Leak(int.MaxValue)),
    ];

    /// <summary>What each case must show: the collection's own bytes (0: not checked), live items, and removed items still reachable.</summary>
    public static (long OwnBytes, long Live, long Removed) Expected(string name) => name switch
    {
        // An array's header takes 24 bytes and a reference 8; an item is 32.
        "array of 100,000 items" => (24 + (100_000 * 8), 100_000, 0),
        // The list object is 32 bytes.
        "List<long> of 50,000, capacity 65,536" => (32 + 24 + (65_536 * 8), 0, 0),
        "queue that secretly keeps 1 item in 100" => (0, 500, 10),
        "the same queue, keeping none" => (0, 500, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static void Leak(int every)
    {
        using var child = new MemoryChild(1);
        var queue = new LeakyQueue(every);
        child.Probe.Subject = queue;
        child.Run(0, 0, _ =>
        {
            for (int i = 0; i < 1_500; i++) queue.Enqueue(new Payload(Payload.Marked, i));
            for (int i = 0; i < 1_000; i++)
            {
                Payload item = queue.Dequeue();
                item.Removed = 1;
                child.Sample(item);
            }
        });
        child.Stop("1,000 of 1,500 taken", 500);
    }

    private sealed class LeakyQueue(int every)
    {
        private readonly ConcurrentQueue<Payload> _queue = new();
        private readonly List<Payload> _kept = [];
        private int _taken;

        public void Enqueue(Payload item) => _queue.Enqueue(item);

        public Payload Dequeue()
        {
            _queue.TryDequeue(out Payload? item);
            if (++_taken % every == 0) _kept.Add(item!);
            return item!;
        }
    }
}
