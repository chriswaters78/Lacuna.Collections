namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the interval tree and a brute-force list with the same random operations, comparing results
/// and checking the tree invariants (order, links, AVL balance, max ends) as it goes.
/// </summary>
public class IntervalTreeModelTests
{
    public static TheoryData<string, IntervalBounds, int> Cases()
    {
        var data = new TheoryData<string, IntervalBounds, int>();
        foreach (string keyType in new[] { "int", "long", "DateTime", "DateTimeOffset" })
        {
            foreach (IntervalBounds bounds in new[] { IntervalBounds.HalfOpen, IntervalBounds.Closed })
            {
                foreach (int seed in new[] { 1, 2, 42 })
                {
                    data.Add(keyType, bounds, seed);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomOperations_MatchBruteForceModel(string keyType, IntervalBounds bounds, int seed)
    {
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        switch (keyType)
        {
            case "int":
                Run(seed, bounds, k => k);
                break;
            case "long":
                Run(seed, bounds, k => (k * 1_000_000_007L) - 100_000_000_000L);
                break;
            case "DateTime":
                Run(seed, bounds, k => baseTime.AddMinutes(15 * k));
                break;
            case "DateTimeOffset":
                // The offset varies with no effect on the instant, so ordering must be by instant.
                Run(seed, bounds, k =>
                {
                    var offset = TimeSpan.FromHours((k % 5) - 2);
                    return new DateTimeOffset(baseTime.AddMinutes(15 * k)).ToOffset(offset);
                });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(keyType));
        }
    }

    private static void Run<TKey>(int seed, IntervalBounds bounds, Func<int, TKey> key)
    {
        const int keyRange = 300; // small, so there are plenty of overlaps, touching ends and duplicates
        var random = new Random(seed);
        var tree = new IntervalTree<TKey, int>(bounds);
        var model = new Model<TKey>(bounds);
        int minLength = bounds == IntervalBounds.HalfOpen ? 1 : 0;

        for (int step = 0; step < 15_000; step++)
        {
            int a = random.Next(keyRange);
            int length = random.Next(4) == 0 ? random.Next(minLength, keyRange / 2) : random.Next(minLength, 12);
            TKey start = key(a);
            TKey end = key(a + length);
            int value = random.Next(4); // few values, so equal (interval, value) pairs recur

            switch (random.Next(12))
            {
                case 0 or 1 or 2 or 3:
                    tree.Add(start, end, value);
                    model.Add(start, end, value);
                    break;
                case 4 when model.Count > 0:
                    // Remove an entry that exists.
                    var (s, e, v) = model.Items[random.Next(model.Count)];
                    Assert.True(tree.Remove(s, e, v));
                    Assert.True(model.Remove(s, e, v));
                    break;
                case 5:
                    Assert.Equal(model.Remove(start, end, value), tree.Remove(start, end, value));
                    Assert.Equal(model.Contains(start, end, value), tree.Contains(start, end, value));
                    break;
                case 6 or 7:
                    TKey point = key(random.Next(-5, keyRange + 5));
                    var containing = model.Containing(point);
                    Assert.Equal(containing, Flatten(tree.EnumerateContaining(point)));
                    Assert.Equal(containing.Count > 0, tree.AnyContaining(point));
                    Assert.Equal(containing.Count > 0, tree.TryGetFirstContaining(point, out var firstContaining));
                    if (containing.Count > 0) Assert.Equal(containing[0], Flatten([firstContaining])[0]);
                    break;
                case 8 or 9 or 10:
                    int qa = random.Next(-5, keyRange + 5);
                    int qLength = random.Next(3) == 0 ? 0 : random.Next(0, 40);
                    TKey qs = key(qa);
                    TKey qe = key(qa + qLength);
                    var overlapping = model.Overlapping(qs, qe);
                    Assert.Equal(overlapping, Flatten(tree.EnumerateOverlapping(qs, qe)));
                    Assert.Equal(overlapping.Count > 0, tree.AnyOverlapping(qs, qe));
                    Assert.Equal(overlapping.Count > 0, tree.TryGetFirstOverlapping(qs, qe, out var firstOverlapping));
                    if (overlapping.Count > 0) Assert.Equal(overlapping[0], Flatten([firstOverlapping])[0]);
                    break;
                case 11 when random.Next(300) == 0:
                    tree.Clear();
                    model.Clear();
                    break;
            }

            Assert.Equal(model.Count, tree.Count);
            if (step % 500 == 0)
            {
                CheckWhole(tree, model);
            }
        }

        CheckWhole(tree, model);

        // Rebuilding from the entries gives a valid tree with the same entries.
        // Reversed input forces a sort; the sort is stable, so equal intervals come out reversed too.
        var entries = tree.ToArray();
        Array.Reverse(entries);
        var rebuilt = new IntervalTree<TKey, int>(entries, bounds);
        rebuilt.CheckInvariants();
        Assert.Equal(Flatten(entries).Order(model.EntryComparer), Flatten(rebuilt));
    }

    private static void CheckWhole<TKey>(IntervalTree<TKey, int> tree, Model<TKey> model)
    {
        tree.CheckInvariants();
        Assert.True(tree.Height <= IntervalTreeTests.MaxAvlHeight(tree.Count), $"Height {tree.Height} for {tree.Count} entries");
        var sorted = model.Sorted();
        Assert.Equal(sorted, Flatten(tree));
        if (sorted.Count > 0)
        {
            Assert.Equal(sorted[0], Flatten([tree.Min])[0]);
            Assert.Equal(sorted[^1], Flatten([tree.Max])[0]);
            Assert.Equal(sorted.Min(x => x.Start), tree.Extent.Start);
            Assert.Equal(sorted.Max(x => x.End), tree.Extent.End);
        }
    }

    private static List<(TKey Start, TKey End, int Value)> Flatten<TKey>(IEnumerable<KeyValuePair<Interval<TKey>, int>> entries) =>
        entries.Select(e => (e.Key.Start, e.Key.End, e.Value)).ToList();

    /// <summary>
    /// Obviously-correct reference: entries in insertion order; queries scan everything, then sort stably
    /// by (start, end) so that equal intervals stay in insertion order.
    /// </summary>
    private sealed class Model<TKey>(IntervalBounds bounds)
    {
        private readonly Comparer<TKey> _comparer = Comparer<TKey>.Default;

        public List<(TKey Start, TKey End, int Value)> Items { get; } = [];

        public int Count => Items.Count;

        public IComparer<(TKey Start, TKey End, int Value)> EntryComparer => Comparer<(TKey Start, TKey End, int Value)>.Create((x, y) =>
        {
            int c = _comparer.Compare(x.Start, y.Start);
            return c != 0 ? c : _comparer.Compare(x.End, y.End);
        });

        public void Add(TKey start, TKey end, int value) => Items.Add((start, end, value));

        public bool Remove(TKey start, TKey end, int value)
        {
            int index = Items.FindIndex(x => Same(x, start, end) && x.Value == value);
            if (index < 0) return false;
            Items.RemoveAt(index);
            return true;
        }

        public bool Contains(TKey start, TKey end, int value) => Items.Exists(x => Same(x, start, end) && x.Value == value);

        public void Clear() => Items.Clear();

        public List<(TKey Start, TKey End, int Value)> Sorted() => [.. Items.Order(EntryComparer)];

        public List<(TKey Start, TKey End, int Value)> Containing(TKey point) =>
        [
            .. Sorted().Where(x => bounds == IntervalBounds.Closed
                ? _comparer.Compare(x.Start, point) <= 0 && _comparer.Compare(point, x.End) <= 0
                : _comparer.Compare(x.Start, point) <= 0 && _comparer.Compare(point, x.End) < 0),
        ];

        public List<(TKey Start, TKey End, int Value)> Overlapping(TKey start, TKey end)
        {
            if (bounds == IntervalBounds.HalfOpen && _comparer.Compare(start, end) == 0)
            {
                return []; // an empty query range holds no points
            }

            return
            [
                .. Sorted().Where(x => bounds == IntervalBounds.Closed
                    ? _comparer.Compare(x.Start, end) <= 0 && _comparer.Compare(start, x.End) <= 0
                    : _comparer.Compare(x.Start, end) < 0 && _comparer.Compare(start, x.End) < 0),
            ];
        }

        private bool Same((TKey Start, TKey End, int Value) x, TKey start, TKey end) =>
            _comparer.Compare(x.Start, start) == 0 && _comparer.Compare(x.End, end) == 0;
    }
}
