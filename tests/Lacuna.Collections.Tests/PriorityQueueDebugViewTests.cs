using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

public class PriorityQueueDebugViewTests
{
    public static TheoryData<string> Kinds() => ["indexed", "keyed", "interval", "keyed interval", "radix", "keyed radix"];

    private static IPriorityQueue<string, int> Create(string kind) => kind switch
    {
        "indexed" => new IndexedPriorityQueue<string, int>(),
        "keyed" => new KeyedPriorityQueue<string, int>(),
        "interval" => new IntervalHeap<string, int>(),
        "keyed interval" => new KeyedIntervalHeap<string, int>(),
        "radix" => new RadixHeap<string, int>(),
        "keyed radix" => new KeyedRadixHeap<string, int>(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryQueue_ShowsItsEntriesInDequeueOrder(string kind)
    {
        IPriorityQueue<string, int> queue = Create(kind);
        queue.Enqueue("c", 3);
        queue.Enqueue("a", 1);
        queue.Enqueue("b", 2);

        var view = new PriorityQueueDebugView<string, int>((IOrderedSnapshot<string, int>)queue);
        Assert.Equal([("a", 1), ("b", 2), ("c", 3)], view.Items);
    }

    [Fact]
    public void NullQueue_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new PriorityQueueDebugView<string, int>(null!));
}
