namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the multimap and a <see cref="SortedDictionary{TKey, TValue}"/> of <see cref="List{T}"/> reference
/// model with the same random operations, comparing results and checking the structural invariants as it goes.
/// </summary>
public class SortedMultiMapModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234, 98765];

    /// <summary>Values are equal under this comparer when they have the same last digit.</summary>
    private static readonly IEqualityComparer<int> LastDigit =
        EqualityComparer<int>.Create((a, b) => a % 10 == b % 10, v => v % 10);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_MatchSortedDictionaryModel(int seed)
    {
        var random = new Random(seed);
        var map = new SortedMultiMap<int, int>();
        var model = new Model();
        int keyRange = 300; // small enough for many values per key, misses and empty buckets
        int nextValue = 0;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(keyRange);
            switch (random.Next(20))
            {
                case 0 or 1 or 2 or 3:
                    int value = nextValue++;
                    map.Add(key, value);
                    model.Add(key, value);
                    break;
                case 4:
                    int[] values = Enumerable.Range(0, random.Next(4)).Select(_ => nextValue++).ToArray();
                    map.AddRange(key, values);
                    model.AddRange(key, values);
                    break;
                case 5:
                    Assert.Equal(model.Remove(key), map.Remove(key));
                    break;
                case 6 or 7:
                    // Probe a value the key probably has, so removals usually hit.
                    int probe = model.TryGetValues(key, out List<int>? existing) && random.Next(4) != 0
                        ? existing[random.Next(existing.Count)]
                        : random.Next(nextValue + 1);
                    if (random.Next(3) == 0)
                    {
                        Assert.Equal(model.Remove(key, probe, LastDigit), map.Remove(key, probe, LastDigit));
                    }
                    else
                    {
                        Assert.Equal(model.Remove(key, probe, EqualityComparer<int>.Default), map.Remove(key, probe));
                    }

                    break;
                case 8 when model.Count > 0:
                    int removeAt = random.Next(model.Count);
                    model.RemoveAt(removeAt);
                    map.RemoveAt(removeAt);
                    break;
                case 9 when random.Next(10) == 0:
                    int low = random.Next(keyRange);
                    int high = low + random.Next(keyRange / 10);
                    Assert.Equal(model.RemoveBetween(low, high), map.RemoveBetween(low, high));
                    break;
                case 10:
                    Assert.Equal(model.ContainsKey(key), map.ContainsKey(key));
                    Assert.Equal(model.CountOf(key), map.CountOf(key));
                    Assert.Equal(model.Values(key), map[key]);
                    Assert.Equal(model.ContainsKey(key), map.TryGetValues(key, out var found));
                    Assert.Equal(model.Values(key), found.AsSpan().ToArray());
                    Assert.Equal(model.IndexOfKey(key), map.IndexOfKey(key));
                    break;
                case 11:
                    int candidate = random.Next(nextValue + 1);
                    Assert.Equal(model.Values(key).Contains(candidate), map.Contains(key, candidate));
                    Assert.Equal(model.Values(key).Any(v => LastDigit.Equals(v, candidate)), map.Contains(key, candidate, LastDigit));
                    break;
                case 12:
                    CheckNeighbours(model, map, key);
                    break;
                case 13:
                    Assert.Equal(model.LowerBound(key), map.LowerBound(key));
                    Assert.Equal(model.UpperBound(key), map.UpperBound(key));
                    break;
                case 14 when model.Count > 0:
                    int index = random.Next(model.Count);
                    Assert.Equal(model.Pairs()[index], map.GetAt(index));
                    int keyIndex = random.Next(model.KeyCount);
                    Assert.Equal(model.Keys[keyIndex], map.GetKeyAtIndex(keyIndex));
                    break;
                case 15:
                    int from = random.Next(keyRange);
                    int to = from + random.Next(keyRange / 5);
                    List<KeyValuePair<int, int>> between = model.Between(from, to);
                    Assert.Equal(between, map.EnumerateBetween(from, to));
                    Assert.Equal(between.Count, map.EnumerateBetween(from, to).Count);
                    Assert.Equal(between.Count, map.CountBetween(from, to));
                    break;
                case 16:
                    int start = random.Next(model.Count + 1);
                    int length = random.Next(Math.Min(model.Count - start, 40) + 1);
                    Assert.Equal(model.Pairs().GetRange(start, length), map.EnumerateRange(start, length));
                    break;
                case 17 when random.Next(10) == 0:
                    // Small batches take the one-by-one path, large ones the merge path.
                    KeyValuePair<int, int>[] batch = Enumerable.Range(0, random.Next(1, random.Next(2) == 0 ? 5 : 600))
                        .Select(_ => KeyValuePair.Create(random.Next(keyRange), nextValue++)).ToArray();
                    map.AddRange(batch);
                    foreach (KeyValuePair<int, int> pair in batch)
                    {
                        model.Add(pair.Key, pair.Value);
                    }

                    break;
                case 18 when random.Next(200) == 0:
                    model.Clear();
                    map.Clear();
                    break;
                case 19 when random.Next(100) == 0:
                    // Rebuild through the bulk constructor, from sorted or reversed input. Either way each
                    // key's values must come out in the order they appear in the input.
                    KeyValuePair<int, int>[] input = random.Next(2) == 0 ? map.ToArray() : map.Reverse().ToArray();
                    map = new SortedMultiMap<int, int>(input);
                    model = Model.From(input);
                    break;
            }

            Assert.Equal(model.Count, map.Count);
            Assert.Equal(model.KeyCount, map.KeyCount);
            if (step % 500 == 0)
            {
                map.CheckInvariants();
                Assert.Equal(model.Pairs(), map);
            }
        }

        map.CheckInvariants();
        Assert.Equal(model.Pairs(), map);
        Assert.Equal(Enumerable.Reverse(model.Pairs()), map.Reverse());
        Assert.Equal(model.Keys, map.Keys);
        Assert.Equal(model.Pairs(), map.ToArray());
    }

    private sealed record Tagged(int Key, int Tag);

    [Fact]
    public void RandomOperations_OnEqualButDistinctKeys_KeepCachedKeysExact()
    {
        // The comparer sees only Key, but record equality also checks Tag, so CheckInvariants catches
        // a cached key that is a different (equal) key object from the node's own.
        var random = new Random(99);
        var map = new SortedMultiMap<Tagged, int>(Comparer<Tagged>.Create((a, b) => a.Key.CompareTo(b.Key)));
        int tag = 0;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(60);
            switch (random.Next(7))
            {
                case 0 or 1 or 2:
                    map.Add(new Tagged(key, tag++), step);
                    break;
                case 3:
                    map.Remove(new Tagged(key, -1));
                    break;
                case 4 when map.Count > 0:
                    map.RemoveAt(random.Next(map.Count));
                    break;
                case 5 when random.Next(20) == 0:
                    map.RemoveBetween(new Tagged(key, -1), new Tagged(key + random.Next(10), -1));
                    break;
                case 6 when random.Next(20) == 0:
                    map.AddRange(Enumerable.Range(0, 200).Select(i => KeyValuePair.Create(new Tagged(random.Next(60), tag++), i)));
                    break;
            }

            if (step % 250 == 0)
            {
                map.CheckInvariants();
            }
        }

        map.CheckInvariants();
    }

    [Fact]
    public void LargeMap_RanksAndSelectsAreConsistent()
    {
        var random = new Random(7);
        var map = new SortedMultiMap<int, int>();
        for (int i = 0; i < 100_000; i++)
        {
            map.Add(random.Next(20_000), i);
        }

        map.CheckInvariants();
        KeyValuePair<int, int>[] pairs = map.ToArray();
        int[] keys = [.. map.Keys];
        Assert.Equal(100_000, pairs.Length);

        for (int i = 0; i < pairs.Length; i += 97)
        {
            Assert.Equal(pairs[i], map.GetAt(i));
            Assert.Equal(Array.FindIndex(pairs, p => p.Key == pairs[i].Key), map.LowerBound(pairs[i].Key));
        }

        for (int k = 0; k < keys.Length; k += 31)
        {
            Assert.Equal(keys[k], map.GetKeyAtIndex(k));
            Assert.Equal(k, map.IndexOfKey(keys[k]));
        }
    }

    private static void CheckNeighbours(Model model, SortedMultiMap<int, int> map, int key)
    {
        List<int> keys = model.Keys;
        int lower = keys.Count(k => k < key);
        int upper = keys.Count(k => k <= key);

        Assert.Equal(upper > 0, map.TryGetFloor(key, out int floor, out var floorValues));
        if (upper > 0)
        {
            Assert.Equal(keys[upper - 1], floor);
            Assert.Equal(model.Values(floor), floorValues);
        }

        Assert.Equal(lower < keys.Count, map.TryGetCeiling(key, out int ceiling));
        if (lower < keys.Count) Assert.Equal(keys[lower], ceiling);

        Assert.Equal(lower > 0, map.TryGetPredecessor(key, out int predecessor));
        if (lower > 0) Assert.Equal(keys[lower - 1], predecessor);

        Assert.Equal(upper < keys.Count, map.TryGetSuccessor(key, out int successor, out var successorValues));
        if (upper < keys.Count)
        {
            Assert.Equal(keys[upper], successor);
            Assert.Equal(model.Values(successor), successorValues);
        }

        if (keys.Count > 0)
        {
            Assert.Equal(keys[0], map.MinKey);
            Assert.Equal(keys[^1], map.MaxKey);
        }
    }

    /// <summary>Obviously-correct reference implementation: a sorted dictionary of lists.</summary>
    private sealed class Model
    {
        private readonly SortedDictionary<int, List<int>> _map = [];

        public int Count { get; private set; }

        public int KeyCount => _map.Count;

        public List<int> Keys => [.. _map.Keys];

        public static Model From(IEnumerable<KeyValuePair<int, int>> pairs)
        {
            var model = new Model();
            foreach (KeyValuePair<int, int> pair in pairs)
            {
                model.Add(pair.Key, pair.Value);
            }

            return model;
        }

        public void Add(int key, int value) => AddRange(key, [value]);

        public void AddRange(int key, int[] values)
        {
            if (values.Length == 0) return;
            if (!_map.TryGetValue(key, out List<int>? list))
            {
                _map[key] = list = [];
            }

            list.AddRange(values);
            Count += values.Length;
        }

        public bool Remove(int key)
        {
            if (!_map.Remove(key, out List<int>? list)) return false;
            Count -= list.Count;
            return true;
        }

        public bool Remove(int key, int value, IEqualityComparer<int> comparer)
        {
            if (!_map.TryGetValue(key, out List<int>? list)) return false;
            int index = list.FindIndex(v => comparer.Equals(v, value));
            if (index < 0) return false;
            list.RemoveAt(index);
            Count--;
            if (list.Count == 0) _map.Remove(key);
            return true;
        }

        public void RemoveAt(int index)
        {
            KeyValuePair<int, int> pair = Pairs()[index];
            int offset = index - LowerBound(pair.Key);
            List<int> list = _map[pair.Key];
            list.RemoveAt(offset);
            Count--;
            if (list.Count == 0) _map.Remove(pair.Key);
        }

        public int RemoveBetween(int low, int high)
        {
            int removed = 0;
            foreach (int key in _map.Keys.Where(k => k >= low && k <= high).ToList())
            {
                removed += _map[key].Count;
                _map.Remove(key);
            }

            Count -= removed;
            return removed;
        }

        public void Clear()
        {
            _map.Clear();
            Count = 0;
        }

        public bool TryGetValues(int key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<int>? values) =>
            _map.TryGetValue(key, out values);

        public bool ContainsKey(int key) => _map.ContainsKey(key);

        public int CountOf(int key) => _map.TryGetValue(key, out List<int>? list) ? list.Count : 0;

        public List<int> Values(int key) => _map.TryGetValue(key, out List<int>? list) ? list : [];

        public int IndexOfKey(int key) => Keys.IndexOf(key);

        public int LowerBound(int key) => _map.Where(kv => kv.Key < key).Sum(kv => kv.Value.Count);

        public int UpperBound(int key) => _map.Where(kv => kv.Key <= key).Sum(kv => kv.Value.Count);

        public List<KeyValuePair<int, int>> Pairs() =>
            [.. _map.SelectMany(kv => kv.Value.Select(v => KeyValuePair.Create(kv.Key, v)))];

        public List<KeyValuePair<int, int>> Between(int low, int high) =>
            [.. Pairs().Where(p => p.Key >= low && p.Key <= high)];
    }
}
