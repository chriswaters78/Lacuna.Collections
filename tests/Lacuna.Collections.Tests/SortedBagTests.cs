using System.Collections;

namespace Lacuna.Collections.Tests;

/// <summary>The edge cases, exceptions and conventions of <see cref="SortedBag{T}"/>.</summary>
public class SortedBagTests
{
    [Fact]
    public void CollectionInitializer_CountsCopies()
    {
        var bag = new SortedBag<int> { 3, 1, 3, 2, 3 };
        Assert.Equal(3, bag.Count);
        Assert.Equal(5, bag.TotalCount);
        Assert.Equal([new(1, 1L), new(2, 1L), new(3, 3L)], bag.ToArray());
    }

    [Fact]
    public void Positions_CountCopies()
    {
        var bag = new SortedBag<int>();
        bag.Add(10, 2);
        bag.Add(20, 3);

        // Copies: 10 10 20 20 20
        Assert.Equal([10, 10, 20, 20, 20], Enumerable.Range(0, 5).Select(i => bag.GetAt(i)));
        Assert.Equal(2, bag.CountBelow(20));       // the first copy of 20 is at position 2
        Assert.Equal(5, bag.CountAtOrBelow(20));   // and the last at 4
        Assert.Equal(20, bag.GetMedian());         // the 3rd of 5
        Assert.Equal(10, bag.GetQuantile(0.4m));   // the 2nd of 5
        Assert.Equal(20, bag.GetQuantile(0.41m));  // the 3rd of 5
    }

    [Fact]
    public void Median_OfAnEvenCount_IsTheLowerMiddle()
    {
        var bag = new SortedBag<int> { 1, 2, 3, 4 };
        Assert.Equal(2, bag.GetMedian());
    }

    [Fact]
    public void DoubleQuantile_RoundsAsDocumented()
    {
        var bag = new SortedBag<int>(Enumerable.Range(1, 100));
        Assert.Equal(7, bag.GetQuantile(0.07m));
        Assert.Equal(8, bag.GetQuantile(0.07));   // the double nearest 0.07 is a little more than 0.07
    }

    [Fact]
    public void AddAndRemoveZero_ChangeNothing()
    {
        var bag = new SortedBag<int> { 5 };
        Assert.Equal(1, bag.Add(5, 0));
        Assert.Equal(0, bag.Add(6, 0));
        Assert.False(bag.Contains(6));
        Assert.Equal(0, bag.Remove(5, 0));
        Assert.Equal(1, bag.CountOf(5));
    }

    [Fact]
    public void Remove_ClampsAndDropsTheValueAtZero()
    {
        var bag = new SortedBag<int>();
        bag.Add(5, 3);
        Assert.Equal(3, bag.Remove(5, 10));
        Assert.False(bag.Contains(5));
        Assert.Empty(bag);
        Assert.False(bag.Remove(5));
        Assert.Equal(0, bag.Remove(5, 2));
    }

    [Fact]
    public void SetCount_ReturnsThePreviousCount()
    {
        var bag = new SortedBag<int>();
        Assert.Equal(0, bag.SetCount(5, 4));
        Assert.Equal(4, bag.SetCount(5, 2));
        Assert.Equal(2, bag.SetCount(5, 2));
        Assert.Equal(2, bag.SetCount(5, 0));
        Assert.False(bag.Contains(5));
        Assert.Equal(0, bag.SetCount(5, 0));
    }

    [Fact]
    public void EqualValues_KeepTheFirstAdded()
    {
        var bag = new SortedBag<string>(StringComparer.OrdinalIgnoreCase) { "alpha", "ALPHA", "Alpha" };
        Assert.Single(bag);
        Assert.Equal(3, bag.CountOf("aLpHa"));
        Assert.True(bag.TryGetValue("ALPHA", out string? kept));
        Assert.Equal("alpha", kept);
        Assert.Equal("alpha", bag.GetAt(2));
        Assert.Same(StringComparer.OrdinalIgnoreCase, bag.Comparer);

        bag.SetCount("ALPHA", 1);
        Assert.Equal("alpha", bag.Min);
        Assert.False(bag.TryGetValue("beta", out _));
    }

    [Fact]
    public void Empty_HasNoMinMaxOrOrderStatistics()
    {
        var bag = new SortedBag<int>();
        Assert.Equal(0, bag.Min);
        Assert.Equal(0, bag.Max);
        Assert.False(bag.TryGetMin(out _));
        Assert.False(bag.TryGetMax(out _));
        Assert.False(bag.TryGetFloor(1, out _));
        Assert.Equal(0, bag.CountBelow(1));
        Assert.Equal(0, bag.CountBetween(1, 2));
        Assert.Equal(0, bag.RemoveBetween(1, 2));
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => bag.GetAt(0)).ParamName);
        Assert.Throws<InvalidOperationException>(() => bag.GetMedian());
        Assert.Throws<InvalidOperationException>(() => bag.GetQuantile(0.5));
        Assert.Throws<InvalidOperationException>(() => bag.GetQuantile(0.5m));
        Assert.Empty(bag);
    }

    [Fact]
    public void MinMax_OfReferenceTypes_AreNullWhenEmpty()
    {
        var bag = new SortedBag<string>();
        Assert.Null(bag.Min);
        Assert.Null(bag.Max);
        bag.Add("b");
        bag.Add("a");
        Assert.True(bag.TryGetMin(out string? min));
        Assert.True(bag.TryGetMax(out string? max));
        Assert.Equal(("a", "b"), (min, max));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(3L)]
    [InlineData(long.MinValue)]
    public void GetAt_OutOfRange_Throws(long index)
    {
        var bag = new SortedBag<int> { 1, 1, 2 };
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => bag.GetAt(index)).ParamName);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    [InlineData(1.0001)]
    [InlineData(double.NaN)]
    public void Quantile_OutOfRange_Throws(double p)
    {
        var bag = new SortedBag<int> { 1 };
        Assert.Equal("p", Assert.Throws<ArgumentOutOfRangeException>(() => bag.GetQuantile(p)).ParamName);
        Assert.Equal("p", Assert.Throws<ArgumentOutOfRangeException>(() => new SortedBag<int>().GetQuantile(p)).ParamName);
        if (!double.IsNaN(p))
        {
            Assert.Equal("p", Assert.Throws<ArgumentOutOfRangeException>(() => bag.GetQuantile((decimal)p)).ParamName);
        }
    }

    [Fact]
    public void NegativeCounts_Throw()
    {
        var bag = new SortedBag<int> { 1 };
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => bag.Add(1, -1)).ParamName);
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => bag.Remove(1, -1)).ParamName);
        Assert.Equal("count", Assert.Throws<ArgumentOutOfRangeException>(() => bag.SetCount(1, -1)).ParamName);
        Assert.Equal(1, bag.TotalCount);
    }

    [Fact]
    public void Overflow_ThrowsAndLeavesTheBagUnchanged()
    {
        var bag = new SortedBag<int>();
        bag.Add(1, long.MaxValue - 1);
        Assert.Throws<OverflowException>(() => bag.Add(2, 2));
        Assert.Throws<OverflowException>(() => bag.SetCount(2, 2));
        Assert.Equal(long.MaxValue - 1, bag.TotalCount);
        Assert.False(bag.Contains(2));

        Assert.Equal(long.MaxValue, bag.Add(1));
        Assert.Throws<OverflowException>(() => bag.Add(1));
        Assert.Equal(long.MaxValue, bag.SetCount(1, 5));   // lowering a count is always allowed
        Assert.Equal(5, bag.TotalCount);
    }

    [Fact]
    public void BetweenWithLowerAboveUpper_Throws()
    {
        var bag = new SortedBag<int> { 1, 2 };
        Assert.Equal("lowerValue", Assert.Throws<ArgumentException>(() => bag.CountBetween(3, 2)).ParamName);
        Assert.Equal("lowerValue", Assert.Throws<ArgumentException>(() => bag.RemoveBetween(3, 2)).ParamName);
        Assert.Equal(2, bag.TotalCount);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Equal("collection", Assert.Throws<ArgumentNullException>(() => new SortedBag<string>((IEnumerable<string>)null!)).ParamName);
        Assert.Equal("collection", Assert.Throws<ArgumentNullException>(() => new SortedBag<string>().AddRange(null!)).ParamName);

        var bag = new SortedBag<string> { "a" };
        Action[] item =
        [
            () => bag.Add(null!),
            () => bag.Add(null!, 2),
            () => bag.Remove(null!),
            () => bag.Remove(null!, 2),
            () => bag.SetCount(null!, 2),
            () => bag.Contains(null!),
            () => bag.CountOf(null!),
        ];
        Assert.All(item, call => Assert.Equal("item", Assert.Throws<ArgumentNullException>(call).ParamName));

        Action[] value =
        [
            () => bag.CountBelow(null!),
            () => bag.CountAtOrBelow(null!),
            () => bag.TryGetFloor(null!, out _),
            () => bag.TryGetCeiling(null!, out _),
            () => bag.TryGetPredecessor(null!, out _),
            () => bag.TryGetSuccessor(null!, out _),
        ];
        Assert.All(value, call => Assert.Equal("value", Assert.Throws<ArgumentNullException>(call).ParamName));

        Assert.Equal("equalValue", Assert.Throws<ArgumentNullException>(() => bag.TryGetValue(null!, out _)).ParamName);
        Assert.Equal("lowerValue", Assert.Throws<ArgumentNullException>(() => bag.CountBetween(null!, "b")).ParamName);
        Assert.Equal("upperValue", Assert.Throws<ArgumentNullException>(() => bag.RemoveBetween("a", null!)).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentNullException>(() => new SortedBag<string>(["a", null!])).ParamName);
    }

    [Fact]
    public void Enumerator_IsInvalidatedByAddingOrRemovingAValue()
    {
        var bag = new SortedBag<int> { 1, 2 };
        Action[] changes = [() => bag.Add(3), () => bag.Remove(2), () => bag.SetCount(1, 0), () => bag.RemoveBetween(1, 1), () => bag.Clear()];
        foreach (Action change in changes)
        {
            bag = new SortedBag<int> { 1, 2 };
            var enumerator = bag.GetEnumerator();
            Assert.True(enumerator.MoveNext());
            change();
            Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        }

        // Changing the count of a value already present is not a structural change, as setting an existing key's
        // value in a Dictionary is not: the enumerator goes on, and sees the new count.
        bag = new SortedBag<int> { 1, 2 };
        var counting = bag.GetEnumerator();
        Assert.True(counting.MoveNext());
        bag.Add(1);
        bag.SetCount(2, 7);
        Assert.True(counting.MoveNext());
        Assert.Equal(new KeyValuePair<int, long>(2, 7), counting.Current);

        bag = new SortedBag<int> { 1, 2, 2 };
        IEnumerator<KeyValuePair<int, long>> boxed = bag.GetEnumerator();
        Assert.True(boxed.MoveNext());
        Assert.True(boxed.MoveNext());
        Assert.Equal(new KeyValuePair<int, long>(2, 2), boxed.Current);
        Assert.Equal(new KeyValuePair<int, long>(2, 2), ((IEnumerator)boxed).Current);
        boxed.Reset();
        Assert.True(boxed.MoveNext());
        Assert.Equal(new KeyValuePair<int, long>(1, 1), boxed.Current);
        boxed.Dispose();
    }

    [Fact]
    public void Comparer_OrdersTheValues()
    {
        var bag = new SortedBag<int>(Comparer<int>.Create((a, b) => b.CompareTo(a))) { 1, 3, 2, 3 };
        Assert.Equal([3, 3, 2, 1], Enumerable.Range(0, 4).Select(i => bag.GetAt(i)));
        Assert.Equal(3, bag.Min);   // the first in the comparer's order
        Assert.Same(Comparer<int>.Default, new SortedBag<int>().Comparer);
    }
}
