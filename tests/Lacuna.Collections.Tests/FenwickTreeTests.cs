using System.Collections;
using System.Numerics;

namespace Lacuna.Collections.Tests;

public class FenwickTreeTests
{
    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var sales = new FenwickTree<int>([5, 3, 0, 8, 2]);

        sales.Add(2, 4);                          // values are now 5, 3, 4, 8, 2
        Assert.Equal(12, sales.PrefixSum(3));     // 5 + 3 + 4
        Assert.Equal(15, sales.RangeSum(1, 3));   // 3 + 4 + 8
        Assert.Equal(10, sales.RangeSum(^2..));   // 8 + 2
        sales[4] = 7;                             // 5, 3, 4, 8, 7
        Assert.Equal(3, sales.LowerBound(13));    // running totals 5, 8, 12, 20, 27: first ≥ 13 is at index 3
        Assert.Equal([5, 3, 4, 8, 7], sales);
    }

    [Fact]
    public void NewTree_IsAllZero()
    {
        var tree = new FenwickTree<int>(5);

        Assert.Equal(5, tree.Count);
        Assert.Equal([0, 0, 0, 0, 0], tree);
        Assert.Equal(0, tree.PrefixSum(5));
        Assert.Equal(0, tree.LowerBound(0));
        Assert.Equal(5, tree.LowerBound(1));
        Assert.Equal(5, tree.UpperBound(0));
    }

    [Fact]
    public void EmptyTree()
    {
        var tree = new FenwickTree<int>(0);

        Assert.Empty(tree);
        Assert.Empty(tree.ToArray());
        Assert.Equal(0, tree.PrefixSum(0));
        Assert.Equal(0, tree.RangeSum(0, 0));
        Assert.Equal(0, tree.RangeSum(..));
        Assert.Equal(0, tree.LowerBound(5));
        Assert.Equal(0, tree.UpperBound(-5));
        tree.CopyTo([]);
        tree.Clear();
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[0]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Add(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.PrefixSum(1));
        Assert.Empty(new FenwickTree<int>([]));
        Assert.Empty(new FenwickTree<int>(Enumerable.Empty<int>()));
    }

    [Fact]
    public void LengthOne()
    {
        var tree = new FenwickTree<long>([7L]);

        Assert.Equal(7, tree[0]);
        tree.Add(0, -10);
        Assert.Equal(-3, tree[0]);
        Assert.Equal(-3, tree.PrefixSum(1));
        Assert.Equal(-3, tree.RangeSum(0, 1));
        tree[0] = 4;
        Assert.Equal(4, tree.RangeSum(..));
        Assert.Equal(0, tree.LowerBound(4));
        Assert.Equal(1, tree.LowerBound(5));
        Assert.Equal(1, tree.UpperBound(4));
        Assert.Equal(0, tree.UpperBound(3));
    }

    [Fact]
    public void Constructors_FromSpanAndCollection_MatchRepeatedAdds()
    {
        int[] values = Enumerable.Range(1, 100).Select(i => i * 7 % 23 - 11).ToArray();
        var byAdds = new FenwickTree<int>(values.Length);
        for (int i = 0; i < values.Length; i++) byAdds.Add(i, values[i]);

        var fromSpan = new FenwickTree<int>(values.AsSpan());
        var fromArray = new FenwickTree<int>((IEnumerable<int>)values);
        var fromList = new FenwickTree<int>(values.ToList());
        var fromLazy = new FenwickTree<int>(values.Select(v => v));

        foreach (FenwickTree<int> tree in new[] { fromSpan, fromArray, fromList, fromLazy })
        {
            Assert.Equal(values, tree);
            for (int k = 0; k <= values.Length; k++)
            {
                Assert.Equal(byAdds.PrefixSum(k), tree.PrefixSum(k));
            }
        }
    }

    [Fact]
    public void Constructor_CopiesInput()
    {
        int[] values = [1, 2, 3];
        var tree = new FenwickTree<int>(values);

        values[0] = 100;
        tree.Add(1, 10);

        Assert.Equal([1, 12, 3], tree);
        Assert.Equal([100, 2, 3], values);
    }

    [Fact]
    public void Constructor_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>("length", () => new FenwickTree<int>(-1));
        Assert.Throws<ArgumentNullException>("collection", () => new FenwickTree<int>((IEnumerable<int>)null!));
    }

    [Fact]
    public void Indexer_GetsAndSetsPointValues()
    {
        var tree = new FenwickTree<int>(Enumerable.Range(0, 16));

        for (int i = 0; i < 16; i++) Assert.Equal(i, tree[i]);

        tree[5] = -50;
        tree[15] = 0;
        tree[0] = 3;

        Assert.Equal(-50, tree[5]);
        Assert.Equal(0, tree[15]);
        Assert.Equal(3, tree[0]);
        Assert.Equal(Enumerable.Range(0, 16).Sum() - 5 - 15 + 3 - 50, tree.PrefixSum(16));
    }

    [Fact]
    public void Indexer_OutOfRange_Throws()
    {
        var tree = new FenwickTree<int>(3);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[-1]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[3]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[3] = 1);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree[int.MinValue] = 1);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Add(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.Add(3, 1));
    }

    [Fact]
    public void PrefixSum_EveryCount()
    {
        int[] values = [4, -1, 7, 0, 3, 9, -6, 2, 5];
        var tree = new FenwickTree<int>(values);

        for (int k = 0; k <= values.Length; k++)
        {
            Assert.Equal(values.Take(k).Sum(), tree.PrefixSum(k));
        }

        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.PrefixSum(-1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.PrefixSum(values.Length + 1));
    }

    [Fact]
    public void RangeSum_EveryRange()
    {
        int[] values = Enumerable.Range(0, 37).Select(i => (i * 13 % 17) - 8).ToArray();
        var tree = new FenwickTree<int>(values);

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
    public void RangeSum_WithRange_SupportsFromEnd()
    {
        var tree = new FenwickTree<int>([1, 2, 3, 4, 5]);

        Assert.Equal(15, tree.RangeSum(..));
        Assert.Equal(9, tree.RangeSum(^2..));
        Assert.Equal(5, tree.RangeSum(1..^2));
        Assert.Equal(0, tree.RangeSum(5..));
        Assert.Equal(0, tree.RangeSum(2..2));
    }

    [Fact]
    public void RangeSum_InvalidArguments_Throw()
    {
        var tree = new FenwickTree<int>(10);

        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.RangeSum(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.RangeSum(0, -1));
        Assert.Throws<ArgumentException>(() => tree.RangeSum(5, 6));
        Assert.Throws<ArgumentException>(() => tree.RangeSum(11, 0));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.RangeSum(0..11));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.RangeSum(5..4));
        Assert.Throws<ArgumentOutOfRangeException>("range", () => tree.RangeSum(^11..));
    }

    [Fact]
    public void LowerBoundAndUpperBound_FindRunningTotals()
    {
        // Running totals: 2, 2, 5, 5, 6, 10
        var tree = new FenwickTree<int>([2, 0, 3, 0, 1, 4]);

        Assert.Equal(0, tree.LowerBound(-1));
        Assert.Equal(0, tree.LowerBound(0));
        Assert.Equal(0, tree.LowerBound(2));
        Assert.Equal(2, tree.LowerBound(3));
        Assert.Equal(2, tree.LowerBound(5));
        Assert.Equal(4, tree.LowerBound(6));
        Assert.Equal(5, tree.LowerBound(7));
        Assert.Equal(5, tree.LowerBound(10));
        Assert.Equal(6, tree.LowerBound(11));

        Assert.Equal(0, tree.UpperBound(-1));
        Assert.Equal(0, tree.UpperBound(1));
        Assert.Equal(2, tree.UpperBound(2));
        Assert.Equal(4, tree.UpperBound(5));
        Assert.Equal(5, tree.UpperBound(6));
        Assert.Equal(6, tree.UpperBound(10));
        Assert.Equal(6, tree.UpperBound(100));
    }

    [Fact]
    public void UpperBound_PicksEachIndexInProportionToItsWeight()
    {
        int[] weights = [3, 0, 1, 4];
        var tree = new FenwickTree<int>(weights);
        int total = tree.PrefixSum(tree.Count);

        int[] picks = new int[weights.Length];
        for (int r = 0; r < total; r++) picks[tree.UpperBound(r)]++;

        Assert.Equal(weights, picks);
    }

    [Fact]
    public void Bounds_WithLengthsAroundPowersOfTwo()
    {
        foreach (int n in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 15, 16, 17, 31, 32, 33, 64, 100 })
        {
            int[] ones = Enumerable.Repeat(1, n).ToArray();
            var tree = new FenwickTree<int>(ones);
            for (int target = 0; target <= n + 1; target++)
            {
                Assert.Equal(Math.Clamp(target - 1, 0, n), tree.LowerBound(target));
                Assert.Equal(Math.Min(target, n), tree.UpperBound(target));
            }
        }
    }

    [Fact]
    public void Clear_SetsEveryValueToZero()
    {
        var tree = new FenwickTree<int>(Enumerable.Range(1, 50));

        tree.Clear();

        Assert.Equal(50, tree.Count);
        Assert.All(tree, v => Assert.Equal(0, v));
        Assert.Equal(0, tree.PrefixSum(50));
        tree.Add(10, 3);
        Assert.Equal(3, tree.RangeSum(5, 10));
    }

    [Fact]
    public void CopyTo_Variants()
    {
        var tree = new FenwickTree<int>(Enumerable.Range(1, 5));

        int[] all = new int[7];
        tree.CopyTo(all, 1);
        Assert.Equal([0, 1, 2, 3, 4, 5, 0], all);

        int[] exact = new int[5];
        tree.CopyTo(exact);
        Assert.Equal([1, 2, 3, 4, 5], exact);

        int[] part = new int[3];
        tree.CopyTo(1, part, 0, 3);
        Assert.Equal([2, 3, 4], part);

        tree.CopyTo(5, part, 3, 0);

        Assert.Throws<ArgumentException>("array", () => tree.CopyTo(new int[4]));
        Assert.Throws<ArgumentException>("array", () => tree.CopyTo(new int[5], 1));
        Assert.Throws<ArgumentNullException>("array", () => tree.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(new int[5], -1));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => tree.CopyTo(-1, part, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => tree.CopyTo(0, part, 0, -1));
        Assert.Throws<ArgumentException>(() => tree.CopyTo(4, part, 0, 2));
    }

    [Fact]
    public void ToArray_ReturnsPointValues()
    {
        int[] values = Enumerable.Range(0, 1000).Select(i => i % 7 - 3).ToArray();
        var tree = new FenwickTree<int>(values);

        Assert.Equal(values, tree.ToArray());
        Assert.NotSame(tree.ToArray(), tree.ToArray());
    }

    [Fact]
    public void Enumerator_ThrowsWhenTreeChanges()
    {
        var tree = new FenwickTree<int>([1, 2, 3]);

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree.Add(0, v);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree[1] = v;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (int v in tree) tree.Clear();
        });
    }

    [Fact]
    public void Enumerator_Reset_Restarts()
    {
        var tree = new FenwickTree<int>([1, 2]);
        IEnumerator<int> enumerator = ((IEnumerable<int>)tree).GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.Equal(2, enumerator.Current);
        Assert.False(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        enumerator.Reset();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, ((IEnumerator)enumerator).Current);
    }

    [Fact]
    public void Linq_UsesIReadOnlyList()
    {
        IReadOnlyList<int> tree = new FenwickTree<int>(Enumerable.Range(0, 100));

        Assert.Equal(50, tree[50]);
        Assert.Equal(4950, tree.Sum());
        Assert.Equal(100, tree.Count);
    }

    [Fact]
    public void IntegerOverflow_Wraps_AndSumsThatFitAreExact()
    {
        // The total overflows int, but each value and every adjacent pair fit, so those queries are exact.
        int[] values = [int.MaxValue, -int.MaxValue, int.MaxValue, int.MaxValue, -int.MaxValue, 1];
        var tree = new FenwickTree<int>(values);

        Assert.Equal(values, tree);
        Assert.Equal(0, tree.RangeSum(0, 2));
        Assert.Equal(0, tree.RangeSum(3, 2));
        Assert.Equal(unchecked(int.MaxValue + int.MaxValue), tree.RangeSum(2, 2));
        Assert.Equal(int.MaxValue, tree.PrefixSum(3));
    }

    [Fact]
    public void Decimal_Overflow_Throws()
    {
        var tree = new FenwickTree<decimal>([decimal.MaxValue, 0m]);

        Assert.Throws<OverflowException>(() => tree.Add(0, 1m));
    }

    [Fact]
    public void OtherAdditiveTypes_Work()
    {
        var halves = new FenwickTree<Half>([(Half)1.5f, (Half)2.5f, (Half)1f]);

        Assert.Equal((Half)3.5f, halves.RangeSum(1, 2));
        Assert.Equal(1, halves.LowerBound((Half)2f));

        // Complex has no ordering, but every member except the bounds works.
        var complex = new FenwickTree<Complex>([new Complex(1, 1), new Complex(2, -1)]);
        Assert.Equal(new Complex(3, 0), complex.PrefixSum(2));
    }

    [Fact]
    public void LowerBound_OnTypeWithoutOrdering_Throws()
    {
        var complex = new FenwickTree<Complex>([Complex.One]);

        Assert.Throws<ArgumentException>(() => complex.LowerBound(Complex.One));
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

        var tree = new FenwickTree<T>([N(3), N(1), N(4), N(1), N(5), N(9), N(2), N(6)]);
        var zeros = new FenwickTree<T>(4);

        Assert.Equal(8, tree.Count);
        Assert.Equal(4, zeros.Count);
        Assert.Equal([N(0), N(0), N(0), N(0)], zeros);
        Assert.Equal(N(9), tree.PrefixSum(4));
        Assert.Equal(N(19), tree.RangeSum(2, 4));
        Assert.Equal(N(8), tree.RangeSum(^2..));

        tree.Add(3, N(-1));
        Assert.Equal(N(0), tree[3]);
        tree[7] = N(10);
        Assert.Equal(N(10), tree[7]);
        Assert.Equal(N(34), tree.PrefixSum(8));

        Assert.Equal(2, tree.LowerBound(N(8)));
        Assert.Equal(4, tree.UpperBound(N(8))); // the value at index 3 is zero
        Assert.Equal(8, tree.LowerBound(N(35)));

        Assert.Equal([N(3), N(1), N(4), N(0), N(5), N(9), N(2), N(10)], tree.ToArray());
        tree.Clear();
        Assert.Equal(N(0), tree.PrefixSum(8));
    }

    [Fact]
    public void CopyTo_ArrayIndexPastTheEnd_ThrowsArgumentOutOfRange()
    {
        var tree = new FenwickTree<int>([1, 2]);
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(new int[3], 4));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(0, new int[3], 4, 0));
        tree.CopyTo(0, new int[3], 3, 0);   // the end of the array is a valid place to copy nothing
    }
}
