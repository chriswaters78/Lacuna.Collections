using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;
namespace Lacuna.Collections;

public sealed partial class IndexableSkipList<T>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        var positions = new Dictionary<Slot[], int>(ReferenceEqualityComparer.Instance);
        var heightCounts = new int[MaxLevel + 1];

        Require(_head.Length == MaxLevel, "Head has the wrong number of levels.");
        Require(_level >= 1 && _level <= MaxLevel, "Level out of range.");

        // Level 0: order, back links, count, heights and duplicate policy.
        Slot[] previous = _head;
        int position = 0;
        for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            Require(ReferenceEquals(node[0].Prev, previous), $"Prev link broken at index {position}.");
            Require(node[0].Width == 1, $"Level-0 width is not 1 at index {position}.");
            Require(node.Length >= 1 && node.Length <= _level, $"Node at index {position} has height {node.Length}, list level is {_level}.");
            if (!ReferenceEquals(previous, _head))
            {
                int c = Compare(previous[0].Value, node[0].Value);
                Require(c <= 0, $"Order broken at index {position}.");
                Require(_allowDuplicates || c != 0, $"Duplicate at index {position}.");
            }

            heightCounts[node.Length]++;
            positions.Add(node, position++);
            previous = node;
        }

        Require(position == _count, $"Count is {_count} but level 0 holds {position} nodes.");
        Require(ReferenceEquals(_head[0].Prev, previous), "Head's Prev is not the last node.");
        Require(_level == 1 || _head[_level - 1].Next is not null, "Top level is empty.");

        // Upper levels: widths match index differences, cached values match targets,
        // and every tall-enough node is linked.
        var equality = EqualityComparer<T>.Default;
        for (int i = 1; i < _level; i++)
        {
            int expected = 0;
            for (int h = i + 1; h <= MaxLevel; h++)
            {
                expected += heightCounts[h];
            }

            int seen = 0;
            Slot[] x = _head;
            int from = -1;
            while (true)
            {
                Slot link = x[i];
                if (link.Next is null)
                {
                    Require(link.Width == _count - from, $"Level {i}: width to end is {link.Width}, expected {_count - from}.");
                    break;
                }

                Require(link.Next.Length > i, $"Level {i}: links to a node of height {link.Next.Length}.");
                Require(equality.Equals(link.Value, link.Next[0].Value), $"Level {i}: cached value does not match the node at index {positions[link.Next]}.");
                int to = positions[link.Next];
                Require(link.Width == to - from, $"Level {i}: width {link.Width} from {from} to {to}.");
                seen++;
                x = link.Next;
                from = to;
            }

            Require(seen == expected, $"Level {i}: {seen} nodes linked, {expected} expected.");
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Skip list", message);
}
