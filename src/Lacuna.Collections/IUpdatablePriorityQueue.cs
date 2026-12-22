using System.Diagnostics.CodeAnalysis;

namespace Lacuna.Collections;

/// <summary>
/// A priority queue whose entries can be found, re-prioritized and removed through the
/// <see cref="PriorityQueueHandle"/> returned when they were added.
/// </summary>
/// <typeparam name="TElement">The type of the elements.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// <para>
/// Members that take a handle and only ask a question (<see cref="Contains(PriorityQueueHandle)"/>,
/// <see cref="TryGetPriority(PriorityQueueHandle, out TPriority)"/> and the <c>Remove</c> overloads)
/// return <see langword="false"/> for a stale handle or one issued by a different queue. Members that
/// need a live entry throw <see cref="ArgumentException"/> for one.
/// </para>
/// <para>
/// Each entry has its own handle. Unless an implementation says otherwise, the same element may be
/// enqueued more than once, as separate entries; <see cref="IKeyedPriorityQueue{TElement, TPriority}"/>
/// implementations allow each element only once.
/// </para>
/// </remarks>
public interface IUpdatablePriorityQueue<TElement, TPriority> : IPriorityQueue<TElement, TPriority>
{
    /// <summary>Adds an element with the specified priority and returns a handle to the new entry.</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    /// <returns>A handle that identifies the new entry until it leaves the queue.</returns>
    new PriorityQueueHandle Enqueue(TElement element, TPriority priority);

    /// <summary>Returns whether the entry a handle identifies is still in the queue.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    bool Contains(PriorityQueueHandle handle);

    /// <summary>Returns the element of the entry a handle identifies.</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's element.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    TElement GetElement(PriorityQueueHandle handle);

    /// <summary>Returns the priority of the entry a handle identifies.</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <returns>The entry's priority.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    TPriority GetPriority(PriorityQueueHandle handle);

    /// <summary>Gets the priority of the entry a handle identifies, if it is still in the queue.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="priority">The entry's priority, or <see langword="default"/> if it is not in the queue.</param>
    /// <returns><see langword="true"/> if the entry is in the queue; otherwise <see langword="false"/>.</returns>
    bool TryGetPriority(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TPriority priority);

    /// <summary>Changes the priority of an entry, moving it towards the front or the back as needed.</summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    void UpdatePriority(PriorityQueueHandle handle, TPriority priority);

    /// <summary>
    /// Changes the priority of an entry only if the new priority is lower than the current one,
    /// which moves the entry towards the front. This is the "relax" step of Dijkstra's and A*'s algorithms.
    /// </summary>
    /// <param name="handle">A handle to an entry in this queue.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns><see langword="true"/> if the priority was lowered; <see langword="false"/> if it was already lower or equal.</returns>
    /// <exception cref="ArgumentException"><paramref name="handle"/> does not identify an entry in this queue.</exception>
    /// <remarks>
    /// "Lower" is in <see cref="IPriorityQueue{TElement, TPriority}.Comparer"/>'s order, not necessarily
    /// numerically lower. With a comparer that puts the largest value first, a decrease is a larger value.
    /// </remarks>
    bool TryDecreasePriority(PriorityQueueHandle handle, TPriority priority);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    bool Remove(PriorityQueueHandle handle);

    /// <summary>Removes the entry a handle identifies, if it is still in the queue, and returns its contents.</summary>
    /// <param name="handle">A handle returned by this queue.</param>
    /// <param name="element">The removed element, or <see langword="default"/> if nothing was removed.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if nothing was removed.</param>
    /// <returns><see langword="true"/> if the entry was removed; otherwise <see langword="false"/>.</returns>
    bool Remove(PriorityQueueHandle handle, [MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority);
}
