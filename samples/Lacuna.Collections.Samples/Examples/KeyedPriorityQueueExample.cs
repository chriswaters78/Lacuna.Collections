namespace Lacuna.Collections.Samples;

/// <summary>Support-ticket triage: escalate, close and reopen tickets by their id.</summary>
/// <remarks>
/// Tickets already have a unique id, and every change arrives with that id ("escalate T-104"). With
/// <see cref="IndexedPriorityQueue{TElement, TPriority}"/> you would keep a <c>Dictionary&lt;string,
/// PriorityQueueHandle&gt;</c> beside the queue and keep it in step on every dequeue. KeyedPriorityQueue
/// is that dictionary and queue in one: update or remove by element in O(log n), each element queued at
/// most once. Compare <see cref="IndexedPriorityQueueExample"/>, which keeps handles instead.
/// </remarks>
public static class KeyedPriorityQueueExample
{
    public static void Run(TextWriter output)
    {
        var titles = new Dictionary<string, string>
        {
            ["T-101"] = "Printer offline in Room A",
            ["T-102"] = "Password reset for bob@example.com",
            ["T-103"] = "Shared drive full",
            ["T-104"] = "Checkout page slow",
        };

        // Element: the ticket id. Priority: severity (1 is most urgent), then the time opened.
        var queue = new KeyedPriorityQueue<string, (int Severity, TimeOnly Opened)>();
        queue.Enqueue("T-101", (3, new(9, 5)));
        queue.Enqueue("T-102", (2, new(9, 10)));
        queue.Enqueue("T-103", (2, new(9, 30)));
        queue.Enqueue("T-104", (3, new(9, 40)));

        // A customer escalates T-104 to severity 1. Found by id: no handle was kept.
        queue.TryGetPriority("T-104", out var t104);
        queue.UpdatePriority("T-104", (1, t104.Opened));

        // Bob reset his own password, so T-102 is closed before anyone takes it.
        queue.Remove("T-102");

        // A duplicate submission of T-103 is refused: an element can be queued only once.
        bool duplicateAdded = queue.TryEnqueue("T-103", (2, new(9, 45)));
        output.WriteLine($"Duplicate T-103 added? {duplicateAdded}. Open tickets: {queue.Count}");

        void Take(string id, (int Severity, TimeOnly Opened) p) =>
            output.WriteLine($"Agent takes {id} {titles[id],-36} severity {p.Severity}, opened {p.Opened:HH:mm}");

        // An agent takes the most urgent ticket...
        queue.TryDequeue(out string? first, out var priority);
        Take(first!, priority);

        // ...and Bob reopens T-102. EnqueueOrUpdate adds it, or updates it if it were still queued.
        queue.EnqueueOrUpdate("T-102", (2, new(10, 15)));

        while (queue.TryDequeue(out string? id, out priority))
        {
            Take(id, priority);
        }
    }
}
