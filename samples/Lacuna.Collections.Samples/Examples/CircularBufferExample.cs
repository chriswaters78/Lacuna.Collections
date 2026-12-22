namespace Lacuna.Collections.Samples;

/// <summary>A rate limiter that allows at most five requests in any ten seconds.</summary>
/// <remarks>
/// A sliding-log rate limiter only needs the times of the last five accepted requests, so it keeps them in a
/// circular buffer of capacity five. A request is allowed unless the buffer is full and its oldest time is less than
/// ten seconds ago; accepting it overwrites that oldest time, so the log never grows and never has to be trimmed.
/// With a <see cref="Queue{T}"/> the limiter would have to dequeue before every enqueue to keep it at five, and
/// nothing would stop the queue growing if one were missed.
/// </remarks>
public static class CircularBufferExample
{
    private sealed class RateLimiter(int limit, double windowSeconds)
    {
        private readonly CircularBuffer<double> _accepted = new(limit);   // times of the last `limit` accepted requests

        /// <summary>Accepts the request, or returns false and the time from which it would be accepted.</summary>
        public bool TryAccept(double now, out double retryAt)
        {
            if (_accepted.IsFull && now - _accepted.PeekFirst() < windowSeconds)
            {
                retryAt = _accepted.PeekFirst() + windowSeconds;
                return false;
            }

            _accepted.AddLast(now);   // when full, overwrites the oldest time, which is now outside the window
            retryAt = now;
            return true;
        }

        public string Log => string.Join(", ", _accepted.Select(t => $"{t:F1}"));
    }

    public static void Run(TextWriter output)
    {
        var limiter = new RateLimiter(limit: 5, windowSeconds: 10);

        foreach (double now in (double[])[0, 1, 2, 2.5, 3, 4, 9.9, 10, 10.5, 12, 25])
        {
            string result = limiter.TryAccept(now, out double retryAt)
                ? "allowed"
                : $"REJECTED, retry at {retryAt:F1} s";
            output.WriteLine($"t = {now,4:F1} s  {result,-26} log: {limiter.Log}");
        }
    }
}
