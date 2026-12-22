using System.Numerics;
using System.Runtime.InteropServices;

namespace Lacuna.Collections.Tests;

public class MonoidTests
{
    [Fact]
    public void Identities_AreTheExpectedValues()
    {
        Assert.Equal(0, SumMonoid<int>.Identity);
        Assert.Equal(BigInteger.Zero, SumMonoid<BigInteger>.Identity);
        Assert.Equal(1L, ProductMonoid<long>.Identity);
        Assert.Equal(int.MaxValue, MinMonoid<int>.Identity);
        Assert.Equal(int.MinValue, MaxMonoid<int>.Identity);
        Assert.Equal(char.MaxValue, MinMonoid<char>.Identity);
        Assert.Equal(Int128.MinValue, MaxMonoid<Int128>.Identity);
        Assert.Equal(0, GcdMonoid<int>.Identity);
        Assert.Equal(-1, BitwiseAndMonoid<int>.Identity);
        Assert.Equal(uint.MaxValue, BitwiseAndMonoid<uint>.Identity);
        Assert.Equal(0, BitwiseOrMonoid<int>.Identity);
        Assert.Equal(0, BitwiseXorMonoid<int>.Identity);
    }

    [Fact]
    public void MinAndMax_UseInfinitiesForFloatingPoint()
    {
        Assert.Equal(double.PositiveInfinity, MinMonoid<double>.Identity);
        Assert.Equal(double.NegativeInfinity, MaxMonoid<double>.Identity);
        Assert.Equal(float.PositiveInfinity, MinMonoid<float>.Identity);
        Assert.Equal(float.NegativeInfinity, MaxMonoid<float>.Identity);
        Assert.Equal(Half.PositiveInfinity, MinMonoid<Half>.Identity);
        Assert.Equal(NFloat.NegativeInfinity, MaxMonoid<NFloat>.Identity);
        Assert.Equal(decimal.MaxValue, MinMonoid<decimal>.Identity);

        // MaxValue would not be an identity for an element equal to infinity.
        Assert.Equal(double.PositiveInfinity, MinMonoid<double>.Combine(MinMonoid<double>.Identity, double.PositiveInfinity));
        Assert.Equal(double.NegativeInfinity, MaxMonoid<double>.Combine(double.NegativeInfinity, MaxMonoid<double>.Identity));
    }

    [Fact]
    public void MinAndMax_PropagateNaN_FromEitherSide()
    {
        Assert.True(double.IsNaN(MinMonoid<double>.Combine(double.NaN, 1)));
        Assert.True(double.IsNaN(MinMonoid<double>.Combine(1, double.NaN)));
        Assert.True(double.IsNaN(MaxMonoid<double>.Combine(double.NaN, 1)));
        Assert.True(double.IsNaN(MaxMonoid<double>.Combine(1, double.NaN)));
        Assert.True(float.IsNaN(MinMonoid<float>.Combine(float.NaN, float.NaN)));

        var tree = new SegmentTree<double, MinMonoid<double>>([3, 1, double.NaN, 2, 0]);
        Assert.True(double.IsNaN(tree.Aggregate()));
        Assert.Equal(1, tree.Aggregate(0, 2));
        Assert.Equal(0, tree.Aggregate(3, 2));
        Assert.True(double.IsNaN(tree.Aggregate(1, 3)));
    }

    [Fact]
    public void MinAndMax_WorkOnOtherOrderedTypes()
    {
        Assert.Equal('d', new SegmentTree<char, MinMonoid<char>>("hello, world".Where(char.IsLetter)).Aggregate());
        Assert.Equal(12.5m, new SegmentTree<decimal, MaxMonoid<decimal>>([3.1m, 12.5m, -7m]).Aggregate());
    }

    [Fact]
    public void Sum_WrapsOnOverflow()
    {
        var tree = new SegmentTree<int, SumMonoid<int>>([int.MaxValue, 1, 1]);

        Assert.Equal(unchecked(int.MaxValue + 2), tree.Aggregate());
        Assert.Equal(int.MinValue, tree.Aggregate(0, 2));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 6, 6)]
    [InlineData(6, 0, 6)]
    [InlineData(12, 18, 6)]
    [InlineData(17, 5, 1)]
    [InlineData(-12, 18, 6)]
    [InlineData(12, -18, 6)]
    [InlineData(-12, -18, 6)]
    [InlineData(int.MinValue, -1, 1)]
    [InlineData(int.MinValue, 6, 2)]
    [InlineData(int.MinValue, int.MinValue, int.MinValue)] // 2^31 wraps, as documented
    [InlineData(int.MinValue, 0, int.MinValue)]
    public void Gcd_HandlesSignsAndExtremes(int left, int right, int expected)
    {
        Assert.Equal(expected, GcdMonoid<int>.Combine(left, right));
    }

    [Fact]
    public void Gcd_AggregatesRanges()
    {
        var tree = new SegmentTree<ulong, GcdMonoid<ulong>>([12, 18, 24, 7, 14]);

        Assert.Equal(6UL, tree.Aggregate(0, 3));
        Assert.Equal(1UL, tree.Aggregate());
        Assert.Equal(7UL, tree.Aggregate(3, 2));
        Assert.Equal(3, tree.MaxRight(0, g => g == 0 || g % 3 == 0));
    }

    [Fact]
    public void Bitwise_AggregatesRanges()
    {
        int[] values = [0b1110, 0b0111, 0b1101];

        Assert.Equal(0b0100, new SegmentTree<int, BitwiseAndMonoid<int>>(values).Aggregate());
        Assert.Equal(0b1111, new SegmentTree<int, BitwiseOrMonoid<int>>(values).Aggregate());
        Assert.Equal(0b0100, new SegmentTree<int, BitwiseXorMonoid<int>>(values).Aggregate());
        Assert.Equal(0b1001, new SegmentTree<int, BitwiseXorMonoid<int>>(values).Aggregate(0, 2));
    }

    [Fact]
    public void Product_AggregatesRanges()
    {
        var tree = new SegmentTree<long, ProductMonoid<long>>([2, 3, 4, 5]);

        Assert.Equal(120, tree.Aggregate());
        Assert.Equal(12, tree.Aggregate(1, 2));
        Assert.Equal(1, tree.Aggregate(4, 0));
    }

    [Fact]
    public void ReadyMadeMonoids_ObeyTheLaws_OnSamples()
    {
        var random = new Random(5);
        CheckLaws<int, SumMonoid<int>>(() => random.Next());
        CheckLaws<long, ProductMonoid<long>>(() => random.NextInt64());
        CheckLaws<int, MinMonoid<int>>(() => random.Next(int.MinValue, int.MaxValue));
        CheckLaws<double, MaxMonoid<double>>(() => random.Next(8) switch
        {
            0 => double.NaN,
            1 => double.PositiveInfinity,
            2 => double.NegativeInfinity,
            _ => random.NextDouble(),
        });
        CheckLaws<long, GcdMonoid<long>>(() => random.NextInt64(0, 1_000) * random.Next(1, 4) * 6);
        CheckLaws<uint, BitwiseAndMonoid<uint>>(() => (uint)random.NextInt64(uint.MaxValue + 1L));
        CheckLaws<int, BitwiseOrMonoid<int>>(() => random.Next());
        CheckLaws<int, BitwiseXorMonoid<int>>(() => random.Next());

        static void CheckLaws<T, TOp>(Func<T> next)
            where TOp : struct, IMonoid<T>
        {
            for (int i = 0; i < 1_000; i++)
            {
                T a = next(), b = next(), c = next();
                Assert.Equal(TOp.Combine(TOp.Combine(a, b), c), TOp.Combine(a, TOp.Combine(b, c)));
                Assert.Equal(a, TOp.Combine(TOp.Identity, a));
                Assert.Equal(a, TOp.Combine(a, TOp.Identity));
            }
        }
    }

    [Fact]
    public void ReadyMadePolicies_ObeyTheLaws_OnSamples()
    {
        var random = new Random(6);
        CheckLaws<long, long, RangeAddSum<long>>(() => random.Next(-1000, 1000), () => random.Next(-50, 50));
        CheckLaws<int, int, RangeAddMin<int>>(() => random.Next(-1000, 1000), () => random.Next(-50, 50));
        CheckLaws<int, int, RangeAddMax<int>>(() => random.Next(-1000, 1000), () => random.Next(-50, 50));
        CheckLaws<int, int?, RangeAssignSum<int>>(() => random.Next(-1000, 1000), () => random.Next(3) == 0 ? null : random.Next(-50, 50));
        CheckLaws<double, double?, RangeAssignMin<double>>(() => random.Next(-1000, 1000), () => random.Next(3) == 0 ? null : random.Next(-50, 50));
        CheckLaws<long, long?, RangeAssignMax<long>>(() => random.Next(-1000, 1000), () => random.Next(3) == 0 ? null : random.Next(-50, 50));

        static void CheckLaws<T, TAction, TPolicy>(Func<T> nextValue, Func<TAction> nextAction)
            where TPolicy : struct, IMonoidAction<T, TAction>
        {
            var random = new Random(7);
            for (int i = 0; i < 1_000; i++)
            {
                T x = nextValue(), y = nextValue();
                TAction f = nextAction(), g = nextAction(), h = nextAction();
                int m = random.Next(1, 10), n = random.Next(1, 10);

                Assert.Equal(x, TPolicy.Apply(TPolicy.IdentityAction, x, n));
                Assert.Equal(f, TPolicy.Compose(f, TPolicy.IdentityAction));
                Assert.Equal(f, TPolicy.Compose(TPolicy.IdentityAction, f));
                Assert.Equal(TPolicy.Compose(TPolicy.Compose(f, g), h), TPolicy.Compose(f, TPolicy.Compose(g, h)));
                Assert.Equal(TPolicy.Apply(TPolicy.Compose(f, g), x, n), TPolicy.Apply(f, TPolicy.Apply(g, x, n), n));
                Assert.Equal(
                    TPolicy.Apply(f, TPolicy.Combine(x, y), m + n),
                    TPolicy.Combine(TPolicy.Apply(f, x, m), TPolicy.Apply(f, y, n)));
            }
        }
    }

    [Fact]
    public void GenericMath_WorksWithBigIntegerSums()
    {
        var tree = new SegmentTree<BigInteger, SumMonoid<BigInteger>>([BigInteger.Pow(10, 30), BigInteger.Pow(10, 30)]);

        Assert.Equal(2 * BigInteger.Pow(10, 30), tree.Aggregate());
    }
    [Fact]
    public void AnyAndAll_FindRunsWithMaxRight()
    {
        bool[] flags = [true, true, false, true, true, true, false, false];
        var all = new SegmentTree<bool, AllMonoid>(flags);
        var any = new SegmentTree<bool, AnyMonoid>(flags);

        Assert.True(AllMonoid.Identity);
        Assert.False(AnyMonoid.Identity);
        Assert.False(all.Aggregate());
        Assert.True(all.Aggregate(3, 3));
        Assert.False(any.Aggregate(6, 2));
        Assert.True(any.Aggregate());

        Assert.Equal(6, all.MaxRight(3, ok => ok));      // the run of trues from index 3 ends before 6
        Assert.Equal(2, new SegmentTree<bool, AnyMonoid>(flags.Select(f => !f)).MaxRight(0, seen => !seen));   // first false at 2

        var random = new Random(3);
        for (int k = 0; k < 200; k++)
        {
            int start = random.Next(flags.Length + 1);
            int count = random.Next(flags.Length - start + 1);
            Assert.Equal(flags.Skip(start).Take(count).All(f => f), all.Aggregate(start, count));
            Assert.Equal(flags.Skip(start).Take(count).Any(f => f), any.Aggregate(start, count));
        }
    }
    private readonly record struct Demand(decimal PeakKw, decimal Kwh) : IMonoid<Demand>
    {
        public static Demand Identity => default;

        public static Demand Combine(Demand left, Demand right) =>
            new(Math.Max(left.PeakKw, right.PeakKw), left.Kwh + right.Kwh);
    }

    [Fact]
    public void AValueCanBeItsOwnMonoid_AsTheReadmeShows()
    {
        var hours = new SegmentTree<Demand, Demand>([new(40, 40), new(95, 95), new(80, 80)]);
        Assert.Equal(new Demand(95, 215), hours.Aggregate());

        var meter = new AggregatingSortedDictionary<int, Demand, Demand> { [6] = new(40, 40), [7] = new(95, 95), [8] = new(80, 80) };
        Assert.Equal(new Demand(95, 175), meter.AggregateBetween(7, 8));
    }
}
