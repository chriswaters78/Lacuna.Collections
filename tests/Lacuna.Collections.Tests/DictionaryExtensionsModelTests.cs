namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives a dictionary through the extension methods, and a second dictionary through plain
/// <c>TryGetValue</c>/<c>Add</c>/indexer calls, with the same random operations (including removals, so freed
/// entries get reused) and checks that the results and contents always agree.
/// </summary>
public class DictionaryExtensionsModelTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(42)]
    [InlineData(1234)]
    public void RandomOperations_MatchPlainDictionary(int seed)
    {
        var random = new Random(seed);
        var actual = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var model = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lookup = actual.GetAlternateLookup<ReadOnlySpan<char>>();

        for (int step = 0; step < 50_000; step++)
        {
            // A small key space, with random casing, so hits, misses and comparer matches all happen often.
            string key = "k" + random.Next(300);
            if (random.Next(2) == 0) key = key.ToUpperInvariant();
            int value = random.Next(1_000);

            switch (random.Next(9))
            {
                case 0:
                    Assert.Equal(ModelGetOrAdd(model, key, value), actual.GetOrAdd(key, value));
                    break;
                case 1:
                    Assert.Equal(ModelGetOrAdd(model, key, key.Length + value), actual.GetOrAdd(key, k => k.Length + value));
                    break;
                case 2:
                    Assert.Equal(
                        ModelGetOrAdd(model, key, value * 2),
                        actual.GetOrAdd(key, static (_, v) => v * 2, value));
                    break;
                case 3:
                    Assert.Equal(
                        ModelAddOrUpdate(model, key, value, static v => v + 1),
                        actual.AddOrUpdate(key, value, static (_, v) => v + 1));
                    break;
                case 4:
                    Assert.Equal(
                        ModelAddOrUpdate(model, key, -value, v => v ^ value),
                        actual.AddOrUpdate(key, _ => -value, (_, v) => v ^ value));
                    break;
                case 5:
                    Assert.Equal(
                        ModelAddOrUpdate(model, key, value, v => v - value),
                        actual.AddOrUpdate(key, static (_, a) => a, static (_, v, a) => v - a, value));
                    break;
                case 6:
                {
                    bool expected = model.ContainsKey(key);
                    if (expected) model[key] = value;
                    Assert.Equal(expected, random.Next(2) == 0 ? actual.TryUpdate(key, value) : lookup.TryUpdate(key.AsSpan(), value));
                    break;
                }
                case 7:
                    if (random.Next(2) == 0)
                    {
                        Assert.Equal(ModelGetOrAdd(model, key, value), lookup.GetOrAdd(key.AsSpan(), value));
                    }
                    else
                    {
                        Assert.Equal(
                            ModelAddOrUpdate(model, key, value, static v => v * 3 % 1_000_003),
                            lookup.AddOrUpdate(key.AsSpan(), value, static (_, v) => v * 3 % 1_000_003));
                    }

                    break;
                default:
                    Assert.Equal(model.Remove(key), actual.Remove(key));
                    break;
            }

            if (step % 997 == 0)
            {
                AssertSameContents(model, actual);
            }
        }

        AssertSameContents(model, actual);
    }

    private static int ModelGetOrAdd(Dictionary<string, int> model, string key, int value)
    {
        if (model.TryGetValue(key, out int existing)) return existing;
        model.Add(key, value);
        return value;
    }

    private static int ModelAddOrUpdate(Dictionary<string, int> model, string key, int addValue, Func<int, int> update)
    {
        int result = model.TryGetValue(key, out int existing) ? update(existing) : addValue;
        model[key] = result;
        return result;
    }

    private static void AssertSameContents(Dictionary<string, int> model, Dictionary<string, int> actual)
    {
        Assert.Equal(model.Count, actual.Count);
        foreach (KeyValuePair<string, int> pair in model)
        {
            Assert.True(actual.TryGetValue(pair.Key, out int value), $"missing {pair.Key}");
            Assert.Equal(pair.Value, value);
        }
    }
}
