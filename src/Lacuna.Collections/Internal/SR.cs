namespace Lacuna.Collections.Internal;

/// <summary>
/// Exception messages, worded to match the base class library where an equivalent exists.
/// Messages more than one collection uses live here; the class is partial so a collection can keep
/// messages only it uses in its own SR.*.cs file. <see cref="ThrowHelper"/> throws most of them.
/// </summary>
internal static partial class SR
{
    // Collections in general.
    internal const string CollectionModified = "Collection was modified; enumeration operation may not execute.";
    internal const string IndexMustBeLessOrEqual = "Index was out of range. Must be non-negative and less than or equal to the size of the collection.";
    internal const string IndexOutOfRange = "Index was out of range. Must be non-negative and less than the size of the collection.";
    internal const string InvalidOffsetLength = "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.";

    /// <summary>Format item {0} is the name of the upper-bound parameter.</summary>
    internal const string LowerGreaterThanUpper = "Must be less than or equal to {0}.";
    internal const string ListEmpty = "The list is empty.";
    internal const string SingleProducerBroken = "Two threads enqueued at the same time on a LockFreeBoundedQueue created for one producer and one consumer. The queue's contents are now undefined.";
    internal const string SingleConsumerBroken = "Two threads dequeued at the same time on a LockFreeBoundedQueue created for one producer and one consumer. The queue's contents are now undefined.";
    internal const string SyncRootNotSupported = "The SyncRoot property may not be used for the synchronization of concurrent collections.";

    // Alternate lookups.
    internal const string IncompatibleComparer = "The collection's comparer does not support the requested operation.";

    // Copying to arrays.
    internal const string ArrayTooSmall = "Destination array is not long enough to copy all the items in the collection. Check array index and length.";
    internal const string IncompatibleArrayType = "Target array type is not compatible with the type of items in the collection.";
    internal const string MultiDimensionalArray = "Only single dimensional arrays are supported for the requested action.";
    internal const string NonZeroLowerBound = "The lower bound of target array must be zero.";

    // Dictionaries.

    /// <summary>Format item {0} is the key.</summary>
    internal const string DuplicateKey = "An item with the same key has already been added. Key: {0}";

    /// <summary>Format item {0} is the key.</summary>
    internal const string KeyNotFound = "The given key '{0}' was not present in the dictionary.";
    internal const string KeyCollectionSet = "Mutating a key collection derived from a dictionary is not allowed.";
    internal const string ValueCollectionSet = "Mutating a value collection derived from a dictionary is not allowed.";

    // Disjoint sets.
    internal const string ElementNotInDisjointSet = "The element is not in the disjoint set. Add it before using it.";

    // Priority queues.
    internal const string DuplicateElement = "The element is already in the queue.";

    /// <summary>Format item {0} is the element.</summary>
    internal const string ElementNotQueued = "The element '{0}' is not in the queue.";
    internal const string EmptyQueue = "Queue empty.";
    internal const string InvalidHandle = "The handle does not identify an entry in this queue. The entry may have been dequeued or removed, or the handle may come from another queue.";

    // Segment trees.
    internal const string PredicateRejectsIdentity = "The predicate must return true for the identity element, which is the aggregate of an empty range.";
}
