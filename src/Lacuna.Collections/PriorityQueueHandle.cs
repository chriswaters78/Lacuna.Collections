using System.Diagnostics;

namespace Lacuna.Collections;

/// <summary>
/// Identifies one entry in an <see cref="IUpdatablePriorityQueue{TElement, TPriority}"/>, so that
/// the entry's priority can be changed, or the entry removed, without searching for it.
/// </summary>
/// <remarks>
/// <para>
/// A handle is returned by <see cref="IUpdatablePriorityQueue{TElement, TPriority}.Enqueue(TElement, TPriority)"/>
/// and stays valid until its entry leaves the queue (it is dequeued, removed, evicted or cleared).
/// After that the handle is stale: <c>Contains</c> returns <see langword="false"/> and members that
/// need a live entry throw <see cref="ArgumentException"/>. Queues reuse storage, so every handle
/// carries a generation number; a stale handle never refers to a later entry by accident.
/// </para>
/// <para>
/// A handle is only meaningful to the queue that issued it. It records that queue's id, so a queue
/// recognizes a handle from another queue as foreign. <see langword="default"/> is never valid.
/// </para>
/// </remarks>
[DebuggerDisplay("{ToString(),nq}")]
public readonly struct PriorityQueueHandle : IEquatable<PriorityQueueHandle>
{
    /// <summary>The last queue id handed out by <see cref="NewQueueId"/>.</summary>
    private static int s_lastQueueId;

    /// <summary>Creates a handle issued by the queue whose id is <paramref name="queueId"/>.</summary>
    internal PriorityQueueHandle(int slot, int generation, int queueId)
    {
        Slot = slot;
        Generation = generation;
        QueueId = queueId;
    }

    /// <summary>The index of the entry's storage slot within the issuing queue.</summary>
    internal int Slot { get; }

    /// <summary>The slot's generation when the handle was issued. Never 0 for a handle a queue issued.</summary>
    internal int Generation { get; }

    /// <summary>
    /// The id of the issuing queue, from <see cref="NewQueueId"/>. Never 0 for a handle a queue issued.
    /// A queue accepts a handle only if this matches its own id.
    /// </summary>
    internal int QueueId { get; }

    /// <summary>Gets whether this is the <see langword="default"/> handle, which no queue ever issues.</summary>
    public bool IsDefault => Generation == 0;

    /// <summary>Returns a new queue id, unique within the process (until 2^32 queues have been created). Never 0.</summary>
    internal static int NewQueueId()
    {
        int id;
        do
        {
            id = Interlocked.Increment(ref s_lastQueueId);
        }
        while (id == 0);

        return id;
    }

    /// <inheritdoc/>
    public bool Equals(PriorityQueueHandle other)
        => Slot == other.Slot && Generation == other.Generation && QueueId == other.QueueId;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is PriorityQueueHandle other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Slot, Generation, QueueId);

    /// <summary>Returns whether two handles identify the same entry.</summary>
    public static bool operator ==(PriorityQueueHandle left, PriorityQueueHandle right) => left.Equals(right);

    /// <summary>Returns whether two handles identify different entries.</summary>
    public static bool operator !=(PriorityQueueHandle left, PriorityQueueHandle right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString()
        => IsDefault ? "PriorityQueueHandle(default)" : $"PriorityQueueHandle({Slot}:{Generation}, queue {QueueId})";
}
