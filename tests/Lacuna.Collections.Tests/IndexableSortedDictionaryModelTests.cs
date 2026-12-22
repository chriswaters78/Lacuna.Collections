using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the dictionary and a <see cref="SortedList{TKey, TValue}"/> reference model with the same random
/// operations, comparing results and checking the structural invariants as it goes. The model's operations
/// are simple and obviously correct; rank and range answers are computed from its key list by brute force.
/// </summary>
public class IndexableSortedDictionaryModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234, 98765];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_MatchSortedListModel(int seed)
    {
        var random = new Random(seed);
        var map = new IndexableSortedDictionary<int, int>();
        var model = new SortedList<int, int>();
        int keyRange = 600; // small enough to produce plenty of hits, misses and duplicate adds

        for (int step = 0; step < 30_000; step++)
        {
            int key = random.Next(keyRange);
            int value = random.Next();
            switch (random.Next(24))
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
                case 3:
                    model[key] = value;
                    map[key] = value;
                    break;
                case 4:
                    ref int slot = ref IndexableSortedDictionaryMarshal.GetValueRefOrAddDefault(map, key, out bool exists);
                    Assert.Equal(model.ContainsKey(key), exists);
                    slot += value % 100;
                    model[key] = model.GetValueOrDefault(key) + value % 100;
                    break;
                case 5 or 6:
                    Assert.Equal(model.Remove(key, out int expectedRemoved), map.Remove(key, out int removed));
                    Assert.Equal(expectedRemoved, removed);
                    break;
                case 7 when model.Count > 0:
                    int removeAt = random.Next(model.Count);
                    model.RemoveAt(removeAt);
                    map.RemoveAt(removeAt);
                    break;
                case 8:
                    Assert.Equal(model.ContainsKey(key), map.ContainsKey(key));
                    Assert.Equal(model.TryGetValue(key, out int expectedValue), map.TryGetValue(key, out int actualValue));
                    Assert.Equal(expectedValue, actualValue);
                    Assert.Equal(model.IndexOfKey(key), map.IndexOfKey(key));
                    ref int found = ref IndexableSortedDictionaryMarshal.GetValueRefOrNullRef(map, key);
                    Assert.Equal(!model.ContainsKey(key), Unsafe.IsNullRef(ref found));
                    break;
                case 9:
                    Assert.Equal(LowerBound(model, key), map.LowerBound(key));
                    Assert.Equal(UpperBound(model, key), map.UpperBound(key));
                    break;
                case 10:
                    CheckNeighbours(model, map, key);
                    break;
                case 11 when model.Count > 0:
                    int index = random.Next(model.Count);
                    Assert.Equal(new KeyValuePair<int, int>(model.Keys[index], model.Values[index]), map.GetAt(index));
                    Assert.Equal(model.Keys[index], map.GetKeyAtIndex(index));
                    Assert.Equal(model.Values[index], map.GetValueAtIndex(index));
                    break;
                case 12 when model.Count > 0:
                    int setAt = random.Next(model.Count);
                    model[model.Keys[setAt]] = value;
                    map.SetValueAtIndex(setAt, value);
                    break;
                case 13:
                    int low = random.Next(keyRange);
                    int high = low + random.Next(keyRange / 5);
                    var expectedBetween = model.Where(e => e.Key >= low && e.Key <= high).ToList();
                    Assert.Equal(expectedBetween, map.EnumerateBetween(low, high));
                    Assert.Equal(expectedBetween.Count, map.CountBetween(low, high));
                    break;
                case 14:
                    int start = random.Next(model.Count + 1);
                    int length = random.Next(Math.Min(model.Count - start, 40) + 1);
                    Assert.Equal(model.Skip(start).Take(length), map.EnumerateRange(start, length));
                    break;
                case 15 when random.Next(10) == 0:
                    int removeStart = random.Next(model.Count + 1);
                    int removeLength = random.Next(Math.Min(model.Count - removeStart, 60) + 1);
                    for (int k = 0; k < removeLength; k++)
                    {
                        model.RemoveAt(removeStart);
                    }

                    map.RemoveRange(removeStart, removeLength);
                    break;
                case 16 when random.Next(5) == 0:
                    int lowKey = random.Next(keyRange);
                    int highKey = lowKey + random.Next(keyRange / 10);
                    int[] doomed = model.Keys.Where(k => k >= lowKey && k <= highKey).ToArray();
                    foreach (int k in doomed)
                    {
                        model.Remove(k);
                    }

                    Assert.Equal(doomed.Length, map.RemoveBetween(lowKey, highKey));
                    break;
                case 17:
                    bool modelHasFirst = model.Count > 0;
                    var expectedFirst = modelHasFirst ? new KeyValuePair<int, int>(model.Keys[0], model.Values[0]) : default;
                    Assert.Equal(modelHasFirst, map.TryRemoveMin(out var first));
                    Assert.Equal(expectedFirst, first);
                    if (modelHasFirst)
                    {
                        model.RemoveAt(0);
                    }

                    break;
                case 18:
                    bool modelHasLast = model.Count > 0;
                    var expectedLast = modelHasLast ? new KeyValuePair<int, int>(model.Keys[^1], model.Values[^1]) : default;
                    Assert.Equal(modelHasLast, map.TryRemoveMax(out var last));
                    Assert.Equal(expectedLast, last);
                    if (modelHasLast)
                    {
                        model.RemoveAt(model.Count - 1);
                    }

                    break;
                case 19 when random.Next(10) == 0:
                    AddBatch(random, model, map, keyRange);
                    break;
                case 20 when random.Next(200) == 0:
                    model.Clear();
                    map.Clear();
                    break;
                case 21 when model.Count > 0:
                    Assert.Equal(model.First(), map.Min);
                    Assert.Equal(model.Last(), map.Max);
                    break;
                case 22:
                    Assert.Equal(model.ContainsValue(value % 1000), map.ContainsValue(value % 1000));
                    break;
                case 23 when random.Next(50) == 0:
                    Assert.Equal(model.Reverse(), map.Reverse());
                    break;
            }

            Assert.Equal(model.Count, map.Count);
            if (step % 500 == 0)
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

    private static void AddBatch(Random random, SortedList<int, int> model, IndexableSortedDictionary<int, int> map, int keyRange)
    {
        // Small batches take the one-by-one path, large ones the merge path. Some batches are sorted,
        // and some hold a key that is already present or repeated, which must leave both unchanged.
        int size = random.Next(1, random.Next(2) == 0 ? 6 : 300);
        var batch = Enumerable.Range(0, size)
            .Select(_ => random.Next(keyRange * 4))
            .Distinct()
            .Select(k => new KeyValuePair<int, int>(k, random.Next()))
            .ToList();
        if (random.Next(3) == 0)
        {
            batch.Sort((a, b) => a.Key.CompareTo(b.Key));
        }

        if (random.Next(4) == 0 && batch.Count > 0)
        {
            batch.Add(new KeyValuePair<int, int>(batch[random.Next(batch.Count)].Key, 0));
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

    private sealed record Tagged(int Key, int Tag);

    [Fact]
    public void RandomOperations_OnEqualButDistinctKeys_KeepCachedKeysExact()
    {
        // The comparer sees only Key, but record equality also checks Tag, so CheckInvariants catches a cached
        // key that is a stale copy rather than the key actually stored in the target node.
        var random = new Random(99);
        var map = new IndexableSortedDictionary<Tagged, int>(Comparer<Tagged>.Create((a, b) => a.Key.CompareTo(b.Key)));
        int tag = 0;

        for (int step = 0; step < 20_000; step++)
        {
            var key = new Tagged(random.Next(200), tag++);
            switch (random.Next(7))
            {
                case 0 or 1 or 2:
                    map.TryAdd(key, step);
                    break;
                case 3:
                    map.Remove(key);
                    break;
                case 4 when map.Count > 0:
                    map.RemoveAt(random.Next(map.Count));
                    break;
                case 5 when random.Next(20) == 0:
                    int start = random.Next(map.Count + 1);
                    map.RemoveRange(start, random.Next(Math.Min(map.Count - start, 20) + 1));
                    break;
                case 6 when random.Next(20) == 0:
                    var upper = new Tagged(key.Key + random.Next(10), -1);
                    map.RemoveBetween(key, upper);
                    break;
            }

            if (step % 250 == 0)
            {
                map.CheckInvariants();
            }
        }

        map.CheckInvariants();
    }

    private static void CheckNeighbours(SortedList<int, int> model, IndexableSortedDictionary<int, int> map, int key)
    {
        int lower = LowerBound(model, key);
        int upper = UpperBound(model, key);

        Check(upper > 0, upper - 1, map.TryGetFloor(key, out var floor), floor);
        Check(lower < model.Count, lower, map.TryGetCeiling(key, out var ceiling), ceiling);
        Check(lower > 0, lower - 1, map.TryGetPredecessor(key, out var predecessor), predecessor);
        Check(upper < model.Count, upper, map.TryGetSuccessor(key, out var successor), successor);

        void Check(bool exists, int index, bool found, KeyValuePair<int, int> entry)
        {
            Assert.Equal(exists, found);
            Assert.Equal(exists ? new KeyValuePair<int, int>(model.Keys[index], model.Values[index]) : default, entry);
        }
    }

    private static int LowerBound(SortedList<int, int> model, int key) => model.Keys.Count(k => k < key);

    private static int UpperBound(SortedList<int, int> model, int key) => model.Keys.Count(k => k <= key);
}
