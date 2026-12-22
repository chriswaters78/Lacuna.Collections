using System.Diagnostics.CodeAnalysis;

namespace Lacuna.Collections;

/// <summary>
/// An updatable priority queue in which each element appears at most once, so entries can also be
/// found, re-prioritized and removed by the element itself.
/// </summary>
/// <typeparam name="TElement">The type of the elements, which act as keys.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// Elements are matched with <see cref="ElementComparer"/>, so they need equality and a hash code
/// that do not change while they are queued. The handle members inherited from
/// <see cref="IUpdatablePriorityQueue{TElement, TPriority}"/> still work and skip the hash lookup.
/// <see cref="IUpdatablePriorityQueue{TElement, TPriority}.Enqueue(TElement, TPriority)"/> throws
/// <see cref="ArgumentException"/> for an element that is already queued.
/// </remarks>
public interface IKeyedPriorityQueue<TElement, TPriority> : IUpdatablePriorityQueue<TElement, TPriority>
    where TElement : notnull
{
    /// <summary>Gets the comparer that decides whether two elements are the same key.</summary>
    IEqualityComparer<TElement> ElementComparer { get; }

    /// <summary>Returns whether an element is in the queue.</summary>
    /// <param name="element">The element to look for.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    bool Contains(TElement element);

    /// <summary>Gets the handle of an element's entry.</summary>
    /// <param name="element">The element to look for.</param>
    /// <param name="handle">The entry's handle, or <see langword="default"/> if the element is not queued.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    bool TryGetHandle(TElement element, out PriorityQueueHandle handle);

    /// <summary>Gets an element's priority.</summary>
    /// <param name="element">The element to look for.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the element is not queued.</param>
    /// <returns><see langword="true"/> if the element is queued; otherwise <see langword="false"/>.</returns>
    bool TryGetPriority(TElement element, [MaybeNullWhen(false)] out TPriority priority);

    /// <summary>Changes an element's priority, moving it towards the front or the back as needed.</summary>
    /// <param name="element">A queued element.</param>
    /// <param name="priority">The new priority.</param>
    /// <exception cref="KeyNotFoundException"><paramref name="element"/> is not in the queue.</exception>
    void UpdatePriority(TElement element, TPriority priority);

    /// <summary>Adds an element, or changes its priority if it is already queued.</summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">Its new priority.</param>
    /// <returns>The handle of the element's entry.</returns>
    PriorityQueueHandle EnqueueOrUpdate(TElement element, TPriority priority);

    /// <summary>
    /// Adds an element, or lowers its priority if it is already queued with a higher one.
    /// This is the "relax" step of Dijkstra's and A*'s algorithms.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="priority">The candidate priority.</param>
    /// <returns>
    /// <see cref="EnqueueResult.Added"/> if the element was not queued and now is;
    /// <see cref="EnqueueResult.Decreased"/> if it was queued and its priority was lowered;
    /// <see cref="EnqueueResult.Unchanged"/> if it was queued with a lower or equal priority. A bounded queue
    /// can also return <see cref="EnqueueResult.Replaced"/> (added, and the highest entry evicted) or
    /// <see cref="EnqueueResult.Rejected"/> (turned away, so not queued).
    /// </returns>
    /// <remarks>
    /// "Lower" is in <see cref="IPriorityQueue{TElement, TPriority}.Comparer"/>'s order: towards the front of the
    /// queue. With a comparer that puts the largest value first, this keeps each element's largest value.
    /// </remarks>
    EnqueueResult EnqueueOrDecrease(TElement element, TPriority priority);

    /// <summary>Removes an element, if it is queued.</summary>
    /// <param name="element">The element to remove.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    bool Remove(TElement element);

    /// <summary>Removes an element, if it is queued, and returns its priority.</summary>
    /// <param name="element">The element to remove.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if it was not queued.</param>
    /// <returns><see langword="true"/> if the element was removed; otherwise <see langword="false"/>.</returns>
    bool Remove(TElement element, [MaybeNullWhen(false)] out TPriority priority);
}
