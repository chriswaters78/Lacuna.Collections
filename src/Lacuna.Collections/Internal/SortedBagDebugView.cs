using System.Diagnostics;

namespace Lacuna.Collections.Internal;

/// <summary>Debugger proxy that shows a <see cref="SortedBag{T}"/>'s distinct values and their counts as rows.</summary>
internal sealed class SortedBagDebugView<T>
    where T : notnull
{
    private readonly SortedBag<T> _bag;

    public SortedBagDebugView(SortedBag<T> bag)
    {
        ArgumentNullException.ThrowIfNull(bag);
        _bag = bag;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
    public DebugViewDictionaryItem<T, long>[] Items
    {
        get
        {
            var items = new DebugViewDictionaryItem<T, long>[_bag.Count];
            int i = 0;
            foreach (KeyValuePair<T, long> entry in _bag)
            {
                items[i++] = new DebugViewDictionaryItem<T, long>(entry);
            }

            return items;
        }
    }
}
