namespace Lacuna.Collections.Tests;

/// <summary>
/// Random operations on a <see cref="SortedBag{T}"/>, checked after each one against a sorted <see cref="List{T}"/>
/// that holds every copy: the list's index is the position among copies, so every query has a plain answer there.
/// </summary>
public class SortedBagModelTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomOperations_MatchSortedList(int seed)
    {
        var random = new Random(seed);
        var bag = new SortedBag<int>();
        var copies = new List<int>();   // sorted, every copy

        for (int step = 0; step < 1500; step++)
        {
            int value = random.Next(40);
            int count = random.Next(5);
            switch (random.Next(10))
            {
                case 0:
                case 1:
                case 2:
                    Assert.Equal(CountOf(copies, value) + 1, bag.Add(value));
                    Insert(copies, value, 1);
                    break;
                case 3:
                case 4:
                    Assert.Equal(CountOf(copies, value) + count, bag.Add(value, count));
                    Insert(copies, value, count);
                    break;
                case 5:
                    Assert.Equal(copies.Remove(value), bag.Remove(value));
                    break;
                case 6:
                {
                    long expected = Math.Min(count, CountOf(copies, value));
                    Assert.Equal(expected, bag.Remove(value, count));
                    for (long i = 0; i < expected; i++)
                    {
                        copies.Remove(value);
                    }

                    break;
                }

                case 7:
                    Assert.Equal(CountOf(copies, value), bag.SetCount(value, count));
                    copies.RemoveAll(c => c == value);
                    Insert(copies, value, count);
                    break;
                case 8:
                {
                    int upper = value + random.Next(6);
                    Assert.Equal(copies.Count(c => c >= value && c <= upper), bag.RemoveBetween(value, upper));
                    copies.RemoveAll(c => c >= value && c <= upper);
                    break;
                }

                default:
                    if (random.Next(50) == 0)
                    {
                        bag.Clear();
                        copies.Clear();
                    }

                    break;
            }

            bag.CheckInvariants();
            AssertSame(copies, bag, random);
        }
    }

    [Fact]
    public void ConstructedFromCollection_MatchesSortedList()
    {
        var random = new Random(7);
        int[] items = [.. Enumerable.Range(0, 500).Select(_ => random.Next(60))];
        var bag = new SortedBag<int>(items);
        bag.CheckInvariants();
        AssertSame([.. items.Order()], bag, random);
    }

    private static void AssertSame(List<int> copies, SortedBag<int> bag, Random random)
    {
        Assert.Equal(copies.Count, bag.TotalCount);
        KeyValuePair<int, long>[] expected = [.. copies.GroupBy(c => c).Select(g => new KeyValuePair<int, long>(g.Key, g.Count()))];
        Assert.Equal(expected, bag.ToArray());
        Assert.Equal(expected.Length, bag.Count);

        if (copies.Count == 0)
        {
            Assert.False(bag.TryGetMin(out _));
            Assert.Throws<InvalidOperationException>(() => bag.GetMedian());
            return;
        }

        Assert.Equal(copies[0], bag.Min);
        Assert.Equal(copies[^1], bag.Max);

        long index = random.NextInt64(copies.Count);
        Assert.Equal(copies[(int)index], bag.GetAt(index));
        Assert.Equal(copies[0], bag.GetAt(0));
        Assert.Equal(copies[^1], bag.GetAt(copies.Count - 1));

        int probe = random.Next(-2, 43);
        Assert.Equal(copies.Count(c => c < probe), bag.CountBelow(probe));
        Assert.Equal(copies.Count(c => c <= probe), bag.CountAtOrBelow(probe));
        int upper = probe + random.Next(8);
        Assert.Equal(copies.Count(c => c >= probe && c <= upper), bag.CountBetween(probe, upper));
        Assert.Equal(copies.Contains(probe), bag.Contains(probe));
        Assert.Equal(CountOf(copies, probe), bag.CountOf(probe));

        AssertFound(copies.LastOrDefault(c => c <= probe, int.MinValue), bag.TryGetFloor(probe, out int found), found);
        AssertFound(copies.FirstOrDefault(c => c >= probe, int.MinValue), bag.TryGetCeiling(probe, out found), found);
        AssertFound(copies.LastOrDefault(c => c < probe, int.MinValue), bag.TryGetPredecessor(probe, out found), found);
        AssertFound(copies.FirstOrDefault(c => c > probe, int.MinValue), bag.TryGetSuccessor(probe, out found), found);

        // Nearest rank: the ⌈p · N⌉-th smallest copy, exact with decimal.
        decimal p = random.Next(1, 101) / 100m;
        Assert.Equal(copies[(int)Math.Ceiling(p * copies.Count) - 1], bag.GetQuantile(p));
        Assert.Equal(copies[(copies.Count + 1) / 2 - 1], bag.GetMedian());
        Assert.Equal(copies[^1], bag.GetQuantile(1.0));
    }

    private static void AssertFound(int expected, bool found, int actual)
    {
        Assert.Equal(expected != int.MinValue, found);
        if (found)
        {
            Assert.Equal(expected, actual);
        }
    }

    private static long CountOf(List<int> copies, int value) => copies.Count(c => c == value);

    private static void Insert(List<int> copies, int value, long count)
    {
        int at = copies.FindLastIndex(c => c <= value) + 1;
        copies.InsertRange(at, Enumerable.Repeat(value, (int)count));
    }
}
