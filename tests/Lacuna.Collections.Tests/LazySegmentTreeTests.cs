using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class LazySegmentTreeTests
{
    /// <summary>
    /// Affine maps x → a·x + b applied to a sum, composed in order: a non-commutative action, so it shows
    /// whether tags are composed newer-after-older.
    /// </summary>
    private readonly struct AffineSum : IMonoidAction<long, (long A, long B)>
    {
        public static long Identity => 0;

        public static (long A, long B) IdentityAction => (1, 0);

        public static long Combine(long left, long right) => left + right;

        public static (long A, long B) Compose((long A, long B) newer, (long A, long B) older) =>
            (newer.A * older.A, (newer.A * older.B) + newer.B);

        public static long Apply((long A, long B) action, long value, int length) => (action.A * value) + (action.B * length);
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var tree = new LazySegmentTree<long, long, RangeAddSum<long>>([1, 2, 3, 4, 5]);

        tree.Apply(1, 3, 10);
        Assert.Equal([1, 12, 13, 14, 5], tree);
        Assert.Equal(26, tree.Aggregate(0, 3));
        Assert.Equal(45, tree.Aggregate());

        var heights = new LazySegmentTree<int, int?, RangeAssignMin<int>>([5, 8, 6, 3, 9]);
        heights.Apply(1..4, 7);
        Assert.Equal([5, 7, 7, 7, 9], heights);
        Assert.Equal(7, heights.Aggregate(1, 4));
        Assert.Equal(4, heights.MinLeft(5, m => m >= 8)); // [4, 5) holds 9; adding the 7 at index 3 fails
    }

    [Fact]
    public void PolicyDocExamples_BehaveAsDocumented()
    {
        var adds = new LazySegmentTree<long, long, RangeAddSum<long>>(5);
        adds.Apply(1, 3, 10);
        Assert.Equal(10, adds.Aggregate(0, 2));

        var assigns = new LazySegmentTree<int, int?, RangeAssignSum<int>>([1, 2, 3, 4]);
        assigns.Apply(1..3, 7);
        Assert.Equal([1, 7, 7, 4], assigns);
        Assert.Equal(19, assigns.Aggregate());
    }

    [Fact]
    public void EmptyTree_AggregatesToIdentity()
    {
        var tree = new LazySegmentTree<int, int, RangeAddMin<int>>(0);

        Assert.Empty(tree);
        Assert.Equal(int.MaxValue, tree.Aggregate());
        Assert.Equal(int.MaxValue, tree.Aggregate(0, 0));
        tree.Apply(0, 0, 5);
        tree.Apply(.., 5);
        Assert.Equal(0, tree.MaxRight(0, _ => true));
        Assert.Equal(0, tree.MinLeft(0, _ => true));
        Assert.Empty(tree.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[0]);
        tree.CheckInvariants();
    }

    [Fact]
    public void LengthConstructor_FillsWithIdentity()
    {
        var tree = new LazySegmentTree<long, long, RangeAddSum<long>>(6);

        Assert.Equal([0, 0, 0, 0, 0, 0], tree);
        tree.Apply(0, 6, 2);
        Assert.Equal(12, tree.Aggregate());
        tree.CheckInvariants();
    }

    [Fact]
    public void SingleElement_Works()
    {
        var tree = new LazySegmentTree<int, int, RangeAddMax<int>>([4]);

        tree.Apply(0, 1, 3);
        Assert.Equal(7, tree[0]);
        Assert.Equal(7, tree.Aggregate());
        Assert.Equal(7, tree.Aggregate(0, 1));
        tree[0] = -2;
        Assert.Equal(-2, tree.Aggregate());
        Assert.Equal(1, tree.MaxRight(0, m => m < 0));
        Assert.Equal(0, tree.MinLeft(1, m => m < 0));
        tree.CheckInvariants();
    }

    [Fact]
    public void NonCommutativeAction_ComposesInOrder()
    {
        var tree = new LazySegmentTree<long, (long A, long B), AffineSum>([1, 2, 3, 4, 5, 6, 7, 8]);
        long[] model = [1, 2, 3, 4, 5, 6, 7, 8];

        void Apply(int index, int count, long a, long b)
        {
            tree.Apply(index, count, (a, b));
            for (int i = index; i < index + count; i++)
            {
                model[i] = (a * model[i]) + b;
            }
        }

        Apply(0, 8, 2, 1);
        Apply(2, 4, 3, -5);
        Apply(1, 3, -1, 10);
        Apply(0, 8, 1, 1);

        tree.CheckInvariants();
        for (int index = 0; index <= 8; index++)
        {
            for (int count = 0; index + count <= 8; count++)
            {
                Assert.Equal(model.Skip(index).Take(count).Sum(), tree.Aggregate(index, count));
            }
        }

        Assert.Equal(model, tree);
    }

    [Fact]
    public void Indexer_SetAfterPendingUpdate_KeepsOtherElements()
    {
        var tree = new LazySegmentTree<int, int?, RangeAssignSum<int>>([1, 2, 3, 4, 5, 6, 7, 8]);

        tree.Apply(0, 8, 9);
        tree[3] = 0;
        tree[7] += 1;

        Assert.Equal([9, 9, 9, 0, 9, 9, 9, 10], tree);
        Assert.Equal(64, tree.Aggregate());
        tree.CheckInvariants();
    }

    [Fact]
    public void Enumeration_IsInvalidatedByChanges()
    {
        var tree = new LazySegmentTree<int, int, RangeAddSum<int>>([1, 2, 3]);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int _ in tree)
            {
                tree.Apply(0, 1, 1);
            }
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int _ in tree)
            {
                tree[0] = 5;
            }
        });

        // Reads push tags down but do not invalidate enumeration.
        tree.Apply(0, 3, 10);
        var seen = new List<int>();
        foreach (int value in tree)
        {
            seen.Add(value);
            _ = tree.Aggregate(1, 2);
            _ = tree[2];
        }

        Assert.Equal([15, 12, 13], seen);

        IEnumerator enumerator = ((IEnumerable)tree).GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(15, enumerator.Current);
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(15, enumerator.Current);
        tree[1] = 0;
        Assert.Throws<InvalidOperationException>(enumerator.Reset);
    }

    [Fact]
    public void ToArrayAndDebuggerView_ReturnCurrentElements()
    {
        var tree = new LazySegmentTree<int, int, RangeAddSum<int>>([3, 1, 4, 1, 5]);
        tree.Apply(1, 3, 2);

        Assert.Equal([3, 3, 6, 3, 5], tree.ToArray());
        Assert.Equal([3, 3, 6, 3, 5], new LazySegmentTreeDebugView<int, int, RangeAddSum<int>>(tree).Items);
        tree.CheckInvariants();
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        var tree = new LazySegmentTree<int, int, RangeAddSum<int>>([1, 2, 3, 4, 5]);

        Assert.Throws<ArgumentOutOfRangeException>("length", () => new LazySegmentTree<int, int, RangeAddSum<int>>(-1));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => new LazySegmentTree<int, int, RangeAddSum<int>>(LazySegmentTree<int, int, RangeAddSum<int>>.MaxLength + 1));
        Assert.Throws<ArgumentNullException>("collection", () => new LazySegmentTree<int, int, RangeAddSum<int>>((IEnumerable<int>)null!));

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[-1]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[5]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[5] = 0);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Aggregate(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.Aggregate(0, -1));
        Assert.Throws<ArgumentException>(() => tree.Aggregate(3, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Aggregate(2..9));

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Apply(-1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.Apply(0, -1, 1));
        Assert.Throws<ArgumentException>(() => tree.Apply(4, 2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Apply(4..2, 1));

        Assert.Throws<ArgumentNullException>("predicate", () => tree.MaxRight(0, null!));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => tree.MaxRight(6, _ => true));
        Assert.Throws<ArgumentException>("predicate", () => tree.MaxRight(0, s => s > 0));
        Assert.Throws<ArgumentNullException>("predicate", () => tree.MinLeft(5, null!));
        Assert.Throws<ArgumentOutOfRangeException>("end", () => tree.MinLeft(-1, _ => true));
        Assert.Throws<ArgumentException>("predicate", () => tree.MinLeft(5, s => s > 0));

        Assert.Equal([1, 2, 3, 4, 5], tree);
        tree.CheckInvariants();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void WholeRangeUpdates_AtPowerOfTwoBoundaries(int length)
    {
        var tree = new LazySegmentTree<long, long?, RangeAssignSum<long>>(Enumerable.Range(1, length).Select(i => (long)i));

        tree.Apply(.., 3);
        Assert.Equal(3L * length, tree.Aggregate());
        tree.Apply(^1.., 10);
        Assert.Equal((3L * (length - 1)) + 10, tree.Aggregate(0, length));
        Assert.Equal(length - 1, tree.MaxRight(0, s => s < 3L * length));
        tree.CheckInvariants();
    }

    [Fact]
    public void RangeOverloads_RangeOutsideTheTree_NameTheRangeParameter()
    {
        var tree = new LazySegmentTree<long, long, RangeAddSum<long>>([1, 2, 3]);
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.Aggregate(1..4));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.Apply(2..1, 5));
    }
}
