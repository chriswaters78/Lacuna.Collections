using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class SortedMultiMap<TKey, TValue>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n + Count). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        var keyIndexes = new Dictionary<Slot[], int>(ReferenceEqualityComparer.Instance);
        var pairStarts = new Dictionary<Slot[], int>(ReferenceEqualityComparer.Instance);
        var heightCounts = new int[MaxLevel + 1];

        Require(_head.Length == MaxLevel, "Head has the wrong number of levels.");
        Require(_level >= 1 && _level <= MaxLevel, "Level out of range.");
        Require(_head[0].PairWidth == 0 && _head[0].Values is null, "Head holds values.");

        // Level 0: key order, back links, buckets, counts and heights.
        Slot[] previous = _head;
        int keyIndex = 0;
        int pairs = 0;
        for (Slot[]? node = _head[0].Next; node is not null; node = node[0].Next)
        {
            ref Slot bucket = ref node[0];
            Require(ReferenceEquals(bucket.Prev, previous), $"Prev link broken at key index {keyIndex}.");
            Require(bucket.Width == 1, $"Level-0 width is not 1 at key index {keyIndex}.");
            Require(node.Length >= 1 && node.Length <= _level, $"Node at key index {keyIndex} has height {node.Length}, map level is {_level}.");
            if (bucket.Values is null)
            {
                Require(bucket.PairWidth == 1, $"Node at key index {keyIndex} has {bucket.PairWidth} values but no array.");
            }
            else
            {
                Require(bucket.PairWidth >= 1 && bucket.PairWidth <= bucket.Values.Length, $"Node at key index {keyIndex} has bucket size {bucket.PairWidth} of capacity {bucket.Values.Length}.");
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() && bucket.Values is not null)
            {
                Require(EqualityComparer<TValue>.Default.Equals(bucket.Value, default!), $"Node at key index {keyIndex} keeps a stale inline value.");
                for (int j = bucket.PairWidth; j < bucket.Values!.Length; j++)
                {
                    Require(EqualityComparer<TValue>.Default.Equals(bucket.Values[j], default!), $"Node at key index {keyIndex} keeps a stale value at {j}.");
                }
            }

            if (!ReferenceEquals(previous, _head))
            {
                Require(Compare(previous[0].Key, bucket.Key) < 0, $"Keys not strictly increasing at key index {keyIndex}.");
            }

            heightCounts[node.Length]++;
            keyIndexes.Add(node, keyIndex++);
            pairStarts.Add(node, pairs);
            pairs += bucket.PairWidth;
            previous = node;
        }

        Require(keyIndex == _keyCount, $"KeyCount is {_keyCount} but level 0 holds {keyIndex} nodes.");
        Require(pairs == _count, $"Count is {_count} but the buckets hold {pairs} values.");
        Require(ReferenceEquals(_head[0].Prev, previous), "Head's Prev is not the last node.");
        Require(_level == 1 || _head[_level - 1].Next is not null, "Top level is empty.");

        // Upper levels: both widths match index differences, cached keys match targets,
        // and every tall-enough node is linked.
        var equality = EqualityComparer<TKey>.Default;
        for (int i = 1; i < _level; i++)
        {
            int expected = 0;
            for (int h = i + 1; h <= MaxLevel; h++)
            {
                expected += heightCounts[h];
            }

            int seen = 0;
            Slot[] x = _head;
            int fromKey = -1;
            int fromPair = 0;
            while (true)
            {
                Slot link = x[i];
                if (link.Next is null)
                {
                    Require(link.Width == _keyCount - fromKey, $"Level {i}: key width to end is {link.Width}, expected {_keyCount - fromKey}.");
                    Require(link.PairWidth == _count - fromPair, $"Level {i}: pair width to end is {link.PairWidth}, expected {_count - fromPair}.");
                    break;
                }

                Require(link.Next.Length > i, $"Level {i}: links to a node of height {link.Next.Length}.");
                int toKey = keyIndexes[link.Next];
                int toPair = pairStarts[link.Next];
                Require(equality.Equals(link.Key, link.Next[0].Key), $"Level {i}: cached key does not match the node at key index {toKey}.");
                Require(link.Width == toKey - fromKey, $"Level {i}: key width {link.Width} from {fromKey} to {toKey}.");
                Require(link.PairWidth == toPair - fromPair, $"Level {i}: pair width {link.PairWidth} from {fromPair} to {toPair}.");
                seen++;
                x = link.Next;
                fromKey = toKey;
                fromPair = toPair;
            }

            Require(seen == expected, $"Level {i}: {seen} nodes linked, {expected} expected.");
        }

        for (int i = _level; i < MaxLevel; i++)
        {
            Require(_head[i].Next is null, $"Unused head level {i} still links a node.");
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Sorted multimap", message);
}
