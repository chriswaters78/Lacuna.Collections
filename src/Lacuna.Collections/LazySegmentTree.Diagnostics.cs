using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LazySegmentTree<T, TAction, TPolicy>
{
    /// <summary>
    /// Checks every structural invariant without pushing any tags, and throws
    /// <see cref="InvalidOperationException"/> on the first violation. O(n). For tests only; compares values
    /// with <see cref="EqualityComparer{T}.Default"/>.
    /// </summary>
    internal void CheckInvariants()
    {
        var equality = EqualityComparer<T>.Default;
        var actionEquality = EqualityComparer<TAction>.Default;

        Require(_count >= 0 && _count <= MaxLength, $"Count {_count} out of range.");
        Require(BitOperations.IsPow2(_leafCount) && _leafCount >= Math.Max(_count, 1) && _leafCount / 2 < Math.Max(_count, 1),
            $"Leaf count {_leafCount} is not the smallest power of two for {_count} elements.");
        Require(_height == BitOperations.Log2((uint)_leafCount), "Height does not match the leaf count.");
        Require(_nodes.Length == 2 * _leafCount, $"Node array has length {_nodes.Length}, expected {2 * _leafCount}.");
        Require(_tags.Length == _leafCount, $"Tag array has length {_tags.Length}, expected {_leafCount}.");

        for (int k = _leafCount + _count; k < 2 * _leafCount; k++)
        {
            Require(equality.Equals(_nodes[k], TPolicy.Identity), $"Padding leaf {k} is not the identity.");
        }

        for (int k = _leafCount - 1; k > 0; k--)
        {
            int depth = BitOperations.Log2((uint)k);
            int length = _leafCount >> depth;
            int firstLeaf = (k << (_height - depth)) - _leafCount;

            // A node's value already includes its own tag, which its children have yet to receive.
            T children = TPolicy.Combine(_nodes[2 * k], _nodes[(2 * k) + 1]);
            if (firstLeaf + length > _count)
            {
                Require(actionEquality.Equals(_tags[k], TPolicy.IdentityAction), $"Node {k} reaches past the last element but has a tag.");
                Require(equality.Equals(_nodes[k], children), $"Node {k} is not the combination of its children.");
            }
            else
            {
                T expected = TPolicy.Apply(_tags[k], children, length);
                Require(equality.Equals(_nodes[k], expected), $"Node {k} is not its tag applied to the combination of its children.");
            }
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Lazy segment tree", message);
}
