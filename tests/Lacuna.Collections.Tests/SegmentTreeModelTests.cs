namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives each tree and a plain array with the same random operations, for every ready-made monoid and
/// policy, comparing results and checking the structural invariants as it goes. The model folds with its
/// own combine function and identity, written out independently of the monoid under test.
/// </summary>
public class SegmentTreeModelTests
{
    private const int Steps = 3_000;

    /// <summary>Lengths around powers of two, plus a larger one; each with its own seed.</summary>
    public static TheoryData<int, int> Cases()
    {
        var data = new TheoryData<int, int>();
        foreach (int length in new[] { 0, 1, 2, 3, 5, 8, 13, 64, 100, 1000 })
        {
            data.Add((length * 7919) + 17, length);
        }

        return data;
    }

    #region SegmentTree, one test per monoid and element type

    [Theory, MemberData(nameof(Cases))]
    public void Sum_Int(int seed, int length) =>
        RunModel<int, SumMonoid<int>>(seed, length, r => r.Next(0, 100), (a, b) => a + b, 0,
            r => { int limit = r.Next(0, 50 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Sum_Int_WithOverflow(int seed, int length) =>
        RunModel<int, SumMonoid<int>>(seed, length, r => r.Next(int.MinValue, int.MaxValue), (a, b) => unchecked(a + b), 0, null);

    [Theory, MemberData(nameof(Cases))]
    public void Sum_Long(int seed, int length) =>
        RunModel<long, SumMonoid<long>>(seed, length, r => r.NextInt64(0, 1_000_000_000_000), (a, b) => a + b, 0,
            r => { long limit = r.NextInt64(0, 500_000_000_000L * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Sum_Double(int seed, int length) =>
        // Multiples of 1/4 below 500 add up exactly, so the order of addition cannot change the result.
        RunModel<double, SumMonoid<double>>(seed, length, r => r.Next(0, 2000) / 4.0, (a, b) => a + b, 0,
            r => { double limit = r.Next(0, 250 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Product_Long(int seed, int length) =>
        RunModel<long, ProductMonoid<long>>(seed, length, r => r.Next(-3, 4), (a, b) => unchecked(a * b), 1, null);

    [Theory, MemberData(nameof(Cases))]
    public void Min_Int(int seed, int length) =>
        RunModel<int, MinMonoid<int>>(seed, length, r => r.Next(-1000, 1000), Math.Min, int.MaxValue,
            r => { int limit = r.Next(-1000, 1000); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Min_Double(int seed, int length) =>
        RunModel<double, MinMonoid<double>>(seed, length, r => r.NextDouble() * 1000, Math.Min, double.PositiveInfinity,
            r => { double limit = r.NextDouble() * 1000; return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Max_Long(int seed, int length) =>
        RunModel<long, MaxMonoid<long>>(seed, length, r => r.NextInt64(), Math.Max, long.MinValue,
            r => { long limit = r.NextInt64(); return m => m <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Max_Double(int seed, int length) =>
        RunModel<double, MaxMonoid<double>>(seed, length, r => (r.NextDouble() - 0.5) * 1e6, Math.Max, double.NegativeInfinity,
            r => { double limit = (r.NextDouble() - 0.5) * 1e6; return m => m <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void Gcd_Int(int seed, int length) =>
        RunModel<int, GcdMonoid<int>>(seed, length, r => r.Next(0, 50) * (1 << r.Next(0, 6)) * (r.Next(2) == 0 ? 3 : 1), ModelGcd, 0,
            r => { int divisor = 1 << r.Next(0, 6); return g => g % divisor == 0; });

    [Theory, MemberData(nameof(Cases))]
    public void BitwiseAnd_Int(int seed, int length) =>
        RunModel<int, BitwiseAndMonoid<int>>(seed, length, r => r.Next() | r.Next(), (a, b) => a & b, -1,
            r => { int mask = 1 << r.Next(0, 31); return v => (v & mask) != 0; });

    [Theory, MemberData(nameof(Cases))]
    public void BitwiseOr_UInt(int seed, int length) =>
        RunModel<uint, BitwiseOrMonoid<uint>>(seed, length, r => 1u << r.Next(0, 32), (a, b) => a | b, 0,
            r => { uint mask = 1u << r.Next(0, 32); return v => (v & mask) == 0; });

    [Theory, MemberData(nameof(Cases))]
    public void BitwiseXor_Long(int seed, int length) =>
        RunModel<long, BitwiseXorMonoid<long>>(seed, length, r => r.NextInt64(), (a, b) => a ^ b, 0, null);

    [Theory, MemberData(nameof(Cases))]
    public void Concat_String_NonCommutative(int seed, int length) =>
        RunModel<string, SegmentTreeTests.Concat>(seed, length, r => ((char)('a' + r.Next(26))).ToString(), (a, b) => a + b, "",
            r => { int limit = r.Next(0, 20); return s => s.Length <= limit; });

    #endregion

    #region LazySegmentTree, one test per policy and element type

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddSum_Int(int seed, int length) =>
        RunLazyModel<int, int, RangeAddSum<int>>(seed, length, r => r.Next(0, 100), r => r.Next(0, 20),
            (f, v) => v + f, (a, b) => a + b, 0,
            r => { int limit = r.Next(0, 200 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddSum_Long_WithNegatives(int seed, int length) =>
        RunLazyModel<long, long, RangeAddSum<long>>(seed, length, r => r.NextInt64(-1_000_000_000, 1_000_000_000), r => r.NextInt64(-1_000_000, 1_000_000),
            (f, v) => v + f, (a, b) => a + b, 0, null);

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddSum_Double(int seed, int length) =>
        RunLazyModel<double, double, RangeAddSum<double>>(seed, length, r => r.Next(0, 400) / 4.0, r => r.Next(0, 40) / 4.0,
            (f, v) => v + f, (a, b) => a + b, 0,
            r => { double limit = r.Next(0, 300 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddMin_Int(int seed, int length) =>
        RunLazyModel<int, int, RangeAddMin<int>>(seed, length, r => r.Next(-1000, 1000), r => r.Next(-100, 100),
            (f, v) => v + f, Math.Min, int.MaxValue,
            r => { int limit = r.Next(-2000, 2000); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddMin_Long(int seed, int length) =>
        RunLazyModel<long, long, RangeAddMin<long>>(seed, length, r => r.NextInt64(-1L << 40, 1L << 40), r => r.NextInt64(-1L << 30, 1L << 30),
            (f, v) => v + f, Math.Min, long.MaxValue,
            r => { long limit = r.NextInt64(-1L << 41, 1L << 41); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddMin_Double(int seed, int length) =>
        RunLazyModel<double, double, RangeAddMin<double>>(seed, length, r => r.Next(-4000, 4000) / 4.0, r => r.Next(-400, 400) / 4.0,
            (f, v) => v + f, Math.Min, double.PositiveInfinity,
            r => { double limit = r.Next(-2000, 2000); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddMax_Int(int seed, int length) =>
        RunLazyModel<int, int, RangeAddMax<int>>(seed, length, r => r.Next(-1000, 1000), r => r.Next(-100, 100),
            (f, v) => v + f, Math.Max, int.MinValue,
            r => { int limit = r.Next(-2000, 2000); return m => m <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAddMax_Double(int seed, int length) =>
        RunLazyModel<double, double, RangeAddMax<double>>(seed, length, r => r.Next(-4000, 4000) / 4.0, r => r.Next(-400, 400) / 4.0,
            (f, v) => v + f, Math.Max, double.NegativeInfinity,
            r => { double limit = r.Next(-2000, 2000); return m => m <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignSum_Int(int seed, int length) =>
        RunLazyModel<int, int?, RangeAssignSum<int>>(seed, length, r => r.Next(0, 100), r => r.Next(5) == 0 ? null : r.Next(0, 100),
            (f, v) => f ?? v, (a, b) => a + b, 0,
            r => { int limit = r.Next(0, 50 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignSum_Long(int seed, int length) =>
        RunLazyModel<long, long?, RangeAssignSum<long>>(seed, length, r => r.NextInt64(-1L << 40, 1L << 40), r => r.Next(5) == 0 ? null : r.NextInt64(-1L << 40, 1L << 40),
            (f, v) => f ?? v, (a, b) => a + b, 0, null);

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignSum_Double(int seed, int length) =>
        RunLazyModel<double, double?, RangeAssignSum<double>>(seed, length, r => r.Next(0, 400) / 4.0, r => r.Next(5) == 0 ? null : r.Next(0, 400) / 4.0,
            (f, v) => f ?? v, (a, b) => a + b, 0,
            r => { double limit = r.Next(0, 50 * Math.Max(length, 1)); return s => s <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignMin_Int(int seed, int length) =>
        RunLazyModel<int, int?, RangeAssignMin<int>>(seed, length, r => r.Next(-1000, 1000), r => r.Next(5) == 0 ? null : r.Next(-1000, 1000),
            (f, v) => f ?? v, Math.Min, int.MaxValue,
            r => { int limit = r.Next(-1000, 1000); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignMin_Double(int seed, int length) =>
        RunLazyModel<double, double?, RangeAssignMin<double>>(seed, length, r => r.NextDouble(), r => r.Next(5) == 0 ? null : r.NextDouble(),
            (f, v) => f ?? v, Math.Min, double.PositiveInfinity,
            r => { double limit = r.NextDouble(); return m => m >= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignMax_Long(int seed, int length) =>
        RunLazyModel<long, long?, RangeAssignMax<long>>(seed, length, r => r.NextInt64(), r => r.Next(5) == 0 ? null : r.NextInt64(),
            (f, v) => f ?? v, Math.Max, long.MinValue,
            r => { long limit = r.NextInt64(); return m => m <= limit; });

    [Theory, MemberData(nameof(Cases))]
    public void RangeAssignMax_Double(int seed, int length) =>
        RunLazyModel<double, double?, RangeAssignMax<double>>(seed, length, r => r.NextDouble(), r => r.Next(5) == 0 ? null : r.NextDouble(),
            (f, v) => f ?? v, Math.Max, double.NegativeInfinity,
            r => { double limit = r.NextDouble(); return m => m <= limit; });

    #endregion

    #region Drivers

    private static void RunModel<T, TOp>(
        int seed,
        int length,
        Func<Random, T> nextValue,
        Func<T, T, T> combine,
        T identity,
        Func<Random, Predicate<T>>? nextPredicate)
        where TOp : struct, IMonoid<T>
    {
        var random = new Random(seed);
        T[] model = Enumerable.Range(0, length).Select(_ => nextValue(random)).ToArray();
        var tree = random.Next(2) == 0 ? new SegmentTree<T, TOp>(model) : new SegmentTree<T, TOp>(model.Select(x => x));
        tree.CheckInvariants();

        for (int step = 0; step < Steps; step++)
        {
            switch (random.Next(8))
            {
                case 0 or 1 when length > 0:
                    int index = random.Next(length);
                    T value = nextValue(random);
                    model[index] = value;
                    tree[index] = value;
                    break;
                case 2 when length > 0:
                    int at = random.Next(length);
                    Assert.Equal(model[at], tree[at]);
                    break;
                case 3 or 4:
                    (int start, int count) = RandomRange(random, length);
                    Assert.Equal(Fold(model, start, count, combine, identity), tree.Aggregate(start, count));
                    Assert.Equal(Fold(model, start, count, combine, identity), tree.Aggregate(start..(start + count)));
                    break;
                case 5:
                    Assert.Equal(Fold(model, 0, length, combine, identity), tree.Aggregate());
                    break;
                case 6 when nextPredicate is not null:
                    Predicate<T> predicate = nextPredicate(random);
                    int from = random.Next(length + 1);
                    Assert.Equal(ModelMaxRight(model, from, predicate, combine, identity), tree.MaxRight(from, predicate));
                    Assert.Equal(ModelMinLeft(model, from, predicate, combine, identity), tree.MinLeft(from, predicate));
                    break;
                case 7 when random.Next(50) == 0:
                    tree.CheckInvariants();
                    Assert.Equal(model, tree);
                    break;
            }
        }

        tree.CheckInvariants();
        Assert.Equal(model, tree);
        Assert.Equal(model, tree.ToArray());
    }

    private static void RunLazyModel<T, TAction, TPolicy>(
        int seed,
        int length,
        Func<Random, T> nextValue,
        Func<Random, TAction> nextAction,
        Func<TAction, T, T> applyOne,
        Func<T, T, T> combine,
        T identity,
        Func<Random, Predicate<T>>? nextPredicate)
        where TPolicy : struct, IMonoidAction<T, TAction>
    {
        var random = new Random(seed);
        T[] model = Enumerable.Range(0, length).Select(_ => nextValue(random)).ToArray();
        var tree = random.Next(2) == 0
            ? new LazySegmentTree<T, TAction, TPolicy>(model)
            : new LazySegmentTree<T, TAction, TPolicy>(model.Select(x => x));
        tree.CheckInvariants();

        for (int step = 0; step < Steps; step++)
        {
            switch (random.Next(10))
            {
                case 0 or 1 or 2:
                    (int start, int count) = RandomRange(random, length);
                    TAction action = nextAction(random);
                    for (int i = start; i < start + count; i++)
                    {
                        model[i] = applyOne(action, model[i]);
                    }

                    if (random.Next(2) == 0)
                    {
                        tree.Apply(start, count, action);
                    }
                    else
                    {
                        tree.Apply(start..(start + count), action);
                    }

                    break;
                case 3 when length > 0:
                    int index = random.Next(length);
                    T value = nextValue(random);
                    model[index] = value;
                    tree[index] = value;
                    break;
                case 4 when length > 0:
                    int at = random.Next(length);
                    Assert.Equal(model[at], tree[at]);
                    break;
                case 5 or 6:
                    (int queryStart, int queryCount) = RandomRange(random, length);
                    Assert.Equal(Fold(model, queryStart, queryCount, combine, identity), tree.Aggregate(queryStart, queryCount));
                    Assert.Equal(Fold(model, queryStart, queryCount, combine, identity), tree.Aggregate(queryStart..(queryStart + queryCount)));
                    break;
                case 7:
                    Assert.Equal(Fold(model, 0, length, combine, identity), tree.Aggregate());
                    break;
                case 8 when nextPredicate is not null:
                    Predicate<T> predicate = nextPredicate(random);
                    int from = random.Next(length + 1);
                    Assert.Equal(ModelMaxRight(model, from, predicate, combine, identity), tree.MaxRight(from, predicate));
                    Assert.Equal(ModelMinLeft(model, from, predicate, combine, identity), tree.MinLeft(from, predicate));
                    break;
                case 9 when random.Next(20) == 0:
                    tree.CheckInvariants();
                    Assert.Equal(model, tree);
                    break;
            }

            if (step % 100 == 0)
            {
                tree.CheckInvariants();
            }
        }

        tree.CheckInvariants();
        Assert.Equal(model, tree.ToArray());
        Assert.Equal(model, tree);
        tree.CheckInvariants();
    }

    /// <summary>A random range, biased towards short ones and ranges that touch the ends.</summary>
    private static (int Start, int Count) RandomRange(Random random, int length)
    {
        int start = random.Next(4) == 0 ? 0 : random.Next(length + 1);
        int count = random.Next(3) switch
        {
            0 => length - start,
            1 => random.Next(Math.Min(length - start, 8) + 1),
            _ => random.Next(length - start + 1),
        };
        return (start, count);
    }

    private static T Fold<T>(T[] values, int start, int count, Func<T, T, T> combine, T identity)
    {
        T sum = identity;
        for (int i = start; i < start + count; i++)
        {
            sum = combine(sum, values[i]);
        }

        return sum;
    }

    private static int ModelMaxRight<T>(T[] values, int start, Predicate<T> predicate, Func<T, T, T> combine, T identity)
    {
        T sum = identity;
        int end = start;
        while (end < values.Length && predicate(combine(sum, values[end])))
        {
            sum = combine(sum, values[end++]);
        }

        return end;
    }

    private static int ModelMinLeft<T>(T[] values, int end, Predicate<T> predicate, Func<T, T, T> combine, T identity)
    {
        T sum = identity;
        int start = end;
        while (start > 0 && predicate(combine(values[start - 1], sum)))
        {
            sum = combine(values[--start], sum);
        }

        return start;
    }

    private static int ModelGcd(int a, int b) => b == 0 ? a : ModelGcd(b, a % b);

    #endregion
}
