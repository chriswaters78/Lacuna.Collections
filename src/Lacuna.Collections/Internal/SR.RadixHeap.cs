namespace Lacuna.Collections.Internal;

internal static partial class SR
{
    /// <summary>Format item {0} is the lowest priority the queue accepts.</summary>
    internal const string PriorityBelowLastDequeued = "The priority must be greater than or equal to the last dequeued priority, {0}. A radix heap's priorities may only rise.";
    internal const string PriorityTypeTooWide = "The priority type is wider than 128 bits, which RadixHeap does not support.";
}
