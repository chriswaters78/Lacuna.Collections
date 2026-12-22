namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/> and a <see cref="SortedList{TKey, TValue}"/>
/// reference model with the same random operations, over every member. Aggregates are checked against
/// brute-force folds of the model, and <c>MaxRight</c> and <c>MinLeft</c> against linear scans. It runs twice:
/// with a sum, and with string concatenation, which is not commutative, so a fold out of order fails.
/// </summary>
public class AggregatingSortedDictionaryModelTests
{
    private readonly struct Concat : IMonoid<string>
    {
        public static string Identity => "";

        public static string Combine(string left, string right) => left + right;
    }

    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_Sum_MatchSortedListModel(int seed) =>
        Run<long, SumMonoid<long>>(
            seed,
            random => random.Next(0, 100), // non-negative, so "sum within a budget" is monotone
            values => values.Sum(),
            random =>
            {
                long budget = random.Next(0, 2_000);
                return s => s <= budget;
            });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_NonCommutative_MatchSortedListModel(int seed) =>
        Run<string, Concat>(
            seed,
            random => ((char)('a' + random.Next(26))).ToString(),
            string.Concat,
            random => random.Next(3) switch
            {
                0 => s => !s.Contains('q'),
                _ => s => s.Length <= 40,
            });

    private static void Run<TValue, TOp>(
        int seed,
        Func<Random, TValue> nextValue,
        Func<IEnumerable<TValue>, TValue> fold,
        Func<Random, Predicate<TValue>> nextPredicate)
        where TOp : struct, IMonoid<TValue>
    {
        var random = new Random(seed);
        var map = new AggregatingSortedDictionary<int, TValue, TOp>();
        var model = new SortedList<int, TValue>();
        const int keyRange = 600;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(keyRange);
            TValue value = nextValue(random);
            switch (random.Next(26))
            {
                case 0 or 1:
                    Assert.Equal(model.TryAdd(key, value), map.TryAdd(key, value));
                    break;
                case 2:
                    if (model.ContainsKey(key))
                    {
                        Assert.Throws<ArgumentException>(() => map.Add(key, value));
                    }
                    else
                    {
                        model.Add(key, value);
                        map.Add(key, value);
                    }

                    break;
                case 3 or 4:
                    model[key] = value;
                    map[key] = value;
                    break;
                case 5:
                    Assert.Equal(model.Remove(key, out TValue? expectedRemoved), map.Remove(key, out TValue? removed));
                    Assert.Equal(expectedRemoved, removed);
                    break;
                case 6 when model.Count > 0:
                    int removeAt = random.Next(model.Count);
                    if (random.Next(2) == 0)
                    {
                        var pair = new KeyValuePair<int, TValue>(model.Keys[removeAt], model.Values[removeAt]);
                        Assert.True(((ICollection<KeyValuePair<int, TValue>>)map).Remove(pair));
                    }
                    else
                    {
                        map.RemoveAt(removeAt);
                    }

                    model.RemoveAt(removeAt);
                    break;
                case 7:
                    Assert.Equal(model.TryGetValue(key, out TValue? expectedValue), map.TryGetValue(key, out TValue? actualValue));
                    Assert.Equal(expectedValue, actualValue);
                    Assert.Equal(model.IndexOfKey(key), map.IndexOfKey(key));
                    Assert.Equal(model.Keys.Count(k => k < key), map.LowerBound(key));
                    Assert.Equal(model.Keys.Count(k => k <= key), map.UpperBound(key));
                    break;
                case 8:
                    CheckNeighbours(model, map, key);
                    break;
                case 9 when model.Count > 0:
                    int index = random.Next(model.Count);
                    Assert.Equal(new KeyValuePair<int, TValue>(model.Keys[index], model.Values[index]), map.GetAt(index));
                    Assert.Equal(model.Keys[index], map.GetKeyAtIndex(index));
                    Assert.Equal(model.Values[index], map.GetValueAtIndex(index));
                    break;
                case 10 when model.Count > 0:
                    int setAt = random.Next(model.Count);
                    model[model.Keys[setAt]] = value;
                    map.SetValueAtIndex(setAt, value);
                    break;
                case 11:
                    int high = key + random.Next(keyRange / 5);
                    var between = model.Where(e => e.Key >= key && e.Key <= high).ToList();
                    Assert.Equal(between, map.EnumerateBetween(key, high));
                    Assert.Equal(between.Count, map.CountBetween(key, high));
                    break;
                case 12:
                    int start = random.Next(model.Count + 1);
                    int length = random.Next(Math.Min(model.Count - start, 40) + 1);
                    Assert.Equal(model.Skip(start).Take(length), map.EnumerateRange(start, length));
                    break;
                case 13 when random.Next(8) == 0:
                    int removeStart = random.Next(model.Count + 1);
                    int removeLength = random.Next(Math.Min(model.Count - removeStart, 60) + 1);
                    for (int k = 0; k < removeLength; k++)
                    {
                        model.RemoveAt(removeStart);
                    }

                    map.RemoveRange(removeStart, removeLength);
                    break;
                case 14 when random.Next(4) == 0:
                    int highKey = key + random.Next(keyRange / 10);
                    int[] doomed = model.Keys.Where(k => k >= key && k <= highKey).ToArray();
                    foreach (int k in doomed)
                    {
                        model.Remove(k);
                    }

                    Assert.Equal(doomed.Length, map.RemoveBetween(key, highKey));
                    break;
                case 15:
                    bool hasFirst = model.Count > 0;
                    var expectedFirst = hasFirst ? new KeyValuePair<int, TValue>(model.Keys[0], model.Values[0]) : default;
                    Assert.Equal(hasFirst, map.TryRemoveMin(out var first));
                    Assert.Equal(expectedFirst, first);
                    if (hasFirst)
                    {
                        model.RemoveAt(0);
                    }

                    break;
                case 16:
                    bool hasLast = model.Count > 0;
                    var expectedLast = hasLast ? new KeyValuePair<int, TValue>(model.Keys[^1], model.Values[^1]) : default;
                    Assert.Equal(hasLast, map.TryRemoveMax(out var last));
                    Assert.Equal(expectedLast, last);
                    if (hasLast)
                    {
                        model.RemoveAt(model.Count - 1);
                    }

                    break;
                case 17 when random.Next(6) == 0:
                    AddBatch(random, nextValue, model, map, keyRange);
                    break;
                case 18 when random.Next(300) == 0:
                    model.Clear();
                    map.Clear();
                    break;
                case 19 when model.Count > 0:
                    Assert.Equal(model.First(), map.Min);
                    Assert.Equal(model.Last(), map.Max);
                    break;
                case 20 when random.Next(50) == 0:
                    Assert.Equal(model.Reverse(), map.Reverse());
                    break;
                case 21 or 22:
                    int from = random.Next(model.Count + 1);
                    int count = random.Next(model.Count - from + 1);
                    TValue expectedRange = fold(model.Values.Skip(from).Take(count));
                    Assert.Equal(expectedRange, map.AggregateRange(from, count));
                    Assert.Equal(expectedRange, map.AggregateRange(from..(from + count)));
                    break;
                case 23:
                    int upper = key + random.Next(keyRange / 3);
                    Assert.Equal(fold(model.Where(e => e.Key >= key && e.Key <= upper).Select(e => e.Value)), map.AggregateBetween(key, upper));
                    break;
                case 24:
                    Predicate<TValue> predicate = nextPredicate(random);
                    int searchStart = random.Next(model.Count + 1);
                    Assert.Equal(ScanMaxRight<TValue, TOp>(model.Values, searchStart, predicate), map.MaxRight(searchStart, predicate));
                    break;
                case 25:
                    Predicate<TValue> leftPredicate = nextPredicate(random);
                    int searchEnd = random.Next(model.Count + 1);
                    Assert.Equal(ScanMinLeft<TValue, TOp>(model.Values, searchEnd, leftPredicate), map.MinLeft(searchEnd, leftPredicate));
                    break;
            }

            Assert.Equal(model.Count, map.Count);
            Assert.Equal(fold(model.Values), map.Aggregate());
            if (step % 250 == 0)
            {
                map.CheckInvariants();
                Assert.Equal(model, map);
            }
        }

        map.CheckInvariants();
        Assert.Equal(model, map);
        Assert.Equal(model.Keys, map.Keys);
        Assert.Equal(model.Values, map.Values);
    }

    private static int ScanMaxRight<TValue, TOp>(IList<TValue> values, int start, Predicate<TValue> predicate)
        where TOp : struct, IMonoid<TValue>
    {
        TValue fold = TOp.Identity;
        int end = start;
        while (end < values.Count && predicate(TOp.Combine(fold, values[end])))
        {
            fold = TOp.Combine(fold, values[end++]);
        }

        return end;
    }

    private static int ScanMinLeft<TValue, TOp>(IList<TValue> values, int end, Predicate<TValue> predicate)
        where TOp : struct, IMonoid<TValue>
    {
        TValue fold = TOp.Identity;
        int start = end;
        while (start > 0 && predicate(TOp.Combine(values[start - 1], fold)))
        {
            fold = TOp.Combine(values[--start], fold);
        }

        return start;
    }

    private static void AddBatch<TValue, TOp>(
        Random random,
        Func<Random, TValue> nextValue,
        SortedList<int, TValue> model,
        AggregatingSortedDictionary<int, TValue, TOp> map,
        int keyRange)
        where TOp : struct, IMonoid<TValue>
    {
        // Small batches take the one-by-one path, large ones the merge path, which rebuilds every summary.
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
        if (clash)
        {
            Assert.Throws<ArgumentException>(() => map.AddRange(batch));
            return;
        }

        map.AddRange(batch);
        foreach (var entry in batch)
        {
            model.Add(entry.Key, entry.Value);
        }
    }

    private static void CheckNeighbours<TValue, TOp>(SortedList<int, TValue> model, AggregatingSortedDictionary<int, TValue, TOp> map, int key)
        where TOp : struct, IMonoid<TValue>
    {
        int lower = model.Keys.Count(k => k < key);
        int upper = model.Keys.Count(k => k <= key);

        Check(upper > 0, upper - 1, map.TryGetFloor(key, out var floor), floor);
        Check(lower < model.Count, lower, map.TryGetCeiling(key, out var ceiling), ceiling);
        Check(lower > 0, lower - 1, map.TryGetPredecessor(key, out var predecessor), predecessor);
        Check(upper < model.Count, upper, map.TryGetSuccessor(key, out var successor), successor);

        void Check(bool exists, int index, bool found, KeyValuePair<int, TValue> entry)
        {
            Assert.Equal(exists, found);
            Assert.Equal(exists ? new KeyValuePair<int, TValue>(model.Keys[index], model.Values[index]) : default, entry);
        }
    }
}
