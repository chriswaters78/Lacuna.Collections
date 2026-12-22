using System.Collections;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class RadixTree<TValue>
{
    /// <summary>Returns an enumerator that iterates through the entries in ordinal order of their keys.</summary>
    /// <returns>An <see cref="Enumerator"/> for the tree.</returns>
    public Enumerator GetEnumerator() => new(this, _root.SubtreeCount == 0 ? null : _root, _version);

    IEnumerator<KeyValuePair<string, TValue>> IEnumerable<KeyValuePair<string, TValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the entries whose keys start with a prefix, in ordinal order of their keys.</summary>
    /// <param name="prefix">The prefix. An empty prefix matches every key.</param>
    /// <returns>An enumerable over the matching entries. Each step is O(1) amortized.</returns>
    /// <remarks>
    /// Finding the first entry is O(p) for a prefix of length p. The range is fixed when this method is called;
    /// enumerating it after a key has been added or removed throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public PrefixEnumerable EnumeratePrefix(ReadOnlySpan<char> prefix) => new(this, FindPrefix(prefix), _version);

    /// <summary>Returns the entries whose keys are prefixes of a text, shortest first.</summary>
    /// <param name="text">The text to match the start of.</param>
    /// <returns>An enumerator over the matching entries; use it with <see langword="foreach"/>.</returns>
    /// <remarks>
    /// The whole walk is O(t) for a text of length t. The result is a <see langword="ref"/> struct, because it reads
    /// <paramref name="text"/> as it goes, so it cannot be stored or used with LINQ.
    /// </remarks>
    public PrefixesOfEnumerator EnumeratePrefixesOf(ReadOnlySpan<char> text) => new(this, text);

    /// <summary>
    /// An enumerable over the entries whose keys start with a prefix, returned by <see cref="EnumeratePrefix"/>. It is
    /// not a live view: enumerating it after a key has been added or removed throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public readonly struct PrefixEnumerable : IEnumerable<KeyValuePair<string, TValue>>
    {
        private readonly RadixTree<TValue> _tree;
        private readonly Node? _start;
        private readonly int _version;

        internal PrefixEnumerable(RadixTree<TValue> tree, Node? start, int version)
        {
            _tree = tree;
            _start = start;
            _version = version;
        }

        /// <summary>Returns an enumerator over the matching entries.</summary>
        /// <returns>An <see cref="Enumerator"/>.</returns>
        public Enumerator GetEnumerator() => new(_tree, _start, _version);

        IEnumerator<KeyValuePair<string, TValue>> IEnumerable<KeyValuePair<string, TValue>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Enumerates the entries of a <see cref="RadixTree{TValue}"/>, or of one prefix, in ordinal order of their keys.</summary>
    /// <remarks>The enumerator allocates one small stack the first time it moves; copies of a started enumerator share it.</remarks>
    public struct Enumerator : IEnumerator<KeyValuePair<string, TValue>>
    {
        private readonly RadixTree<TValue> _tree;
        private readonly Node? _start;
        private readonly int _version;
        private Node[]? _stack;
        private int _stackCount;
        private bool _started;
        private KeyValuePair<string, TValue> _current;

        internal Enumerator(RadixTree<TValue> tree, Node? start, int version)
        {
            _tree = tree;
            _start = start;
            _version = version;
            _stack = null;
            _stackCount = 0;
            _started = false;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<string, TValue> Current => _current;

        readonly object IEnumerator.Current => _current;

        /// <summary>Advances the enumerator to the next entry.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">A key was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (!_started)
            {
                _started = true;
                if (_start is not null)
                {
                    _stack = new Node[16];
                    _stack[0] = _start;
                    _stackCount = 1;
                }
            }

            // Pre-order walk: a node's own key comes before its children's, and children are pushed in reverse
            // so the smallest first character is visited first. That is ordinal order.
            while (_stackCount > 0)
            {
                Node node = _stack![--_stackCount];
                _stack[_stackCount] = null!;
                int children = node.ChildCount;
                if (children > 0)
                {
                    if (_stack.Length - _stackCount < children)
                    {
                        Array.Resize(ref _stack, Math.Max(_stack.Length * 2, _stackCount + children));
                    }

                    Node[] nodes = node.Children!;
                    for (int c = children - 1; c >= 0; c--)
                    {
                        _stack[_stackCount++] = nodes[c];
                    }
                }

                if (node.Key is not null)
                {
                    _current = new KeyValuePair<string, TValue>(node.Key, node.Value);
                    return true;
                }
            }

            _current = default;
            return false;
        }

        void IEnumerator.Reset()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            _stack = null;
            _stackCount = 0;
            _started = false;
            _current = default;
        }

        /// <summary>Releases resources used by the enumerator. Does nothing.</summary>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>
    /// Enumerates the entries whose keys are prefixes of a text, shortest first. Returned by <see cref="EnumeratePrefixesOf"/>;
    /// use it with <see langword="foreach"/>.
    /// </summary>
    public ref struct PrefixesOfEnumerator
    {
        private readonly RadixTree<TValue> _tree;
        private readonly ReadOnlySpan<char> _text;
        private readonly int _version;
        private Node? _node;
        private int _position;
        private bool _started;
        private KeyValuePair<string, TValue> _current;

        internal PrefixesOfEnumerator(RadixTree<TValue> tree, ReadOnlySpan<char> text)
        {
            _tree = tree;
            _text = text;
            _version = tree._version;
            _node = tree._root;
            _position = 0;
            _started = false;
            _current = default;
        }

        /// <summary>Gets the entry at the current position of the enumerator.</summary>
        public readonly KeyValuePair<string, TValue> Current => _current;

        /// <summary>Returns this enumerator, so that it can be used with <see langword="foreach"/>.</summary>
        /// <returns>This enumerator.</returns>
        public readonly PrefixesOfEnumerator GetEnumerator() => this;

        /// <summary>Advances to the next key that is a prefix of the text.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to an entry; <see langword="false"/> if there are no more.</returns>
        /// <exception cref="InvalidOperationException">A key was added or removed after the enumerator was created.</exception>
        public bool MoveNext()
        {
            if (_version != _tree._version)
            {
                ThrowHelper.ThrowVersionChanged();
            }

            if (!_started)
            {
                _started = true;
                if (_node!.Key is not null)
                {
                    _current = new KeyValuePair<string, TValue>(_node.Key, _node.Value);
                    return true;
                }
            }

            while (_node is not null && _position < _text.Length)
            {
                int index = _node.IndexOfChild(_text[_position]);
                if (index < 0)
                {
                    break;
                }

                Node child = _node.Children![index];
                ReadOnlySpan<char> label = child.Label;
                if (!_text[_position..].StartsWith(label))
                {
                    break;
                }

                _node = child;
                _position += label.Length;
                if (child.Key is not null)
                {
                    _current = new KeyValuePair<string, TValue>(child.Key, child.Value);
                    return true;
                }
            }

            _node = null;
            _current = default;
            return false;
        }
    }
}
