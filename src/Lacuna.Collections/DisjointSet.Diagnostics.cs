using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class DisjointSet<T>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n log n). For tests only; it does not change any links.
    /// </summary>
    internal void CheckInvariants()
    {
        var sizes = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        int roots = 0;
        int maxDepth = _nodes.Count == 0 ? 0 : BitOperations.Log2((uint)_nodes.Count);

        foreach (Node node in _nodes.Values)
        {
            Require(node.Parent is not null, "A node has no parent.");
            Require(ReferenceEquals(_nodes[node.Value], node), "A node is not stored under its own value.");

            if (node.Parent == node)
            {
                roots++;
            }
            else
            {
                // Union by size: a node's subtree was smaller than its parent's when it was linked,
                // and sizes never shrink, so a parent's recorded size is always larger.
                Require(node.Parent.Size > node.Size, "A parent's size is not larger than its child's.");
            }

            int depth = 0;
            Node root = node;
            while (root.Parent != root)
            {
                root = root.Parent;
                depth++;
            }

            Require(depth <= maxDepth, $"A path of length {depth} is longer than log2(n) = {maxDepth}.");
            sizes[root] = sizes.GetValueOrDefault(root) + 1;
        }

        Require(roots == SetCount, $"SetCount is {SetCount} but there are {roots} roots.");
        foreach ((Node root, int size) in sizes)
        {
            Require(root.Size == size, $"A root records size {root.Size} but its set holds {size} elements.");
        }
    }

    /// <summary>The number of links from an element to its root, without changing any links. For tests only.</summary>
    internal int DepthOf(T item)
    {
        int depth = 0;
        for (Node x = _nodes[item]; x.Parent != x; x = x.Parent)
        {
            depth++;
        }

        return depth;
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Disjoint set", message);
}
