using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;
namespace Lacuna.Collections;

public sealed partial class BacktrackingDisjointSet<T>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n log n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        var sizes = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        int roots = 0;

        foreach (Node node in _nodes.Values)
        {
            Node? parent = node.Parent;
            Require(parent is not null, "A node has no parent.");
            Require(ReferenceEquals(_nodes[node.Value], node), "A node is not stored under its own value.");

            if (parent == node)
            {
                roots++;
                Require(node.Shortcut is null || !IsLive(node.ShortcutStamp, node.ShortcutDepth), "A root has a valid shortcut.");
            }
            else
            {
                // The link must belong to a union that is still on the stack.
                Require(IsLive(node.ParentStamp, node.ParentDepth), "A parent link's union is no longer on the stack.");
                UnionRecord record = _unions[node.ParentDepth];
                Require(record.Child == node && record.Root == parent, "A parent link does not match its union record.");
                Require(node.Rank < parent!.Rank, "A child's rank is not below its parent's.");
            }

            Require(PathMode != DisjointSetPathMode.None || node.Shortcut is null, "A shortcut exists in DisjointSetPathMode.None.");
            if (node.Shortcut is { } shortcut && IsLive(node.ShortcutStamp, node.ShortcutDepth))
            {
                Require(IsAncestor(shortcut, node), "A valid shortcut does not point to an ancestor.");
            }

            Node root = FindPlain(node);
            sizes[root] = sizes.GetValueOrDefault(root) + 1;
        }

        Require(roots == SetCount, $"SetCount is {SetCount} but there are {roots} roots.");
        foreach ((Node root, int size) in sizes)
        {
            Require(root.Size == size, $"A root records size {root.Size} but its set holds {size} elements.");
            Require(root.Rank < 32 && (1L << root.Rank) <= size, $"A root has rank {root.Rank} with only {size} elements.");
        }

        int merges = 0;
        long previousStamp = 0;
        for (int i = 0; i < _unions.Count; i++)
        {
            UnionRecord record = _unions[i];
            Require(record.Stamp > previousStamp && record.Stamp <= _lastStamp, $"Union stamps are not increasing at depth {i}.");
            previousStamp = record.Stamp;
            if (record.Child is { } child)
            {
                merges++;
                Require(child.Parent == record.Root && child.ParentStamp == record.Stamp && child.ParentDepth == i,
                    $"The union at depth {i} is not reflected in its child's parent link.");
            }
        }

        Require(merges == Count - SetCount, $"{merges} merging unions on the stack, expected {Count - SetCount}.");
        Require(_path is null || _path.Count == 0, "The path scratch list is not empty.");
    }

    private static bool IsAncestor(Node ancestor, Node node)
    {
        for (Node x = node.Parent; ; x = x.Parent)
        {
            if (x == ancestor)
            {
                return true;
            }

            if (x.Parent == x)
            {
                return false;
            }
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Backtracking disjoint set", message);
}
