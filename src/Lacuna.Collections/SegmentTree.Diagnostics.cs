using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class SegmentTree<T, TOp>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only; compares values with <see cref="EqualityComparer{T}.Default"/>.
    /// </summary>
    internal void CheckInvariants()
    {
        var equality = EqualityComparer<T>.Default;

        Require(_count >= 0 && _count <= MaxLength, $"Count {_count} out of range.");
        Require(BitOperations.IsPow2(_leafCount) && _leafCount >= Math.Max(_count, 1) && _leafCount / 2 < Math.Max(_count, 1),
            $"Leaf count {_leafCount} is not the smallest power of two for {_count} elements.");
        Require(_nodes.Length == 2 * _leafCount, $"Node array has length {_nodes.Length}, expected {2 * _leafCount}.");

        for (int k = _leafCount + _count; k < 2 * _leafCount; k++)
        {
            Require(equality.Equals(_nodes[k], TOp.Identity), $"Padding leaf {k} is not the identity.");
        }

        for (int k = _leafCount - 1; k > 0; k--)
        {
            T expected = TOp.Combine(_nodes[2 * k], _nodes[(2 * k) + 1]);
            Require(equality.Equals(_nodes[k], expected), $"Node {k} is not the combination of its children.");
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Segment tree", message);
}
