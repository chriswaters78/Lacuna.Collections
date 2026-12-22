namespace Lacuna.Collections.Samples;

/// <summary>A least-recently-used cache of user profiles.</summary>
/// <remarks>
/// The list keeps entries in recency order, most recent first, and the dictionary maps each key to its
/// node. A hit is one hash lookup and an O(1) <c>MoveFirst</c>; an eviction is an O(1) removal from the
/// end. <c>MoveFirst</c> relinks the node itself rather than copying the value into a new node, so the
/// dictionary entry stays valid and never has to be rewritten.
/// <see cref="LinkedList{T}"/> can do the same with <c>Remove(node)</c> then <c>AddFirst(node)</c>, so an
/// LRU alone is no reason to switch. DoublyLinkedList earns its place when nodes move in bulk: moving a
/// range or splicing a whole list in O(1), splitting a list, and rotating a circular one.
/// </remarks>
public static class DoublyLinkedListExample
{
    private sealed class LruCache<TKey, TValue>(int capacity) where TKey : notnull
    {
        private readonly Dictionary<TKey, DoublyLinkedListNode<(TKey Key, TValue Value)>> _nodes = [];
        private readonly DoublyLinkedList<(TKey Key, TValue Value)> _recency = new();

        public IEnumerable<TKey> KeysByRecency => _recency.Select(entry => entry.Key);

        public bool TryGet(TKey key, out TValue value)
        {
            if (_nodes.TryGetValue(key, out var node))
            {
                _recency.MoveFirst(node);   // O(1): now the most recently used
                value = node.Value.Value;
                return true;
            }

            value = default!;
            return false;
        }

        /// <summary>Adds an entry and returns the key it evicted, if any.</summary>
        public TKey? Add(TKey key, TValue value)
        {
            _nodes[key] = _recency.AddFirst((key, value));
            if (_recency.Count <= capacity) return default;

            DoublyLinkedListNode<(TKey Key, TValue Value)> oldest = _recency.Last!;
            _recency.Remove(oldest);         // O(1): the least recently used
            _nodes.Remove(oldest.Value.Key);
            return oldest.Value.Key;
        }
    }

    public static void Run(TextWriter output)
    {
        var profiles = new LruCache<string, string>(capacity: 3);

        foreach (string email in (string[])["alice@example.com", "bob@example.com", "alice@example.com",
                                            "carol@example.com", "dan@example.com", "bob@example.com"])
        {
            if (profiles.TryGet(email, out string? name))
            {
                output.WriteLine($"hit   {email,-18} -> {name}");
            }
            else
            {
                string loaded = $"{char.ToUpperInvariant(email[0])}{email[1..email.IndexOf('@')]} Example";
                string? evicted = profiles.Add(email, loaded);   // a real cache would load it from a database
                output.WriteLine($"miss  {email,-18} -> loaded {loaded}{(evicted is null ? "" : $", evicted {evicted}")}");
            }

            output.WriteLine($"      most recent first: {string.Join(", ", profiles.KeysByRecency)}");
        }
    }
}
