namespace Lacuna.Collections.Tests;

/// <summary>
/// Every updatable queue must treat a handle issued by another queue, of the same type or not, as not
/// identifying any of its entries, even when slot and generation happen to match.
/// </summary>
public class PriorityQueueForeignHandleTests
{
    public static TheoryData<string, string> Pairs()
    {
        string[] kinds = ["IndexedPriorityQueue", "KeyedPriorityQueue", "IntervalHeap", "RadixHeap"];
        var data = new TheoryData<string, string>();
        foreach (string issuer in kinds)
        {
            foreach (string receiver in kinds)
            {
                data.Add(issuer, receiver);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void HandleFromAnotherQueue_IsForeign(string issuerKind, string receiverKind)
    {
        IUpdatablePriorityQueue<string, int> issuer = Create(issuerKind);
        IUpdatablePriorityQueue<string, int> receiver = Create(receiverKind);

        // Same element and priority in both, so the first entries tend to get the same slot and generation.
        PriorityQueueHandle foreign = issuer.Enqueue("a", 1);
        PriorityQueueHandle own = receiver.Enqueue("a", 1);

        Assert.NotEqual(own, foreign);
        Assert.True(issuer.Contains(foreign));
        Assert.True(receiver.Contains(own));

        Assert.False(receiver.Contains(foreign));
        Assert.False(receiver.TryGetPriority(foreign, out _));
        Assert.Throws<ArgumentException>("handle", () => receiver.GetElement(foreign));
        Assert.Throws<ArgumentException>("handle", () => receiver.GetPriority(foreign));
        Assert.Throws<ArgumentException>("handle", () => receiver.UpdatePriority(foreign, 0));
        Assert.Throws<ArgumentException>("handle", () => receiver.TryDecreasePriority(foreign, 0));
        Assert.False(receiver.Remove(foreign));
        Assert.False(receiver.Remove(foreign, out _, out _));

        // Nothing happened to the receiver's own entry.
        Assert.Equal(1, receiver.Count);
        Assert.Equal(1, receiver.GetPriority(own));
    }

    private static IUpdatablePriorityQueue<string, int> Create(string kind) => kind switch
    {
        "IndexedPriorityQueue" => new IndexedPriorityQueue<string, int>(),
        "KeyedPriorityQueue" => new KeyedPriorityQueue<string, int>(),
        "IntervalHeap" => new IntervalHeap<string, int>(),
        "RadixHeap" => new RadixHeap<string, int>(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
