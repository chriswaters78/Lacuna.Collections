using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;
namespace Lacuna.Collections;

public sealed partial class IntervalTree<TKey, TValue>
{
    /// <summary>Gets the height of the tree: 0 when empty, 1 for a single node. For tests only.</summary>
    internal int Height => HeightOf(_root);

    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        Require(_root is null || _root.Parent is null, "Root has a parent.");
        int count = CheckSubtree(_root, null);
        Require(count == _count, $"Count is {_count} but the tree holds {count} nodes.");

        // In-order sequence is sorted by (start, end).
        Node? previous = null;
        for (Node? node = _root is null ? null : Leftmost(_root); node is not null; node = Successor(node))
        {
            if (previous is not null)
            {
                Require(
                    CompareIntervals(previous.Start, previous.End, node.Start, node.End) <= 0,
                    $"Order broken at {node.Start}..{node.End}.");
            }

            previous = node;
        }
    }

    /// <summary>Checks a subtree's links, heights, balance, max ends and intervals; returns its size.</summary>
    private int CheckSubtree(Node? node, Node? parent)
    {
        if (node is null)
        {
            return 0;
        }

        string at = $"{node.Start}..{node.End}";
        Require(ReferenceEquals(node.Parent, parent), $"Parent link broken at {at}.");

        int c = Compare(node.Start, node.End);
        Require(c < 0 || (c == 0 && _bounds == IntervalBounds.Closed), $"Invalid interval {at}.");

        int size = 1 + CheckSubtree(node.Left, node) + CheckSubtree(node.Right, node);

        int leftHeight = HeightOf(node.Left);
        int rightHeight = HeightOf(node.Right);
        Require(node.Height == 1 + Math.Max(leftHeight, rightHeight), $"Height is {node.Height} at {at}, expected {1 + Math.Max(leftHeight, rightHeight)}.");
        Require(Math.Abs(leftHeight - rightHeight) <= 1, $"Out of balance at {at}: left {leftHeight}, right {rightHeight}.");

        TKey maxEnd = node.End;
        if (node.Left is not null && Compare(node.Left.MaxEnd, maxEnd) > 0)
        {
            maxEnd = node.Left.MaxEnd;
        }

        if (node.Right is not null && Compare(node.Right.MaxEnd, maxEnd) > 0)
        {
            maxEnd = node.Right.MaxEnd;
        }

        Require(Compare(node.MaxEnd, maxEnd) == 0, $"MaxEnd is {node.MaxEnd} at {at}, expected {maxEnd}.");
        return size;
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Interval tree", message);
}
