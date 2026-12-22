namespace Lacuna.Collections;

public sealed partial class SortedBag<T>
{
    /// <summary>
    /// Checks every structural invariant, and that every stored count is positive, and throws
    /// <see cref="InvalidOperationException"/> on the first violation. O(d). For tests only.
    /// </summary>
    internal void CheckInvariants()
    {
        _counts.CheckInvariants();
        foreach (KeyValuePair<T, long> entry in _counts)
        {
            if (entry.Value <= 0)
            {
                throw new InvalidOperationException($"The count of {entry.Key} is {entry.Value}, not positive.");
            }
        }
    }
}
