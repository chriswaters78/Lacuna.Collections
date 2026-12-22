namespace Lacuna.Collections.Samples;

/// <summary>A timer queue whose timers can be rescheduled and cancelled through the handle Enqueue returns.</summary>
/// <remarks>
/// <see cref="PriorityQueue{TElement, TPriority}"/> can't change a due time and removes by a linear scan.
/// IndexedPriorityQueue returns a <see cref="PriorityQueueHandle"/> for each entry, so a reschedule or
/// a cancel is O(log n) with no searching and no hashing. Because entries are found by handle, not by
/// element, the same element can be queued twice: here, two "Heartbeat" timers.
/// Compare <see cref="KeyedPriorityQueueExample"/>, where each element is its own key and no handle is kept.
/// </remarks>
public static class IndexedPriorityQueueExample
{
    public static void Run(TextWriter output)
    {
        // Element: what to do. Priority: when, in minutes from now. Stable, so equal times fire in order.
        var timers = new IndexedPriorityQueue<string, int>(stable: true);

        PriorityQueueHandle sessionTimeout = timers.Enqueue("Expire session for alice@example.com", 30);
        PriorityQueueHandle reminder = timers.Enqueue("Send reminder to bob@example.com", 10);
        timers.Enqueue("Heartbeat", 5);
        timers.Enqueue("Heartbeat", 15);   // the same element again: fine, each has its own handle
        timers.Enqueue("Rotate log files", 20);

        // Minute 8: Alice is active again, so push her timeout back to 38. O(log n), found by handle.
        timers.UpdatePriority(sessionTimeout, 38);
        output.WriteLine($"Alice's session now expires at minute {timers.GetPriority(sessionTimeout)}");

        // Minute 9: Bob replied, so cancel his reminder. The handle goes stale and stays stale.
        timers.Remove(reminder);
        output.WriteLine($"Reminder cancelled; handle still valid? {timers.Contains(reminder)}");

        // Run the clock to minute 40, firing each timer when it falls due.
        while (timers.TryPeek(out string? action, out int due) && due <= 40)
        {
            timers.Dequeue();
            output.WriteLine($"minute {due,2}: {action}");
        }

        output.WriteLine($"Timers left: {timers.Count}; Alice's handle valid after firing? {timers.Contains(sessionTimeout)}");
    }
}
