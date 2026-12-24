namespace Lacuna.Collections.Samples;

/// <summary>
/// A pool of buffers that request threads rent and return: <c>TryPop</c> takes the buffer returned most recently, which
/// is the likeliest to still be in a cache, and <c>Push</c> gives it back. No thread takes a lock.
/// </summary>
/// <remarks>
/// A pool is a stack's natural job, and a busy one is a hard one: every rent and every return goes through the top of
/// the stack. <c>ConcurrentStack</c> serializes them there. When a return and a rent collide, this stack pairs them in
/// its elimination array instead, so the buffer passes straight from the thread returning it to the one renting it.
/// </remarks>
public static class LockFreeStackExample
{
    public static void Run(TextWriter output)
    {
        // The rules first, on one thread.
        var stack = new LockFreeStack<int>();
        stack.Push(1);
        stack.PushRange([2, 3, 4]);   // one step: 4 ends on top
        stack.TryPeek(out int top);
        output.WriteLine($"Pushed 1, then 2, 3, 4 at once: top is {top}, {stack.Count} items, top first: {string.Join(", ", stack)}");
        int[] two = new int[2];
        int taken = stack.TryPopRange(two);
        stack.TryPop(out int next);
        output.WriteLine($"TryPopRange took {taken}: {two[0]}, {two[1]}; then TryPop gave {next}; {stack.Count} left");

        // A buffer pool: eight threads each serve 25,000 requests, renting a buffer for each and returning it.
        var pool = new LockFreeStack<byte[]>();
        int created = 0;
        long served = 0;
        Parallel.For(0, 8, _ =>
        {
            for (int request = 0; request < 25_000; request++)
            {
                if (!pool.TryPop(out byte[]? buffer))
                {
                    buffer = new byte[4096];
                    Interlocked.Increment(ref created);
                }

                buffer[0] = (byte)request;   // use it
                pool.Push(buffer);
                Interlocked.Increment(ref served);
            }
        });

        output.WriteLine($"Served {served} requests; buffers made: at most 8? {created <= 8}; all back in the pool? {pool.Count == created}");
    }
}
