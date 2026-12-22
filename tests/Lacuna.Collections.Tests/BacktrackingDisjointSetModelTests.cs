namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the disjoint set with long random sequences of operations and checks every answer
/// against a simple model that rebuilds the sets from scratch out of the unions still in place,
/// checking the structural invariants as it goes.
/// </summary>
public class BacktrackingDisjointSetModelTests
{
    public static TheoryData<DisjointSetPathMode, int> ModesAndSeeds()
    {
        var data = new TheoryData<DisjointSetPathMode, int>();
        foreach (DisjointSetPathMode mode in Enum.GetValues<DisjointSetPathMode>())
        {
            foreach (int seed in new[] { 1, 2, 3, 42, 1234 })
            {
                data.Add(mode, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ModesAndSeeds))]
    public void RandomOperations_WithLongKeys_MatchModel(DisjointSetPathMode mode, int seed)
    {
        var used = new HashSet<long>();
        Run(mode, seed, EqualityComparer<long>.Default,
            makeKey: random =>
            {
                long key;
                do
                {
                    key = random.NextInt64(long.MinValue, long.MaxValue);
                }
                while (!used.Add(key));
                return key;
            },
            spell: (_, key) => key);
    }

    [Theory]
    [MemberData(nameof(ModesAndSeeds))]
    public void RandomOperations_WithCaseInsensitiveStrings_MatchModel(DisjointSetPathMode mode, int seed)
    {
        int next = 0;
        Run(mode, seed, StringComparer.OrdinalIgnoreCase,
            makeKey: _ => $"key{next++}",
            spell: (random, key) => random.Next(2) == 0 ? key.ToUpperInvariant() : key);
    }

    private static void Run<T>(
        DisjointSetPathMode mode,
        int seed,
        IEqualityComparer<T> comparer,
        Func<Random, T> makeKey,
        Func<Random, T, T> spell)
        where T : notnull
    {
        const int Operations = 4_000;
        const int InitialElements = 40;
        const int MaxElements = 300;

        var random = new Random(seed);
        var set = new BacktrackingDisjointSet<T>(0, comparer, mode);
        var model = new Model<T>(comparer);
        var checkpoints = new List<int>();

        void AddOne()
        {
            T key = makeKey(random);
            Assert.True(set.Add(key));
            model.Elements.Add(key);
        }

        T Pick() => spell(random, model.Elements[random.Next(model.Elements.Count)]);

        for (int i = 0; i < InitialElements; i++)
        {
            AddOne();
        }

        for (int step = 0; step < Operations; step++)
        {
            int roll = random.Next(100);
            if (roll < 8 && model.Elements.Count < MaxElements)
            {
                AddOne();
            }
            else if (roll < 55)
            {
                T a = Pick(), b = Pick();
                bool expected = !model.Build().Connected(a, b);
                Assert.Equal(expected, set.Union(a, b));
                model.Unions.Add((a, b));
            }
            else if (roll < 75)
            {
                bool expected = model.Unions.Count > 0;
                Assert.Equal(expected, set.TryDeunion());
                if (expected)
                {
                    model.Unions.RemoveAt(model.Unions.Count - 1);
                }
            }
            else if (roll < 79)
            {
                checkpoints.Add(set.Checkpoint());
            }
            else if (roll < 82)
            {
                checkpoints.RemoveAll(c => c > set.UnionDepth);
                if (checkpoints.Count > 0)
                {
                    int checkpoint = checkpoints[random.Next(checkpoints.Count)];
                    set.RollbackTo(checkpoint);
                    model.Unions.RemoveRange(checkpoint, model.Unions.Count - checkpoint);
                }
            }
            else
            {
                // Queries, which also lay down shortcuts for later operations to trip over.
                Model<T>.Components built = model.Build();
                for (int q = 0; q < 5; q++)
                {
                    T a = Pick(), b = Pick();
                    Assert.Equal(built.Connected(a, b), set.AreConnected(a, b));
                    Assert.Equal(built.Size(a), set.SizeOf(a));
                }
            }

            Assert.Equal(model.Unions.Count, set.UnionDepth);
            Assert.Equal(model.Elements.Count, set.Count);

            if (step % 100 == 0 || step == Operations - 1)
            {
                CheckEverything(set, model, comparer);
                set.CheckInvariants();
            }
        }
    }

    private static void CheckEverything<T>(BacktrackingDisjointSet<T> set, Model<T> model, IEqualityComparer<T> comparer)
        where T : notnull
    {
        Model<T>.Components built = model.Build();
        Assert.Equal(built.SetCount, set.SetCount);

        foreach (T x in model.Elements)
        {
            T representative = set.Find(x);
            Assert.True(set.Contains(representative));
            Assert.True(built.Connected(x, representative));
            Assert.Equal(built.Size(x), set.SizeOf(x));
            Assert.True(comparer.Equals(representative, set.Find(representative)));
        }
    }

    /// <summary>
    /// The elements and the stack of unions in place. <see cref="Build"/> computes the sets from
    /// scratch with a plain union-find, so it shares no code or tricks with the class under test.
    /// </summary>
    private sealed class Model<T>(IEqualityComparer<T> comparer)
        where T : notnull
    {
        public List<T> Elements { get; } = [];

        public List<(T A, T B)> Unions { get; } = [];

        public Components Build()
        {
            var parent = new Dictionary<T, T>(comparer);
            foreach (T x in Elements)
            {
                parent[x] = x;
            }

            T Root(T x)
            {
                while (!comparer.Equals(parent[x], x))
                {
                    x = parent[x];
                }

                return x;
            }

            foreach ((T a, T b) in Unions)
            {
                T ra = Root(a), rb = Root(b);
                if (!comparer.Equals(ra, rb))
                {
                    parent[ra] = rb;
                }
            }

            var root = new Dictionary<T, T>(comparer);
            var size = new Dictionary<T, int>(comparer);
            foreach (T x in Elements)
            {
                T r = Root(x);
                root[x] = r;
                size[r] = size.GetValueOrDefault(r) + 1;
            }

            return new Components(root, size, comparer);
        }

        public sealed class Components(Dictionary<T, T> root, Dictionary<T, int> size, IEqualityComparer<T> comparer)
        {
            public int SetCount => size.Count;

            public bool Connected(T a, T b) => comparer.Equals(root[a], root[b]);

            public int Size(T x) => size[root[x]];
        }
    }
}
