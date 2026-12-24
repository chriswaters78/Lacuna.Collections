using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeBoundedQueue<T>
{
    /// <summary>
    /// Checks every invariant and throws <see cref="InvalidOperationException"/> on the first violation. Call it
    /// only when no other thread is using the queue. O(capacity). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        long head = Volatile.Read(ref _headAndTail.Head);
        long tail = Volatile.Read(ref _headAndTail.Tail);
        long mask = _lapSize - 1;
        Require((head & mask) < _slots.Length, $"The head {head} points past the last slot.");
        Require((tail & mask) < _slots.Length, $"The tail {tail} points past the last slot.");

        long count = Sequence(tail) - Sequence(head);
        Require(0 <= count && count <= _slots.Length, $"The tail is {count} positions after the head, outside [0, {_slots.Length}].");

        // Walk one lap of positions from the head: the first Count slots hold items, the rest wait for the enqueue
        // at their position, and a free slot holds no reference.
        long position = head;
        for (long i = 0; i < _slots.Length; i++)
        {
            ref Slot slot = ref SlotAt(position);
            Require(slot.Stamp >= 0, $"Position {position} is marked as being cleared, but no dequeue is in flight.");
            if (i < count)
            {
                Require(slot.Stamp == position + 1, $"Position {position} should hold an item (stamp {position + 1}) but has stamp {slot.Stamp}.");
            }
            else
            {
                Require(slot.Stamp == position, $"Position {position} should be free (stamp {position}) but has stamp {slot.Stamp}.");
                Require(
                    !RuntimeHelpers.IsReferenceOrContainsReferences<T>() || EqualityComparer<T>.Default.Equals(slot.Item, default),
                    $"Free position {position} still holds an item.");
            }

            position = Next(position);
        }
    }

    /// <summary>
    /// The positions from the head to the tail, unclamped, reading the tail first. By default every position the tail
    /// passes was freed by a dequeue that had already moved the head, so this never exceeds <see cref="Capacity"/>
    /// while the queue is correct, even with operations in flight. With one producer and one consumer, the consumer
    /// frees slots before it moves the head, so it can exceed the capacity by the batch being dequeued. For stress
    /// tests.
    /// </summary>
    internal long PositionsInUse()
    {
        long tail = Volatile.Read(ref _headAndTail.Tail);
        long head = Volatile.Read(ref _headAndTail.Head);
        return Sequence(tail) - Sequence(head);
    }

    /// <summary>
    /// The items from the head to the tail, for the debugger. Not thread safe: while other threads use the queue
    /// it can show items twice or leave some out. Slots claimed but not yet written are skipped.
    /// </summary>
    internal T[] ToArrayForDebugger()
    {
        long head = Volatile.Read(ref _headAndTail.Head);
        long tail = Volatile.Read(ref _headAndTail.Tail);
        var items = new List<T>();
        for (long position = head; position != tail && items.Count < _slots.Length; position = Next(position))
        {
            ref Slot slot = ref SlotAt(position);
            if (Volatile.Read(ref slot.Stamp) == position + 1)
            {
                items.Add(slot.Item);
            }
        }

        return [.. items];
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Lock-free bounded queue", message);
}
