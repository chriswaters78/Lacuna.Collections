namespace Lacuna.Collections;

public sealed partial class IndexableSortedDictionary<TKey, TValue>
{
    /// <summary>
    /// Checks every structural invariant and throws <see cref="InvalidOperationException"/> on the first
    /// violation. O(n). For tests only.
    /// </summary>
    internal void CheckInvariants() => _engine.CheckInvariants();
}
