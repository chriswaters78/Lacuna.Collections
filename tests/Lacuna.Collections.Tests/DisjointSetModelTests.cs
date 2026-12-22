namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the disjoint set and a simple labelling model with the same random operations,
/// comparing results and checking the structural invariants as it goes.
/// </summary>
public class DisjointSetModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 3, 42, 1234, 98765];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_MatchLabellingModel(int seed)
    {
        var random = new Random(seed);
        var set = new DisjointSet<long>();
        var label = new Dictionary<long, int>(); // element -> set label; a union relabels the smaller set
        var elements = new List<long>();
        int nextLabel = 0;

        void AddOne()
        {
            long key;
            do
            {
                key = random.NextInt64(long.MinValue, long.MaxValue);
            }
            while (label.ContainsKey(key));

            Assert.True(set.Add(key));
            label[key] = nextLabel++;
            elements.Add(key);
        }

        long Pick() => elements[random.Next(elements.Count)];

        for (int i = 0; i < 50; i++)
        {
            AddOne();
        }

        for (int step = 0; step < 20_000; step++)
        {
            switch (random.Next(10))
            {
                case 0 when elements.Count < 2_000:
                    AddOne();
                    break;
                case 1 or 2 or 3:
                    long a = Pick(), b = Pick();
                    int la = label[a], lb = label[b];
                    Assert.Equal(la != lb, set.Union(a, b));
                    if (la != lb)
                    {
                        foreach (long e in elements)
                        {
                            if (label[e] == lb)
                            {
                                label[e] = la;
                            }
                        }
                    }

                    break;
                case 4 or 5 or 6:
                    long x = Pick(), y = Pick();
                    Assert.Equal(label[x] == label[y], set.AreConnected(x, y));
                    break;
                case 7:
                    long z = Pick();
                    Assert.Equal(label.Values.Count(l => l == label[z]), set.SizeOf(z));
                    break;
                default:
                    long w = Pick();
                    Assert.Equal(label[w], label[set.Find(w)]);
                    break;
            }

            if (step % 500 == 0)
            {
                Assert.Equal(label.Values.Distinct().Count(), set.SetCount);
                Assert.Equal(elements.Count, set.Count);
                set.CheckInvariants();
            }
        }

        set.CheckInvariants();
    }
}
