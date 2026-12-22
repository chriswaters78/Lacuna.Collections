using System.Collections;

namespace Lacuna.Collections.Tests;

public class IntervalTreeTests
{
    private static List<(int Start, int End, string Value)> Entries<TValue>(IEnumerable<KeyValuePair<Interval<int>, TValue>> source) =>
        source.Select(e => (e.Key.Start, e.Key.End, e.Value?.ToString() ?? "null")).ToList();

    private static IntervalTree<int, string> Sample(IntervalBounds bounds = IntervalBounds.HalfOpen)
    {
        var tree = new IntervalTree<int, string>(bounds);
        tree.Add(10, 20, "a");
        tree.Add(15, 25, "b");
        tree.Add(20, 30, "c");
        tree.Add(0, 100, "all");
        tree.Add(40, 50, "d");
        tree.Add(12, 14, "inner");
        return tree;
    }

    [Fact]
    public void ReadmeExample_BehavesAsDocumented()
    {
        var day = new DateTime(2026, 3, 2);
        var room = new IntervalTree<DateTime, string>(); // half-open [start, end)
        room.Add(day.AddHours(9), day.AddHours(10), "Stand-up");
        room.Add(day.AddHours(10), day.AddHours(12), "Design review");
        room.Add(day.AddHours(14), day.AddHours(15), "1:1");

        // 10:00–11:00 clashes with the design review; 12:00–14:00 fits between bookings.
        Assert.True(room.AnyOverlapping(day.AddHours(10), day.AddHours(11)));
        Assert.False(room.AnyOverlapping(day.AddHours(12), day.AddHours(14)));

        Assert.True(room.TryGetFirstOverlapping(day.AddHours(9.5), day.AddHours(11), out var clash));
        Assert.Equal("Stand-up", clash.Value);

        Assert.Equal(["Stand-up", "Design review"], room.EnumerateOverlapping(day.AddHours(9.5), day.AddHours(11)).Select(e => e.Value));
        Assert.Equal(["Design review"], room.EnumerateContaining(day.AddHours(10)).Select(e => e.Value));

        foreach (var (slot, meeting) in room.EnumerateOverlapping(day.AddHours(9.5), day.AddHours(11)))
        {
            Assert.True(slot.Start < day.AddHours(11) && slot.End > day.AddHours(9.5), meeting);
        }

        room.Remove(day.AddHours(10), day.AddHours(12), "Design review");
        Assert.False(room.AnyOverlapping(day.AddHours(10), day.AddHours(11)));
        Assert.Equal(new Interval<DateTime>(day.AddHours(9), day.AddHours(15)), room.Extent);
    }

    [Fact]
    public void NewTree_IsEmpty()
    {
        var tree = new IntervalTree<int, string>();

        Assert.Empty(tree);
        Assert.Equal(IntervalBounds.HalfOpen, tree.Bounds);
        Assert.Same(Comparer<int>.Default, tree.Comparer);
        Assert.Same(EqualityComparer<string>.Default, tree.ValueComparer);
        Assert.Equal(default, tree.Min);
        Assert.Equal(default, tree.Max);
        Assert.Equal(default, tree.Extent);
        Assert.Empty(tree.EnumerateContaining(1));
        Assert.Empty(tree.EnumerateOverlapping(0, 10));
        Assert.False(tree.AnyContaining(1));
        Assert.False(tree.AnyOverlapping(0, 10));
        Assert.False(tree.TryGetFirstContaining(1, out _));
        Assert.False(tree.TryGetFirstOverlapping(0, 10, out _));
        Assert.False(tree.Remove(0, 10, "x"));
        Assert.False(tree.Contains(0, 10, "x"));
        Assert.Empty(tree.ToArray());
        Assert.Equal(0, tree.Height);
        tree.CheckInvariants();
    }

    [Fact]
    public void Enumeration_IsInStartThenEndOrder_WithEqualIntervalsInInsertionOrder()
    {
        var tree = new IntervalTree<int, string>
        {
            { 5, 9, "x" },
            { 1, 9, "y" },
            { 5, 7, "z" },
            { 5, 9, "x2" },
            { 1, 2, "w" },
            { 5, 9, "x3" },
        };

        Assert.Equal(
            [(1, 2, "w"), (1, 9, "y"), (5, 7, "z"), (5, 9, "x"), (5, 9, "x2"), (5, 9, "x3")],
            Entries(tree));
        Assert.Equal((1, 2, "w"), Entries([tree.Min])[0]);
        Assert.Equal((5, 9, "x3"), Entries([tree.Max])[0]);
        Assert.Equal(new Interval<int>(1, 9), tree.Extent);
        tree.CheckInvariants();
    }

    [Fact]
    public void Extent_UsesLatestEnd_NotLastStart()
    {
        var tree = new IntervalTree<int, string> { { 0, 100, "long" }, { 50, 60, "late" } };

        Assert.Equal(new Interval<int>(0, 100), tree.Extent);
        Assert.Equal("late", tree.Max.Value);
    }

    [Theory]
    [InlineData(IntervalBounds.HalfOpen, 10, new[] { "all", "a" })]
    [InlineData(IntervalBounds.HalfOpen, 20, new[] { "all", "b", "c" })]
    [InlineData(IntervalBounds.HalfOpen, 14, new[] { "all", "a" })]
    [InlineData(IntervalBounds.HalfOpen, 13, new[] { "all", "a", "inner" })]
    [InlineData(IntervalBounds.HalfOpen, 100, new string[0])]
    [InlineData(IntervalBounds.HalfOpen, -1, new string[0])]
    [InlineData(IntervalBounds.HalfOpen, 35, new[] { "all" })]
    [InlineData(IntervalBounds.Closed, 20, new[] { "all", "a", "b", "c" })]
    [InlineData(IntervalBounds.Closed, 14, new[] { "all", "a", "inner" })]
    [InlineData(IntervalBounds.Closed, 100, new[] { "all" })]
    [InlineData(IntervalBounds.Closed, 50, new[] { "all", "d" })]
    public void EnumerateContaining_RespectsBounds(IntervalBounds bounds, int point, string[] expected)
    {
        var tree = Sample(bounds);

        // Expected values are listed in (start, end) order: all(0), a(10), inner(12), b(15), c(20), d(40).
        Assert.Equal(expected, tree.EnumerateContaining(point).Select(e => e.Value));
        Assert.Equal(expected.Length > 0, tree.AnyContaining(point));
        Assert.Equal(expected.Length > 0, tree.TryGetFirstContaining(point, out var first));
        Assert.Equal(expected.FirstOrDefault(), first.Value);
    }

    [Theory]
    [InlineData(IntervalBounds.HalfOpen, 30, 40, new[] { "all" })]
    [InlineData(IntervalBounds.HalfOpen, 29, 41, new[] { "all", "c", "d" })]
    [InlineData(IntervalBounds.HalfOpen, 20, 20, new string[0])]
    [InlineData(IntervalBounds.HalfOpen, 100, 200, new string[0])]
    [InlineData(IntervalBounds.HalfOpen, -10, 0, new string[0])]
    [InlineData(IntervalBounds.HalfOpen, -10, 1, new[] { "all" })]
    [InlineData(IntervalBounds.HalfOpen, 0, 100, new[] { "all", "a", "inner", "b", "c", "d" })]
    [InlineData(IntervalBounds.Closed, 30, 40, new[] { "all", "c", "d" })]
    [InlineData(IntervalBounds.Closed, 20, 20, new[] { "all", "a", "b", "c" })]
    [InlineData(IntervalBounds.Closed, 100, 200, new[] { "all" })]
    [InlineData(IntervalBounds.Closed, -10, 0, new[] { "all" })]
    [InlineData(IntervalBounds.Closed, 51, 99, new[] { "all" })]
    public void EnumerateOverlapping_RespectsBounds(IntervalBounds bounds, int start, int end, string[] expected)
    {
        var tree = Sample(bounds);

        Assert.Equal(expected, tree.EnumerateOverlapping(start, end).Select(e => e.Value));
        Assert.Equal(expected.Length > 0, tree.AnyOverlapping(start, end));
        Assert.Equal(expected.Length > 0, tree.TryGetFirstOverlapping(start, end, out var first));
        Assert.Equal(expected.FirstOrDefault(), first.Value);
    }

    [Fact]
    public void ClosedTree_PointQuery_MatchesContaining()
    {
        var tree = Sample(IntervalBounds.Closed);

        for (int p = -5; p <= 105; p++)
        {
            Assert.Equal(tree.EnumerateContaining(p).ToArray(), tree.EnumerateOverlapping(p, p).ToArray());
        }
    }

    [Fact]
    public void HalfOpen_RejectsEmptyIntervals_ClosedAcceptsPoints()
    {
        var halfOpen = new IntervalTree<int, string>();
        var closed = new IntervalTree<int, string>(IntervalBounds.Closed);

        var empty = Assert.Throws<ArgumentException>("start", () => halfOpen.Add(5, 5, "empty"));
        Assert.Contains("half-open", empty.Message);

        closed.Add(5, 5, "point");
        Assert.Equal(["point"], closed.EnumerateContaining(5).Select(e => e.Value));
        Assert.Empty(closed.EnumerateContaining(4));
        Assert.Empty(closed.EnumerateContaining(6));
        Assert.True(closed.AnyOverlapping(0, 5));
        Assert.True(closed.AnyOverlapping(5, 9));
        Assert.False(closed.AnyOverlapping(6, 9));
        closed.CheckInvariants();
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        var tree = Sample();

        Assert.Throws<ArgumentException>("start", () => tree.Add(5, 4, "backwards"));
        Assert.Throws<ArgumentException>("start", () => tree.EnumerateOverlapping(5, 4));
        Assert.Throws<ArgumentException>("start", () => tree.AnyOverlapping(5, 4));
        Assert.Throws<ArgumentException>("start", () => tree.TryGetFirstOverlapping(5, 4, out _));
        Assert.Throws<ArgumentOutOfRangeException>("bounds", () => new IntervalTree<int, string>((IntervalBounds)2));
        Assert.Throws<ArgumentNullException>("collection", () => new IntervalTree<int, string>(null!, IntervalBounds.HalfOpen));
        Assert.Throws<ArgumentException>("start", () => new IntervalTree<int, string>([new(new(1, 1), "x")], IntervalBounds.HalfOpen));

        // Lookups never throw for an interval that cannot be present.
        Assert.False(tree.Remove(5, 4, "a"));
        Assert.False(tree.Contains(5, 4, "a"));
        Assert.Equal(6, tree.Count);
        tree.CheckInvariants();
    }

    [Fact]
    public void Duplicates_SameIntervalAndValue_AreKeptAndRemovedOneAtATime()
    {
        var tree = new IntervalTree<int, string> { { 1, 5, "x" }, { 1, 5, "x" }, { 1, 5, "y" } };

        Assert.Equal(3, tree.Count);
        Assert.Equal(3, tree.EnumerateContaining(3).Count());
        Assert.True(tree.Contains(1, 5, "x"));

        Assert.True(tree.Remove(1, 5, "x"));
        Assert.Equal([(1, 5, "x"), (1, 5, "y")], Entries(tree));
        Assert.True(tree.Remove(1, 5, "x"));
        Assert.False(tree.Remove(1, 5, "x"));
        Assert.False(tree.Contains(1, 5, "x"));
        Assert.False(tree.Remove(1, 6, "y"));
        Assert.Equal([(1, 5, "y")], Entries(tree));
        tree.CheckInvariants();
    }

    private sealed record Booking(string Reference, string Owner);

    [Fact]
    public void Remove_UsesValueComparer_AndRemovesFirstAdded()
    {
        var byReference = EqualityComparer<Booking>.Create((a, b) => a?.Reference == b?.Reference, b => b.Reference.GetHashCode());
        var tree = new IntervalTree<int, Booking>(IntervalBounds.HalfOpen, valueComparer: byReference)
        {
            { 1, 5, new Booking("R1", "first") },
            { 1, 5, new Booking("R2", "other") },
            { 1, 5, new Booking("R1", "second") },
        };

        Assert.Same(byReference, tree.ValueComparer);
        Assert.True(tree.Contains(1, 5, new Booking("R1", "?")));
        Assert.True(tree.Remove(1, 5, new Booking("R1", "?")));

        Assert.Equal(["other", "second"], tree.Select(e => e.Value.Owner));
        tree.CheckInvariants();
    }

    [Fact]
    public void NestedAndIdenticalIntervals_AreAllFound()
    {
        var tree = new IntervalTree<int, int>(IntervalBounds.Closed);
        for (int i = 0; i < 50; i++)
        {
            tree.Add(i, 100 - i, i); // nested, all containing 50
            tree.Add(40, 60, 1000 + i); // identical
        }

        Assert.Equal(100, tree.EnumerateContaining(50).Count());
        Assert.Equal(Enumerable.Range(0, 40), tree.EnumerateContaining(39).Select(e => e.Value));
        Assert.Equal(Enumerable.Range(1000, 50), tree.EnumerateOverlapping(60, 60).Select(e => e.Value).Where(v => v >= 1000));
        tree.CheckInvariants();
    }

    [Fact]
    public void CustomComparer_DefinesOrderAndValidity()
    {
        // Descending order: "start ≤ end" under the comparer means start is numerically larger.
        var descending = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var tree = new IntervalTree<int, string>(IntervalBounds.HalfOpen, descending)
        {
            { 10, 5, "a" },
            { 20, 10, "b" },
        };

        Assert.Same(descending, tree.Comparer);
        Assert.Throws<ArgumentException>("start", () => tree.Add(5, 10, "backwards"));
        Assert.Equal(["b", "a"], tree.Select(e => e.Value));
        Assert.Equal(["a"], tree.EnumerateContaining(10).Select(e => e.Value));
        Assert.Equal(["b", "a"], tree.EnumerateOverlapping(12, 8).Select(e => e.Value));
        Assert.Equal(new Interval<int>(20, 5), tree.Extent);
        tree.CheckInvariants();
    }

    [Fact]
    public void ReferenceTypeKeys_WithNull_UseDefaultComparer()
    {
        var tree = new IntervalTree<string?, int>(IntervalBounds.Closed) { { null, "m", 1 }, { "a", "c", 2 } };

        Assert.Equal([1], tree.EnumerateContaining(null).Select(e => e.Value));
        Assert.Equal([1, 2], tree.EnumerateContaining("b").Select(e => e.Value));
    }

    [Fact]
    public void DateTimeOffsetKeys_CompareInstants()
    {
        var utc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var tree = new IntervalTree<DateTimeOffset, string>();
        tree.Add(utc, utc.AddHours(2), "utc");

        // 13:00 at +01:00 is 12:00 UTC, the start of the interval; 15:00 at +01:00 is its (excluded) end.
        var plusOne = TimeSpan.FromHours(1);
        Assert.True(tree.AnyContaining(new DateTimeOffset(2026, 6, 1, 13, 0, 0, plusOne)));
        Assert.False(tree.AnyContaining(new DateTimeOffset(2026, 6, 1, 15, 0, 0, plusOne)));
        Assert.True(tree.Remove(utc.ToOffset(plusOne), utc.AddHours(2).ToOffset(plusOne), "utc"));
    }

    [Fact]
    public void LongKeys_NearTheLimits()
    {
        var tree = new IntervalTree<long, int>(IntervalBounds.Closed) { { long.MinValue, 0, 1 }, { 0, long.MaxValue, 2 }, { long.MinValue, long.MaxValue, 3 } };

        Assert.Equal([1, 3, 2], tree.EnumerateContaining(0).Select(e => e.Value));
        Assert.Equal([3, 2], tree.EnumerateContaining(long.MaxValue).Select(e => e.Value));
        Assert.Equal(new Interval<long>(long.MinValue, long.MaxValue), tree.Extent);
    }

    [Fact]
    public void Constructor_FromCollection_SortsStablyAndBuildsBalancedTree()
    {
        KeyValuePair<Interval<int>, string>[] source =
        [
            new(new(5, 9), "first"), new(new(1, 3), "one"), new(new(5, 9), "second"), new(new(2, 8), "two"),
        ];

        var tree = new IntervalTree<int, string>(source, IntervalBounds.HalfOpen);

        Assert.Equal([(1, 3, "one"), (2, 8, "two"), (5, 9, "first"), (5, 9, "second")], Entries(tree));
        tree.CheckInvariants();

        var sorted = new IntervalTree<int, int>(
            Enumerable.Range(0, 10_000).Select(i => new KeyValuePair<Interval<int>, int>(new(i, i + 10), i)),
            IntervalBounds.Closed, null, null);
        sorted.CheckInvariants();
        Assert.Equal(10_000, sorted.Count);
        Assert.Equal(14, sorted.Height); // ⌈log2(10,001)⌉
        Assert.Equal(Enumerable.Range(90, 11), sorted.EnumerateContaining(100).Select(e => e.Value));

        Assert.Empty(new IntervalTree<int, int>([], IntervalBounds.HalfOpen));
    }

    [Fact]
    public void ManySequentialAddsAndRemoves_StayBalanced()
    {
        const int n = 100_000;
        var tree = new IntervalTree<int, int>();
        for (int i = 0; i < n; i++)
        {
            tree.Add(i, i + 5, i);
        }

        tree.CheckInvariants();
        Assert.True(tree.Height <= MaxAvlHeight(n), $"Height {tree.Height}");

        for (int i = 0; i < n; i += 2)
        {
            Assert.True(tree.Remove(i, i + 5, i));
        }

        tree.CheckInvariants();
        Assert.Equal(n / 2, tree.Count);
        Assert.True(tree.Height <= MaxAvlHeight(n / 2), $"Height {tree.Height}");
        Assert.Equal([49_997, 49_999], tree.EnumerateContaining(50_000).Select(e => e.Value));
    }

    /// <summary>An AVL tree with n nodes has height below 1.4405 log2(n + 2) − 0.3277.</summary>
    internal static int MaxAvlHeight(int n) => (int)Math.Floor((1.4405 * Math.Log2(n + 2)) - 0.3277);

    [Fact]
    public void Enumerators_ThrowWhenTreeChanges()
    {
        var tree = Sample();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var entry in tree) tree.Add(1, 2, "x");
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var entry in tree.EnumerateContaining(15)) tree.Remove(entry.Key.Start, entry.Key.End, entry.Value);
        });

        IntervalTree<int, string>.OverlapEnumerable query = tree.EnumerateOverlapping(0, 50);
        tree.Clear();
        Assert.Throws<InvalidOperationException>(() => query.ToList());
    }

    [Fact]
    public void Enumerators_Reset_Restarts()
    {
        var tree = Sample();

        IEnumerator<KeyValuePair<Interval<int>, string>> all = ((IEnumerable<KeyValuePair<Interval<int>, string>>)tree).GetEnumerator();
        while (all.MoveNext())
        {
        }

        all.Reset();
        Assert.True(all.MoveNext());
        Assert.Equal("all", all.Current.Value);
        Assert.Equal("all", ((KeyValuePair<Interval<int>, string>)((IEnumerator)all).Current).Value);

        IEnumerator<KeyValuePair<Interval<int>, string>> overlap = ((IEnumerable<KeyValuePair<Interval<int>, string>>)tree.EnumerateOverlapping(18, 22)).GetEnumerator();
        Assert.True(overlap.MoveNext());
        Assert.True(overlap.MoveNext());
        overlap.Reset();
        Assert.Equal(["all", "a", "b", "c"], Drain(overlap));
        Assert.False(overlap.MoveNext()); // stays finished
        Assert.Equal(default, overlap.Current);

        tree.Add(1, 2, "x");
        Assert.Throws<InvalidOperationException>(() => overlap.Reset());
        Assert.Throws<InvalidOperationException>(() => all.Reset());

        static List<string> Drain(IEnumerator<KeyValuePair<Interval<int>, string>> e)
        {
            var values = new List<string>();
            while (e.MoveNext()) values.Add(e.Current.Value);
            return values;
        }
    }

    [Fact]
    public void Queries_DoNotAllocate()
    {
        var tree = new IntervalTree<int, int>();
        for (int i = 0; i < 1000; i++)
        {
            tree.Add(i, i + 20, i);
        }

        long sum = Run(tree); // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        sum += Run(tree);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(sum > 0);

        static long Run(IntervalTree<int, int> tree)
        {
            long total = 0;
            foreach (var entry in tree.EnumerateOverlapping(100, 200)) total += entry.Value;
            foreach (var entry in tree.EnumerateContaining(500)) total += entry.Value;
            foreach (var entry in tree) total += entry.Value;
            if (tree.AnyOverlapping(10, 11)) total++;
            return total;
        }
    }

    [Fact]
    public void CopyTo_AndICollectionMembers()
    {
        var tree = new IntervalTree<int, string> { { 3, 4, "b" }, { 1, 2, "a" } };
        var collection = (ICollection<KeyValuePair<Interval<int>, string>>)tree;

        var all = new KeyValuePair<Interval<int>, string>[4];
        tree.CopyTo(all, 1);
        Assert.Equal([(1, 2, "a"), (3, 4, "b")], Entries(all.Skip(1).Take(2)));
        Assert.Null(all[3].Value);

        object[] objects = new object[2];
        ((ICollection)tree).CopyTo(objects, 0);
        Assert.Equal(tree.ToArray().Cast<object>(), objects);

        var typed = new KeyValuePair<Interval<int>, string>[2];
        ((ICollection)tree).CopyTo(typed, 0);
        Assert.Equal(tree.ToArray(), typed);

        Assert.Throws<ArgumentException>("array", () => tree.CopyTo(new KeyValuePair<Interval<int>, string>[2], 1));
        Assert.Throws<ArgumentOutOfRangeException>("arrayIndex", () => tree.CopyTo(new KeyValuePair<Interval<int>, string>[2], -1));
        Assert.Throws<ArgumentNullException>("array", () => tree.CopyTo(null!, 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)tree).CopyTo(new string[2], 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)tree).CopyTo(new object[2, 1], 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)tree).CopyTo(Array.CreateInstance(typeof(object), [2], [1]), 0));
        Assert.Throws<ArgumentException>("array", () => ((ICollection)tree).CopyTo(new object[1], 0));

        Assert.False(collection.IsReadOnly);
        Assert.False(((ICollection)tree).IsSynchronized);
        Assert.Same(tree, ((ICollection)tree).SyncRoot);

        collection.Add(new(new(5, 6), "c"));
        Assert.True(collection.Contains(new(new(5, 6), "c")));
        Assert.True(collection.Remove(new(new(1, 2), "a")));
        Assert.False(collection.Remove(new(new(1, 2), "a")));
        Assert.Equal([(3, 4, "b"), (5, 6, "c")], Entries(tree));
    }

    [Fact]
    public void Clear_ThenReuse()
    {
        var tree = Sample();

        tree.Clear();
        tree.CheckInvariants();
        Assert.Empty(tree);
        Assert.False(tree.AnyContaining(15));

        tree.Add(3, 4, "x");
        Assert.Equal([(3, 4, "x")], Entries(tree));
        tree.CheckInvariants();
    }

    [Fact]
    public void RemovingEveryEntry_InEveryOrder_KeepsInvariants()
    {
        // Small enough to try each removal order of 6 entries with two-child, one-child and leaf cases.
        (int, int, string)[] entries = [(10, 20, "a"), (15, 25, "b"), (20, 30, "c"), (0, 100, "all"), (40, 50, "d"), (12, 14, "inner")];
        foreach (int[] order in Permutations([0, 1, 2, 3, 4, 5]))
        {
            var tree = Sample();
            var remaining = entries.ToList();
            foreach (int k in order)
            {
                var (s, e, v) = entries[k];
                Assert.True(tree.Remove(s, e, v));
                remaining.Remove(entries[k]);
                tree.CheckInvariants();
                Assert.Equal(remaining.Count(r => r.Item1 <= 22 && r.Item2 > 22), tree.EnumerateContaining(22).Count());
            }

            Assert.Empty(tree);
        }

        static IEnumerable<int[]> Permutations(int[] items)
        {
            if (items.Length <= 1)
            {
                yield return items;
                yield break;
            }

            for (int i = 0; i < items.Length; i++)
            {
                int[] rest = [.. items[..i], .. items[(i + 1)..]];
                foreach (int[] tail in Permutations(rest))
                {
                    yield return [items[i], .. tail];
                }
            }
        }
    }
}
