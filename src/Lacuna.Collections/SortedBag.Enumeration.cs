using System.Collections;

namespace Lacuna.Collections;

public sealed partial class SortedBag<T>
{
    /// <summary>Returns an enumerator over the distinct values and their counts, in ascending order.</summary>
    /// <returns>An <see cref="Enumerator"/> for the bag.</returns>
    /// <remarks>
    /// Each step is O(1). Adding a new value or removing one invalidates the enumerator. Changing the count of a value
    /// that stays in the bag does not, as setting an existing key's value in a <see cref="Dictionary{TKey, TValue}"/>
    /// does not: the enumerator goes on and reports the count as it is when it gets there.
    /// </remarks>
    public Enumerator GetEnumerator() => new(_counts.GetEnumerator());

    IEnumerator<KeyValuePair<T, long>> IEnumerable<KeyValuePair<T, long>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the distinct values of a <see cref="SortedBag{T}"/> with their counts, in ascending order.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<T, long>>
    {
        // A mutable struct: keep this field non-readonly, so MoveNext advances it rather than a copy.
        private AggregatingSortedDictionary<T, long, SumMonoid<long>>.Enumerator _inner;

        internal Enumerator(AggregatingSortedDictionary<T, long, SumMonoid<long>>.Enumerator inner) => _inner = inner;

        /// <summary>Gets the value and its count at the current position of the enumerator.</summary>
        public readonly KeyValuePair<T, long> Current => _inner.Current;

        readonly object IEnumerator.Current => Current;

        /// <summary>Advances the enumerator to the next distinct value.</summary>
        /// <returns><see langword="true"/> if the enumerator moved to a value; <see langword="false"/> if it passed the end.</returns>
        /// <exception cref="InvalidOperationException">A value was added to or removed from the bag after the enumerator was created.</exception>
        public bool MoveNext() => _inner.MoveNext();

        void IEnumerator.Reset() => _inner.ResetCore();

        /// <summary>Releases nothing; present for <see cref="IDisposable"/>.</summary>
        public readonly void Dispose()
        {
        }
    }
}
