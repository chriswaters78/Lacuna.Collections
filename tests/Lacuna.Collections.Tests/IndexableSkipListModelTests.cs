namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the skip list and a simple sorted <see cref="List{T}"/> model with the same random
/// operations, comparing results and checking the structural invariants as it goes.
/// </summary>
public class IndexableSkipListModelTests
{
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
    public void RandomOperations_MatchSortedListModel(int seed, bool allowDuplicates)
    {
        var random = new Random(seed);
        var list = new IndexableSkipList<int>(allowDuplicates: allowDuplicates);
        var model = new SortedModel(allowDuplicates);
        int valueRange = 500; // small enough to produce plenty of duplicates and misses

        for (int step = 0; step < 20_000; step++)
        {
            int value = random.Next(valueRange);
            switch (random.Next(16))
            {
                case 0 or 1 or 2 or 3:
                    Assert.Equal(model.Add(value), list.Add(value));
                    break;
                case 4 or 5:
                    Assert.Equal(model.Remove(value), list.Remove(value));
                    break;
                case 6 when model.Count > 0:
                    int removeAt = random.Next(model.Count);
                    model.RemoveAt(removeAt);
                    list.RemoveAt(removeAt);
                    break;
                case 7 when model.Count > 0:
                    int index = random.Next(model.Count);
                    Assert.Equal(model[index], list[index]);
                    break;
                case 8:
                    Assert.Equal(model.IndexOf(value), list.IndexOf(value));
                    Assert.Equal(model.LastIndexOf(value), list.LastIndexOf(value));
                    Assert.Equal(model.BinarySearch(value), list.BinarySearch(value));
                    Assert.Equal(model.Contains(value), list.Contains(value));
                    break;
                case 9:
                    Assert.Equal(model.LowerBound(value), list.LowerBound(value));
                    Assert.Equal(model.UpperBound(value), list.UpperBound(value));
                    Assert.Equal(model.UpperBound(value) - model.LowerBound(value), list.CountOf(value));
                    break;
                case 10:
                    CheckNeighbours(model, list, value);
                    break;
                case 11 when random.Next(20) == 0:
                    int start = random.Next(model.Count + 1);
                    int length = random.Next(Math.Min(model.Count - start, 60) + 1);
                    model.RemoveRange(start, length);
                    list.RemoveRange(start, length);
                    break;
                case 12 when random.Next(10) == 0:
                    int[] batch = Enumerable.Range(0, random.Next(1, random.Next(2) == 0 ? 5 : 400))
                        .Select(_ => random.Next(valueRange)).ToArray();
                    Assert.Equal(model.AddRange(batch), list.AddRange(batch));
                    break;
                case 13 when random.Next(50) == 0:
                    int modulus = random.Next(2, 7);
                    Assert.Equal(model.RemoveAll(v => v % modulus == 0), list.RemoveAll(v => v % modulus == 0));
                    break;
                case 14:
                    int low = random.Next(valueRange);
                    int high = low + random.Next(valueRange / 5);
                    Assert.Equal(model.Between(low, high), list.EnumerateBetween(low, high));
                    Assert.Equal(model.Between(low, high).Count, list.CountBetween(low, high));
                    if (random.Next(20) == 0)
                    {
                        Assert.Equal(model.RemoveAll(v => v >= low && v <= high), list.RemoveBetween(low, high));
                    }

                    break;
                case 15 when random.Next(200) == 0:
                    model.Clear();
                    list.Clear();
                    break;
            }

            Assert.Equal(model.Count, list.Count);
            if (step % 500 == 0)
            {
                list.CheckInvariants();
                Assert.Equal(model.Items, list);
            }
        }

        list.CheckInvariants();
        Assert.Equal(model.Items, list);
        Assert.Equal(Enumerable.Reverse(model.Items), list.Reverse());
    }

    private sealed record Tagged(int Key, int Tag);

    [Fact]
    public void RandomOperations_OnEqualButDistinctElements_KeepCachedKeysExact()
    {
        // The comparer sees only Key, but record equality also checks Tag, so CheckInvariants
        // catches a cached key that points at the wrong one of several equal elements.
        var random = new Random(99);
        var list = new IndexableSkipList<Tagged>(Comparer<Tagged>.Create((a, b) => a.Key.CompareTo(b.Key)));
        int tag = 0;

        for (int step = 0; step < 20_000; step++)
        {
            int key = random.Next(50);
            switch (random.Next(6))
            {
                case 0 or 1 or 2:
                    list.Add(new Tagged(key, tag++));
                    break;
                case 3:
                    list.Remove(new Tagged(key, -1));
                    break;
                case 4 when list.Count > 0:
                    list.RemoveAt(random.Next(list.Count));
                    break;
                case 5 when random.Next(20) == 0:
                    int start = random.Next(list.Count + 1);
                    list.RemoveRange(start, random.Next(Math.Min(list.Count - start, 20) + 1));
                    break;
            }

            if (step % 250 == 0)
            {
                list.CheckInvariants();
            }
        }

        list.CheckInvariants();
    }

    [Fact]
    public void LargeList_IndexingAndRanksAreConsistent()
    {
        var random = new Random(7);
        var list = new IndexableSkipList<int>();
        for (int i = 0; i < 100_000; i++)
        {
            list.Add(random.Next());
        }

        list.CheckInvariants();
        int[] expected = [.. list];
        Assert.True(expected.AsSpan().SequenceEqual([.. expected.Order()]));

        for (int i = 0; i < expected.Length; i += 97)
        {
            Assert.Equal(expected[i], list[i]);
            Assert.Equal(Array.IndexOf(expected, expected[i]), list.IndexOf(expected[i]));
        }
    }

    private static void CheckNeighbours(SortedModel model, IndexableSkipList<int> list, int value)
    {
        int lower = model.LowerBound(value);
        int upper = model.UpperBound(value);

        Assert.Equal(upper > 0, list.TryGetFloor(value, out int floor));
        if (upper > 0) Assert.Equal(model[upper - 1], floor);

        Assert.Equal(lower < model.Count, list.TryGetCeiling(value, out int ceiling));
        if (lower < model.Count) Assert.Equal(model[lower], ceiling);

        Assert.Equal(lower > 0, list.TryGetPredecessor(value, out int predecessor));
        if (lower > 0) Assert.Equal(model[lower - 1], predecessor);

        Assert.Equal(upper < model.Count, list.TryGetSuccessor(value, out int successor));
        if (upper < model.Count) Assert.Equal(model[upper], successor);
    }

    /// <summary>Obviously-correct reference implementation over a sorted list.</summary>
    private sealed class SortedModel(bool allowDuplicates)
    {
        public List<int> Items { get; } = [];

        public int Count => Items.Count;

        public int this[int index] => Items[index];

        public bool Add(int value)
        {
            if (!allowDuplicates && Items.Contains(value)) return false;
            Items.Insert(UpperBound(value), value);
            return true;
        }

        public int AddRange(IEnumerable<int> values) => values.Count(Add);

        public bool Remove(int value) => Items.Remove(value);

        public void RemoveAt(int index) => Items.RemoveAt(index);

        public void RemoveRange(int index, int count) => Items.RemoveRange(index, count);

        public int RemoveAll(Predicate<int> match) => Items.RemoveAll(match);

        public void Clear() => Items.Clear();

        public bool Contains(int value) => Items.Contains(value);

        public int IndexOf(int value) => Items.IndexOf(value);

        public int LastIndexOf(int value) => Items.LastIndexOf(value);

        public int BinarySearch(int value)
        {
            int lower = LowerBound(value);
            return lower < Items.Count && Items[lower] == value ? lower : ~lower;
        }

        public int LowerBound(int value) => Items.Count(v => v < value);

        public int UpperBound(int value) => Items.Count(v => v <= value);

        public List<int> Between(int low, int high) => Items.Where(v => v >= low && v <= high).ToList();
    }
}
