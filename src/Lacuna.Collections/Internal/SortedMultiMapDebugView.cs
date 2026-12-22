using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>Debugger proxy that shows a <see cref="SortedMultiMap{TKey, TValue}"/> as one entry per key.</summary>
internal sealed class SortedMultiMapDebugView<TKey, TValue>
{
    private readonly SortedMultiMap<TKey, TValue> _map;

    public SortedMultiMapDebugView(SortedMultiMap<TKey, TValue> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        _map = map;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public Group[] Groups => Array.ConvertAll(_map.ToGroupArray(), static pair => new Group(pair.Key, pair.Value));

    /// <summary>One key and its values.</summary>
    [DebuggerDisplay("{Key}: {Values.Length} value(s)")]
    internal sealed class Group(TKey key, TValue[] values)
    {
        public TKey Key { get; } = key;

        public TValue[] Values { get; } = values;
    }
}
