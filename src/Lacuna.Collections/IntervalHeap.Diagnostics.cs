using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class IntervalHeap<TElement, TPriority>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        int n = _count;
        Require(n >= 0 && n <= _nodes.Length, $"Count {n} outside capacity {_nodes.Length}.");
        Require(n <= _maxCount, $"Count {n} exceeds the maximum {_maxCount}.");
        Require(_slotCount <= _entries.Length, "Slot count exceeds the slot table.");
        Require(_sequences is null || _sequences.Length >= _slotCount, "Sequence table is too short.");
        Require(_freshGeneration != 0, "Fresh generation is 0.");
        Require(_queueId != 0, "Queue id is 0.");

        // Positions and slots agree, and live slots have a non-zero generation.
        var seen = new bool[_slotCount];
        for (int i = 0; i < n; i++)
        {
            int slot = _nodes[i].Slot;
            Require((uint)slot < (uint)_slotCount, $"Position {i} names slot {slot}, outside [0, {_slotCount}).");
            Require(!seen[slot], $"Slot {slot} is used twice.");
            seen[slot] = true;
            Require(_entries[slot].Position == i, $"Slot {slot} records position {_entries[slot].Position}, but sits at {i}.");
            Require(_entries[slot].Generation != 0, $"Live slot {slot} has generation 0.");
        }

        // Every other used slot is on the free list exactly once.
        int free = 0;
        for (int slot = _freeSlot; slot != -1; slot = -(_entries[slot].Position + 2))
        {
            Require((uint)slot < (uint)_slotCount, $"Free list names slot {slot}, outside [0, {_slotCount}).");
            Require(!seen[slot], $"Slot {slot} is both live and free (or free twice).");
            Require(_entries[slot].Position < 0, $"Free slot {slot} has a position.");
            seen[slot] = true;
            free++;
        }

        Require(free + n == _slotCount, $"{n} live and {free} free slots, but {_slotCount} used.");

        // Interval heap order: each node is ordered, and lies within its parent's interval.
        for (int i = 0; i + 1 < n; i += 2)
        {
            Require(!Less(_nodes[i + 1], _nodes[i]), $"Node {i / 2}: high ranks below low.");
        }

        for (int i = 2; i < n; i++)
        {
            int parentLow = ParentLow(i);
            bool single = (i & 1) == 0 && i + 1 == n;
            if ((i & 1) == 0)
            {
                Require(!Less(_nodes[i], _nodes[parentLow]), $"Position {i} ranks below its parent's low.");
            }

            if ((i & 1) != 0 || single)
            {
                Require(!Less(_nodes[parentLow + 1], _nodes[i]), $"Position {i} ranks above its parent's high.");
            }
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Interval heap", message);
}
