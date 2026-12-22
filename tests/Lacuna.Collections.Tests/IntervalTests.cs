namespace Lacuna.Collections.Tests;

public class IntervalTests
{
    [Theory]
    // a, b, c, d: does [a, b) / [a, b] overlap [c, d) / [c, d]?
    [InlineData(1, 5, 5, 9, false, true)]   // touching
    [InlineData(5, 9, 1, 5, false, true)]   // touching, other way round
    [InlineData(1, 5, 4, 9, true, true)]    // partial
    [InlineData(1, 9, 3, 4, true, true)]    // nested
    [InlineData(3, 4, 1, 9, true, true)]    // nested, other way round
    [InlineData(1, 5, 1, 5, true, true)]    // identical
    [InlineData(1, 2, 3, 4, false, false)]  // disjoint
    [InlineData(3, 3, 1, 9, false, true)]   // empty (half-open) or a point (closed) inside
    [InlineData(1, 9, 3, 3, false, true)]
    [InlineData(3, 3, 3, 3, false, true)]
    [InlineData(1, 3, 3, 3, false, true)]   // point at the end
    [InlineData(3, 3, 3, 5, false, true)]   // point at the start
    public void Overlaps_FollowsBounds(int a, int b, int c, int d, bool halfOpen, bool closed)
    {
        var x = new Interval<int>(a, b);
        var y = new Interval<int>(c, d);

        Assert.Equal(halfOpen, x.Overlaps(y, IntervalBounds.HalfOpen));
        Assert.Equal(closed, x.Overlaps(y, IntervalBounds.Closed));
    }

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(3, true, true)]
    [InlineData(5, false, true)]
    [InlineData(0, false, false)]
    [InlineData(6, false, false)]
    public void Contains_IncludesStart_AndEndOnlyWhenClosed(int point, bool halfOpen, bool closed)
    {
        var interval = new Interval<int>(1, 5);

        Assert.Equal(halfOpen, interval.Contains(point, IntervalBounds.HalfOpen));
        Assert.Equal(closed, interval.Contains(point, IntervalBounds.Closed));
    }

    [Fact]
    public void IsEmpty_OnlyForHalfOpenWithEqualEndpoints()
    {
        Assert.True(new Interval<int>(3, 3).IsEmpty(IntervalBounds.HalfOpen));
        Assert.False(new Interval<int>(3, 3).IsEmpty(IntervalBounds.Closed));
        Assert.False(new Interval<int>(3, 4).IsEmpty(IntervalBounds.HalfOpen));
        Assert.False(new Interval<int>(3, 3).Contains(3, IntervalBounds.HalfOpen));
        Assert.True(new Interval<int>(3, 3).Contains(3, IntervalBounds.Closed));
    }

    [Fact]
    public void Methods_UseTheSuppliedComparer()
    {
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var interval = new Interval<string>("b", "D");

        Assert.True(interval.Contains("c", IntervalBounds.HalfOpen, ignoreCase));
        Assert.False(interval.Contains("d", IntervalBounds.HalfOpen, ignoreCase));
        Assert.True(interval.Contains("d", IntervalBounds.Closed, ignoreCase));
        Assert.True(interval.Overlaps(new Interval<string>("C", "z"), IntervalBounds.HalfOpen, ignoreCase));
        Assert.True(new Interval<string>("a", "A").IsEmpty(IntervalBounds.HalfOpen, ignoreCase));
    }

    [Fact]
    public void Equality_ToString_AndDeconstruct()
    {
        var a = new Interval<int>(1, 5);
        var b = new Interval<int>(1, 5);
        var c = new Interval<int>(1, 6);

        Assert.True(a == b);
        Assert.False(a != b);
        Assert.True(a != c);
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals("1..5"));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal("1..5", a.ToString());

        (int start, int end) = a;
        Assert.Equal((1, 5), (start, end));
        Assert.Equal(new Interval<string?>(null, null), default);
    }
}
