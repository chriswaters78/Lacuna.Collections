using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the Fenwick trees and a plain array model with the same random operations, comparing every
/// result. Values are small integers, so double and decimal sums are exact and can be compared exactly.
/// </summary>
public class FenwickTreeModelTests
{
    private const int Steps = 20_000;

    public static TheoryData<int, bool> Seeds()
    {
        var data = new TheoryData<int, bool>();
        foreach (int seed in new[] { 1, 2, 3, 42, 1234, 98765 })
        {
            data.Add(seed, true);
            data.Add(seed, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Int_MatchesArrayModel(int seed, bool nonNegative) => RunFenwick<int>(seed, nonNegative);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Long_MatchesArrayModel(int seed, bool nonNegative) => RunFenwick<long>(seed, nonNegative);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Double_MatchesArrayModel(int seed, bool nonNegative) => RunFenwick<double>(seed, nonNegative);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Decimal_MatchesArrayModel(int seed, bool nonNegative) => RunFenwick<decimal>(seed, nonNegative);

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Int_WithWrappingValues_MatchesUncheckedArrayModel(int seed)
    {
        // Values span the whole int range, so nearly every sum wraps; the tree must agree with an
        // array model that wraps in the same way.
        var random = new Random(seed);
        int[] model = Enumerable.Range(0, random.Next(1, 200)).Select(_ => random.Next(int.MinValue, int.MaxValue)).ToArray();
        var tree = new FenwickTree<int>(model);

        for (int step = 0; step < Steps; step++)
        {
            int index = random.Next(model.Length);
            int value = random.Next(int.MinValue, int.MaxValue);
            switch (random.Next(4))
            {
                case 0:
                    tree.Add(index, value);
                    model[index] = unchecked(model[index] + value);
                    break;
                case 1:
                    tree[index] = value;
                    model[index] = value;
                    break;
                case 2:
                    Assert.Equal(model[index], tree[index]);
                    break;
                case 3:
                    int count = random.Next(model.Length - index + 1);
                    Assert.Equal(Sum(model, index, count), tree.RangeSum(index, count));
                    break;
            }
        }

        Assert.Equal(model, tree);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Range_Int_MatchesArrayModel(int seed, bool small) => RunRangeFenwick<int>(seed, small);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Range_Long_MatchesArrayModel(int seed, bool small) => RunRangeFenwick<long>(seed, small);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Range_Double_MatchesArrayModel(int seed, bool small) => RunRangeFenwick<double>(seed, small);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Range_Decimal_MatchesArrayModel(int seed, bool small) => RunRangeFenwick<decimal>(seed, small);

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Range_Int_WithWrappingValues_MatchesUncheckedArrayModel(int seed)
    {
        var random = new Random(seed);
        int[] model = Enumerable.Range(0, random.Next(1, 200)).Select(_ => random.Next(int.MinValue, int.MaxValue)).ToArray();
        var tree = new RangeFenwickTree<int>(model);

        for (int step = 0; step < Steps; step++)
        {
            int index = random.Next(model.Length);
            int count = random.Next(model.Length - index + 1);
            int value = random.Next(int.MinValue, int.MaxValue);
            switch (random.Next(3))
            {
                case 0:
                    tree.AddToRange(index, count, value);
                    for (int i = index; i < index + count; i++) model[i] = unchecked(model[i] + value);
                    break;
                case 1:
                    Assert.Equal(model[index], tree[index]);
                    break;
                case 2:
                    Assert.Equal(Sum(model, index, count), tree.RangeSum(index, count));
                    break;
            }
        }

        Assert.Equal(model, tree);
    }

    private static void RunFenwick<T>(int seed, bool nonNegative)
        where T : INumber<T>
    {
        var random = new Random(seed);
        T[] model = RandomValues<T>(random, random.Next(0, 300), nonNegative);
        var tree = new FenwickTree<T>(model);

        for (int step = 0; step < Steps; step++)
        {
            int n = model.Length;
            int index = n == 0 ? 0 : random.Next(n);
            switch (random.Next(12))
            {
                case 0 or 1 or 2 when n > 0:
                    // Keep values non-negative when the bounds are being checked.
                    T delta = T.CreateChecked(nonNegative ? random.Next(-int.CreateChecked(model[index]), 21) : random.Next(-20, 21));
                    tree.Add(index, delta);
                    model[index] += delta;
                    break;
                case 3 when n > 0:
                    T value = T.CreateChecked(nonNegative ? random.Next(0, 21) : random.Next(-20, 21));
                    tree[index] = value;
                    model[index] = value;
                    break;
                case 4 when n > 0:
                    Assert.Equal(model[index], tree[index]);
                    break;
                case 5:
                    int k = random.Next(n + 1);
                    Assert.Equal(Sum(model, 0, k), tree.PrefixSum(k));
                    break;
                case 6:
                    int start = random.Next(n + 1);
                    int count = random.Next(n - start + 1);
                    Assert.Equal(Sum(model, start, count), tree.RangeSum(start, count));
                    Assert.Equal(Sum(model, start, count), tree.RangeSum(start..(start + count)));
                    break;
                case 7 or 8 when nonNegative:
                    T target = T.CreateChecked(random.Next(-2, int.CreateChecked(Sum(model, 0, n)) + 3));
                    Assert.Equal(LowerBound(model, target, inclusive: false), tree.LowerBound(target));
                    Assert.Equal(LowerBound(model, target, inclusive: true), tree.UpperBound(target));
                    break;
                case 9 when random.Next(10) == 0:
                    int copyStart = random.Next(n + 1);
                    int copyCount = random.Next(n - copyStart + 1);
                    T[] destination = new T[copyCount + 2];
                    tree.CopyTo(copyStart, destination, 1, copyCount);
                    Assert.Equal(model.AsSpan(copyStart, copyCount).ToArray(), destination.AsSpan(1, copyCount).ToArray());
                    break;
                case 10 when random.Next(50) == 0:
                    // Rebuild from scratch with a new length, as the O(n) constructors do.
                    model = RandomValues<T>(random, random.Next(0, 300), nonNegative);
                    tree = random.Next(2) == 0 ? new FenwickTree<T>(model) : new FenwickTree<T>(model.ToList());
                    break;
                case 11 when random.Next(200) == 0:
                    Array.Clear(model);
                    tree.Clear();
                    break;
            }

            Assert.Equal(model.Length, tree.Count);
            if (step % 500 == 0)
            {
                Assert.Equal(model, tree.ToArray());
            }
        }

        Assert.Equal(model, tree);
    }

    private static void RunRangeFenwick<T>(int seed, bool small)
        where T : INumber<T>
    {
        var random = new Random(seed);
        int maxLength = small ? 20 : 300;
        T[] model = RandomValues<T>(random, random.Next(0, maxLength), nonNegative: false);
        var tree = new RangeFenwickTree<T>(model);

        for (int step = 0; step < Steps; step++)
        {
            int n = model.Length;
            int index = n == 0 ? 0 : random.Next(n);
            int start = random.Next(n + 1);
            int count = random.Next(n - start + 1);
            T delta = T.CreateChecked(random.Next(-20, 21));
            switch (random.Next(10))
            {
                case 0 or 1 or 2:
                    tree.AddToRange(start, count, delta);
                    for (int i = start; i < start + count; i++) model[i] += delta;
                    break;
                case 3:
                    tree.AddToRange(start..(start + count), delta);
                    for (int i = start; i < start + count; i++) model[i] += delta;
                    break;
                case 4 when n > 0:
                    if (random.Next(2) == 0)
                    {
                        tree.Add(index, delta);
                        model[index] += delta;
                    }
                    else
                    {
                        tree[index] = delta;
                        model[index] = delta;
                    }

                    break;
                case 5 when n > 0:
                    Assert.Equal(model[index], tree[index]);
                    break;
                case 6:
                    Assert.Equal(Sum(model, 0, count), tree.PrefixSum(count));
                    break;
                case 7:
                    Assert.Equal(Sum(model, start, count), tree.RangeSum(start, count));
                    Assert.Equal(Sum(model, start, count), tree.RangeSum(start..(start + count)));
                    break;
                case 8 when random.Next(50) == 0:
                    model = RandomValues<T>(random, random.Next(0, maxLength), nonNegative: false);
                    tree = random.Next(2) == 0 ? new RangeFenwickTree<T>(model) : new RangeFenwickTree<T>(model.ToList());
                    break;
                case 9 when random.Next(200) == 0:
                    Array.Clear(model);
                    tree.Clear();
                    break;
            }

            Assert.Equal(model.Length, tree.Count);
            if (step % 500 == 0)
            {
                Assert.Equal(model, tree.ToArray());
                Assert.Equal(model, tree);
            }
        }

        Assert.Equal(model, tree);
    }

    private static T[] RandomValues<T>(Random random, int length, bool nonNegative)
        where T : INumber<T> =>
        Enumerable.Range(0, length).Select(_ => T.CreateChecked(nonNegative ? random.Next(0, 21) : random.Next(-20, 21))).ToArray();

    private static T Sum<T>(T[] values, int start, int count)
        where T : INumber<T>
    {
        T sum = T.Zero;
        for (int i = start; i < start + count; i++) sum += values[i];
        return sum;
    }

    /// <summary>Linear scan: the first index whose running total is ≥ (or, when inclusive, &gt;) the target.</summary>
    private static int LowerBound<T>(T[] values, T target, bool inclusive)
        where T : INumber<T>
    {
        T total = T.Zero;
        for (int i = 0; i < values.Length; i++)
        {
            total += values[i];
            if (inclusive ? total > target : total >= target) return i;
        }

        return values.Length;
    }
}
