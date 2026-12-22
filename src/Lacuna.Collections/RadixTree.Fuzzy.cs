using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lacuna.Collections;

public sealed partial class RadixTree<TValue>
{
    /// <summary>A key found by <see cref="FindWithinEditDistance"/>, with its value and its distance from the search word.</summary>
    /// <param name="Key">The stored key.</param>
    /// <param name="Value">The value for the key.</param>
    /// <param name="Distance">The Levenshtein distance between the key and the search word.</param>
    public readonly record struct EditDistanceMatch(string Key, TValue Value, int Distance);

    /// <summary>
    /// Finds every key within a maximum Levenshtein (edit) distance of a word: the number of single-character
    /// insertions, deletions and substitutions needed to turn one into the other.
    /// </summary>
    /// <param name="word">The word to compare keys with.</param>
    /// <param name="maxDistance">The largest distance to accept. 0 finds only an exact match.</param>
    /// <returns>
    /// The matching keys, closest first: in order of distance, and keys at the same distance in ordinal order.
    /// The first match is the best "did you mean" suggestion.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDistance"/> is negative.</exception>
    /// <remarks>
    /// <para>
    /// The search walks the tree computing one row of the edit-distance table per character, so keys that share a
    /// prefix share the work. A branch is abandoned as soon as every entry in its row exceeds
    /// <paramref name="maxDistance"/>, because the distance can only grow from there. With a small distance only a
    /// small part of the tree is visited; the worst case is O(N × w) for N characters of labels and a word of length w.
    /// </para>
    /// <para>
    /// The tree is walked in ordinal order and the matches are then put in distance order with a stable
    /// counting sort, which costs O(m) for m matches.
    /// </para>
    /// <para>Distances are counted in UTF-16 code units, and comparison is ordinal.</para>
    /// </remarks>
    public List<EditDistanceMatch> FindWithinEditDistance(ReadOnlySpan<char> word, int maxDistance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDistance);

        var results = new List<EditDistanceMatch>();
        if (Count == 0)
        {
            return results;
        }

        int width = word.Length + 1;

        // rows holds one table row per depth (characters from the root) on the current path. A node's label starts
        // at depth LabelStart and every node is visited after its ancestors, so the rows it reads are still there.
        // A row at depth d has entries of at least d - word.Length, so no surviving branch is deeper than this.
        long deepest = (long)word.Length + maxDistance + 1;
        int[] rows = ArrayPool<int>.Shared.Rent((int)Math.Min(deepest + 1, 64) * width);
        Node[] stack = ArrayPool<Node>.Shared.Rent(16);
        try
        {
            for (int j = 0; j < width; j++)
            {
                rows[j] = j;
            }

            if (_root.Key is not null && word.Length <= maxDistance)
            {
                results.Add(new EditDistanceMatch(_root.Key, _root.Value, word.Length));
            }

            int stackCount = 0;
            PushChildren(ref stack, ref stackCount, _root);
            while (stackCount > 0)
            {
                Node node = stack[--stackCount];
                ReadOnlySpan<char> label = node.Label;
                int depth = node.LabelStart;
                bool alive = true;
                for (int k = 0; k < label.Length && alive; k++)
                {
                    depth++;
                    if ((long)(depth + 1) * width > rows.Length)
                    {
                        rows = Grow(rows, (depth + 1) * width);
                    }

                    alive = ComputeRow(rows.AsSpan((depth - 1) * width, width), rows.AsSpan(depth * width, width), word, label[k], depth, maxDistance);
                }

                if (!alive)
                {
                    continue;
                }

                int distance = rows[depth * width + word.Length];
                if (node.Key is not null && distance <= maxDistance)
                {
                    results.Add(new EditDistanceMatch(node.Key, node.Value, distance));
                }

                PushChildren(ref stack, ref stackCount, node);
            }

            SortByDistance(results);
            return results;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rows);
            ArrayPool<Node>.Shared.Return(stack, clearArray: true);
        }
    }

    /// <summary>
    /// Orders matches by distance, keeping the ordinal order of matches at the same distance: a stable
    /// counting sort, since distances are small integers.
    /// </summary>
    private static void SortByDistance(List<EditDistanceMatch> results)
    {
        if (results.Count < 2)
        {
            return;
        }

        Span<EditDistanceMatch> matches = CollectionsMarshal.AsSpan(results);
        int maxDistance = 0;
        bool sorted = true;
        for (int i = 0; i < matches.Length; i++)
        {
            int distance = matches[i].Distance;
            if (distance < maxDistance)
            {
                sorted = false;
            }
            else
            {
                maxDistance = distance;
            }
        }

        if (sorted)
        {
            return;
        }

        // starts[d] is where the next match at distance d goes. A distance is at most the length of the
        // longer of the key and the word, so the array is small next to the matches themselves.
        int[] starts = ArrayPool<int>.Shared.Rent(maxDistance + 1);
        EditDistanceMatch[] copy = ArrayPool<EditDistanceMatch>.Shared.Rent(matches.Length);
        try
        {
            Array.Clear(starts, 0, maxDistance + 1);
            foreach (EditDistanceMatch match in matches)
            {
                starts[match.Distance]++;
            }

            int next = 0;
            for (int d = 0; d <= maxDistance; d++)
            {
                int count = starts[d];
                starts[d] = next;
                next += count;
            }

            foreach (EditDistanceMatch match in matches)
            {
                copy[starts[match.Distance]++] = match;
            }

            copy.AsSpan(0, matches.Length).CopyTo(matches);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(starts);
            ArrayPool<EditDistanceMatch>.Shared.Return(copy, clearArray: RuntimeHelpers.IsReferenceOrContainsReferences<EditDistanceMatch>());
        }
    }

    /// <summary>Computes the edit-distance row after appending <paramref name="c"/>; returns whether any entry is within the limit.</summary>
    private static bool ComputeRow(ReadOnlySpan<int> previous, Span<int> current, ReadOnlySpan<char> word, char c, int depth, int maxDistance)
    {
        current[0] = depth;
        int best = depth;
        for (int j = 1; j < current.Length; j++)
        {
            int substitute = previous[j - 1] + (word[j - 1] == c ? 0 : 1);
            int delete = previous[j] + 1;
            int insert = current[j - 1] + 1;
            int value = Math.Min(substitute, Math.Min(delete, insert));
            current[j] = value;
            if (value < best)
            {
                best = value;
            }
        }

        return best <= maxDistance;
    }

    private static void PushChildren(ref Node[] stack, ref int stackCount, Node node)
    {
        int children = node.ChildCount;
        if (children == 0)
        {
            return;
        }

        if (stack.Length - stackCount < children)
        {
            Node[] larger = ArrayPool<Node>.Shared.Rent(Math.Max(stack.Length * 2, stackCount + children));
            Array.Copy(stack, larger, stackCount);
            ArrayPool<Node>.Shared.Return(stack, clearArray: true);
            stack = larger;
        }

        // Reverse order, so the smallest first character is popped first and matches are found in ordinal order.
        Node[] nodes = node.Children!;
        for (int c = children - 1; c >= 0; c--)
        {
            stack[stackCount++] = nodes[c];
        }
    }

    private static int[] Grow(int[] rows, int needed)
    {
        int[] larger = ArrayPool<int>.Shared.Rent(Math.Max(rows.Length * 2, needed));
        Array.Copy(rows, larger, rows.Length);
        ArrayPool<int>.Shared.Return(rows);
        return larger;
    }
}
