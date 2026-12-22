using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// Represents a doubly linked list that can be circular, and whose nodes can be moved, spliced and
/// split between lists in place, without copying.
/// </summary>
/// <typeparam name="T">The type of elements in the list.</typeparam>
/// <remarks>
/// <para>
/// The API follows <see cref="LinkedList{T}"/> (<c>AddFirst</c>, <c>AddAfter</c>, <c>Find</c>,
/// <c>Remove</c> and so on), and adds the operations that make linked lists worth using:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Moving nodes.</b> <c>MoveFirst</c>, <c>MoveLast</c>, <c>MoveBefore</c> and <c>MoveAfter</c> relink a node,
/// or a range of nodes, from this list or any other. The nodes keep their identity.
/// </description></item>
/// <item><description>
/// <b>Splicing.</b> <c>SpliceFirst</c>, <c>SpliceLast</c>, <c>SpliceBefore</c> and <c>SpliceAfter</c> move
/// every node of another list into this one in O(1). <see cref="SplitAfter"/> does the reverse.
/// </description></item>
/// <item><description>
/// <b>Circular lists.</b> When <see cref="IsCircular"/> is <see langword="true"/>, <see cref="DoublyLinkedListNode{T}.Next"/>
/// and <see cref="DoublyLinkedListNode{T}.Previous"/> wrap around instead of returning <see langword="null"/>.
/// <see cref="Rotate"/> and <see cref="RotateTo"/> choose which node is <see cref="First"/>. A range of nodes
/// (for moving or reversing) always runs from its first node towards <see cref="Last"/>; to use a range that
/// wraps past the end, rotate the list first.
/// </description></item>
/// <item><description>
/// <b>In-place algorithms.</b> <see cref="Reverse()"/>, <see cref="Sort()"/> (stable), <see cref="Merge(DoublyLinkedList{T})"/>,
/// <see cref="Swap"/> and <see cref="RemoveAll"/> rearrange nodes rather than values.
/// </description></item>
/// </list>
/// <para>
/// Every node knows its list, so passing a node that belongs elsewhere throws, as it does with
/// <see cref="LinkedList{T}"/>. Ownership is tracked with a union-find structure, which is what lets a
/// whole list be spliced in O(1) while its nodes still report the right <see cref="DoublyLinkedListNode{T}.List"/>.
/// </para>
/// <para>
/// Instance members are not thread safe. Enumerators are invalidated by any change to the list's
/// nodes or their order, as with the other generic collections. Setting <see cref="IsCircular"/>
/// does not invalidate them.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class DoublyLinkedList<T> : ICollection<T>, IReadOnlyCollection<T>, ICollection
{
    // Layout
    // ------
    // The nodes form a ring through _sentinel: _sentinel._next is First and _sentinel._prev is Last, and
    // an empty list is the sentinel linked to itself. The sentinel's kind records IsCircular.
    //
    // Ownership
    // ---------
    // Each node points to an Owner token, and the tokens form a union-find forest. A node belongs to the
    // list named by the root of its token's tree; _owner is always this list's root. Splicing a whole list
    // unions the two roots (O(1)) instead of visiting every node. Path halving and union by rank keep
    // lookups close to O(1). Mutating members compress paths; the read-only Node.List getter does not, so
    // concurrent readers never write.

    private readonly DoublyLinkedListNode<T> _sentinel;
    private Owner _owner;
    private int _count;
    private int _version;

    #region Constructors

    /// <summary>Initializes a new, empty list that is not circular.</summary>
    public DoublyLinkedList()
    {
        _sentinel = new DoublyLinkedListNode<T>(LinkedNodeKind.Sentinel);
        _owner = new Owner(this);
    }

    /// <summary>Initializes a new list, not circular, that contains the elements of the specified collection in order.</summary>
    /// <param name="collection">The elements to copy into the new list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public DoublyLinkedList(IEnumerable<T> collection)
        : this()
    {
        ArgumentNullException.ThrowIfNull(collection);
        foreach (T item in collection)
        {
            AddLast(item);
        }
    }

    #endregion

    #region Properties

    /// <summary>Gets the number of elements in the list. O(1).</summary>
    public int Count => _count;

    /// <summary>Gets the first node, or <see langword="null"/> if the list is empty.</summary>
    /// <remarks>In a circular list this is the node the list is currently rotated to.</remarks>
    public DoublyLinkedListNode<T>? First => _count == 0 ? null : _sentinel._next;

    /// <summary>Gets the last node, or <see langword="null"/> if the list is empty.</summary>
    /// <remarks>In a circular list this is the node before <see cref="First"/>.</remarks>
    public DoublyLinkedListNode<T>? Last => _count == 0 ? null : _sentinel._prev;

    /// <summary>Gets or sets a value that indicates whether the ends of the list wrap around.</summary>
    /// <value>
    /// <see langword="true"/> if the last node's <see cref="DoublyLinkedListNode{T}.Next"/> is the first node and
    /// the first node's <see cref="DoublyLinkedListNode{T}.Previous"/> is the last node; <see langword="false"/>
    /// (the default) if they are <see langword="null"/>.
    /// </value>
    /// <remarks>
    /// Changing this is O(1) and does not reorder the list. Enumerating the list visits each element once,
    /// from <see cref="First"/> to <see cref="Last"/>, either way.
    /// </remarks>
    public bool IsCircular
    {
        get => _sentinel._kind == LinkedNodeKind.CircularSentinel;
        set => _sentinel._kind = value ? LinkedNodeKind.CircularSentinel : LinkedNodeKind.Sentinel;
    }

    bool ICollection<T>.IsReadOnly => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    #endregion

    #region Adding

    /// <summary>Adds a new node holding the specified value at the start of the list. O(1).</summary>
    /// <param name="value">The value to add.</param>
    /// <returns>The new node.</returns>
    public DoublyLinkedListNode<T> AddFirst(T value)
    {
        var node = new DoublyLinkedListNode<T>(value);
        Insert(_sentinel._next!, node);
        return node;
    }

    /// <summary>Adds a node that is not in any list at the start of the list. O(1).</summary>
    /// <param name="node">The node to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> already belongs to a list. Use <see cref="MoveFirst(DoublyLinkedListNode{T})"/> to move it.</exception>
    public void AddFirst(DoublyLinkedListNode<T> node)
    {
        ValidateDetached(node, nameof(node));
        Insert(_sentinel._next!, node);
    }

    /// <summary>Adds a new node holding the specified value at the end of the list. O(1).</summary>
    /// <param name="value">The value to add.</param>
    /// <returns>The new node.</returns>
    public DoublyLinkedListNode<T> AddLast(T value)
    {
        var node = new DoublyLinkedListNode<T>(value);
        Insert(_sentinel, node);
        return node;
    }

    /// <summary>Adds a node that is not in any list at the end of the list. O(1).</summary>
    /// <param name="node">The node to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> already belongs to a list. Use <see cref="MoveLast(DoublyLinkedListNode{T})"/> to move it.</exception>
    public void AddLast(DoublyLinkedListNode<T> node)
    {
        ValidateDetached(node, nameof(node));
        Insert(_sentinel, node);
    }

    /// <summary>Adds a new node holding the specified value before an existing node. O(1).</summary>
    /// <param name="node">The node to add before.</param>
    /// <param name="value">The value to add.</param>
    /// <returns>The new node.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public DoublyLinkedListNode<T> AddBefore(DoublyLinkedListNode<T> node, T value)
    {
        ValidateOwned(node, nameof(node));
        var newNode = new DoublyLinkedListNode<T>(value);
        Insert(node, newNode);
        return newNode;
    }

    /// <summary>Adds a node that is not in any list before an existing node. O(1).</summary>
    /// <param name="node">The node to add before.</param>
    /// <param name="newNode">The node to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> or <paramref name="newNode"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="node"/> does not belong to this list, or <paramref name="newNode"/> already belongs to a list.
    /// </exception>
    public void AddBefore(DoublyLinkedListNode<T> node, DoublyLinkedListNode<T> newNode)
    {
        ValidateOwned(node, nameof(node));
        ValidateDetached(newNode, nameof(newNode));
        Insert(node, newNode);
    }

    /// <summary>Adds a new node holding the specified value after an existing node. O(1).</summary>
    /// <param name="node">The node to add after.</param>
    /// <param name="value">The value to add.</param>
    /// <returns>The new node.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public DoublyLinkedListNode<T> AddAfter(DoublyLinkedListNode<T> node, T value)
    {
        ValidateOwned(node, nameof(node));
        var newNode = new DoublyLinkedListNode<T>(value);
        Insert(node._next!, newNode);
        return newNode;
    }

    /// <summary>Adds a node that is not in any list after an existing node. O(1).</summary>
    /// <param name="node">The node to add after.</param>
    /// <param name="newNode">The node to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> or <paramref name="newNode"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="node"/> does not belong to this list, or <paramref name="newNode"/> already belongs to a list.
    /// </exception>
    public void AddAfter(DoublyLinkedListNode<T> node, DoublyLinkedListNode<T> newNode)
    {
        ValidateOwned(node, nameof(node));
        ValidateDetached(newNode, nameof(newNode));
        Insert(node._next!, newNode);
    }

    void ICollection<T>.Add(T item) => AddLast(item);

    #endregion

    #region Removing

    /// <summary>Removes the first node whose value equals the specified value. O(n).</summary>
    /// <param name="value">The value to remove.</param>
    /// <returns><see langword="true"/> if a node was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(T value)
    {
        DoublyLinkedListNode<T>? node = Find(value);
        if (node is null)
        {
            return false;
        }

        Detach(node);
        return true;
    }

    /// <summary>Removes the specified node from the list. O(1).</summary>
    /// <param name="node">The node to remove. Afterwards it is not in any list and can be added to one again.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public void Remove(DoublyLinkedListNode<T> node)
    {
        ValidateOwned(node, nameof(node));
        Detach(node);
    }

    /// <summary>Removes the first node. O(1).</summary>
    /// <exception cref="InvalidOperationException">The list is empty.</exception>
    public void RemoveFirst()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyList();
        }

        Detach(_sentinel._next!);
    }

    /// <summary>Removes the last node. O(1).</summary>
    /// <exception cref="InvalidOperationException">The list is empty.</exception>
    public void RemoveLast()
    {
        if (_count == 0)
        {
            ThrowHelper.ThrowEmptyList();
        }

        Detach(_sentinel._prev!);
    }

    /// <summary>Removes the first node, if there is one, and returns its value. O(1).</summary>
    /// <param name="value">The value of the removed node, or the default value if the list is empty.</param>
    /// <returns><see langword="true"/> if a node was removed; <see langword="false"/> if the list is empty.</returns>
    public bool TryRemoveFirst([MaybeNullWhen(false)] out T value)
    {
        if (_count == 0)
        {
            value = default;
            return false;
        }

        DoublyLinkedListNode<T> node = _sentinel._next!;
        value = node._value;
        Detach(node);
        return true;
    }

    /// <summary>Removes the last node, if there is one, and returns its value. O(1).</summary>
    /// <param name="value">The value of the removed node, or the default value if the list is empty.</param>
    /// <returns><see langword="true"/> if a node was removed; <see langword="false"/> if the list is empty.</returns>
    public bool TryRemoveLast([MaybeNullWhen(false)] out T value)
    {
        if (_count == 0)
        {
            value = default;
            return false;
        }

        DoublyLinkedListNode<T> node = _sentinel._prev!;
        value = node._value;
        Detach(node);
        return true;
    }

    /// <summary>Removes every node whose value matches a predicate. O(n).</summary>
    /// <param name="match">The predicate that selects the values to remove.</param>
    /// <returns>The number of nodes removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <remarks>If <paramref name="match"/> throws, the nodes already removed stay removed and the list remains valid.</remarks>
    public int RemoveAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);

        int removed = 0;
        DoublyLinkedListNode<T> node = _sentinel._next!;
        while (node != _sentinel)
        {
            DoublyLinkedListNode<T> next = node._next!;
            if (match(node._value))
            {
                Detach(node);
                removed++;
            }

            node = next;
        }

        return removed;
    }

    /// <summary>Removes every node. O(n), because each node is detached so it can be reused.</summary>
    public void Clear()
    {
        DoublyLinkedListNode<T> node = _sentinel._next!;
        while (node != _sentinel)
        {
            DoublyLinkedListNode<T> next = node._next!;
            node._next = null;
            node._prev = null;
            node._owner = null;
            node = next;
        }

        _sentinel._next = _sentinel;
        _sentinel._prev = _sentinel;
        _count = 0;
        _version++;
    }

    #endregion

    #region Searching

    /// <summary>Finds the first node whose value equals the specified value. O(n).</summary>
    /// <param name="value">The value to find.</param>
    /// <returns>The first matching node, or <see langword="null"/> if there is none.</returns>
    /// <remarks>Values are compared with <see cref="EqualityComparer{T}.Default"/>.</remarks>
    public DoublyLinkedListNode<T>? Find(T value)
    {
        for (DoublyLinkedListNode<T> node = _sentinel._next!; node != _sentinel; node = node._next!)
        {
            if (EqualityComparer<T>.Default.Equals(node._value, value))
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Finds the last node whose value equals the specified value. O(n).</summary>
    /// <param name="value">The value to find.</param>
    /// <returns>The last matching node, or <see langword="null"/> if there is none.</returns>
    /// <remarks>Values are compared with <see cref="EqualityComparer{T}.Default"/>.</remarks>
    public DoublyLinkedListNode<T>? FindLast(T value)
    {
        for (DoublyLinkedListNode<T> node = _sentinel._prev!; node != _sentinel; node = node._prev!)
        {
            if (EqualityComparer<T>.Default.Equals(node._value, value))
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Determines whether the list contains the specified value. O(n).</summary>
    /// <param name="value">The value to find.</param>
    /// <returns><see langword="true"/> if the value is in the list; otherwise <see langword="false"/>.</returns>
    public bool Contains(T value) => Find(value) is not null;

    #endregion

    #region Moving nodes

    /// <summary>Moves a node to the start of this list. O(1).</summary>
    /// <param name="node">The node to move. It may belong to this list, to another list, or to none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public void MoveFirst(DoublyLinkedListNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(node);
        MoveNode(_sentinel._next!, node);
    }

    /// <summary>Moves a node to the end of this list. O(1).</summary>
    /// <param name="node">The node to move. It may belong to this list, to another list, or to none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public void MoveLast(DoublyLinkedListNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(node);
        MoveNode(_sentinel, node);
    }

    /// <summary>Moves a node so that it comes immediately before a node of this list. O(1).</summary>
    /// <param name="position">The node of this list to move before.</param>
    /// <param name="node">The node to move. It may belong to this list, to another list, or to none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/> or <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="position"/> does not belong to this list, or is <paramref name="node"/> itself.
    /// </exception>
    public void MoveBefore(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> node)
    {
        ValidateOwned(position, nameof(position));
        ArgumentNullException.ThrowIfNull(node);
        if (position == node)
        {
            ThrowPositionInsideRange();
        }

        MoveNode(position, node);
    }

    /// <summary>Moves a node so that it comes immediately after a node of this list. O(1).</summary>
    /// <param name="position">The node of this list to move after.</param>
    /// <param name="node">The node to move. It may belong to this list, to another list, or to none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/> or <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="position"/> does not belong to this list, or is <paramref name="node"/> itself.
    /// </exception>
    public void MoveAfter(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> node)
    {
        ValidateOwned(position, nameof(position));
        ArgumentNullException.ThrowIfNull(node);
        if (position == node)
        {
            ThrowPositionInsideRange();
        }

        MoveNode(position._next!, node);
    }

    /// <summary>
    /// Moves the nodes from <paramref name="first"/> to <paramref name="last"/> inclusive, from this list or another,
    /// to the start of this list, keeping their order.
    /// </summary>
    /// <param name="first">The first node of the range.</param>
    /// <param name="last">The last node of the range: <paramref name="first"/> itself or a node after it in the same list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="last"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="first"/> is not in a list, or <paramref name="last"/> does not follow it in the same list.
    /// </exception>
    /// <remarks>
    /// O(k) for a range of k nodes, to check the range and count it. Moving every node of another list is O(1).
    /// </remarks>
    public void MoveFirst(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last) =>
        MoveRange(_sentinel._next!, first, last, excluded: null);

    /// <summary>
    /// Moves the nodes from <paramref name="first"/> to <paramref name="last"/> inclusive, from this list or another,
    /// to the end of this list, keeping their order.
    /// </summary>
    /// <param name="first">The first node of the range.</param>
    /// <param name="last">The last node of the range: <paramref name="first"/> itself or a node after it in the same list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="last"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="first"/> is not in a list, or <paramref name="last"/> does not follow it in the same list.
    /// </exception>
    /// <remarks>
    /// O(k) for a range of k nodes, to check the range and count it. Moving every node of another list is O(1).
    /// </remarks>
    public void MoveLast(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last) =>
        MoveRange(_sentinel, first, last, excluded: null);

    /// <summary>
    /// Moves the nodes from <paramref name="first"/> to <paramref name="last"/> inclusive, from this list or another,
    /// so that they come immediately before a node of this list, keeping their order.
    /// </summary>
    /// <param name="position">The node of this list to move before. It must not be in the range.</param>
    /// <param name="first">The first node of the range.</param>
    /// <param name="last">The last node of the range: <paramref name="first"/> itself or a node after it in the same list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/>, <paramref name="first"/> or <paramref name="last"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="position"/> does not belong to this list or is inside the range, <paramref name="first"/> is not in a
    /// list, or <paramref name="last"/> does not follow it in the same list.
    /// </exception>
    /// <remarks>
    /// O(k) for a range of k nodes, to check the range and count it. Moving every node of another list is O(1).
    /// </remarks>
    public void MoveBefore(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last)
    {
        ValidateOwned(position, nameof(position));
        MoveRange(position, first, last, excluded: position);
    }

    /// <summary>
    /// Moves the nodes from <paramref name="first"/> to <paramref name="last"/> inclusive, from this list or another,
    /// so that they come immediately after a node of this list, keeping their order.
    /// </summary>
    /// <param name="position">The node of this list to move after. It must not be in the range.</param>
    /// <param name="first">The first node of the range.</param>
    /// <param name="last">The last node of the range: <paramref name="first"/> itself or a node after it in the same list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/>, <paramref name="first"/> or <paramref name="last"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="position"/> does not belong to this list or is inside the range, <paramref name="first"/> is not in a
    /// list, or <paramref name="last"/> does not follow it in the same list.
    /// </exception>
    /// <remarks>
    /// O(k) for a range of k nodes, to check the range and count it. Moving every node of another list is O(1).
    /// </remarks>
    public void MoveAfter(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last)
    {
        ValidateOwned(position, nameof(position));
        MoveRange(position._next!, first, last, excluded: position);
    }

    /// <summary>Exchanges the positions of two nodes of this list. O(1).</summary>
    /// <param name="first">One of the nodes.</param>
    /// <param name="second">The other node.</param>
    /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="second"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="first"/> or <paramref name="second"/> does not belong to this list.</exception>
    public void Swap(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> second)
    {
        ValidateOwned(first, nameof(first));
        ValidateOwned(second, nameof(second));
        if (first == second)
        {
            return;
        }

        if (first._next == second)
        {
            Unlink(first);
            LinkBefore(second._next!, first);
        }
        else if (second._next == first)
        {
            Unlink(second);
            LinkBefore(first._next!, second);
        }
        else
        {
            DoublyLinkedListNode<T> afterFirst = first._next!;
            Unlink(first);
            LinkBefore(second, first);
            Unlink(second);
            LinkBefore(afterFirst, second);
        }

        _version++;
    }

    #endregion

    #region Splicing and splitting

    /// <summary>Moves every node of another list to the start of this list, leaving the other list empty. O(1).</summary>
    /// <param name="source">The list to take the nodes from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    public void SpliceFirst(DoublyLinkedList<T> source)
    {
        ValidateSource(source);
        SpliceAll(_sentinel._next!, source);
    }

    /// <summary>Moves every node of another list to the end of this list, leaving the other list empty. O(1).</summary>
    /// <param name="source">The list to take the nodes from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    public void SpliceLast(DoublyLinkedList<T> source)
    {
        ValidateSource(source);
        SpliceAll(_sentinel, source);
    }

    /// <summary>
    /// Moves every node of another list so that they come immediately before a node of this list, leaving
    /// the other list empty. O(1).
    /// </summary>
    /// <param name="position">The node of this list to move before.</param>
    /// <param name="source">The list to take the nodes from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/> or <paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="position"/> does not belong to this list.</exception>
    public void SpliceBefore(DoublyLinkedListNode<T> position, DoublyLinkedList<T> source)
    {
        ValidateOwned(position, nameof(position));
        ValidateSource(source);
        SpliceAll(position, source);
    }

    /// <summary>
    /// Moves every node of another list so that they come immediately after a node of this list, leaving
    /// the other list empty. O(1).
    /// </summary>
    /// <param name="position">The node of this list to move after.</param>
    /// <param name="source">The list to take the nodes from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/> or <paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="position"/> does not belong to this list.</exception>
    public void SpliceAfter(DoublyLinkedListNode<T> position, DoublyLinkedList<T> source)
    {
        ValidateOwned(position, nameof(position));
        ValidateSource(source);
        SpliceAll(position._next!, source);
    }

    /// <summary>Moves the nodes after the specified node into a new list.</summary>
    /// <param name="node">The node of this list to split after. It stays in this list, as its last node.</param>
    /// <returns>A new list, with the same <see cref="IsCircular"/> setting, holding the nodes that followed <paramref name="node"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    /// <remarks>
    /// O(min(p, s)), where p and s are the sizes of the two parts: only the smaller part's nodes are visited.
    /// </remarks>
    public DoublyLinkedList<T> SplitAfter(DoublyLinkedListNode<T> node)
    {
        ValidateOwned(node, nameof(node));
        var result = new DoublyLinkedList<T> { IsCircular = IsCircular };

        // Walk outwards from the node in both directions until one side runs out, to learn which part
        // is smaller without visiting more than twice its size.
        DoublyLinkedListNode<T> forward = node, backward = node;
        int steps = 0;
        bool suffixIsSmaller;
        while (true)
        {
            if (forward._next == _sentinel)
            {
                suffixIsSmaller = true;
                break;
            }

            if (backward._prev == _sentinel)
            {
                suffixIsSmaller = false;
                break;
            }

            forward = forward._next!;
            backward = backward._prev!;
            steps++;
        }

        int suffixCount = suffixIsSmaller ? steps : _count - (steps + 1);
        if (suffixCount == 0)
        {
            return result;
        }

        DoublyLinkedListNode<T> first = node._next!;
        DoublyLinkedListNode<T> last = _sentinel._prev!;
        node._next = _sentinel;
        _sentinel._prev = node;
        DoublyLinkedListNode<T> resultSentinel = result._sentinel;
        resultSentinel._next = first;
        first._prev = resultSentinel;
        resultSentinel._prev = last;
        last._next = resultSentinel;

        if (suffixIsSmaller)
        {
            Reown(first, last, result._owner);
        }
        else
        {
            // The suffix is larger: give it this list's ownership tree as it stands, and re-own the
            // smaller prefix under a fresh root.
            Owner root = _owner;
            root.List = result;
            result._owner = root;
            _owner = new Owner(this);
            Reown(_sentinel._next!, node, _owner);
        }

        result._count = suffixCount;
        _count -= suffixCount;
        _version++;
        return result;
    }

    /// <summary>
    /// Merges another list, whose elements must already be sorted, into this sorted list, leaving the other list
    /// empty. Equal elements from this list come first. O(n + m).
    /// </summary>
    /// <param name="source">The sorted list to take the nodes from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    public void Merge(DoublyLinkedList<T> source) => Merge(source, null);

    /// <summary>
    /// Merges another list, whose elements must already be sorted by <paramref name="comparer"/>, into this list,
    /// which must be sorted the same way, leaving the other list empty. Equal elements from this list come first. O(n + m).
    /// </summary>
    /// <param name="source">The sorted list to take the nodes from.</param>
    /// <param name="comparer">The comparer both lists are sorted by, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is this list.</exception>
    /// <remarks>If the comparer throws, both lists remain valid, with the nodes merged so far in this list.</remarks>
    public void Merge(DoublyLinkedList<T> source, IComparer<T>? comparer)
    {
        ValidateSource(source);
        comparer ??= Comparer<T>.Default;

        DoublyLinkedListNode<T> position = _sentinel._next!;
        while (source._count > 0)
        {
            DoublyLinkedListNode<T> candidate = source._sentinel._next!;
            while (position != _sentinel && comparer.Compare(position._value, candidate._value) <= 0)
            {
                position = position._next!;
            }

            if (position == _sentinel)
            {
                SpliceAll(_sentinel, source);
                return;
            }

            Unlink(candidate);
            source._count--;
            source._version++;
            LinkBefore(position, candidate);
            candidate._owner = _owner;
            _count++;
            _version++;
        }
    }

    #endregion

    #region Reordering

    /// <summary>Reverses the order of the nodes in place. O(n).</summary>
    public void Reverse()
    {
        DoublyLinkedListNode<T> node = _sentinel;
        do
        {
            DoublyLinkedListNode<T> next = node._next!;
            node._next = node._prev;
            node._prev = next;
            node = next;
        }
        while (node != _sentinel);

        _version++;
    }

    /// <summary>Reverses the order of the nodes from <paramref name="first"/> to <paramref name="last"/> inclusive, in place. O(k).</summary>
    /// <param name="first">The first node of the range.</param>
    /// <param name="last">The last node of the range: <paramref name="first"/> itself or a node after it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="last"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="first"/> does not belong to this list, or <paramref name="last"/> does not follow it.
    /// </exception>
    public void Reverse(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last)
    {
        ValidateOwned(first, nameof(first));
        ArgumentNullException.ThrowIfNull(last);
        MeasureRange(first, last, excluded: null);
        if (first == last)
        {
            return;
        }

        DoublyLinkedListNode<T> before = first._prev!;
        DoublyLinkedListNode<T> after = last._next!;
        DoublyLinkedListNode<T> node = first;
        while (true)
        {
            DoublyLinkedListNode<T> next = node._next!;
            node._next = node._prev;
            node._prev = next;
            if (node == last)
            {
                break;
            }

            node = next;
        }

        before._next = last;
        last._prev = before;
        first._next = after;
        after._prev = first;
        _version++;
    }

    /// <summary>
    /// Rotates the list so that the element at index <paramref name="count"/> becomes <see cref="First"/>.
    /// O(min(k, n − k)) where k is <paramref name="count"/> modulo <see cref="Count"/>.
    /// </summary>
    /// <param name="count">
    /// How far to rotate. Positive values move elements from the start to the end (so <c>Rotate(1)</c> moves the first
    /// element to the end); negative values move elements from the end to the start. Any value is reduced modulo
    /// <see cref="Count"/>.
    /// </param>
    /// <remarks>Works whether or not the list is circular. Nodes are not reallocated or copied.</remarks>
    public void Rotate(int count)
    {
        if (_count == 0)
        {
            return;
        }

        int k = count % _count;
        if (k < 0)
        {
            k += _count;
        }

        if (k == 0)
        {
            return;
        }

        DoublyLinkedListNode<T> target;
        if (k <= _count / 2)
        {
            target = _sentinel._next!;
            for (int i = 0; i < k; i++)
            {
                target = target._next!;
            }
        }
        else
        {
            target = _sentinel;
            for (int i = 0; i < _count - k; i++)
            {
                target = target._prev!;
            }
        }

        MoveSentinelBefore(target);
    }

    /// <summary>Rotates the list so that the specified node becomes <see cref="First"/>. O(1).</summary>
    /// <param name="node">The node to make first.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="node"/> does not belong to this list.</exception>
    public void RotateTo(DoublyLinkedListNode<T> node)
    {
        ValidateOwned(node, nameof(node));
        if (node != _sentinel._next)
        {
            MoveSentinelBefore(node);
        }
    }

    /// <summary>Sorts the nodes in place using the default comparer. The sort is stable. O(n log n).</summary>
    /// <exception cref="InvalidOperationException">The default comparer cannot compare the elements, or it throws.</exception>
    public void Sort() => Sort((IComparer<T>?)null);

    /// <summary>Sorts the nodes in place using a comparison delegate. The sort is stable. O(n log n).</summary>
    /// <param name="comparison">The comparison to order the elements by.</param>
    /// <exception cref="ArgumentNullException"><paramref name="comparison"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="comparison"/> throws.</exception>
    public void Sort(Comparison<T> comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        Sort(Comparer<T>.Create(comparison));
    }

    /// <summary>Sorts the nodes in place using a comparer. The sort is stable. O(n log n).</summary>
    /// <param name="comparer">The comparer to order elements with, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
    /// <exception cref="InvalidOperationException">The comparer throws.</exception>
    /// <remarks>
    /// Nodes are relinked, not copied, so references to them stay valid. The values are sorted in pooled
    /// buffers, then the nodes are relinked in one pass. If the comparer throws, the list is left unchanged and the exception is
    /// wrapped in an <see cref="InvalidOperationException"/>, as <see cref="List{T}.Sort()"/> does.
    /// </remarks>
    public void Sort(IComparer<T>? comparer)
    {
        if (_count < 2)
        {
            return;
        }

        int count = _count;
        DoublyLinkedListNode<T>[] nodes = ArrayPool<DoublyLinkedListNode<T>>.Shared.Rent(count);
        T[] keyBuffer = ArrayPool<T>.Shared.Rent(count);
        int[] orderBuffer = ArrayPool<int>.Shared.Rent(count);
        try
        {
            int i = 0;
            for (DoublyLinkedListNode<T> node = _sentinel._next!; node != _sentinel; node = node._next!)
            {
                nodes[i] = node;
                keyBuffer[i] = node._value;
                orderBuffer[i] = i;
                i++;
            }

            Span<T> keys = keyBuffer.AsSpan(0, count);
            Span<int> order = orderBuffer.AsSpan(0, count);
            bool useDefault = comparer is null || ReferenceEquals(comparer, Comparer<T>.Default);

            // The BCL's introsort is fast (and specialized for primitive keys) but not stable. Sorting each run of
            // equal keys by original position afterwards restores stability. A throwing comparer leaves the list
            // as it was, because nodes are relinked only after both steps succeed.
            if (useDefault)
            {
                keys.Sort(order);
            }
            else
            {
                keys.Sort(order, comparer);
            }

            try
            {
                if (useDefault)
                {
                    SortTies(keys, order, default(DefaultComparer));
                }
                else
                {
                    SortTies(keys, order, new WrappedComparer(comparer!));
                }
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(SR.ComparerFailed, e);
            }

            DoublyLinkedListNode<T> previous = _sentinel;
            foreach (int index in order)
            {
                DoublyLinkedListNode<T> node = nodes[index];
                previous._next = node;
                node._prev = previous;
                previous = node;
            }

            previous._next = _sentinel;
            _sentinel._prev = previous;
            _version++;
        }
        finally
        {
            ArrayPool<DoublyLinkedListNode<T>>.Shared.Return(nodes, clearArray: true);
            ArrayPool<T>.Shared.Return(keyBuffer, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            ArrayPool<int>.Shared.Return(orderBuffer);
        }
    }

    #endregion

    #region Copying

    /// <summary>Copies the elements, in order, to an array starting at the specified index. O(n).</summary>
    /// <param name="array">The destination array.</param>
    /// <param name="index">The index in <paramref name="array"/> at which copying begins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is less than zero or greater than the length of <paramref name="array"/>.</exception>
    /// <exception cref="ArgumentException">The destination array is too small.</exception>
    public void CopyTo(T[] array, int index)
    {
        CollectionHelpers.ValidateCopyToArguments(_count, array, index);

        for (DoublyLinkedListNode<T> node = _sentinel._next!; node != _sentinel; node = node._next!)
        {
            array[index++] = node._value;
        }
    }

    void ICollection.CopyTo(Array array, int index)
    {
        CollectionHelpers.CopyTo(this, Count, array, index);
    }

    #endregion

    #region Core operations

    private static void LinkBefore(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> node)
    {
        DoublyLinkedListNode<T> previous = position._prev!;
        node._next = position;
        node._prev = previous;
        previous._next = node;
        position._prev = node;
    }

    private static void Unlink(DoublyLinkedListNode<T> node)
    {
        node._prev!._next = node._next;
        node._next!._prev = node._prev;
    }

    /// <summary>Links a detached node before <paramref name="position"/> (a node of this list or the sentinel).</summary>
    private void Insert(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> node)
    {
        LinkBefore(position, node);
        node._owner = _owner;
        _count++;
        _version++;
    }

    /// <summary>Unlinks a node of this list and clears its links so that it reports no list.</summary>
    private void Detach(DoublyLinkedListNode<T> node)
    {
        Unlink(node);
        node._next = null;
        node._prev = null;
        node._owner = null;
        _count--;
        _version++;
    }

    /// <summary>
    /// Moves <paramref name="node"/>, from any list or none, before <paramref name="position"/> (a node of this list or the
    /// sentinel). Moving a node before itself, or to where it already is, does nothing.
    /// </summary>
    private void MoveNode(DoublyLinkedListNode<T> position, DoublyLinkedListNode<T> node)
    {
        if (position == node || node._next == position)
        {
            return;
        }

        DoublyLinkedList<T>? source = RootOf(node)?.List;
        if (source is not null)
        {
            Unlink(node);
            source._count--;
            source._version++;
        }

        LinkBefore(position, node);
        node._owner = _owner;
        _count++;
        _version++;
    }

    /// <summary>
    /// Moves the range <paramref name="first"/>..<paramref name="last"/>, from any list, before <paramref name="target"/>
    /// (a node of this list or the sentinel). <paramref name="excluded"/>, if given, is a node of this list that must not
    /// be inside the range.
    /// </summary>
    private void MoveRange(DoublyLinkedListNode<T> target, DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last, DoublyLinkedListNode<T>? excluded)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(last);

        Owner? root = RootOf(first);
        if (root is null || RootOf(last) != root)
        {
            ThrowRangeOutOfOrder();
        }

        DoublyLinkedList<T> source = root.List!;
        if (source != this && first._prev == source._sentinel && last._next == source._sentinel)
        {
            // The range is the whole of another list.
            SpliceAll(target, source);
            return;
        }

        int count = source.MeasureRange(first, last, source == this ? excluded : null);
        if (target == first || last._next == target)
        {
            return;
        }

        DoublyLinkedListNode<T> before = first._prev!;
        DoublyLinkedListNode<T> after = last._next!;
        before._next = after;
        after._prev = before;

        DoublyLinkedListNode<T> previous = target._prev!;
        first._prev = previous;
        last._next = target;
        previous._next = first;
        target._prev = last;

        if (source != this)
        {
            Reown(first, last, _owner);
            source._count -= count;
            source._version++;
            _count += count;
        }

        _version++;
    }

    /// <summary>
    /// Counts the range <paramref name="first"/>..<paramref name="last"/> of this list, checking that <paramref name="last"/>
    /// follows <paramref name="first"/> and that <paramref name="excluded"/> is not inside it.
    /// </summary>
    private int MeasureRange(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last, DoublyLinkedListNode<T>? excluded)
    {
        int count = 1;
        for (DoublyLinkedListNode<T> node = first; ; node = node._next!)
        {
            if (node == excluded)
            {
                ThrowPositionInsideRange();
            }

            if (node == last)
            {
                return count;
            }

            if (node._next == _sentinel)
            {
                ThrowRangeOutOfOrder();
            }

            count++;
        }
    }

    /// <summary>Moves every node of <paramref name="source"/> before <paramref name="target"/> in O(1).</summary>
    private void SpliceAll(DoublyLinkedListNode<T> target, DoublyLinkedList<T> source)
    {
        if (source._count == 0)
        {
            return;
        }

        DoublyLinkedListNode<T> sourceSentinel = source._sentinel;
        DoublyLinkedListNode<T> first = sourceSentinel._next!;
        DoublyLinkedListNode<T> last = sourceSentinel._prev!;
        sourceSentinel._next = sourceSentinel;
        sourceSentinel._prev = sourceSentinel;

        DoublyLinkedListNode<T> previous = target._prev!;
        first._prev = previous;
        last._next = target;
        previous._next = first;
        target._prev = last;

        Owner root = Union(_owner, source._owner);
        root.List = this;
        _owner = root;
        source._owner = new Owner(source);

        _count += source._count;
        source._count = 0;
        _version++;
        source._version++;
    }

    private void MoveSentinelBefore(DoublyLinkedListNode<T> node)
    {
        Unlink(_sentinel);
        LinkBefore(node, _sentinel);
        _version++;
    }

    #endregion

    #region Ownership

    /// <summary>A node in the union-find forest that records which list owns which nodes. See the notes at the top of the class.</summary>
    internal sealed class Owner
    {
        /// <summary>The owning list. Set only while this token is a root; cleared when it becomes a child.</summary>
        internal DoublyLinkedList<T>? List;

        /// <summary>The parent token, or <see langword="null"/> for a root.</summary>
        internal Owner? Parent;

        /// <summary>An upper bound on the height of the tree below this root.</summary>
        internal byte Rank;

        internal Owner(DoublyLinkedList<T> list) => List = list;
    }

    /// <summary>Returns the list that owns nodes holding <paramref name="owner"/>, without modifying the forest.</summary>
    internal static DoublyLinkedList<T>? ListOf(Owner? owner)
    {
        if (owner is null)
        {
            return null;
        }

        while (owner.Parent is { } parent)
        {
            owner = parent;
        }

        return owner.List;
    }

    /// <summary>Returns the root owner of a node (or <see langword="null"/> if it is detached), halving the path on the way.</summary>
    private static Owner? RootOf(DoublyLinkedListNode<T> node)
    {
        Owner? owner = node._owner;
        if (owner?.Parent is null)
        {
            return owner;
        }

        while (owner.Parent is { } parent)
        {
            Owner? grandparent = parent.Parent;
            if (grandparent is null)
            {
                owner = parent;
                break;
            }

            owner.Parent = grandparent;
            owner = grandparent;
        }

        node._owner = owner;
        return owner;
    }

    /// <summary>Joins two root owners, by rank, and returns the new root.</summary>
    private static Owner Union(Owner a, Owner b)
    {
        Debug.Assert(a.Parent is null && b.Parent is null && a != b);
        if (a.Rank < b.Rank)
        {
            (a, b) = (b, a);
        }
        else if (a.Rank == b.Rank)
        {
            a.Rank++;
        }

        b.Parent = a;
        b.List = null;
        return a;
    }

    private static void Reown(DoublyLinkedListNode<T> first, DoublyLinkedListNode<T> last, Owner owner)
    {
        for (DoublyLinkedListNode<T> node = first; ; node = node._next!)
        {
            node._owner = owner;
            if (node == last)
            {
                return;
            }
        }
    }

    #endregion

    #region Validation helpers

    private void ValidateOwned(DoublyLinkedListNode<T> node, string paramName)
    {
        ArgumentNullException.ThrowIfNull(node, paramName);
        if (RootOf(node) != _owner)
        {
            throw new InvalidOperationException(SR.NodeNotInList);
        }
    }

    private static void ValidateDetached(DoublyLinkedListNode<T> node, string paramName)
    {
        ArgumentNullException.ThrowIfNull(node, paramName);
        if (node._owner is not null)
        {
            throw new InvalidOperationException(SR.NodeAlreadyInList);
        }
    }

    private void ValidateSource(DoublyLinkedList<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source == this)
        {
            throw new ArgumentException(SR.SourceIsThisList, nameof(source));
        }
    }

    [DoesNotReturn]
    private static void ThrowRangeOutOfOrder() => throw new InvalidOperationException(SR.RangeOutOfOrder);

    [DoesNotReturn]
    private static void ThrowPositionInsideRange() => throw new InvalidOperationException(SR.PositionInsideRange);

    #endregion

    #region Sorting support

    /// <summary>Calls <see cref="Comparer{T}.Default"/> directly, so the JIT can inline it for value types.</summary>
    private readonly struct DefaultComparer : IComparer<T>
    {
        public int Compare(T? x, T? y) => Comparer<T>.Default.Compare(x!, y!);
    }

    private readonly struct WrappedComparer(IComparer<T> comparer) : IComparer<T>
    {
        public int Compare(T? x, T? y) => comparer.Compare(x!, y!);
    }

    /// <summary>Within each run of equal keys in sorted <paramref name="keys"/>, puts the original positions back in ascending order.</summary>
    private static void SortTies<TComparer>(Span<T> keys, Span<int> order, TComparer comparer)
        where TComparer : struct, IComparer<T>
    {
        int start = 0;
        for (int i = 1; i <= keys.Length; i++)
        {
            if (i == keys.Length || comparer.Compare(keys[i - 1], keys[i]) != 0)
            {
                if (i - start > 1)
                {
                    order[start..i].Sort();
                }

                start = i;
            }
        }
    }

    #endregion
}
