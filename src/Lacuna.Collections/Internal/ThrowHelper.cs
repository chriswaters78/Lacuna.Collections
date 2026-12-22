using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Throws the exceptions the collections share. Each method is a separate, never-inlined call site,
/// so the code that throws stays out of the hot methods that call it.
/// </summary>
internal static class ThrowHelper
{
    /// <summary>An enumerator, view or bulk operation noticed that the collection changed under it.</summary>
    [DoesNotReturn]
    internal static void ThrowVersionChanged() => throw new InvalidOperationException(SR.CollectionModified);

    [DoesNotReturn]
    internal static void ThrowEmptyQueue() => throw new InvalidOperationException(SR.EmptyQueue);

    [DoesNotReturn]
    internal static void ThrowEmptyList() => throw new InvalidOperationException(SR.ListEmpty);

    [DoesNotReturn]
    internal static void ThrowIndexOutOfRange(int index, string paramName = "index") =>
        throw new ArgumentOutOfRangeException(paramName, index, SR.IndexOutOfRange);

    /// <summary>A position that may equal the collection's size (an end, or a start before an empty range) is out of range.</summary>
    [DoesNotReturn]
    internal static void ThrowIndexMustBeLessOrEqual(int index, string paramName) =>
        throw new ArgumentOutOfRangeException(paramName, index, SR.IndexMustBeLessOrEqual);

    /// <summary>An argument is not one of its enum type's named values.</summary>
    [DoesNotReturn]
    internal static void ThrowUndefinedEnumValue<TEnum>(TEnum value, string paramName)
        where TEnum : struct, Enum =>
        throw new ArgumentOutOfRangeException(paramName, value, null);

    /// <summary>An (index, count) pair does not describe a range inside the collection.</summary>
    [DoesNotReturn]
    internal static void ThrowInvalidOffsetLength() => throw new ArgumentException(SR.InvalidOffsetLength);

    /// <summary>
    /// A range's lower bound is greater than its upper bound. As with
    /// <see cref="SortedSet{T}.GetViewBetween"/>, <see cref="ArgumentException.ParamName"/> is the lower-bound
    /// parameter; the message names the upper-bound parameter ("lowerValue: Must be less than or equal to upperValue.").
    /// </summary>
    [DoesNotReturn]
    internal static void ThrowLowerGreaterThanUpper(string lowerParamName, string upperParamName) =>
        throw new ArgumentException(string.Format(null, SR.LowerGreaterThanUpper, upperParamName), lowerParamName);

    [DoesNotReturn]
    internal static void ThrowArgumentNull(string paramName) => throw new ArgumentNullException(paramName);

    /// <summary>
    /// Throws <see cref="ArgumentNullException"/> if <paramref name="value"/> is <see langword="null"/>.
    /// Unlike <see cref="ArgumentNullException.ThrowIfNull(object?, string?)"/> it does not box a value
    /// type, and the JIT drops the check entirely for a non-nullable one.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ThrowIfNull<T>(T value, string paramName)
    {
        if (value is null)
        {
            ThrowArgumentNull(paramName);
        }
    }

    [DoesNotReturn]
    internal static void ThrowDuplicateKey<TKey>(TKey key, string paramName = "key") =>
        throw new ArgumentException(string.Format(null, SR.DuplicateKey, key), paramName);

    [DoesNotReturn]
    internal static void ThrowKeyNotFound<TKey>(TKey key) =>
        throw new KeyNotFoundException(string.Format(null, SR.KeyNotFound, key));

    /// <summary>A disjoint set was asked about an element that has not been added.</summary>
    [DoesNotReturn]
    internal static void ThrowElementNotInDisjointSet() => throw new KeyNotFoundException(SR.ElementNotInDisjointSet);

    #region Priority queues

    /// <summary>A handle is stale, default, or was issued by another queue.</summary>
    [DoesNotReturn]
    internal static void ThrowInvalidHandle(string paramName = "handle") => throw new ArgumentException(SR.InvalidHandle, paramName);

    /// <summary>A keyed queue was asked to add an element it already holds.</summary>
    [DoesNotReturn]
    internal static void ThrowDuplicateElement(string paramName) => throw new ArgumentException(SR.DuplicateElement, paramName);

    /// <summary>
    /// A monotone (radix) queue was given a priority below the lowest one it can still hold: the last dequeued
    /// priority, or the current minimum for a dequeue-then-enqueue.
    /// </summary>
    [DoesNotReturn]
    internal static void ThrowPriorityBelowFloor<TPriority>(TPriority priority, string paramName, TPriority floor) =>
        throw new ArgumentOutOfRangeException(paramName, priority, string.Format(null, SR.PriorityBelowLastDequeued, floor));

    /// <summary>A keyed queue was asked to update an element it does not hold.</summary>
    [DoesNotReturn]
    internal static void ThrowElementNotQueued<TElement>(TElement element) =>
        throw new KeyNotFoundException(string.Format(null, SR.ElementNotQueued, element));

    #endregion

    #region Segment trees

    /// <summary>A search predicate returned false for the identity element, so no prefix could satisfy it.</summary>
    [DoesNotReturn]
    internal static void ThrowPredicateRejectsIdentity(string paramName = "predicate") =>
        throw new ArgumentException(SR.PredicateRejectsIdentity, paramName);

    #endregion

    #region Order statistics and threshold searches

    [DoesNotReturn]
    internal static void ThrowThresholdIsNaN<T>(T threshold, string paramName = "threshold") =>
        throw new ArgumentOutOfRangeException(paramName, threshold, SR.ThresholdIsNaN);

    [DoesNotReturn]
    internal static void ThrowRankOutOfRange<TWeight>(TWeight rank, string paramName = "rank") =>
        throw new ArgumentOutOfRangeException(paramName, rank, SR.RankOutOfRange);

    [DoesNotReturn]
    internal static void ThrowQuantileOutOfRange<TFraction>(TFraction p, string paramName = "p") =>
        throw new ArgumentOutOfRangeException(paramName, p, SR.QuantileOutOfRange);

    [DoesNotReturn]
    internal static void ThrowWeightNotPositive<TWeight>(TWeight weight, string paramName = "weight") =>
        throw new ArgumentOutOfRangeException(paramName, weight, SR.WeightNotPositive);

    [DoesNotReturn]
    internal static void ThrowWeightExceedsStored<TWeight>(TWeight weight, TWeight stored, string paramName = "weight") =>
        throw new ArgumentOutOfRangeException(paramName, weight, string.Format(null, SR.WeightExceedsStored, stored));

    [DoesNotReturn]
    internal static void ThrowTotalWeightZero() => throw new InvalidOperationException(SR.TotalWeightZero);

    [DoesNotReturn]
    internal static void ThrowWeightOverflow() => throw new OverflowException(SR.WeightOverflow);

    [DoesNotReturn]
    internal static void ThrowEmptyBag() => throw new InvalidOperationException(SR.BagEmpty);

    [DoesNotReturn]
    internal static void ThrowBagOverflow() => throw new OverflowException(SR.BagOverflow);

    [DoesNotReturn]
    internal static void ThrowBagIndexOutOfRange(long index, string paramName = "index") =>
        throw new ArgumentOutOfRangeException(paramName, index, SR.BagIndexOutOfRange);

    #endregion

    #region Copying to arrays

    [DoesNotReturn]
    internal static void ThrowArrayTooSmall() => throw new ArgumentException(SR.ArrayTooSmall, "array");

    [DoesNotReturn]
    internal static void ThrowIncompatibleArrayType() => throw new ArgumentException(SR.IncompatibleArrayType, "array");

    #endregion
}
