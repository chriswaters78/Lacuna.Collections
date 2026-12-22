using System.Collections;
using System.Numerics;

namespace Lacuna.Collections.Tests;

public class RangeFenwickTreeTests
{
    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var seats = new RangeFenwickTree<int>(10);   // seats booked per night

        seats.AddToRange(2, 3, 4);                     // nights 2-4: +4
        seats.AddToRange(3..^2, 1);                    // nights 3-7: +1
        Assert.Equal(5, seats[3]);
        Assert.Equal(14, seats.RangeSum(0, 5));        // 0 + 0 + 4 + 5 + 5
        Assert.Equal(17, seats.PrefixSum(seats.Count));
        Assert.Equal([0, 0, 4, 5, 5, 1, 1, 1, 0, 0], seats);
    }

    [Fact]
    public void NewTree_IsAllZero()
    {
        var tree = new RangeFenwickTree<long>(4);

        Assert.Equal(4, tree.Count);
        Assert.Equal([0L, 0, 0, 0], tree);
        Assert.Equal(0, tree.PrefixSum(4));
    }

    [Fact]
    public void EmptyTree()
    {
        var tree = new RangeFenwickTree<int>(0);

        Assert.Empty(tree);
        Assert.Empty(tree.ToArray());
        Assert.Equal(0, tree.PrefixSum(0));
        Assert.Equal(0, tree.RangeSum(..));
        tree.AddToRange(0, 0, 5);
        tree.AddToRange(.., 5);
        tree.Clear();
        tree.CopyTo([]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[0]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Add(0, 1));
        Assert.Empty(new RangeFenwickTree<int>([]));
    }

    [Fact]
    public void LengthOne()
    {
        var tree = new RangeFenwickTree<int>([7]);

        tree.AddToRange(0, 1, 3);
        Assert.Equal(10, tree[0]);
        tree.Add(0, -4);
        Assert.Equal(6, tree.PrefixSum(1));
        tree[0] = -2;
        Assert.Equal(-2, tree.RangeSum(..));
        Assert.Equal([-2], tree);
    }

    [Fact]
    public void Constructors_FromSpanAndCollection()
    {
        int[] values = Enumerable.Range(0, 50).Select(i => i * 7 % 11 - 5).ToArray();

        foreach (RangeFenwickTree<int> tree in new[]
        {
            new RangeFenwickTree<int>(values.AsSpan()),
            new RangeFenwickTree<int>((IEnumerable<int>)values),
            new RangeFenwickTree<int>(values.Select(v => v)),
        })
        {
            Assert.Equal(values, tree);
            for (int k = 0; k <= values.Length; k++)
            {
                Assert.Equal(values.Take(k).Sum(), tree.PrefixSum(k));
            }
        }
    }

    [Fact]
    public void Constructor_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>("length", () => new RangeFenwickTree<int>(-1));
        Assert.Throws<ArgumentNullException>("collection", () => new RangeFenwickTree<int>((IEnumerable<int>)null!));
    }

    [Fact]
    public void AddToRange_EveryRange()
    {
        const int N = 13;
        for (int index = 0; index <= N; index++)
        {
            for (int count = 0; index + count <= N; count++)
            {
                var tree = new RangeFenwickTree<int>(Enumerable.Range(0, N));
                tree.AddToRange(index, count, 100);

                int[] expected = Enumerable.Range(0, N).Select(i => i >= index && i < index + count ? i + 100 : i).ToArray();
                Assert.Equal(expected, tree);
                for (int k = 0; k <= N; k++)
                {
                    Assert.Equal(expected.Take(k).Sum(), tree.PrefixSum(k));
                }
            }
        }
    }

    [Fact]
    public void RangeSum_EveryRange()
    {
        int[] values = Enumerable.Range(0, 21).Select(i => (i * 5 % 9) - 4).ToArray();
        var tree = new RangeFenwickTree<int>(values);

        for (int index = 0; index <= values.Length; index++)
        {
            for (int count = 0; index + count <= values.Length; count++)
            {
                int expected = values.Skip(index).Take(count).Sum();
                Assert.Equal(expected, tree.RangeSum(index, count));
                Assert.Equal(expected, tree.RangeSum(index..(index + count)));
            }
        }
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        var tree = new RangeFenwickTree<int>(10);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[-1]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[10] = 1);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Add(10, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.PrefixSum(-1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.PrefixSum(11));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.AddToRange(-1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.AddToRange(0, -1, 1));
        Assert.Throws<ArgumentException>(() => tree.AddToRange(5, 6, 1));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.AddToRange(0..11, 1));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.RangeSum(-1, 1));
        Assert.Throws<ArgumentException>(() => tree.RangeSum(5, 6));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.RangeSum(6..5));
        Assert.Equal(0, tree.PrefixSum(10)); // nothing was changed by the failed calls
    }

    [Fact]
    public void Clear_SetsEveryValueToZero()
    {
        var tree = new RangeFenwickTree<int>(Enumerable.Range(1, 20));

        tree.Clear();

        Assert.All(tree, v => Assert.Equal(0, v));
        tree.AddToRange(5, 5, 2);
        Assert.Equal(10, tree.PrefixSum(20));
    }

    [Fact]
    public void CopyTo_Variants()
    {
        var tree = new RangeFenwickTree<int>(Enumerable.Range(1, 5));

        int[] all = new int[7];
        tree.CopyTo(all, 1);
        Assert.Equal([0, 1, 2, 3, 4, 5, 0], all);

        int[] exact = new int[5];
        tree.CopyTo(exact);
        Assert.Equal([1, 2, 3, 4, 5], exact);

        int[] part = new int[3];
        tree.CopyTo(1, part, 0, 3);
        Assert.Equal([2, 3, 4], part);

        Assert.Throws<ArgumentException>("array", () => tree.CopyTo(new int[4]));
        Assert.Throws<ArgumentNullException>("array", () => tree.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(new int[5], -1));
        Assert.Throws<ArgumentException>(() => tree.CopyTo(4, part, 0, 2));
    }

    [Fact]
    public void Enumerator_ThrowsWhenTreeChanges()
    {
        var tree = new RangeFenwickTree<int>([1, 2, 3]);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree.AddToRange(0, 2, v);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree[0] = v;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree.Clear();
        });
    }

    [Fact]
    public void Enumerator_Reset_Restarts()
    {
        var tree = new RangeFenwickTree<int>([4, 5]);
        IEnumerator<int> enumerator = ((IEnumerable<int>)tree).GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.Equal(5, enumerator.Current);
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(4, ((IEnumerator)enumerator).Current);
    }

    [Fact]
    public void Decimal_ProductOverflow_Throws()
    {
        var tree = new RangeFenwickTree<decimal>(3);

        Assert.Throws<OverflowException>(() => tree.AddToRange(1, 1, decimal.MaxValue));
        Assert.Equal([0m, 0m, 0m], tree); // the products are computed before anything changes
    }

    public static TheoryData<string> NumericTypes() => ["int", "long", "double", "decimal"];

    [Theory]
    [MemberData(nameof(NumericTypes))]
    public void AllMembers_WorkForNumericTypes(string type)
    {
        switch (type)
        {
            case "int": Exercise<int>(); break;
            case "long": Exercise<long>(); break;
            case "double": Exercise<double>(); break;
            case "decimal": Exercise<decimal>(); break;
        }
    }

    private static void Exercise<T>()
        where T : INumber<T>
    {
        static T N(int value) => T.CreateChecked(value);

        var tree = new RangeFenwickTree<T>([N(3), N(1), N(4), N(1), N(5)]);

        tree.AddToRange(1, 3, N(2));       // 3, 3, 6, 3, 5
        tree.AddToRange(^2.., N(-1));      // 3, 3, 6, 2, 4
        tree.Add(0, N(1));                 // 4, 3, 6, 2, 4
        tree[2] = N(0);                    // 4, 3, 0, 2, 4

        Assert.Equal(5, tree.Count);
        Assert.Equal([N(4), N(3), N(0), N(2), N(4)], tree.ToArray());
        Assert.Equal(N(7), tree.PrefixSum(2));
        Assert.Equal(N(5), tree.RangeSum(1, 3));
        Assert.Equal(N(6), tree.RangeSum(3..));
        Assert.Equal(N(2), tree[3]);
        tree.Clear();
        Assert.Equal(N(0), tree.PrefixSum(5));
        Assert.Equal(5, new RangeFenwickTree<T>(5).Count);
    }

    [Fact]
    public void CopyTo_ArrayIndexPastTheEnd_ThrowsArgumentOutOfRange()
    {
        var tree = new RangeFenwickTree<int>(2);
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(new int[3], 4));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(0, new int[3], 4, 0));
        tree.CopyTo(0, new int[3], 3, 0);   // the end of the array is a valid place to copy nothing
    }
}
