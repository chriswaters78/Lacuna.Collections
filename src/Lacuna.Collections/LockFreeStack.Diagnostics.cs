using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeStack<T>
{
    private const string Name = "Lock-free stack";

    /// <summary>
    /// Checks the stack's structure and throws <see cref="InvalidOperationException"/> if it is broken. Call it only
    /// while no other thread uses the stack. O(n).
    /// </summary>
    internal void CheckInvariants()
    {
        // The list ends: Floyd's cycle check.
        Node? slow = _head;
        Node? fast = _head;
        while (fast?.Next is not null)
        {
            slow = slow!.Next;
            fast = fast.Next.Next;
            Invariant.Require(!ReferenceEquals(slow, fast) || fast is null, Name, "The list of nodes has a cycle.");
        }

        if (_exchanger is { } exchanger)
        {
            int width = exchanger.Width;
            Invariant.Require(width >= 1 && width <= exchanger.SlotCount, Name, $"The elimination width {width} is outside [1, {exchanger.SlotCount}].");
            for (int i = 0; i < exchanger.SlotCount; i++)
            {
                Invariant.Require(exchanger.Slot(i) is null, Name, $"Elimination slot {i} still holds an offer with no push in flight.");
            }
        }
    }

    /// <summary>For tests: whether a contended call has made the elimination array.</summary>
    internal bool HasEliminationArray => Volatile.Read(ref _exchanger) is not null;

    /// <summary>For tests: the elimination array's current width and its number of slots.</summary>
    internal (int Width, int Slots) EliminationWidth() =>
        Volatile.Read(ref _exchanger) is { } exchanger ? (exchanger.Width, exchanger.SlotCount) : (0, 0);

    /// <summary>
    /// For tests: offers an item in the elimination array once, as a contended push does, and reports whether a pop
    /// took it there. If none did, the item goes on the top.
    /// </summary>
    internal bool PushViaElimination(T item)
    {
        var node = new Node(item);
        if (Exchange().Offer(node) == Offered.Taken)
        {
            return true;
        }

        while (true)
        {
            Node? head = Volatile.Read(ref _head);
            node.Next = head;
            if (Interlocked.CompareExchange(ref _head, node, head) == head)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// For tests: looks for an offer in the elimination array once, as a contended pop does, then pops from the top
    /// if there was none. Reports where the item came from.
    /// </summary>
    internal bool TryPopViaElimination(out T result, out bool eliminated)
    {
        if (Exchange().TryTake(out Node? offered))
        {
            result = offered.Value;
            eliminated = true;
            return true;
        }

        eliminated = false;
        while (true)
        {
            Node? head = Volatile.Read(ref _head);
            if (head is null)
            {
                result = default!;
                return false;
            }

            if (Interlocked.CompareExchange(ref _head, head.Next, head) == head)
            {
                result = head.Value;
                return true;
            }
        }
    }
}
