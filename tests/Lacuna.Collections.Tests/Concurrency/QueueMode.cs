namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>The promise a <see cref="LockFreeBoundedQueue{T}"/> is created with.</summary>
public enum QueueMode
{
    /// <summary>No promise: any number of producers and consumers.</summary>
    Multi,

    /// <summary>One producer and one consumer at a time.</summary>
    SingleProducerSingleConsumer,
}

internal static class QueueModeExtensions
{
    public static LockFreeBoundedQueue<T> Create<T>(this QueueMode mode, int capacity) =>
        mode == QueueMode.Multi
            ? new LockFreeBoundedQueue<T>(capacity)
            : new LockFreeBoundedQueue<T>(capacity, singleProducerSingleConsumer: true);
}
