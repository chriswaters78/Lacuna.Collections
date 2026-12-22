using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a dictionary of string keys stored in a radix tree (a compressed trie), which adds prefix queries,
/// longest-prefix matching and approximate (edit-distance) search to the usual dictionary operations.
/// </summary>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <remarks>
/// <para>
/// Keys are compared ordinally, character by character, and the tree enumerates them in ordinal order
/// (<see cref="string.CompareOrdinal(string, string)"/>). Finding, adding or removing a key of length m takes
/// O(m) time however many keys are stored.
/// </para>
/// <para>
/// Prefix operations are where the structure earns its place: <see cref="CountPrefix"/>, <see cref="ContainsPrefix"/>
/// and <see cref="RemovePrefix"/> take O(p) for a prefix of length p, and <see cref="EnumeratePrefix"/> takes O(p) to
/// start and then yields the matching entries in order. <see cref="TryGetLongestPrefix"/> and
/// <see cref="EnumeratePrefixesOf"/> find the stored keys that are prefixes of a text, as routers and tokenizers need.
/// <see cref="FindWithinEditDistance"/> finds every key within a given Levenshtein distance of a word.
/// </para>
/// <para>
/// The tree keeps the key strings it is given and never copies them: edge labels are slices of stored keys, and
/// enumeration and matching return the stored instances. Lookups also accept a <see cref="ReadOnlySpan{T}"/> of
/// <see cref="char"/>, so a key can be found without allocating a string.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change that adds or removes a key, as
/// with <see cref="Dictionary{TKey, TValue}"/>.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(RadixTreeDebugView<>))]
public sealed partial class RadixTree<TValue> : IDictionary<string, TValue>, IReadOnlyDictionary<string, TValue>
{
    // Layout
    // ------
    // Every node except the root has a non-empty label; the labels on the path from the root spell a prefix, and a
    // node with a value (Key is not null) marks a stored key. Children are kept sorted by their label's first
    // character in two parallel arrays, so a step is one vectorized IndexOf over a few chars. A node without a value
    // has at least two children (except the root), so the tree stays compressed.
    //
    // A label is a slice (LabelSource, LabelStart, LabelLength) of a string whose first LabelStart + LabelLength
    // characters spell the path to the end of the node; LabelStart is therefore the node's depth. Because of that,
    // a node can be merged into its only child just by widening the child's slice, and splitting a label only
    // narrows slices; neither allocates a string.
    //
    // SubtreeCount is the number of keys at or below a node, which makes prefix counts and prefix removal O(p).

    private Node _root = Node.CreateRoot();
    private int _version;

    /// <summary>Scratch array for the path from the root during an update, reused to avoid allocating.</summary>
    private Node?[]? _path;

    private KeyCollection? _keys;
    private ValueCollection? _values;

    #region Constructors

    /// <summary>Initializes a new, empty tree.</summary>
    public RadixTree()
    {
    }

    /// <summary>Initializes a new tree that contains the entries of the specified collection.</summary>
    /// <param name="collection">The entries to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>, or contains a <see langword="null"/> key.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> contains a key more than once.</exception>
    public RadixTree(IEnumerable<KeyValuePair<string, TValue>> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        foreach (KeyValuePair<string, TValue> pair in collection)
        {
            Add(pair.Key, pair.Value);
        }
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of keys in the tree. O(1).</summary>
    public int Count => _root.SubtreeCount;

    /// <summary>Gets or sets the value for a key. O(m) for a key of length m.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The value for <paramref name="key"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">The getter was called and <paramref name="key"/> is not in the tree.</exception>
    /// <remarks>Setting the value of a key that is already present keeps the stored key instance, as <see cref="Dictionary{TKey, TValue}"/> does.</remarks>
    public TValue this[string key]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(key);
            Node? node = FindExact(key);
            if (node is null)
            {
                ThrowHelper.ThrowKeyNotFound(key);
            }

            return node.Value;
        }
        set => Insert(key, value, InsertBehavior.Overwrite);
    }

    /// <summary>Gets the keys, in ordinal order.</summary>
    public KeyCollection Keys => _keys ??= new KeyCollection(this);

    /// <summary>Gets the values, in the ordinal order of their keys.</summary>
    public ValueCollection Values => _values ??= new ValueCollection(this);

    ICollection<string> IDictionary<string, TValue>.Keys => Keys;

    ICollection<TValue> IDictionary<string, TValue>.Values => Values;

    IEnumerable<string> IReadOnlyDictionary<string, TValue>.Keys => Keys;

    IEnumerable<TValue> IReadOnlyDictionary<string, TValue>.Values => Values;

    bool ICollection<KeyValuePair<string, TValue>>.IsReadOnly => false;

    #endregion

    #region Adding

    /// <summary>Adds a key and its value. O(m) for a key of length m.</summary>
    /// <param name="key">The key to add.</param>
    /// <param name="value">The value for the key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> is already in the tree.</exception>
    public void Add(string key, TValue value) => Insert(key, value, InsertBehavior.ThrowOnExisting);

    /// <summary>Adds a key and its value if the key is not already present. O(m) for a key of length m.</summary>
    /// <param name="key">The key to add.</param>
    /// <param name="value">The value for the key.</param>
    /// <returns><see langword="true"/> if the key was added; <see langword="false"/> if it was already present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryAdd(string key, TValue value) => Insert(key, value, InsertBehavior.None);

    void ICollection<KeyValuePair<string, TValue>>.Add(KeyValuePair<string, TValue> item) => Add(item.Key, item.Value);

    #endregion

    #region Lookup

    /// <summary>Gets the value for a key. O(m) for a key of length m.</summary>
    /// <param name="key">The key to find.</param>
    /// <param name="value">The value for <paramref name="key"/>, or the default value if it is not in the tree.</param>
    /// <returns><see langword="true"/> if the key was found; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out TValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return TryGetValue(key.AsSpan(), out value);
    }

    /// <summary>Gets the value for a key given as characters, without allocating a string. O(m) for a key of length m.</summary>
    /// <param name="key">The key to find.</param>
    /// <param name="value">The value for <paramref name="key"/>, or the default value if it is not in the tree.</param>
    /// <returns><see langword="true"/> if the key was found; otherwise <see langword="false"/>.</returns>
    public bool TryGetValue(ReadOnlySpan<char> key, [MaybeNullWhen(false)] out TValue value)
    {
        Node? node = FindExact(key);
        if (node is null)
        {
            value = default;
            return false;
        }

        value = node.Value;
        return true;
    }

    /// <summary>Gets the stored key instance and value for a key given as characters. O(m) for a key of length m.</summary>
    /// <param name="key">The key to find.</param>
    /// <param name="actualKey">The stored key string, or <see langword="null"/> if the key is not in the tree.</param>
    /// <param name="value">The value for the key, or the default value if it is not in the tree.</param>
    /// <returns><see langword="true"/> if the key was found; otherwise <see langword="false"/>.</returns>
    /// <remarks>Useful for interning: look a key up from a span and reuse the stored string instead of allocating one.</remarks>
    public bool TryGetValue(ReadOnlySpan<char> key, [NotNullWhen(true)] out string? actualKey, [MaybeNullWhen(false)] out TValue value)
    {
        Node? node = FindExact(key);
        if (node is null)
        {
            actualKey = null;
            value = default;
            return false;
        }

        actualKey = node.Key!;
        value = node.Value;
        return true;
    }

    /// <summary>Determines whether the tree contains a key. O(m) for a key of length m.</summary>
    /// <param name="key">The key to find.</param>
    /// <returns><see langword="true"/> if the key is in the tree; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool ContainsKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return FindExact(key) is not null;
    }

    /// <summary>Determines whether the tree contains a key given as characters. O(m) for a key of length m.</summary>
    /// <param name="key">The key to find.</param>
    /// <returns><see langword="true"/> if the key is in the tree; otherwise <see langword="false"/>.</returns>
    public bool ContainsKey(ReadOnlySpan<char> key) => FindExact(key) is not null;

    bool ICollection<KeyValuePair<string, TValue>>.Contains(KeyValuePair<string, TValue> item)
    {
        ArgumentNullException.ThrowIfNull(item.Key, "key");
        Node? node = FindExact(item.Key);
        return node is not null && EqualityComparer<TValue>.Default.Equals(node.Value, item.Value);
    }

    #endregion

    #region Removing

    /// <summary>Removes a key and its value. O(m) for a key of length m.</summary>
    /// <param name="key">The key to remove.</param>
    /// <returns><see langword="true"/> if the key was removed; <see langword="false"/> if it was not in the tree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool Remove(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return RemoveCore(key, out _);
    }

    /// <summary>Removes a key and returns its value. O(m) for a key of length m.</summary>
    /// <param name="key">The key to remove.</param>
    /// <param name="value">The removed value, or the default value if the key was not in the tree.</param>
    /// <returns><see langword="true"/> if the key was removed; <see langword="false"/> if it was not in the tree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public bool Remove(string key, [MaybeNullWhen(false)] out TValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return RemoveCore(key, out value);
    }

    /// <summary>Removes a key given as characters. O(m) for a key of length m.</summary>
    /// <param name="key">The key to remove.</param>
    /// <returns><see langword="true"/> if the key was removed; <see langword="false"/> if it was not in the tree.</returns>
    public bool Remove(ReadOnlySpan<char> key) => RemoveCore(key, out _);

    bool ICollection<KeyValuePair<string, TValue>>.Remove(KeyValuePair<string, TValue> item)
    {
        ArgumentNullException.ThrowIfNull(item.Key, "key");
        Node? node = FindExact(item.Key);
        return node is not null
            && EqualityComparer<TValue>.Default.Equals(node.Value, item.Value)
            && RemoveCore(item.Key, out _);
    }

    /// <summary>Removes every key. O(1).</summary>
    public void Clear()
    {
        _root = Node.CreateRoot();
        _version++;
    }

    #endregion

    #region Prefix queries

    /// <summary>Returns the number of keys that start with a prefix. O(p) for a prefix of length p.</summary>
    /// <param name="prefix">The prefix. An empty prefix matches every key.</param>
    /// <returns>The number of keys that start with <paramref name="prefix"/>, including <paramref name="prefix"/> itself if it is a key.</returns>
    public int CountPrefix(ReadOnlySpan<char> prefix) => FindPrefix(prefix)?.SubtreeCount ?? 0;

    /// <summary>Determines whether any key starts with a prefix. O(p) for a prefix of length p.</summary>
    /// <param name="prefix">The prefix. An empty prefix matches every key.</param>
    /// <returns><see langword="true"/> if at least one key starts with <paramref name="prefix"/>; otherwise <see langword="false"/>.</returns>
    public bool ContainsPrefix(ReadOnlySpan<char> prefix) => CountPrefix(prefix) > 0;

    /// <summary>Removes every key that starts with a prefix. O(p) for a prefix of length p.</summary>
    /// <param name="prefix">The prefix. An empty prefix removes every key.</param>
    /// <returns>The number of keys removed.</returns>
    /// <remarks>The matching keys are detached as one subtree, so the cost does not depend on how many are removed.</remarks>
    public int RemovePrefix(ReadOnlySpan<char> prefix)
    {
        Node?[] path = RentPath();
        int depth = 0;
        Node node = _root;
        int i = 0;
        try
        {
            path = Push(path, ref depth, node);
            while (i < prefix.Length)
            {
                int index = node.IndexOfChild(prefix[i]);
                if (index < 0)
                {
                    return 0;
                }

                Node child = node.Children![index];
                ReadOnlySpan<char> label = child.Label;
                ReadOnlySpan<char> rest = prefix[i..];
                if (rest.Length < label.Length ? !label.StartsWith(rest) : !rest.StartsWith(label))
                {
                    return 0;
                }

                node = child;
                i += label.Length;
                path = Push(path, ref depth, node);
            }

            if (node == _root)
            {
                int all = Count;
                if (all > 0)
                {
                    Clear();
                }

                return all;
            }

            int removed = node.SubtreeCount;
            Node parent = path[depth - 2]!;
            parent.RemoveChildAt(parent.IndexOfChild(node.FirstChar));
            for (int d = 0; d < depth - 1; d++)
            {
                path[d]!.SubtreeCount -= removed;
            }

            if (parent != _root && parent.Key is null && parent.ChildCount == 1)
            {
                MergeWithOnlyChild(path[depth - 3]!, parent);
            }

            _version++;
            return removed;
        }
        finally
        {
            Array.Clear(path, 0, depth);
        }
    }

    /// <summary>
    /// Finds the longest key that is a prefix of a text. O(t) for a text of length t (at most the length of the
    /// longest key is examined).
    /// </summary>
    /// <param name="text">The text to match the start of.</param>
    /// <param name="key">The longest stored key that <paramref name="text"/> starts with, or <see langword="null"/> if there is none.</param>
    /// <param name="value">The value for that key, or the default value if there is none.</param>
    /// <returns><see langword="true"/> if some key is a prefix of <paramref name="text"/>; otherwise <see langword="false"/>.</returns>
    /// <remarks>An empty key, if stored, is a prefix of every text. <paramref name="key"/> is the stored instance, so <c>key.Length</c> gives the match length without allocating.</remarks>
    public bool TryGetLongestPrefix(ReadOnlySpan<char> text, [NotNullWhen(true)] out string? key, [MaybeNullWhen(false)] out TValue value)
    {
        Node node = _root;
        Node? best = node.Key is null ? null : node;
        int i = 0;
        while (i < text.Length)
        {
            int index = node.IndexOfChild(text[i]);
            if (index < 0)
            {
                break;
            }

            Node child = node.Children![index];
            ReadOnlySpan<char> label = child.Label;
            if (!text[i..].StartsWith(label))
            {
                break;
            }

            node = child;
            i += label.Length;
            if (node.Key is not null)
            {
                best = node;
            }
        }

        if (best is null)
        {
            key = null;
            value = default;
            return false;
        }

        key = best.Key!;
        value = best.Value;
        return true;
    }

    #endregion

    #region Copying

    void ICollection<KeyValuePair<string, TValue>>.CopyTo(KeyValuePair<string, TValue>[] array, int arrayIndex)
    {
        CollectionHelpers.ValidateCopyToArguments(Count, array, arrayIndex);
        foreach (KeyValuePair<string, TValue> pair in this)
        {
            array[arrayIndex++] = pair;
        }
    }

    #endregion

    #region Core algorithms

    private enum InsertBehavior
    {
        None,
        Overwrite,
        ThrowOnExisting,
    }

    /// <summary>Returns the node that holds exactly <paramref name="key"/>, or <see langword="null"/>.</summary>
    private Node? FindExact(ReadOnlySpan<char> key)
    {
        Node node = _root;
        int i = 0;
        while (i < key.Length)
        {
            int index = node.IndexOfChild(key[i]);
            if (index < 0)
            {
                return null;
            }

            node = node.Children![index];
            ReadOnlySpan<char> label = node.Label;
            if (!key[i..].StartsWith(label))
            {
                return null;
            }

            i += label.Length;
        }

        return node.Key is null ? null : node;
    }

    /// <summary>Returns the highest node whose subtree holds exactly the keys that start with <paramref name="prefix"/>, or <see langword="null"/>.</summary>
    private Node? FindPrefix(ReadOnlySpan<char> prefix)
    {
        Node node = _root;
        int i = 0;
        while (i < prefix.Length)
        {
            int index = node.IndexOfChild(prefix[i]);
            if (index < 0)
            {
                return null;
            }

            node = node.Children![index];
            ReadOnlySpan<char> label = node.Label;
            ReadOnlySpan<char> rest = prefix[i..];
            if (rest.Length <= label.Length)
            {
                return label.StartsWith(rest) ? node : null;
            }

            if (!rest.StartsWith(label))
            {
                return null;
            }

            i += label.Length;
        }

        return node.SubtreeCount == 0 ? null : node;
    }

    /// <returns><see langword="true"/> if a new key was added.</returns>
    private bool Insert(string key, TValue value, InsertBehavior behavior)
    {
        ArgumentNullException.ThrowIfNull(key);

        Node?[] path = RentPath();
        int depth = 0;
        try
        {
            Node node = _root;
            int i = 0;
            while (true)
            {
                path = Push(path, ref depth, node);
                if (i == key.Length)
                {
                    if (node.Key is not null)
                    {
                        if (behavior == InsertBehavior.Overwrite)
                        {
                            node.Value = value;
                            return false;
                        }

                        if (behavior == InsertBehavior.ThrowOnExisting)
                        {
                            ThrowHelper.ThrowDuplicateKey(key);
                        }

                        return false;
                    }

                    node.Key = key;
                    node.Value = value;
                    break;
                }

                int index = node.IndexOfChild(key[i]);
                if (index < 0)
                {
                    node.InsertChild(new Node(key, i, key.Length - i) { Key = key, Value = value, SubtreeCount = 1 });
                    break;
                }

                Node child = node.Children![index];
                int common = child.Label.CommonPrefixLength(key.AsSpan(i));
                if (common < child.LabelLength)
                {
                    // The key leaves (or ends inside) the child's label: split the label at that point.
                    var middle = new Node(child.LabelSource, child.LabelStart, common) { SubtreeCount = child.SubtreeCount };
                    child.LabelStart += common;
                    child.LabelLength -= common;
                    middle.InsertChild(child);
                    node.Children[index] = middle;
                    child = middle;
                }

                node = child;
                i += common;
            }

            for (int d = 0; d < depth; d++)
            {
                path[d]!.SubtreeCount++;
            }

            _version++;
            return true;
        }
        finally
        {
            Array.Clear(path, 0, depth);
        }
    }

    private bool RemoveCore(ReadOnlySpan<char> key, [MaybeNullWhen(false)] out TValue value)
    {
        Node?[] path = RentPath();
        int depth = 0;
        try
        {
            Node node = _root;
            int i = 0;
            path = Push(path, ref depth, node);
            while (i < key.Length)
            {
                int index = node.IndexOfChild(key[i]);
                if (index < 0)
                {
                    value = default;
                    return false;
                }

                node = node.Children![index];
                ReadOnlySpan<char> label = node.Label;
                if (!key[i..].StartsWith(label))
                {
                    value = default;
                    return false;
                }

                i += label.Length;
                path = Push(path, ref depth, node);
            }

            if (node.Key is null)
            {
                value = default;
                return false;
            }

            value = node.Value;
            node.Key = null;
            node.Value = default!;
            for (int d = 0; d < depth; d++)
            {
                path[d]!.SubtreeCount--;
            }

            if (node != _root)
            {
                Node parent = path[depth - 2]!;
                if (node.ChildCount == 0)
                {
                    parent.RemoveChildAt(parent.IndexOfChild(node.FirstChar));
                    if (parent != _root && parent.Key is null && parent.ChildCount == 1)
                    {
                        MergeWithOnlyChild(path[depth - 3]!, parent);
                    }
                }
                else if (node.ChildCount == 1)
                {
                    MergeWithOnlyChild(parent, node);
                }
            }

            _version++;
            return true;
        }
        finally
        {
            Array.Clear(path, 0, depth);
        }
    }

    /// <summary>Replaces <paramref name="node"/>, which has no value and one child, by that child with a combined label.</summary>
    private static void MergeWithOnlyChild(Node parent, Node node)
    {
        Debug.Assert(node.Key is null && node.ChildCount == 1);
        Node child = node.Children![0];

        // The child's label source spells the whole path down to the child, so widening its slice backwards
        // covers the node's label too.
        child.LabelLength += node.LabelLength;
        child.LabelStart = node.LabelStart;
        parent.Children![parent.IndexOfChild(node.FirstChar)] = child;
    }

    private Node?[] RentPath() => _path ??= new Node?[16];

    private Node?[] Push(Node?[] path, ref int depth, Node node)
    {
        if (depth == path.Length)
        {
            Array.Resize(ref path, path.Length * 2);
            _path = path;
        }

        path[depth++] = node;
        return path;
    }

    #endregion

    /// <summary>A node of the tree. See the layout notes at the top of the class.</summary>
    internal sealed class Node
    {
        internal string LabelSource;
        internal int LabelStart;
        internal int LabelLength;
        internal char[]? ChildChars;
        internal Node[]? Children;
        internal int ChildCount;
        internal int SubtreeCount;

        /// <summary>The stored key, if this node marks one; otherwise <see langword="null"/>.</summary>
        internal string? Key;
        internal TValue Value = default!;

        internal Node(string labelSource, int labelStart, int labelLength)
        {
            LabelSource = labelSource;
            LabelStart = labelStart;
            LabelLength = labelLength;
        }

        internal static Node CreateRoot() => new(string.Empty, 0, 0);

        internal ReadOnlySpan<char> Label => LabelSource.AsSpan(LabelStart, LabelLength);

        internal char FirstChar => LabelSource[LabelStart];

        /// <summary>The number of characters from the root to the end of this node's label.</summary>
        internal int Depth => LabelStart + LabelLength;

        internal int IndexOfChild(char c) => ChildCount == 0 ? -1 : ChildChars.AsSpan(0, ChildCount).IndexOf(c);

        internal void InsertChild(Node child)
        {
            char c = child.FirstChar;
            int index = ChildCount == 0 ? ~0 : ChildChars.AsSpan(0, ChildCount).BinarySearch(c);
            Debug.Assert(index < 0, "A child with this first character already exists.");
            index = ~index;

            if (Children is null)
            {
                ChildChars = new char[2];
                Children = new Node[2];
            }
            else if (ChildCount == Children.Length)
            {
                Array.Resize(ref ChildChars, ChildCount * 2);
                Array.Resize(ref Children, ChildCount * 2);
            }

            Array.Copy(ChildChars!, index, ChildChars!, index + 1, ChildCount - index);
            Array.Copy(Children, index, Children, index + 1, ChildCount - index);
            ChildChars![index] = c;
            Children[index] = child;
            ChildCount++;
        }

        internal void RemoveChildAt(int index)
        {
            ChildCount--;
            Array.Copy(ChildChars!, index + 1, ChildChars!, index, ChildCount - index);
            Array.Copy(Children!, index + 1, Children!, index, ChildCount - index);
            Children![ChildCount] = null!;
            if (ChildCount == 0)
            {
                ChildChars = null;
                Children = null;
            }
        }
    }
}
