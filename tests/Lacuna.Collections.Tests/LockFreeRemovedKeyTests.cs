using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

/// <summary>
/// What the hash types return after a key was removed and an equal one added while the table is being copied. The old
/// table still holds the removed key object, and its new table the one that is present. The two are equal, but they
/// aren't the same object, and a caller can tell: by reference, or by what the comparer ignores.
/// </summary>
public class LockFreeRemovedKeyTests
{
    /// <summary>Enough capacity for 4,096 slots, so no write helps far enough to finish the copy.</summary>
    private const int Capacity = 2_048;

    private const int Slots = 4_096;

    [Fact]
    public void HashSet_EnumeratesTheItemThatIsPresent_NotAnEqualOneRemovedBefore()
    {
        var set = new LockFreeHashSet<Key>(Capacity);
        Key removed = new(1);
        Key present = new(1);
        Assert.True(set.Add(removed));
        Assert.True(set.Remove(removed));
        CopyEverySlot(set.BeginMigration, set.CopySlot);
        Assert.True(set.Add(present));

        // The case needs both tables: once the copy is finished, the old one is gone.
        Assert.Equal(2, set.TableChainLength());
        Assert.True(set.TryGetValue(present, out Key? stored));
        Assert.Same(present, stored);
        var enumerated = new List<Key>();
        foreach (Key key in set)
        {
            enumerated.Add(key);
        }

        Assert.Same(present, Assert.Single(enumerated));
        Assert.Same(present, Assert.Single(set.ToArray()));
        set.CheckInvariants();
    }

    [Fact]
    public void DictionaryWithPackedValues_EnumeratesTheKeyThatIsPresent_NotAnEqualOneRemovedBefore() => Dictionary(1, 2);

    [Fact]
    public void DictionaryWithBoxedValues_EnumeratesTheKeyThatIsPresent_NotAnEqualOneRemovedBefore() => Dictionary("old", "new");

    private static void Dictionary<TValue>(TValue old, TValue current)
    {
        var dictionary = new LockFreeDictionary<Key, TValue>(Capacity);
        Key removed = new(1);
        Key present = new(1);
        Assert.True(dictionary.TryAdd(removed, old));
        Assert.True(dictionary.TryRemove(removed, out _));
        CopyEverySlot(dictionary.BeginMigration, dictionary.CopySlot);
        Assert.True(dictionary.TryAdd(present, current));

        Assert.Equal(2, dictionary.TableChainLength());
        var enumerated = new List<KeyValuePair<Key, TValue>>();
        foreach (KeyValuePair<Key, TValue> pair in dictionary)
        {
            enumerated.Add(pair);
        }

        foreach (KeyValuePair<Key, TValue> pair in new[] { Assert.Single(enumerated), Assert.Single(dictionary.ToArray()) })
        {
            Assert.Same(present, pair.Key);
            Assert.Equal(current, pair.Value);
        }

        Assert.Same(present, Assert.Single(dictionary.Keys));
        Assert.Equal(current, Assert.Single(dictionary.Values));
        dictionary.CheckInvariants();
    }

    private static void CopyEverySlot(Action<bool> beginMigration, Action<int> copySlot)
    {
        beginMigration(false);
        for (int i = 0; i < Slots; i++)
        {
            copySlot(i);
        }
    }

    private sealed class Key(int id) : IEquatable<Key>
    {
        private readonly int _id = id;

        public bool Equals(Key? other) => other is not null && other._id == _id;

        public override bool Equals(object? obj) => Equals(obj as Key);

        public override int GetHashCode() => _id;
    }
}
