namespace Lacuna.Collections.Tests.Concurrency;

// Sequential specifications for the linearizability checker, with the operation records they read.

internal enum QueueOpKind
{
    Enqueue,
    Dequeue,
    Peek,
    DequeueRange,
    IsEmpty,
}

/// <summary>A queue operation and its result.</summary>
/// <param name="Kind">The member called.</param>
/// <param name="Success">What it returned: success for the Try members, the answer for <c>IsEmpty</c>.</param>
/// <param name="Value">The item enqueued, or the item dequeued or peeked.</param>
/// <param name="Requested">For a range dequeue, the length of the destination.</param>
/// <param name="Items">For a range dequeue, the items it returned.</param>
internal sealed record QueueOp(QueueOpKind Kind, bool Success, int Value = 0, int Requested = 0, int[]? Items = null)
{
    public static QueueOp Enqueue(int value, bool success) => new(QueueOpKind.Enqueue, success, value);

    public static QueueOp Dequeue(bool success, int value) => new(QueueOpKind.Dequeue, success, success ? value : 0);

    public static QueueOp Peek(bool success, int value) => new(QueueOpKind.Peek, success, success ? value : 0);

    public static QueueOp DequeueRange(int requested, int[] items) => new(QueueOpKind.DequeueRange, items.Length > 0, 0, requested, items);

    public static QueueOp IsEmpty(bool empty) => new(QueueOpKind.IsEmpty, empty);

    public override string ToString() => Kind switch
    {
        QueueOpKind.Enqueue => $"TryEnqueue({Value}) -> {Success}",
        QueueOpKind.Dequeue => Success ? $"TryDequeue -> {Value}" : "TryDequeue -> false",
        QueueOpKind.Peek => Success ? $"TryPeek -> {Value}" : "TryPeek -> false",
        QueueOpKind.DequeueRange => $"TryDequeueRange({Requested}) -> [{string.Join(", ", Items!)}]",
        _ => $"IsEmpty -> {Success}",
    };
}

/// <summary>A queue's contents, front first, with value equality.</summary>
internal sealed class QueueState(int[] items) : IEquatable<QueueState>
{
    public static readonly QueueState Empty = new([]);

    public int[] Items { get; } = items;

    public bool Equals(QueueState? other) => other is not null && Items.AsSpan().SequenceEqual(other.Items);

    public override bool Equals(object? obj) => Equals(obj as QueueState);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (int item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// A first-in, first-out queue holding at most <paramref name="capacity"/> items. A full queue refuses an enqueue
/// and an empty one refuses a dequeue or peek. A range dequeue on a non-empty queue takes at least one item and at
/// most the destination's length, all from the front: under concurrency it may take fewer than are present.
/// </summary>
/// <param name="capacity">The most items the queue holds.</param>
/// <param name="initial">The items in the queue before the history starts, front first.</param>
internal sealed class BoundedQueueSpec(int capacity, int[]? initial = null) : ISequentialSpec<QueueState, QueueOp>
{
    public QueueState Initial { get; } = initial is null ? QueueState.Empty : new QueueState(initial);

    public bool TryApply(QueueState state, QueueOp op, out QueueState next)
    {
        int[] items = state.Items;
        next = state;
        switch (op.Kind)
        {
            case QueueOpKind.Enqueue:
                if (items.Length < capacity)
                {
                    next = new QueueState([.. items, op.Value]);
                    return op.Success;
                }

                return !op.Success;

            case QueueOpKind.Dequeue:
                if (items.Length == 0)
                {
                    return !op.Success;
                }

                next = new QueueState(items[1..]);
                return op.Success && op.Value == items[0];

            case QueueOpKind.Peek:
                return items.Length == 0 ? !op.Success : op.Success && op.Value == items[0];

            case QueueOpKind.DequeueRange:
            {
                int[] taken = op.Items!;
                if (items.Length == 0)
                {
                    return taken.Length == 0;
                }

                if (taken.Length == 0 || taken.Length > Math.Min(op.Requested, items.Length) || !taken.AsSpan().SequenceEqual(items.AsSpan(0, taken.Length)))
                {
                    return false;
                }

                next = new QueueState(items[taken.Length..]);
                return true;
            }

            default:
                return op.Success == (items.Length == 0);
        }
    }
}

/// <summary>A counter operation: an increment that returns the new value, or a read.</summary>
internal readonly record struct CounterOp(bool IsIncrement, long Result)
{
    public override string ToString() => IsIncrement ? $"Increment -> {Result}" : $"Read -> {Result}";
}

/// <summary>A counter that starts at 0.</summary>
internal sealed class CounterSpec : ISequentialSpec<long, CounterOp>
{
    public long Initial => 0;

    public bool TryApply(long state, CounterOp op, out long next)
    {
        next = op.IsIncrement ? state + 1 : state;
        return op.Result == next;
    }
}

internal enum SetOpKind
{
    Add,
    Remove,
    Contains,

    /// <summary>Removes every key; its result is ignored. In a partitioned history it belongs to every key's part.</summary>
    Clear,
}

/// <summary>A set operation on one key, and what it returned.</summary>
internal readonly record struct SetOp(SetOpKind Kind, int Key, bool Result)
{
    public override string ToString() => $"{Kind}({Key}) -> {Result}";
}

/// <summary>
/// One key of a set, for <see cref="LinearizabilityChecker.CheckPartitioned"/>: the state is whether the key is
/// present.
/// </summary>
internal sealed class SetKeySpec : ISequentialSpec<bool, SetOp>
{
    public bool Initial => false;

    public bool TryApply(bool present, SetOp op, out bool next)
    {
        switch (op.Kind)
        {
            case SetOpKind.Add:
                next = true;
                return op.Result == !present;
            case SetOpKind.Remove:
                next = false;
                return op.Result == present;
            case SetOpKind.Clear:
                next = false;
                return true;
            default:
                next = present;
                return op.Result == present;
        }
    }
}

internal enum MapOpKind
{
    TryAdd,
    TryRemove,
    TryRemovePair,
    TryGetValue,
    Set,
    TryUpdate,
    GetOrAdd,

    /// <summary>AddOrUpdate that adds <c>Value</c> or adds 1 to the value present; returns the value stored.</summary>
    AddOrIncrement,

    /// <summary>Removes every key; its result is ignored. In a partitioned history it belongs to every key's part.</summary>
    Clear,
}

/// <summary>A dictionary operation on one key, and what it returned.</summary>
/// <param name="Kind">The member called.</param>
/// <param name="Key">The key.</param>
/// <param name="Value">The value passed in: to add, set, or compare a removal with.</param>
/// <param name="Comparison">For <c>TryUpdate</c>, the value the key must have.</param>
/// <param name="Success">The <see langword="bool"/> it returned, where it returns one.</param>
/// <param name="Returned">The value it returned or put in an out parameter.</param>
internal readonly record struct MapOp(MapOpKind Kind, int Key, int Value, int Comparison, bool Success, int Returned)
{
    public override string ToString() => Kind switch
    {
        MapOpKind.TryAdd => $"TryAdd({Key}, {Value}) -> {Success}",
        MapOpKind.TryRemove => $"TryRemove({Key}) -> {Success}, {Returned}",
        MapOpKind.TryRemovePair => $"TryRemove({Key}, {Value}) -> {Success}",
        MapOpKind.TryGetValue => $"TryGetValue({Key}) -> {Success}, {Returned}",
        MapOpKind.Set => $"[{Key}] = {Value}",
        MapOpKind.TryUpdate => $"TryUpdate({Key}, {Value}, {Comparison}) -> {Success}",
        MapOpKind.GetOrAdd => $"GetOrAdd({Key}, {Value}) -> {Returned}",
        MapOpKind.AddOrIncrement => $"AddOrUpdate({Key}, {Value}, +1) -> {Returned}",
        _ => "Clear",
    };
}

/// <summary>
/// One key of a dictionary, for a partitioned check: the state is the key's value, or -1 when it is absent (values
/// in the histories are never negative).
/// </summary>
internal sealed class MapKeySpec : ISequentialSpec<int, MapOp>
{
    public int Initial => -1;

    public bool TryApply(int value, MapOp op, out int next)
    {
        bool present = value >= 0;
        next = value;
        switch (op.Kind)
        {
            case MapOpKind.TryAdd:
                next = present ? value : op.Value;
                return op.Success == !present;
            case MapOpKind.TryRemove:
                next = -1;
                return present ? op.Success && op.Returned == value : !op.Success;
            case MapOpKind.TryRemovePair:
                bool matches = present && value == op.Value;
                next = matches ? -1 : value;
                return op.Success == matches;
            case MapOpKind.TryGetValue:
                return present ? op.Success && op.Returned == value : !op.Success;
            case MapOpKind.Set:
                next = op.Value;
                return true;
            case MapOpKind.TryUpdate:
                bool equal = present && value == op.Comparison;
                next = equal ? op.Value : value;
                return op.Success == equal;
            case MapOpKind.GetOrAdd:
                next = present ? value : op.Value;
                return op.Returned == next;
            case MapOpKind.AddOrIncrement:
                next = present ? value + 1 : op.Value;
                return op.Returned == next;
            default:
                next = -1;
                return true;
        }
    }
}

internal enum StackOpKind
{
    Push,
    PushRange,
    Pop,
    PopRange,
    Peek,
    IsEmpty,
    Count,
    Clear,
}

/// <summary>A stack operation and its result.</summary>
/// <param name="Kind">The member called.</param>
/// <param name="Success">What a Try member or <c>IsEmpty</c> returned.</param>
/// <param name="Value">The item pushed, popped or peeked, or the count.</param>
/// <param name="Requested">For a range pop, the length of the destination.</param>
/// <param name="Items">The items pushed by a range push, in order, or taken by a range pop, top first.</param>
internal sealed record StackOp(StackOpKind Kind, bool Success, int Value = 0, int Requested = 0, int[]? Items = null)
{
    public override string ToString() => Kind switch
    {
        StackOpKind.Push => $"Push({Value})",
        StackOpKind.PushRange => $"PushRange([{string.Join(", ", Items!)}])",
        StackOpKind.Pop => Success ? $"TryPop -> {Value}" : "TryPop -> false",
        StackOpKind.PopRange => $"TryPopRange({Requested}) -> [{string.Join(", ", Items!)}]",
        StackOpKind.Peek => Success ? $"TryPeek -> {Value}" : "TryPeek -> false",
        StackOpKind.IsEmpty => $"IsEmpty -> {Success}",
        StackOpKind.Count => $"Count -> {Value}",
        _ => "Clear",
    };
}

/// <summary>
/// A last-in, first-out stack, its contents held top first in a <see cref="QueueState"/>. A range push puts its last
/// item on top. A range pop takes exactly as many items as it asked for, or all of them if there are fewer, from the top.
/// </summary>
/// <param name="initial">The items before the history starts, top first.</param>
internal sealed class StackSpec(int[]? initial = null) : ISequentialSpec<QueueState, StackOp>
{
    public QueueState Initial { get; } = initial is null ? QueueState.Empty : new QueueState(initial);

    public bool TryApply(QueueState state, StackOp op, out QueueState next)
    {
        int[] items = state.Items;
        next = state;
        switch (op.Kind)
        {
            case StackOpKind.Push:
                next = new QueueState([op.Value, .. items]);
                return true;

            case StackOpKind.PushRange:
                next = new QueueState([.. op.Items!.Reverse(), .. items]);
                return true;

            case StackOpKind.Pop:
                if (items.Length == 0)
                {
                    return !op.Success;
                }

                next = new QueueState(items[1..]);
                return op.Success && op.Value == items[0];

            case StackOpKind.Peek:
                return items.Length == 0 ? !op.Success : op.Success && op.Value == items[0];

            case StackOpKind.PopRange:
            {
                int[] taken = op.Items!;
                int expected = Math.Min(op.Requested, items.Length);
                if (taken.Length != expected || !taken.AsSpan().SequenceEqual(items.AsSpan(0, expected)))
                {
                    return false;
                }

                next = new QueueState(items[expected..]);
                return true;
            }

            case StackOpKind.IsEmpty:
                return op.Success == (items.Length == 0);

            case StackOpKind.Count:
                return op.Value == items.Length;

            default:
                next = QueueState.Empty;
                return true;
        }
    }
}
