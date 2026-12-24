namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// A sequential specification: the state of an object before any operation, and whether an operation, with the
/// result it returned, could have happened in a given state.
/// </summary>
/// <typeparam name="TState">
/// The object's abstract state, with value equality (a record, or a type that overrides
/// <see cref="object.Equals(object)"/> and <see cref="object.GetHashCode"/>): the checker caches states it has
/// already explored.
/// </typeparam>
/// <typeparam name="TOp">An operation with its recorded result.</typeparam>
internal interface ISequentialSpec<TState, TOp>
    where TState : notnull
{
    /// <summary>The state before any operation.</summary>
    TState Initial { get; }

    /// <summary>
    /// Returns whether <paramref name="op"/>, applied alone to <paramref name="state"/>, returns the result it
    /// recorded; if so, <paramref name="next"/> is the state after it.
    /// </summary>
    bool TryApply(TState state, TOp op, out TState next);
}

/// <summary>
/// Decides whether a concurrent history is linearizable: whether there is an order of its operations that respects
/// real time (an operation that returned before another was called comes first) and in which every operation
/// returns what it recorded when applied to a sequential specification.
/// </summary>
/// <remarks>
/// <para>
/// The search is Wing and Gong's (1993): take any operation that could be next, one whose call precedes every
/// pending return, apply it to the specification, and backtrack when stuck. Lowe's pruning ("Testing for
/// linearizability", 2017) keeps a cache of (set of operations done, state) pairs already explored, so the search
/// never explores the same configuration twice; without it, the search is exponential in the overlap. The list
/// manipulation follows Porcupine's implementation of the same algorithm.
/// </para>
/// <para>
/// A history is at most 64 operations, so the set of operations done fits in a <see cref="ulong"/>. Maps and sets
/// split a history by key first (<see cref="CheckPartitioned"/>): each key is an independent object, so each
/// part's search is small.
/// </para>
/// </remarks>
internal static class LinearizabilityChecker
{
    /// <summary>The most operations in one history (or one part of a partitioned history).</summary>
    public const int MaxOperations = 64;

    private sealed class Node
    {
        public int Id;          // index of the operation
        public Node? Match;     // a call's return; null for a return
        public Node? Prev;
        public Node? Next;
    }

    /// <summary>Returns whether <paramref name="history"/> is linearizable with respect to <paramref name="spec"/>.</summary>
    public static bool Check<TState, TOp>(IReadOnlyList<Operation<TOp>> history, ISequentialSpec<TState, TOp> spec)
        where TState : notnull
    {
        int n = history.Count;
        if (n > MaxOperations)
        {
            throw new ArgumentException($"A history may have at most {MaxOperations} operations; this one has {n}.", nameof(history));
        }

        if (n == 0)
        {
            return true;
        }

        // Build the event list: a call and a return per operation, in time order. Timestamps from the recorder are
        // unique; on a tie (hand-written histories) calls go first, which treats the two operations as overlapping.
        var events = new List<(long Time, bool IsCall, Node Node)>(2 * n);
        for (int id = 0; id < n; id++)
        {
            Operation<TOp> operation = history[id];
            if (operation.Response < operation.Invoke)
            {
                throw new ArgumentException($"Operation {id} returns before it is called.", nameof(history));
            }

            var ret = new Node { Id = id };
            var call = new Node { Id = id, Match = ret };
            events.Add((operation.Invoke, true, call));
            events.Add((operation.Response, false, ret));
        }

        events.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : b.IsCall.CompareTo(a.IsCall));

        var head = new Node { Id = -1 };
        Node last = head;
        foreach ((_, _, Node node) in events)
        {
            last.Next = node;
            node.Prev = last;
            last = node;
        }

        var cache = new HashSet<(ulong, TState)>();
        var calls = new Stack<(Node Call, TState State)>();
        TState state = spec.Initial;
        ulong linearized = 0;
        Node? entry = head.Next;

        while (head.Next is not null)
        {
            if (entry!.Match is not null)
            {
                // A call: try linearizing this operation next.
                if (spec.TryApply(state, history[entry.Id].Op, out TState next))
                {
                    ulong withThis = linearized | (1UL << entry.Id);
                    if (cache.Add((withThis, next)))
                    {
                        calls.Push((entry, state));
                        state = next;
                        linearized = withThis;
                        Lift(entry);
                        entry = head.Next;
                        continue;
                    }
                }

                entry = entry.Next;
            }
            else
            {
                // A return of an operation not yet linearized: every choice since the last one is exhausted.
                if (calls.Count == 0)
                {
                    return false;
                }

                (Node call, TState before) = calls.Pop();
                state = before;
                linearized &= ~(1UL << call.Id);
                Unlift(call);
                entry = call.Next;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks each key's operations as a separate history, for maps and sets, whose keys are independent objects.
    /// Returns the key of the first part that isn't linearizable, or <see langword="null"/> if every part is.
    /// </summary>
    /// <param name="history">The whole history.</param>
    /// <param name="keyOf">The key an operation is on.</param>
    /// <param name="spec">The specification of one key.</param>
    public static TKey? CheckPartitioned<TState, TOp, TKey>(
        IReadOnlyList<Operation<TOp>> history,
        Func<TOp, TKey> keyOf,
        ISequentialSpec<TState, TOp> spec)
        where TState : notnull
        where TKey : struct
    {
        foreach (IGrouping<TKey, Operation<TOp>> part in history.GroupBy(o => keyOf(o.Op)))
        {
            if (!Check(part.ToArray(), spec))
            {
                return part.Key;
            }
        }

        return null;
    }

    /// <summary>Removes a call and its return from the list.</summary>
    private static void Lift(Node call)
    {
        call.Prev!.Next = call.Next;
        call.Next!.Prev = call.Prev;
        Node ret = call.Match!;
        ret.Prev!.Next = ret.Next;
        if (ret.Next is not null)
        {
            ret.Next.Prev = ret.Prev;
        }
    }

    /// <summary>Puts back a call and its return that <see cref="Lift"/> removed, in reverse order.</summary>
    private static void Unlift(Node call)
    {
        Node ret = call.Match!;
        ret.Prev!.Next = ret;
        if (ret.Next is not null)
        {
            ret.Next.Prev = ret;
        }

        call.Prev!.Next = call;
        call.Next!.Prev = call;
    }
}
