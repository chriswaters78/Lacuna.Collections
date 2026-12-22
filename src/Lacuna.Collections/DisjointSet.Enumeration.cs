using System.Collections;

namespace Lacuna.Collections;

public sealed partial class DisjointSet<T>
{
    /// <summary>Returns an enumerator over the elements, in no particular order.</summary>
    /// <returns>A struct enumerator; <see langword="foreach"/> over it does not allocate.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the elements of a <see cref="DisjointSet{T}"/>.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private Dictionary<T, Node>.KeyCollection.Enumerator _inner;

        internal Enumerator(DisjointSet<T> set) => _inner = set._nodes.Keys.GetEnumerator();

        /// <inheritdoc/>
        public readonly T Current => _inner.Current;

        readonly object IEnumerator.Current => _inner.Current;

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">An element was added after the enumerator was created.</exception>
        public bool MoveNext() => _inner.MoveNext();

        /// <inheritdoc/>
        public void Dispose() => _inner.Dispose();

        void IEnumerator.Reset() => ((IEnumerator)_inner).Reset();
    }
}
