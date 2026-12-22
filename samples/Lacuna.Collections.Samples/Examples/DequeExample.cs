namespace Lacuna.Collections.Samples;

/// <summary>The busiest minute of the last five, updated as each minute's request count arrives.</summary>
/// <remarks>
/// A sliding-window maximum with a monotonic deque. The deque holds the minutes that could still be the peak of a
/// later window, oldest first, with their counts strictly decreasing. A new minute removes from the back every
/// minute it beats, since those can never be the peak again, then joins at the back; the minute at the front leaves
/// once it falls out of the window. The front is then always the window's peak. Every minute is added once and
/// removed at most once, so the stream costs O(1) per minute, where rescanning the window costs O(window).
/// <see cref="Queue{T}"/> can't remove from the back and <see cref="Stack{T}"/> can't remove from the front;
/// <see cref="LinkedList{T}"/> can do both, but allocates a node per minute.
/// </remarks>
public static class DequeExample
{
    public static void Run(TextWriter output)
    {
        const int Window = 5;
        int[] requests = [120, 95, 180, 140, 60, 75, 90, 210, 50, 40, 30, 35, 20, 45];
        var start = new TimeOnly(10, 0);

        var candidates = new Deque<int>();   // minutes, oldest first, with strictly decreasing request counts
        int beaten = 0, expired = 0;

        for (int minute = 0; minute < requests.Length; minute++)
        {
            while (candidates.TryPeekLast(out int last) && requests[last] <= requests[minute])
            {
                candidates.RemoveLast();          // beaten by this minute: never the peak again
                beaten++;
            }

            candidates.AddLast(minute);
            if (candidates.PeekFirst() <= minute - Window)
            {
                candidates.RemoveFirst();         // fell out of the window
                expired++;
            }

            int peak = candidates.PeekFirst();
            output.WriteLine(
                $"{start.AddMinutes(minute):HH:mm}  {requests[minute],3} requests  " +
                $"peak of the last {Window} minutes {requests[peak],3} at {start.AddMinutes(peak):HH:mm}");
        }

        output.WriteLine(
            $"{requests.Length} minutes added once each; {beaten} dropped as beaten, {expired} expired, " +
            $"{candidates.Count} left in the deque.");
    }
}
