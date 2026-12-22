using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>Debugger proxy that shows a dictionary's entries as a flat array of key/value rows.</summary>
internal sealed class DictionaryDebugView<TKey, TValue>
{
    private readonly ICollection<KeyValuePair<TKey, TValue>> _dictionary;

    public DictionaryDebugView(ICollection<KeyValuePair<TKey, TValue>> dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        _dictionary = dictionary;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public DebugViewDictionaryItem<TKey, TValue>[] Items
    {
        get
        {
            var entries = new KeyValuePair<TKey, TValue>[_dictionary.Count];
            _dictionary.CopyTo(entries, 0);
            var items = new DebugViewDictionaryItem<TKey, TValue>[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                items[i] = new DebugViewDictionaryItem<TKey, TValue>(entries[i]);
            }

            return items;
        }
    }
}

/// <summary>One row of <see cref="DictionaryDebugView{TKey, TValue}"/>: shows the key as the name and the value alongside.</summary>
[DebuggerDisplay("{Value}", Name = "[{Key}]")]
internal readonly struct DebugViewDictionaryItem<TKey, TValue>
{
    public DebugViewDictionaryItem(KeyValuePair<TKey, TValue> entry)
    {
        Key = entry.Key;
        Value = entry.Value;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Collapsed)]
    public TKey Key { get; }

    [DebuggerBrowsable(DebuggerBrowsableState.Collapsed)]
    public TValue Value { get; }
}

/// <summary>
/// Debugger proxy for a dictionary's key view. It takes both type arguments because the view is nested in a
/// generic dictionary type, and a proxy for a nested type must have the same type parameters as its target.
/// </summary>
internal sealed class DictionaryKeyCollectionDebugView<TKey, TValue>
{
    private readonly ICollection<TKey> _collection;

    public DictionaryKeyCollectionDebugView(ICollection<TKey> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public TKey[] Items
    {
        get
        {
            var items = new TKey[_collection.Count];
            _collection.CopyTo(items, 0);
            return items;
        }
    }
}

/// <summary>Debugger proxy for a dictionary's value view. See <see cref="DictionaryKeyCollectionDebugView{TKey, TValue}"/>.</summary>
internal sealed class DictionaryValueCollectionDebugView<TKey, TValue>
{
    private readonly ICollection<TValue> _collection;

    public DictionaryValueCollectionDebugView(ICollection<TValue> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public TValue[] Items
    {
        get
        {
            var items = new TValue[_collection.Count];
            _collection.CopyTo(items, 0);
            return items;
        }
    }
}

// A debugger proxy must have the same type parameters as the type it displays, so the aggregating dictionary and
// its views, which have a third, need their own.

/// <summary>Debugger proxy for an <see cref="AggregatingSortedDictionary{TKey, TValue, TOp}"/>: its aggregate, then its entries.</summary>
internal sealed class AggregatingSortedDictionaryDebugView<TKey, TValue, TOp>
    where TKey : notnull
    where TOp : struct, IMonoid<TValue>
{
    private readonly AggregatingSortedDictionary<TKey, TValue, TOp> _dictionary;

    public AggregatingSortedDictionaryDebugView(AggregatingSortedDictionary<TKey, TValue, TOp> dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        _dictionary = dictionary;
    }

    public TValue Aggregate => _dictionary.Aggregate();

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public DebugViewDictionaryItem<TKey, TValue>[] Items => new DictionaryDebugView<TKey, TValue>(_dictionary).Items;
}

/// <summary>Debugger proxy for an aggregating dictionary's key view.</summary>
internal sealed class AggregatingSortedDictionaryKeyCollectionDebugView<TKey, TValue, TOp>
    where TKey : notnull
    where TOp : struct, IMonoid<TValue>
{
    private readonly ICollection<TKey> _collection;

    public AggregatingSortedDictionaryKeyCollectionDebugView(AggregatingSortedDictionary<TKey, TValue, TOp>.KeyCollection collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public TKey[] Items => new DictionaryKeyCollectionDebugView<TKey, TValue>(_collection).Items;
}

/// <summary>Debugger proxy for an aggregating dictionary's value view.</summary>
internal sealed class AggregatingSortedDictionaryValueCollectionDebugView<TKey, TValue, TOp>
    where TKey : notnull
    where TOp : struct, IMonoid<TValue>
{
    private readonly ICollection<TValue> _collection;

    public AggregatingSortedDictionaryValueCollectionDebugView(AggregatingSortedDictionary<TKey, TValue, TOp>.ValueCollection collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        _collection = collection;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public TValue[] Items => new DictionaryValueCollectionDebugView<TKey, TValue>(_collection).Items;
}
