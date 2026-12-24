using System.Numerics;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the dictionary and a <see cref="Dictionary{TKey, TValue}"/> through the same random single-threaded
/// operations, comparing every result and checking the invariants as it goes: growth from the smallest table,
/// tombstone-heavy key spaces, migrations left part-way, and string keys with a custom comparer.
/// </summary>
/// <typeparam name="TValue">
/// The value type: <see cref="int"/> values are packed into the entries' states, <see cref="long"/> values live in
/// state objects, so each representation gets every test.
/// </typeparam>
public abstract class LockFreeDictionaryModelTests<TValue>
    where TValue : INumber<TValue>
{
    public static TheoryData<int, int, int> IntCases()
    {
        // key space, initial capacity, seed
        var data = new TheoryData<int, int, int>();
        foreach ((int keys, int capacity) in new[] { (4, 0), (16, 0), (300, 0), (5_000, 0), (5_000, 2_000), (1_000_000, 0) })
        {
            foreach (int seed in new[] { 1, 2, 42 })
            {
                data.Add(keys, capacity, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(IntCases))]
    public void RandomOperations_MatchModel_Int(int keySpace, int capacity, int seed)
    {
        var random = new Random(seed);
        Run(random, new LockFreeDictionary<int, TValue>(capacity), new Dictionary<int, TValue>(), () => random.Next(keySpace), partialMigrations: false);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomOperations_MatchModel_DuringPartialMigrations(int seed)
    {
        var random = new Random(seed);
        Run(random, new LockFreeDictionary<int, TValue>(3_000), new Dictionary<int, TValue>(), () => random.Next(4_000), partialMigrations: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void RandomOperations_MatchModel_StringsWithACustomComparer(int seed)
    {
        var random = new Random(seed);
        string[] words = [.. Enumerable.Range(0, 400).Select(i => $"Key{i}")];
        Run(
            random,
            new LockFreeDictionary<string, TValue>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase),
            () =>
            {
                string word = words[random.Next(words.Length)];
                return random.Next(2) == 0 ? word.ToUpperInvariant() : word;
            },
            partialMigrations: true);
    }

    private static void Run<TKey>(Random random, LockFreeDictionary<TKey, TValue> dictionary, Dictionary<TKey, TValue> model, Func<TKey> nextKey, bool partialMigrations)
        where TKey : notnull
    {
        for (int step = 0; step < 30_000; step++)
        {
            // Lean towards adds or removes in long stretches, so the table grows, shrinks and fills with tombstones.
            bool grow = (step / 3_000) % 2 == 0;
            TKey key = nextKey();
            TValue value = TValue.CreateChecked(random.Next(4));
            switch (random.Next(24))
            {
                case < 4:
                case < 7 when grow:
                    Assert.Equal(model.TryAdd(key, value), dictionary.TryAdd(key, value));
                    break;

                case < 9:
                {
                    Assert.Equal(model.Remove(key, out TValue? expected), dictionary.TryRemove(key, out TValue? actual));
                    Assert.Equal(expected, actual);
                    break;
                }

                case < 11:
                {
                    Assert.Equal(model.TryGetValue(key, out TValue? expected), dictionary.TryGetValue(key, out TValue? actual));
                    Assert.Equal(expected, actual);
                    Assert.Equal(model.ContainsKey(key), dictionary.ContainsKey(key));
                    break;
                }

                case 11:
                    model[key] = value;
                    dictionary[key] = value;
                    break;

                case 12:
                {
                    TValue comparison = TValue.CreateChecked(random.Next(4));
                    bool expected = model.TryGetValue(key, out TValue? current) && current == comparison;
                    if (expected)
                    {
                        model[key] = value;
                    }

                    Assert.Equal(expected, dictionary.TryUpdate(key, value, comparison));
                    break;
                }

                case 13:
                {
                    bool expected = model.TryGetValue(key, out TValue? current) && current == value;
                    if (expected)
                    {
                        model.Remove(key);
                    }

                    Assert.Equal(expected, dictionary.TryRemove(KeyValuePair.Create(key, value)));
                    break;
                }

                case 14:
                {
                    TValue expected = model.TryGetValue(key, out TValue? current) ? current : model[key] = value;
                    Assert.Equal(expected, random.Next(2) == 0 ? dictionary.GetOrAdd(key, value) : dictionary.GetOrAdd(key, _ => value));
                    break;
                }

                case 15:
                {
                    TValue ten = TValue.CreateChecked(10);
                    TValue expected = model[key] = model.TryGetValue(key, out TValue? current) ? current + ten : value;
                    Assert.Equal(expected, random.Next(2) == 0
                        ? dictionary.AddOrUpdate(key, value, (_, v) => v + ten)
                        : dictionary.AddOrUpdate(key, (_, add) => add, (_, v, _) => v + ten, value));
                    break;
                }

                case 16:
                    Assert.Equal(model.Count, dictionary.Count);
                    Assert.Equal(model.Count == 0, dictionary.IsEmpty);
                    break;

                case 17 when partialMigrations && random.Next(20) == 0 && dictionary.TableChainLength() == 1:
                    dictionary.BeginMigration(grow: random.Next(2) == 0);
                    for (int i = random.Next(50); i > 0; i--)
                    {
                        dictionary.CopySlot(random.Next());
                    }

                    break;

                case 18 when random.Next(1_000) == 0:
                    model.Clear();
                    dictionary.Clear();
                    break;

                default:
                    break;
            }

            if (step % 2_500 == 0)
            {
                dictionary.CheckInvariants();
                AssertSame(model, dictionary);
            }
        }

        dictionary.CheckInvariants();
        Assert.Equal(model.Count, dictionary.Count);
        AssertSame(model, dictionary);
    }

    private static void AssertSame<TKey>(Dictionary<TKey, TValue> model, LockFreeDictionary<TKey, TValue> dictionary)
        where TKey : notnull
    {
        KeyValuePair<TKey, TValue>[] pairs = dictionary.ToArray();
        Assert.Equal(model.Count, pairs.Length);
        foreach (KeyValuePair<TKey, TValue> pair in pairs)
        {
            Assert.True(model.TryGetValue(pair.Key, out TValue? value) && value == pair.Value, $"{pair.Key} = {pair.Value} isn't in the model.");
        }
    }
}

/// <summary>Every model test with <see cref="int"/> values, which are packed into the entries' states.</summary>
public class LockFreeDictionaryModelTests : LockFreeDictionaryModelTests<int>;

/// <summary>Every model test with <see cref="long"/> values, which live in state objects.</summary>
public class LockFreeDictionaryBoxedModelTests : LockFreeDictionaryModelTests<long>;
