using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class CircularBuffer<T>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(capacity). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        T[] array = _array;
        Require(array.Length > 0, "The capacity is zero.");
        Require(_count >= 0, $"Count is negative ({_count}).");
        Require(_count <= array.Length, $"Count {_count} exceeds the capacity {array.Length}.");
        Require((uint)_head < (uint)array.Length, $"Head {_head} is outside the array of length {array.Length}.");

        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            // Free slots must not keep removed or overwritten elements alive.
            for (int index = _count; index < array.Length; index++)
            {
                int slot = PhysicalIndex(index);
                Require(
                    EqualityComparer<T>.Default.Equals(array[slot], default!),
                    $"Free slot {slot} (logical index {index}) still holds a value.");
            }
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Circular buffer", message);
}
