namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the radix tree and an ordinal <see cref="SortedDictionary{TKey, TValue}"/> with the same random operations,
/// checking prefix, longest-prefix and edit-distance queries against brute force, and the structural invariants
/// as it goes. Keys use a three-letter alphabet so that labels are split and merged constantly.
/// </summary>
public class RadixTreeModelTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(42)]
    [InlineData(1234)]
    [InlineData(98765)]
    public void RandomOperations_MatchSortedDictionaryModel(int seed)
    {
        var random = new Random(seed);
        var tree = new RadixTree<int>();
        var model = new SortedDictionary<string, int>(StringComparer.Ordinal);

        for (int step = 0; step < 20_000; step++)
        {
            string key = RandomKey(random);
            int value = random.Next(1000);
            switch (random.Next(16))
            {
                case 0 or 1 or 2:
                    Assert.Equal(model.TryAdd(key, value), tree.TryAdd(key, value));
                    break;
                case 3:
                    model[key] = value;
                    tree[key] = value;
                    break;
                case 4 or 5:
                    Assert.Equal(model.Remove(key, out int expected), tree.Remove(key, out int actual));
                    Assert.Equal(expected, actual);
                    break;
                case 6:
                    Assert.Equal(model.TryGetValue(key, out expected), tree.TryGetValue(key.AsSpan(), out actual));
                    Assert.Equal(expected, actual);
                    Assert.Equal(model.ContainsKey(key), tree.ContainsKey(key));
                    break;
                case 7:
                {
                    string prefix = key[..random.Next(key.Length + 1)];
                    List<KeyValuePair<string, int>> matches = model.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                    Assert.Equal(matches.Count, tree.CountPrefix(prefix));
                    Assert.Equal(matches.Count > 0, tree.ContainsPrefix(prefix));
                    Assert.Equal(matches, tree.EnumeratePrefix(prefix));
                    break;
                }

                case 8 when random.Next(8) == 0:
                {
                    string prefix = key[..random.Next(Math.Min(key.Length, 3) + 1)];
                    List<string> doomed = model.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                    Assert.Equal(doomed.Count, tree.RemovePrefix(prefix));
                    foreach (string k in doomed)
                    {
                        model.Remove(k);
                    }

                    break;
                }

                case 9:
                {
                    string text = key + RandomKey(random);
                    List<string> prefixes = model.Keys.Where(k => text.StartsWith(k, StringComparison.Ordinal)).OrderBy(k => k.Length).ToList();
                    var found = new List<string>();
                    foreach (KeyValuePair<string, int> pair in tree.EnumeratePrefixesOf(text))
                    {
                        Assert.Equal(model[pair.Key], pair.Value);
                        found.Add(pair.Key);
                    }

                    Assert.Equal(prefixes, found);
                    Assert.Equal(prefixes.Count > 0, tree.TryGetLongestPrefix(text, out string? longest, out int longestValue));
                    if (prefixes.Count > 0)
                    {
                        Assert.Equal(prefixes[^1], longest);
                        Assert.Equal(model[prefixes[^1]], longestValue);
                    }

                    break;
                }

                case 10 when random.Next(4) == 0:
                {
                    int maxDistance = random.Next(3);
                    var expectedMatches = model
                        .Select(p => new RadixTree<int>.EditDistanceMatch(p.Key, p.Value, Levenshtein(p.Key, key)))
                        .Where(m => m.Distance <= maxDistance)
                        .OrderBy(m => m.Distance)
                        .ThenBy(m => m.Key, StringComparer.Ordinal)
                        .ToList();
                    Assert.Equal(expectedMatches, tree.FindWithinEditDistance(key, maxDistance));
                    break;
                }

                case 11 when random.Next(500) == 0:
                    model.Clear();
                    tree.Clear();
                    break;

                case 12:
                    Assert.Equal(model.TryGetValue(key, out expected), tree.TryGetValue(key.AsSpan(), out string? actualKey, out actual));
                    if (actualKey is not null)
                    {
                        Assert.Equal(key, actualKey);
                        Assert.Equal(expected, actual);
                    }

                    break;

                default:
                    Assert.Equal(model.Remove(key), tree.Remove(key.AsSpan()));
                    break;
            }

            Assert.Equal(model.Count, tree.Count);
            if (step % 500 == 0)
            {
                tree.CheckInvariants();
                Assert.Equal(model, tree);
            }
        }

        tree.CheckInvariants();
        Assert.Equal(model, tree);
        Assert.Equal(model.Keys, tree.Keys);
        Assert.Equal(model.Values, tree.Values);
    }

    private static string RandomKey(Random random)
    {
        int length = random.Next(9);
        var chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            // Mostly a, b, c; occasionally the extremes of the char range, to test ordering.
            int r = random.Next(40);
            chars[i] = r == 0 ? '\0' : r == 1 ? '\uffff' : (char)('a' + r % 3);
        }

        return new string(chars);
    }

    internal static int Levenshtein(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
