using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;
namespace Lacuna.Collections;

public sealed partial class RadixTree<TValue>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(total label length). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        Require(_root.LabelStart == 0 && _root.LabelLength == 0, "The root has a label.");
        Require(_root.Key is null || _root.Key.Length == 0, "The root holds a non-empty key.");

        // Iterative, so long chains of keys cannot overflow the stack.
        var pending = new Stack<(Node Node, string Path)>();
        pending.Push((_root, string.Empty));
        var subtreeTotals = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        var postOrder = new List<Node>();
        while (pending.Count > 0)
        {
            (Node node, string path) = pending.Pop();
            postOrder.Add(node);

            Require(node.Depth == path.Length, $"Node at '{path}' has depth {node.Depth}.");
            Require(node.LabelSource.Length >= node.Depth, $"Label source of '{path}' is too short.");
            Require(node.LabelSource.AsSpan(0, node.Depth).SequenceEqual(path), $"Label source of '{path}' does not spell the path to it.");
            Require(node.Key is null || node.Key == path, $"Node at '{path}' holds key '{node.Key}'.");
            if (node != _root)
            {
                Require(node.LabelLength > 0, $"Empty label below the root at '{path}'.");
                Require(node.Key is not null || node.ChildCount >= 2, $"Node at '{path}' has no key and {node.ChildCount} children, so it should have been merged.");
            }

            Require(node.ChildCount == 0 ? node.Children is null && node.ChildChars is null : node.Children is not null && node.ChildChars is not null,
                $"Child arrays of '{path}' do not match the child count.");
            for (int c = 0; c < node.ChildCount; c++)
            {
                Node child = node.Children![c];
                Require(child is not null, $"Null child {c} at '{path}'.");
                Require(node.ChildChars![c] == child!.FirstChar, $"Child char {c} at '{path}' does not match the child's label.");
                Require(c == 0 || node.ChildChars[c - 1] < node.ChildChars[c], $"Children of '{path}' are not in strictly ascending order.");
                Require(child.LabelStart == node.Depth, $"Child of '{path}' starts at {child.LabelStart}.");
                pending.Push((child, path + child.Label.ToString()));
            }

            for (int c = node.ChildCount; node.Children is not null && c < node.Children.Length; c++)
            {
                Require(node.Children[c] is null, $"Unused child slot {c} at '{path}' is not cleared.");
            }
        }

        for (int k = postOrder.Count - 1; k >= 0; k--)
        {
            Node node = postOrder[k];
            int total = node.Key is null ? 0 : 1;
            for (int c = 0; c < node.ChildCount; c++)
            {
                total += subtreeTotals[node.Children![c]];
            }

            Require(node.SubtreeCount == total, $"Subtree count {node.SubtreeCount} should be {total}.");
            subtreeTotals[node] = total;
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Radix tree", message);
}
