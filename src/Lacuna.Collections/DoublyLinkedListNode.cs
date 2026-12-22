using System.Diagnostics;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>Represents a node in a <see cref="DoublyLinkedList{T}"/>.</summary>
/// <typeparam name="T">The type of the value the node holds.</typeparam>
/// <remarks>
/// A node can be created on its own and then added to a list, and it can be moved between lists
/// without being copied, so references to it held elsewhere (for example in a dictionary) stay valid.
/// </remarks>
[DebuggerDisplay("{Value}")]
public sealed class DoublyLinkedListNode<T>
{
    // Every list is internally a ring that runs through one sentinel node. The sentinel holds no value
    // and is never returned to callers; its kind also records whether the list is circular, so Next and
    // Previous can decide what to return without looking up the owning list.
    internal DoublyLinkedListNode<T>? _next;
    internal DoublyLinkedListNode<T>? _prev;
    internal DoublyLinkedList<T>.Owner? _owner;
    internal T _value;
    internal LinkedNodeKind _kind;

    /// <summary>Initializes a new node, not yet in any list, that holds the specified value.</summary>
    /// <param name="value">The value to hold.</param>
    public DoublyLinkedListNode(T value)
    {
        _value = value;
    }

    /// <summary>Creates a list's sentinel: an empty ring of one node.</summary>
    internal DoublyLinkedListNode(LinkedNodeKind kind)
    {
        Debug.Assert(kind != LinkedNodeKind.Element);
        _value = default!;
        _kind = kind;
        _next = this;
        _prev = this;
    }

    /// <summary>Gets the list that the node belongs to, or <see langword="null"/> if it is not in a list.</summary>
    public DoublyLinkedList<T>? List => DoublyLinkedList<T>.ListOf(_owner);

    /// <summary>Gets the next node in the list.</summary>
    /// <value>
    /// The next node; <see langword="null"/> if the node is not in a list, or if it is the last node of a
    /// list that is not circular. In a circular list the last node's next node is the first node.
    /// </value>
    public DoublyLinkedListNode<T>? Next
    {
        get
        {
            DoublyLinkedListNode<T>? next = _next;
            if (next is null || next._kind == LinkedNodeKind.Element)
            {
                return next;
            }

            return next._kind == LinkedNodeKind.CircularSentinel ? next._next : null;
        }
    }

    /// <summary>Gets the previous node in the list.</summary>
    /// <value>
    /// The previous node; <see langword="null"/> if the node is not in a list, or if it is the first node of
    /// a list that is not circular. In a circular list the first node's previous node is the last node.
    /// </value>
    public DoublyLinkedListNode<T>? Previous
    {
        get
        {
            DoublyLinkedListNode<T>? previous = _prev;
            if (previous is null || previous._kind == LinkedNodeKind.Element)
            {
                return previous;
            }

            return previous._kind == LinkedNodeKind.CircularSentinel ? previous._prev : null;
        }
    }

    /// <summary>Gets or sets the value held by the node.</summary>
    public T Value
    {
        get => _value;
        set => _value = value;
    }

    /// <summary>Gets a reference to the value held by the node.</summary>
    public ref T ValueRef => ref _value;
}
