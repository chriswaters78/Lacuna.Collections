namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>
/// What the parent process looks for on a child's heap: the collection under test, and what the workload knows
/// about which items are still in it.
/// </summary>
internal sealed class MemoryProbe
{
    /// <summary>The collection.</summary>
    public object? Subject;

    /// <summary>A second root, such as an open enumerator: what it alone keeps alive is reported separately.</summary>
    public object? Extra;

    /// <summary>
    /// For keyed collections: owner <c>i</c>'s keys with sequence numbers from <c>Low[i]</c> up to but not including
    /// <c>High[i]</c> are present. Items of an owner past the end of the array carry their own mark instead.
    /// </summary>
    public long[] Low = [];

    public long[] High = [];

    /// <summary>Set when a <c>Clear</c> has removed every item at once, marks or no marks.</summary>
    public bool Emptied;
}

/// <summary>An item or key: 32 bytes. Equal to any other with the same owner and sequence number.</summary>
internal sealed class Payload(int owner, long sequence) : IEquatable<Payload>
{
    /// <summary>The owner of items that carry their own mark (see <see cref="MemoryProbe.Low"/>).</summary>
    public const int Marked = int.MaxValue;

    public const int Bytes = 32;

    /// <summary>Set by whoever takes the item out of a queue or stack.</summary>
    public int Removed;

    public int Owner = owner;
    public long Sequence = sequence;

    public bool Equals(Payload? other) => other is not null && other.Sequence == Sequence && other.Owner == Owner;

    public override bool Equals(object? obj) => Equals(obj as Payload);

    public override int GetHashCode() => HashCode.Combine(Owner, Sequence);
}

/// <summary>A dictionary value.</summary>
internal sealed class PayloadValue(long number)
{
    public const int Bytes = 24;

    public readonly long Number = number;
}
