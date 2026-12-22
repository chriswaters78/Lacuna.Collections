using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IndexedPriorityQueue<TElement, TPriority>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> naming the
    /// first one broken. O(n). For tests.
    /// </summary>
    internal void CheckInvariants()
    {
        Require(_count >= 0 && _count <= _nodes.Length, $"Count {_count} is outside [0, {_nodes.Length}].");
        Require(_slotCount >= _count && _slotCount <= _slots.Length, $"Slot count {_slotCount} is outside [{_count}, {_slots.Length}].");

        for (int i = 0; i < _count; i++)
        {
            Node node = _nodes[i];
            Require((uint)node.Slot < (uint)_slotCount, $"Node {i} points at slot {node.Slot}, outside [0, {_slotCount}).");

            Slot slot = _slots[node.Slot];
            Require(slot.HeapIndex == i, $"Slot {node.Slot} records heap index {slot.HeapIndex}, but sits at {i}.");
            Require(slot.Generation != 0, $"Live slot {node.Slot} has generation 0.");
            Require(i == 0 || !Precedes(node, _nodes[(i - 1) >> Log2Arity]), $"Node {i} precedes its parent.");
        }

        int live = 0;
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].HeapIndex >= 0)
            {
                live++;
            }
        }

        Require(live == _count, $"{live} slots are live but the heap holds {_count} nodes.");

        var seen = new HashSet<int>();
        for (int free = _freeSlot; free >= 0; free = DecodeFree(_slots[free].HeapIndex))
        {
            Require(free < _slotCount && _slots[free].HeapIndex < 0 && seen.Add(free), $"The free list is broken at slot {free}.");
        }

        Require(seen.Count == _slotCount - _count, $"The free list holds {seen.Count} slots; expected {_slotCount - _count}.");
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Indexed priority queue", message);
}
