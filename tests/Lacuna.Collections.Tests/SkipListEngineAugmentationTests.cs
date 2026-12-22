using System.Numerics;
using Lacuna.Collections.Internal;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Tests the summaries, back links and cached total that <see cref="SkipListEngine{TKey, TValue, TAug}"/> keeps
/// when its augmentation is enabled. The engine is internal; the public type over it comes later. Without
/// augmentation, the <see cref="IndexableSortedDictionary{TKey, TValue}"/> tests cover it, and
/// <c>CheckInvariants</c> there also checks that the augmentation fields stay untouched.
/// </summary>
public class SkipListEngineAugmentationTests(ITestOutputHelper output)
{
    /// <summary>String concatenation: associative but not commutative, so any fold out of order changes the result.</summary>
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

    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Sum_MatchBruteForceFold(int seed) =>
        RunModel<int, SumMonoid<int>>(seed, random => random.Next(-1000, 1000), values => values.Sum());

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_NonCommutative_MatchBruteForceFold(int seed) =>
        RunModel<string, Concat>(seed, random => ((char)('a' + random.Next(26))).ToString(), string.Concat);

    private static void RunModel<TValue, TOp>(int seed, Func<Random, TValue> nextValue, Func<IEnumerable<TValue>, TValue> fold)
        where TOp : struct, IMonoid<TValue>
    {
        var random = new Random(seed);
        var engine = new SkipListEngine<int, TValue, MonoidAugmentation<TValue, TOp>>(null);
        var model = new SortedList<int, TValue>();
        const int keyRange = 600;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(keyRange);
            TValue value = nextValue(random);
            switch (random.Next(14))
            {
                case 0 or 1 or 2:
                    Assert.Equal(model.TryAdd(key, value), engine.TryAdd(key, value));
                    break;
                case 3 or 4:
                    model[key] = value;
                    engine.SetValue(key, value);
                    break;
                case 5 when model.Count > 0:
                    int setAt = random.Next(model.Count);
                    model[model.Keys[setAt]] = value;
                    engine.SetValueAtIndex(setAt, value);
                    break;
                case 6 or 7:
                    Assert.Equal(model.Remove(key), engine.Remove(key, out _));
                    break;
                case 8 when model.Count > 0:
                    int removeAt = random.Next(model.Count);
                    var entry = new KeyValuePair<int, TValue>(model.Keys[removeAt], model.Values[removeAt]);
                    if (random.Next(2) == 0)
                    {
                        Assert.True(engine.RemoveEntry(entry));
                    }
                    else
                    {
                        engine.RemoveAt(removeAt);
                    }

                    model.RemoveAt(removeAt);
                    break;
                case 9 when random.Next(8) == 0:
                    int start = random.Next(model.Count + 1);
                    int length = random.Next(Math.Min(model.Count - start, 60) + 1);
                    for (int k = 0; k < length; k++)
                    {
                        model.RemoveAt(start);
                    }

                    engine.RemoveRange(start, length);
                    break;
                case 10 when random.Next(4) == 0:
                    int high = key + random.Next(keyRange / 10);
                    int[] doomed = model.Keys.Where(k => k >= key && k <= high).ToArray();
                    foreach (int k in doomed)
                    {
                        model.Remove(k);
                    }

                    Assert.Equal(doomed.Length, engine.RemoveBetween(key, high));
                    break;
                case 11:
                    if (random.Next(2) == 0)
                    {
                        Assert.Equal(model.Count > 0, engine.TryRemoveMin(out _));
                        if (model.Count > 0)
                        {
                            model.RemoveAt(0);
                        }
                    }
                    else
                    {
                        Assert.Equal(model.Count > 0, engine.TryRemoveMax(out _));
                        if (model.Count > 0)
                        {
                            model.RemoveAt(model.Count - 1);
                        }
                    }

                    break;
                case 12 when random.Next(6) == 0:
                    AddBatch(random, nextValue, model, ref engine, keyRange);
                    break;
                case 13 when random.Next(300) == 0:
                    model.Clear();
                    engine.Clear();
                    break;
            }

            Assert.Equal(model.Count, engine.Count);
            Assert.Equal(fold(model.Values), engine.Total);
            if (step % 200 == 0)
            {
                engine.CheckInvariants();
            }
        }

        engine.CheckInvariants();
        var values = new TValue[engine.Count];
        engine.CopyValuesTo(values, 0);
        Assert.Equal(model.Values, values);
    }

    private static void AddBatch<TValue, TOp>(
        Random random,
        Func<Random, TValue> nextValue,
        SortedList<int, TValue> model,
        ref SkipListEngine<int, TValue, MonoidAugmentation<TValue, TOp>> engine,
        int keyRange)
        where TOp : struct, IMonoid<TValue>
    {
        // Small batches into a large list take the one-by-one path, the rest the merge path, which relinks
        // every node and rebuilds every summary. A clash must leave the summaries untouched.
        int size = random.Next(1, random.Next(2) == 0 ? 6 : 300);
        var batch = Enumerable.Range(0, size)
            .Select(_ => random.Next(keyRange * 4))
            .Distinct()
            .Select(k => new KeyValuePair<int, TValue>(k, nextValue(random)))
            .ToList();
        if (random.Next(4) == 0 && batch.Count > 0)
        {
            batch.Add(new KeyValuePair<int, TValue>(batch[random.Next(batch.Count)].Key, nextValue(random)));
        }

        bool clash = batch.Select(e => e.Key).Distinct().Count() != batch.Count || batch.Any(e => model.ContainsKey(e.Key));
        try
        {
            engine.AddRange(batch);
            Assert.False(clash, "AddRange accepted a duplicate key.");
            foreach (var entry in batch)
            {
                model.Add(entry.Key, entry.Value);
            }
        }
        catch (ArgumentException) when (clash)
        {
            engine.CheckInvariants();
        }
    }

    [Fact]
    public void Empty_TotalIsIdentity_AndClearResetsIt()
    {
        var engine = new SkipListEngine<int, string, MonoidAugmentation<string, Concat>>(null);
        Assert.Equal("", engine.Total);
        engine.CheckInvariants();

        engine.AddRange([new(2, "b"), new(1, "a"), new(3, "c")]);
        Assert.Equal("abc", engine.Total);
        engine.CheckInvariants();

        engine.Clear();
        Assert.Equal("", engine.Total);
        engine.CheckInvariants();

        engine.TryAdd(5, "e");
        engine.TryAdd(4, "d");
        Assert.Equal("de", engine.Total);
        Assert.Equal(2, engine.RemoveBetween(0, 10)); // removing everything takes the Clear path
        Assert.Equal("", engine.Total);
        engine.CheckInvariants();
    }

    [Fact]
    public void ManyLevels_SummariesAndBackLinksHold()
    {
        // Enough entries that the list has several levels, built both one at a time and in bulk.
        var single = new SkipListEngine<int, string, MonoidAugmentation<string, Concat>>(null);
        var bulk = new SkipListEngine<int, string, MonoidAugmentation<string, Concat>>(null);
        var entries = Enumerable.Range(0, 5_000).Select(k => new KeyValuePair<int, string>(k, ((char)('a' + k % 26)).ToString())).ToArray();
        string expected = string.Concat(entries.Select(e => e.Value));

        foreach (var entry in entries.Reverse())
        {
            single.Add(entry.Key, entry.Value);
        }

        bulk.AddRange(entries);
        Assert.Equal(expected, single.Total);
        Assert.Equal(expected, bulk.Total);
        single.CheckInvariants();
        bulk.CheckInvariants();

        // Changing one value in the middle must reach every summary above it.
        bulk.SetValue(2_500, "!");
        single.SetValueAtIndex(2_500, "!");
        string changed = expected[..2_500] + "!" + expected[2_501..];
        Assert.Equal(changed, single.Total);
        Assert.Equal(changed, bulk.Total);
        single.CheckInvariants();
        bulk.CheckInvariants();
    }

    [Fact]
    public void UpdateCost_IsLogarithmic()
    {
        // Pins down the plan's cost claim: each update recomputes about one link per level, each from about
        // 1/p = 4 links below. With n = 2^16 that is a few dozen combines, against n for a linear refold.
        const int n = 1 << 16;
        int log2 = BitOperations.Log2(n);
        var random = new Random(7);
        int[] keys = Enumerable.Range(0, n).OrderBy(_ => random.Next()).ToArray();
        var engine = new SkipListEngine<int, long, MonoidAugmentation<long, CountingSum>>(null);

        CountingSum.Calls = 0;
        foreach (int key in keys)
        {
            engine.Add(key, key);
        }

        double perInsert = (double)CountingSum.Calls / n;

        CountingSum.Calls = 0;
        const int sets = n / 4;
        for (int k = 0; k < sets; k++)
        {
            engine.SetValue(keys[k], 1);
        }

        double perSet = (double)CountingSum.Calls / sets;

        CountingSum.Calls = 0;
        const int removes = n / 4;
        for (int k = 0; k < removes; k++)
        {
            Assert.True(engine.Remove(keys[k], out _));
        }

        double perRemove = (double)CountingSum.Calls / removes;
        engine.CheckInvariants();

        var bulk = new SkipListEngine<int, long, MonoidAugmentation<long, CountingSum>>(null);
        CountingSum.Calls = 0;
        bulk.AddRange(Enumerable.Range(0, n).Select(k => new KeyValuePair<int, long>(k, k)));
        double perBulkEntry = (double)CountingSum.Calls / n;

        output.WriteLine($"Combines per insert {perInsert:F1}, per set {perSet:F1}, per remove {perRemove:F1}, per bulk-built entry {perBulkEntry:F2}; log2 n = {log2}.");
        Assert.True(perInsert < 4 * log2, $"{perInsert:F1} combines per insert.");
        Assert.True(perSet < 4 * log2, $"{perSet:F1} combines per set.");
        Assert.True(perRemove < 4 * log2, $"{perRemove:F1} combines per remove.");
        Assert.True(perBulkEntry < 2, $"{perBulkEntry:F2} combines per bulk-built entry.");
    }
}
