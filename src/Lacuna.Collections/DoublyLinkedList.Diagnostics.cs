using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class DoublyLinkedList<T>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        Require(_sentinel._kind != LinkedNodeKind.Element, "Sentinel has the element kind.");
        Require(_owner.Parent is null, "The list's owner is not a root.");
        Require(ReferenceEquals(_owner.List, this), "The list's root owner names another list.");

        int position = 0;
        DoublyLinkedListNode<T> previous = _sentinel;
        for (DoublyLinkedListNode<T>? node = _sentinel._next; node != _sentinel; node = node._next)
        {
            Require(node is not null, $"Null forward link after index {position - 1}.");
            Require(node!._kind == LinkedNodeKind.Element, $"Second sentinel at index {position}.");
            Require(ReferenceEquals(node._prev, previous), $"Prev link broken at index {position}.");
            Require(ReferenceEquals(ListOf(node._owner), this), $"Node at index {position} reports another list.");

            for (Owner? owner = node._owner; owner!.Parent is not null; owner = owner.Parent)
            {
                Require(owner.List is null, $"A non-root owner of the node at index {position} still names a list.");
            }

            Require(position < _count, $"More than Count = {_count} nodes are linked.");
            previous = node;
            position++;
        }

        Require(position == _count, $"Count is {_count} but {position} nodes are linked.");
        Require(ReferenceEquals(_sentinel._prev, previous), "Sentinel's Prev is not the last node.");
        Require(_count != 0 || (First is null && Last is null), "An empty list reports a First or Last node.");
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message) =>
        Invariant.Require(condition, "Linked list", message);
}
