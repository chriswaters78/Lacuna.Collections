using System.Text;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// One completed operation in a history: which thread ran it, when it was called and when it returned (on the
/// recorder's clock), and the operation with its result.
/// </summary>
/// <typeparam name="TOp">The operation and its result, for example a dequeue and the item it returned.</typeparam>
internal readonly record struct Operation<TOp>(int Thread, long Invoke, long Response, TOp Op)
{
    public override string ToString() => $"T{Thread} [{Invoke,4} .. {Response,4}]  {Op}";
}

/// <summary>
/// Records a concurrent history. Each thread appends to its own list, so recording shares nothing between
/// threads except the clock: one <see cref="Interlocked.Increment(ref long)"/> before the call and one after the
/// return. A shared counter gives exact real-time order (operation A precedes B exactly when A's response is
/// below B's invocation), which a timestamp from <see cref="System.Diagnostics.Stopwatch"/> can't at the speed of
/// these operations.
/// </summary>
/// <typeparam name="TOp">The operation and its result.</typeparam>
internal sealed class HistoryRecorder<TOp>
{
    private readonly List<Operation<TOp>>[] _perThread;
    private long _clock;

    public HistoryRecorder(int threads)
    {
        _perThread = new List<Operation<TOp>>[threads];
        for (int i = 0; i < threads; i++)
        {
            _perThread[i] = [];
        }
    }

    /// <summary>Clears the history for another run with the same threads.</summary>
    public void Reset()
    {
        foreach (List<Operation<TOp>> list in _perThread)
        {
            list.Clear();
        }

        _clock = 0;
    }

    /// <summary>Takes the invocation time of an operation <paramref name="thread"/> is about to call.</summary>
    public long Invoke() => Interlocked.Increment(ref _clock);

    /// <summary>Takes the response time of the operation that has just returned, and records it.</summary>
    public void Respond(int thread, long invoke, TOp op)
    {
        long response = Interlocked.Increment(ref _clock);
        _perThread[thread].Add(new Operation<TOp>(thread, invoke, response, op));
    }

    /// <summary>Calls <paramref name="call"/> and records it as one operation of <paramref name="thread"/>.</summary>
    public TOp Record(int thread, Func<TOp> call)
    {
        long invoke = Invoke();
        TOp op = call();
        Respond(thread, invoke, op);
        return op;
    }

    /// <summary>Every recorded operation, in order of invocation. Call once the threads have stopped.</summary>
    public Operation<TOp>[] ToHistory() => [.. _perThread.SelectMany(list => list).OrderBy(o => o.Invoke)];

    /// <summary>Formats a history one operation per line, in order of invocation, for a failure message.</summary>
    public static string Format(IEnumerable<Operation<TOp>> history)
    {
        var text = new StringBuilder();
        foreach (Operation<TOp> operation in history.OrderBy(o => o.Invoke))
        {
            text.Append("  ").Append(operation).AppendLine();
        }

        return text.ToString();
    }
}
