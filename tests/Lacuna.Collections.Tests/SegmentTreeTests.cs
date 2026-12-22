using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class SegmentTreeTests
{
    /// <summary>Concatenation: associative but not commutative, so it shows whether operands stay in order.</summary>
    internal readonly struct Concat : IMonoid<string>
    {
        public static string Identity => "";

        public static string Combine(string left, string right) => left + right;
    }

    /// <summary>The custom monoid from the <see cref="IMonoid{T}"/> documentation.</summary>
    private readonly struct MaxWithCount : IMonoid<(int Max, int Count)>
    {
        public static (int Max, int Count) Identity => (int.MinValue, 0);

        public static (int Max, int Count) Combine((int Max, int Count) left, (int Max, int Count) right) =>
            left.Max == right.Max ? (left.Max, left.Count + right.Count)
            : left.Max > right.Max ? left : right;
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var sums = new SegmentTree<int, SumMonoid<int>>([5, 3, 8, 6, 1]);

        Assert.Equal(23, sums.Aggregate());
        Assert.Equal(17, sums.Aggregate(1, 3));
        sums[2] = 0;
        Assert.Equal(8, sums.Aggregate(..3));
        Assert.Equal(3, sums.MaxRight(0, s => s <= 10));

        var lows = new SegmentTree<int, MinMonoid<int>>([7, 2, 9, 4, 6]);
        Assert.Equal(2, lows.Aggregate(0, 3));
        lows[1] = 8;
        Assert.Equal(4, lows.Aggregate(^3..));
        Assert.Equal(3, lows.MaxRight(0, m => m >= 5)); // the first element below 5 is at index 3
    }

    [Fact]
    public void CustomMonoidFromDocs_BehavesAsDocumented()
    {
        var tree = new SegmentTree<(int Max, int Count), MaxWithCount>([(3, 1), (7, 1), (7, 1), (2, 1)]);

        Assert.Equal((7, 2), tree.Aggregate(0, 4));
        Assert.Equal((3, 1), tree.Aggregate(0, 1));
        Assert.Equal((int.MinValue, 0), tree.Aggregate(2, 0));
    }

    [Fact]
    public void EmptyTree_AggregatesToIdentity()
    {
        var tree = new SegmentTree<int, MinMonoid<int>>(0);

        Assert.Empty(tree);
        Assert.Equal(int.MaxValue, tree.Aggregate());
        Assert.Equal(int.MaxValue, tree.Aggregate(0, 0));
        Assert.Equal(int.MaxValue, tree.Aggregate(..));
        Assert.Equal(0, tree.MaxRight(0, _ => true));
        Assert.Equal(0, tree.MinLeft(0, _ => true));
        Assert.Empty(tree.ToArray());
        Assert.True(tree.AsSpan().IsEmpty);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[0]);
        tree.CheckInvariants();

        Assert.Empty(new SegmentTree<int, SumMonoid<int>>([]));
        Assert.Empty(new SegmentTree<int, SumMonoid<int>>(Enumerable.Empty<int>()));
    }

    [Fact]
    public void LengthConstructor_FillsWithIdentity()
    {
        var tree = new SegmentTree<int, MinMonoid<int>>(5);

        Assert.Equal(5, tree.Count);
        Assert.All(tree, value => Assert.Equal(int.MaxValue, value));
        Assert.Equal(int.MaxValue, tree.Aggregate());
        tree.CheckInvariants();

        tree[3] = 10;
        Assert.Equal(10, tree.Aggregate());
        Assert.Equal(int.MaxValue, tree.Aggregate(0, 3));
        tree.CheckInvariants();
    }

    [Fact]
    public void SingleElement_Works()
    {
        var tree = new SegmentTree<long, SumMonoid<long>>([42L]);

        Assert.Equal(42, tree[0]);
        Assert.Equal(42, tree.Aggregate());
        Assert.Equal(42, tree.Aggregate(0, 1));
        Assert.Equal(0, tree.Aggregate(1, 0));
        Assert.Equal(1, tree.MaxRight(0, s => s < 100));
        Assert.Equal(0, tree.MaxRight(0, s => s < 10));
        Assert.Equal(1, tree.MaxRight(1, s => s < 10));
        Assert.Equal(0, tree.MinLeft(1, s => s < 100));
        Assert.Equal(1, tree.MinLeft(1, s => s < 10));

        tree[0] = -1;
        Assert.Equal(-1, tree.Aggregate());
        tree.CheckInvariants();
    }

    [Fact]
    public void Indexer_SetUpdatesAggregates_AndCompoundAssignmentWorks()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([1, 2, 3, 4, 5, 6, 7]);

        tree[6] = 70;
        tree[0] += 10;

        Assert.Equal([11, 2, 3, 4, 5, 6, 70], tree);
        Assert.Equal(101, tree.Aggregate());
        Assert.Equal(81, tree.Aggregate(4, 3));
        tree.CheckInvariants();
    }

    [Fact]
    public void Constructors_FromSpanArrayListAndSequence_AgreeAndCopy()
    {
        int[] array = [4, 1, 3, 1, 5, 9, 2, 6];
        var list = new List<int>(array);

        var fromSpan = new SegmentTree<int, MaxMonoid<int>>(array.AsSpan());
        var fromArray = new SegmentTree<int, MaxMonoid<int>>((IEnumerable<int>)array);
        var fromList = new SegmentTree<int, MaxMonoid<int>>(list);
        var fromSequence = new SegmentTree<int, MaxMonoid<int>>(array.Select(x => x));

        foreach (var tree in new[] { fromSpan, fromArray, fromList, fromSequence })
        {
            Assert.Equal(array, tree);
            Assert.Equal(9, tree.Aggregate());
            tree.CheckInvariants();
        }

        array[5] = 100;
        list[5] = 100;
        Assert.Equal(9, fromArray.Aggregate());
        Assert.Equal(9, fromList.Aggregate());
    }

    [Fact]
    public void Aggregate_KeepsOperandsInOrder_ForEveryRange()
    {
        for (int length = 0; length <= 33; length++)
        {
            string[] letters = Enumerable.Range(0, length).Select(i => ((char)('a' + (i % 26))).ToString()).ToArray();
            var tree = new SegmentTree<string, Concat>(letters);
            string all = string.Concat(letters);

            Assert.Equal(all, tree.Aggregate());
            for (int index = 0; index <= length; index++)
            {
                for (int count = 0; index + count <= length; count++)
                {
                    Assert.Equal(all.Substring(index, count), tree.Aggregate(index, count));
                }
            }

            tree.CheckInvariants();
        }
    }

    [Fact]
    public void Aggregate_RangeOverload_MatchesIndexAndCount()
    {
        var tree = new SegmentTree<string, Concat>(["a", "b", "c", "d", "e"]);

        Assert.Equal("bcd", tree.Aggregate(1..4));
        Assert.Equal("de", tree.Aggregate(^2..));
        Assert.Equal("abcde", tree.Aggregate(..));
        Assert.Equal("", tree.Aggregate(5..));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Aggregate(3..6));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Aggregate(4..2));
    }

    [Fact]
    public void MaxRightAndMinLeft_FindRangeBoundaries()
    {
        var tree = new SegmentTree<string, Concat>(["a", "b", "c", "d", "e", "f"]);

        Assert.Equal(4, tree.MaxRight(1, s => s.Length <= 3));
        Assert.Equal(6, tree.MaxRight(1, s => !s.Contains('z')));
        Assert.Equal(2, tree.MaxRight(0, s => !s.Contains('c')));
        Assert.Equal(6, tree.MaxRight(6, s => s.Length == 0));
        Assert.Equal(3, tree.MinLeft(6, s => s.Length <= 3));
        Assert.Equal(0, tree.MinLeft(5, s => !s.Contains('z')));
        Assert.Equal(3, tree.MinLeft(5, s => !s.Contains('c')));
        Assert.Equal(0, tree.MinLeft(0, s => s.Length == 0));

        var heights = new SegmentTree<int, MaxMonoid<int>>([1, 3, 2, 7, 4, 8]);
        Assert.Equal(3, heights.MaxRight(1, m => m < 5));   // the next element ≥ 5 after index 1 is at 3
        Assert.Equal(4, heights.MinLeft(5, m => m < 5));    // [4, 5) is the longest run ending before 5 that stays below 5
    }

    [Fact]
    public void Enumeration_SeesCurrentValues()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([1, 2, 3]);
        var seen = new List<int>();

        foreach (int value in tree)
        {
            seen.Add(value);
            if (seen.Count == 1)
            {
                tree[2] = 30;
            }
        }

        Assert.Equal([1, 2, 30], seen);

        IEnumerator enumerator = ((IEnumerable)tree).GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, enumerator.Current);
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, enumerator.Current);
    }

    [Fact]
    public void AsSpanAndToArray_ReturnElements()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([3, 1, 4]);

        Assert.Equal([3, 1, 4], tree.AsSpan().ToArray());
        int[] copy = tree.ToArray();
        tree[0] = 9;
        Assert.Equal([3, 1, 4], copy);
        Assert.Equal(9, tree.AsSpan()[0]);
    }

    [Fact]
    public void DebuggerView_ShowsElements()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([3, 1, 4]);

        Assert.Equal([3, 1, 4], new SegmentTreeDebugView<int, SumMonoid<int>>(tree).Items);
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([1, 2, 3, 4, 5]);

        Assert.Throws<ArgumentOutOfRangeException>("length", () => new SegmentTree<int, SumMonoid<int>>(-1));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => new SegmentTree<int, SumMonoid<int>>(SegmentTree<int, SumMonoid<int>>.MaxLength + 1));
        Assert.Throws<ArgumentNullException>("collection", () => new SegmentTree<int, SumMonoid<int>>((IEnumerable<int>)null!));

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[-1]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[5]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[5] = 0);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Aggregate(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.Aggregate(0, -1));
        Assert.Throws<ArgumentException>(() => tree.Aggregate(3, 3));
        Assert.Throws<ArgumentException>(() => tree.Aggregate(6, 0));

        Assert.Throws<ArgumentNullException>("predicate", () => tree.MaxRight(0, null!));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => tree.MaxRight(-1, _ => true));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => tree.MaxRight(6, _ => true));
        Assert.Throws<ArgumentException>("predicate", () => tree.MaxRight(0, s => s > 0));

        Assert.Throws<ArgumentNullException>("predicate", () => tree.MinLeft(5, null!));
        Assert.Throws<ArgumentOutOfRangeException>("end", () => tree.MinLeft(-1, _ => true));
        Assert.Throws<ArgumentOutOfRangeException>("end", () => tree.MinLeft(6, _ => true));
        Assert.Throws<ArgumentException>("predicate", () => tree.MinLeft(5, s => s > 0));

        tree.CheckInvariants();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    public void PowerOfTwoBoundaries_BuildValidTrees(int length)
    {
        var tree = new SegmentTree<int, SumMonoid<int>>(Enumerable.Range(1, length));

        tree.CheckInvariants();
        Assert.Equal(length * (length + 1) / 2, tree.Aggregate());
        Assert.Equal(length, tree.MaxRight(0, _ => true));
        Assert.Equal(0, tree.MinLeft(length, _ => true));
    }

    [Fact]
    public void Aggregate_RangeOutsideTheTree_NamesTheRangeParameter()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([1, 2, 3]);
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.Aggregate(1..4));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.Aggregate(2..1));
    }
}
