using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;
namespace Lacuna.Collections;

public sealed partial class RadixHeap<TElement, TPriority>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n + capacity). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        Require(_base <= _floor, "The base is above the floor.");
        Require(_slotsUsed <= _slots.Length, "More slots used than allocated.");

        // Free list: only free slots below _slotsUsed, each once.
        var seen = new bool[_slotsUsed];
        int free = 0;
        for (int slot = _freeList; slot != NoSlot; slot = _slots[slot].Position)
        {
            Require((uint)slot < (uint)_slotsUsed, $"Free list points outside the used slots: {slot}.");
            Require(!seen[slot], $"Free list visits slot {slot} twice.");
            Require(_slots[slot].Generation == 0, $"Slot {slot} is on the free list but has a generation.");
            seen[slot] = true;
            free++;
        }

        // Buckets: live counts, Start on a live item, every item in the right bucket, slots pointing back.
        int listed = 0;
        for (int index = 0; index < s_bucketCount; index++)
        {
            Bucket bucket = _buckets[index];
            Require(bucket.Items is not null, $"Bucket {index} has no array.");
            Item[] items = bucket.Items;
            Require(0 <= bucket.Start && bucket.Start <= bucket.End && bucket.End <= items.Length, $"Bucket {index}: bad range.");
            Require(_nonEmpty.IsSet(index) == (bucket.Live != 0), $"Bucket {index}: the non-empty mask is wrong.");
            Require(bucket.Live != 0 || bucket.End == 0, $"Bucket {index} is empty but its range is not.");
            Require(bucket.Live == 0 || items[bucket.Start].Slot != Dead, $"Bucket {index}: Start is on a dead item.");

            int live = 0;
            for (int position = bucket.Start; position < bucket.End; position++)
            {
                Item item = items[position];
                if (item.Slot == Dead)
                {
                    continue;
                }

                int slot = item.Slot;
                Require((uint)slot < (uint)_slotsUsed, $"Bucket {index} points outside the used slots: {slot}.");
                Require(!seen[slot], $"Slot {slot} is listed twice.");
                seen[slot] = true;
                SlotEntry entry = _slots[slot];
                Require(entry.Generation != 0, $"Slot {slot} is in bucket {index} but has no generation.");
                Require(entry.Bucket == index && entry.Position == position, $"Slot {slot} says ({entry.Bucket}, {entry.Position}) but is at ({index}, {position}).");
                Require(item.Priority >= _floor, $"Slot {slot}: priority {item.Priority} is below the floor {_floor}.");
                Require(BucketOf(item.Priority) == index, $"Slot {slot}: priority {item.Priority} belongs in bucket {BucketOf(item.Priority)}, not {index}.");
                live++;
            }

            Require(live == bucket.Live, $"Bucket {index} counts {bucket.Live} live items but holds {live}.");
            listed += live;
        }

        Require(listed == _count, $"Count is {_count} but the buckets hold {listed} entries.");
        Require(listed + free == _slotsUsed, $"{listed} live and {free} free slots, but {_slotsUsed} are used.");

        if (_minPosition != NoPosition)
        {
            Require(_buckets[0].Live == 0, "A cached minimum is set while bucket 0 is not empty.");
            Require(_minPosition == ScanForMinimum(LowestNonEmptyBucket()), "The cached minimum is stale.");
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Radix heap", message);
}
