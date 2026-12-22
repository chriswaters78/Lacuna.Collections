using System.Diagnostics.CodeAnalysis;

namespace Lacuna.Collections;

/// <summary>
/// A collection of elements, each with a priority, from which the element with the lowest
/// priority is removed first.
/// </summary>
/// <typeparam name="TElement">The type of the elements.</typeparam>
/// <typeparam name="TPriority">The type of the priorities.</typeparam>
/// <remarks>
/// The members match those of <see cref="PriorityQueue{TElement, TPriority}"/>, so code written
/// against this interface reads the same as code written against the base class library type.
/// "Lowest" means first according to <see cref="Comparer"/>.
/// </remarks>
public interface IPriorityQueue<TElement, TPriority>
{
    /// <summary>Gets the number of elements in the queue.</summary>
    int Count { get; }

    /// <summary>Gets the comparer that orders priorities.</summary>
    IComparer<TPriority> Comparer { get; }

    /// <summary>Adds an element with the specified priority.</summary>
    /// <param name="element">The element to add.</param>
    /// <param name="priority">The priority of the element.</param>
    void Enqueue(TElement element, TPriority priority);

    /// <summary>Returns the element with the lowest priority without removing it.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    TElement Peek();

    /// <summary>Returns the element with the lowest priority, and its priority, without removing it.</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority);

    /// <summary>Removes and returns the element with the lowest priority.</summary>
    /// <returns>The element with the lowest priority.</returns>
    /// <exception cref="InvalidOperationException">The queue is empty.</exception>
    TElement Dequeue();

    /// <summary>Removes the element with the lowest priority and returns it with its priority.</summary>
    /// <param name="element">The element, or <see langword="default"/> if the queue is empty.</param>
    /// <param name="priority">Its priority, or <see langword="default"/> if the queue is empty.</param>
    /// <returns><see langword="true"/> if the queue was not empty; otherwise <see langword="false"/>.</returns>
    bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority);

    /// <summary>Removes all elements.</summary>
    void Clear();
}
