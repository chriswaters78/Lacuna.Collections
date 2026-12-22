using System.Numerics;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Checks the aggregate queries of <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> against brute-force
/// folds and linear scans. String concatenation is not commutative, so a query that combines out of order fails.
/// </summary>
public class AggregatingSortedDictionaryTests(ITestOutputHelper output)
{
    private readonly struct Concat : IMonoid<string>
    {
        public static string Identity => "";

        public static string Combine(string left, string right) => left + right;
    }

    /// <summary>Sum that counts its calls on the current thread.</summary>
    private readonly struct CountingSum : IMonoid<long>
    {
        [ThreadStatic]
        internal static long Calls;

        public static long Identity => 0;

        public static long Combine(long left, long right)
        {
            Calls++;
            return left + right;
        }
    }

    private static AggregatingSortedDictionary<int, string, Concat> Build(Random random, int count, out List<KeyValuePair<int, string>> model)
    {
        var map = new AggregatingSortedDictionary<int, string, Concat>();
        while (map.Count < count)
        {
            int key = random.Next(count * 10);
            map[key] = ((char)('a' + random.Next(26))).ToString();
        }

        model = [.. map];
        return map;
    }

    [Fact]
    public void AggregateRange_EveryRangeOfSmallDictionaries_MatchesFold()
    {
        var random = new Random(1);
        for (int n = 0; n <= 40; n++)
        {
            var map = Build(random, n, out var model);
            Assert.Equal(string.Concat(model.Select(e => e.Value)), map.Aggregate());
            for (int index = 0; index <= n; index++)
            {
                for (int count = 0; index + count <= n; count++)
                {
                    string expected = string.Concat(model.Skip(index).Take(count).Select(e => e.Value));
                    Assert.Equal(expected, map.AggregateRange(index, count));
                    Assert.Equal(expected, map.AggregateRange(index..(index + count)));
                }
            }

            map.CheckInvariants();
        }
    }

    [Fact]
    public void AggregateBetween_RandomKeyRanges_MatchFold()
    {
        var random = new Random(2);
        var map = Build(random, 3_000, out var model);
        for (int k = 0; k < 2_000; k++)
        {
            int low = random.Next(-10, 30_010);
            int high = low + random.Next(k % 10 == 0 ? 30_000 : 300);
            string expected = string.Concat(model.Where(e => e.Key >= low && e.Key <= high).Select(e => e.Value));
            Assert.Equal(expected, map.AggregateBetween(low, high));
        }

        Assert.Throws<ArgumentException>(() => map.AggregateBetween(5, 4));
    }

    [Fact]
    public void MaxRightAndMinLeft_MatchLinearScan()
    {
        var random = new Random(3);
        foreach (int n in new[] { 0, 1, 2, 3, 7, 50, 3_000 })
        {
            var map = Build(random, n, out var model);
            string all = string.Concat(model.Select(e => e.Value)); // one character per entry
            for (int trial = 0; trial < 400; trial++)
            {
                int limit = random.Next(n + 2);
                bool Fits(string s) => s.Length <= limit;

                int start = random.Next(n + 1);
                int expectedEnd = Math.Min(n, start + limit);
                Assert.Equal(expectedEnd, map.MaxRight(start, Fits));

                int end = random.Next(n + 1);
                int expectedStart = Math.Max(0, end - limit);
                Assert.Equal(expectedStart, map.MinLeft(end, Fits));

                // A predicate on content, not just length: stop before the first 'z'.
                bool NoZ(string s) => !s.Contains('z');
                int firstZ = all.IndexOf('z', start);
                Assert.Equal(firstZ < 0 ? n : firstZ, map.MaxRight(start, NoZ));
                int lastZ = end == 0 ? -1 : all.LastIndexOf('z', end - 1);
                Assert.Equal(lastZ + 1, map.MinLeft(end, NoZ));
            }
        }
    }

    [Fact]
    public void SearchesAndRanges_StayCorrectAfterUpdates()
    {
        var random = new Random(4);
        var map = new AggregatingSortedDictionary<int, long, SumMonoid<long>>();
        var model = new SortedList<int, long>();
        for (int step = 0; step < 5_000; step++)
        {
            int key = random.Next(2_000);
            switch (random.Next(4))
            {
                case 0 or 1:
                    long value = random.Next(0, 100);
                    map[key] = value;
                    model[key] = value;
                    break;
                case 2:
                    Assert.Equal(model.Remove(key), map.Remove(key));
                    break;
                case 3 when model.Count > 0:
                    int at = random.Next(model.Count);
                    map.SetValueAtIndex(at, 7);
                    model[model.Keys[at]] = 7;
                    break;
            }

            if (step % 50 == 0)
            {
                long budget = random.Next(0, 3_000);
                int start = random.Next(model.Count + 1);
                int end = start;
                long sum = 0;
                while (end < model.Count && sum + model.Values[end] <= budget)
                {
                    sum += model.Values[end++];
                }

                Assert.Equal(end, map.MaxRight(start, s => s <= budget));
                Assert.Equal(model.Values.Sum(), map.Aggregate());
                int low = random.Next(2_000);
                int high = low + random.Next(500);
                Assert.Equal(model.Where(e => e.Key >= low && e.Key <= high).Sum(e => e.Value), map.AggregateBetween(low, high));
            }
        }

        map.CheckInvariants();
    }

    [Fact]
    public void Searches_ValidateArguments()
    {
        var map = new AggregatingSortedDictionary<int, int, SumMonoid<int>> { [1] = 5, [2] = 6 };
        Assert.Throws<ArgumentNullException>(() => map.MaxRight(0, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.MaxRight(3, _ => true));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.MinLeft(-1, _ => true));
        Assert.Throws<ArgumentException>(() => map.MaxRight(0, s => s > 0)); // false for the identity
        Assert.Equal(2, map.MaxRight(2, _ => true));
        Assert.Equal(0, map.MinLeft(0, _ => true));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.AggregateRange(-1, 1));
        Assert.Throws<ArgumentException>(() => map.AggregateRange(1, 2));
        Assert.Equal(0, map.AggregateRange(2, 0));
        Assert.Equal(11, map.Aggregate());

        var empty = new AggregatingSortedDictionary<int, int, MaxMonoid<int>>();
        Assert.Equal(int.MinValue, empty.Aggregate());
        Assert.Equal(int.MinValue, empty.AggregateBetween(0, 10));
        Assert.Equal(0, empty.MaxRight(0, _ => true));
        Assert.Equal(0, empty.MinLeft(0, _ => true));
    }

    [Fact]
    public void QueryCost_IsLogarithmic()
    {
        // Pins down the expected-O(log n) claims for the forward fold and the two searches. A linear fold would
        // cost thousands of combines per query here, not dozens.
        const int n = 1 << 16;
        int log2 = BitOperations.Log2(n);
        var random = new Random(11);
        var map = new AggregatingSortedDictionary<int, long, CountingSum>(
            Enumerable.Range(0, n).Select(k => new KeyValuePair<int, long>(k * 3, random.Next(1, 100))));
        long total = map.Aggregate();
        const int queries = 4_000;

        CountingSum.Calls = 0;
        for (int q = 0; q < queries; q++)
        {
            int index = random.Next(n);
            map.AggregateRange(index, random.Next(n - index + 1));
        }

        double perRange = (double)CountingSum.Calls / queries;

        CountingSum.Calls = 0;
        for (int q = 0; q < queries; q++)
        {
            int low = random.Next(3 * n);
            map.AggregateBetween(low, low + random.Next(3 * n));
        }

        double perBetween = (double)CountingSum.Calls / queries;

        CountingSum.Calls = 0;
        long predicateCalls = 0;
        for (int q = 0; q < queries; q++)
        {
            long budget = random.NextInt64(total);
            map.MaxRight(random.Next(n + 1), s => { predicateCalls++; return s <= budget; });
            map.MinLeft(random.Next(n + 1), s => { predicateCalls++; return s <= budget; });
        }

        double perSearch = (double)CountingSum.Calls / (2 * queries);
        double predicatesPerSearch = (double)predicateCalls / (2 * queries);

        output.WriteLine($"Combines per AggregateRange {perRange:F1}, per AggregateBetween {perBetween:F1}, per search {perSearch:F1} (predicate calls {predicatesPerSearch:F1}); log2 n = {log2}.");
        Assert.True(perRange < 4 * log2, $"{perRange:F1} combines per AggregateRange.");
        Assert.True(perBetween < 4 * log2, $"{perBetween:F1} combines per AggregateBetween.");
        Assert.True(perSearch < 4 * log2, $"{perSearch:F1} combines per search.");
        Assert.True(predicatesPerSearch < 4 * log2, $"{predicatesPerSearch:F1} predicate calls per search.");
    }

    private sealed class CountingComparer : IComparer<int>
    {
        internal long Calls;

        public int Compare(int x, int y)
        {
            Calls++;
            return x.CompareTo(y);
        }
    }

    [Fact]
    public void AggregateBetween_ComparesKeys_ForOneSearchAndAFold()
    {
        // AggregateBetween searches for the lower key, then folds forward and stops at the upper key by reading the
        // next-key copies on the links, so it costs one search's comparisons plus about one per link folded, not a
        // second search for the upper key. Narrow windows show it best: their fold is short. Measured here: about 21
        // comparisons beyond one search for a 64-entry window, where a second search cost about 30.
        const int n = 1 << 16;
        int log2 = BitOperations.Log2(n);
        var comparer = new CountingComparer();
        var random = new Random(12);
        var map = new AggregatingSortedDictionary<int, long, SumMonoid<long>>(
            Enumerable.Range(0, n).Select(k => new KeyValuePair<int, long>(k * 3, random.Next(1, 100))), comparer);
        var model = map.Values.ToArray();
        const int queries = 4_000;

        comparer.Calls = 0;
        for (int q = 0; q < queries; q++)
        {
            int first = random.Next(n - 64);
            long expected = model.AsSpan(first, 64).ToArray().Sum();
            Assert.Equal(expected, map.AggregateBetween(3 * first, 3 * (first + 63)));
        }

        double perNarrow = (double)comparer.Calls / queries;

        comparer.Calls = 0;
        for (int q = 0; q < queries; q++)
        {
            int low = random.Next(3 * n);
            map.AggregateBetween(low, low + random.Next(3 * n));
        }

        double perWide = (double)comparer.Calls / queries;

        comparer.Calls = 0;
        for (int q = 0; q < queries; q++)
        {
            map.LowerBound(random.Next(3 * n));
        }

        double perSearch = (double)comparer.Calls / queries;

        output.WriteLine($"Key comparisons per narrow AggregateBetween {perNarrow:F1}, per wide {perWide:F1}, per LowerBound {perSearch:F1}; log2 n = {log2}.");
        Assert.True(perNarrow < perSearch + 25, $"{perNarrow:F1} comparisons per narrow AggregateBetween.");
        Assert.True(perWide < perSearch + (2 * log2), $"{perWide:F1} comparisons per wide AggregateBetween.");
    }

    [Fact]
    public void ReadmeApiExample_GivesTheStatedResults()
    {
        var sales = new AggregatingSortedDictionary<DateOnly, decimal, SumMonoid<decimal>>
        {
            [new(2026, 1, 2)] = 120m, [new(2026, 1, 5)] = 80m, [new(2026, 1, 7)] = 200m, [new(2026, 1, 9)] = 50m,
        };

        Assert.Equal(450m, sales.Aggregate());
        Assert.Equal(280m, sales.AggregateBetween(new(2026, 1, 3), new(2026, 1, 8)));
        Assert.Equal(200m, sales.AggregateRange(0, 2));
        sales[new(2026, 1, 4)] = 30m;
        Assert.Equal(3, sales.MaxRight(0, total => total <= 250));
        Assert.Equal(230m, sales.AggregateRange(0, 3));
    }
}
