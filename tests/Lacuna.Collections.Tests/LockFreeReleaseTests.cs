using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Tests;

/// <summary>
/// A lock-free collection lets go of an item once it is removed, whichever members were called while it was there.
/// Each case adds an item, calls one reading member, removes the item, and asks the garbage collector whether
/// anything still refers to it.
/// </summary>
/// <remarks>
/// Two kinds of retention are documented, and are tested as such rather than as leaks. A peek or a snapshot of a
/// <see cref="LockFreeQueue{T}"/> keeps the segment's items until every thread has moved past the segment. A removed
/// set item or dictionary key keeps its entry until the table is next copied.
/// </remarks>
public class LockFreeReleaseTests
{
    public enum Read
    {
        Nothing,
        IsEmpty,
        TryPeek,
        Count,
        ToArray,
        Enumeration,
    }

    // ---- Released by the removal itself ----

    [Theory]
    [InlineData(Read.Nothing)]
    [InlineData(Read.IsEmpty)]
    [InlineData(Read.Count)]
    public void Queue_ReleasesADequeuedItem(Read read) =>
        AssertReleased(new LockFreeQueue<object>(), static (queue, item) => queue.Enqueue(item), queue => ReadQueue(queue, read), static (queue, _) => queue.TryDequeue(out object? _));

    [Theory]
    [InlineData(Read.Nothing)]
    [InlineData(Read.IsEmpty)]
    [InlineData(Read.TryPeek)]
    [InlineData(Read.Count)]
    [InlineData(Read.ToArray)]
    [InlineData(Read.Enumeration)]
    public void Stack_ReleasesAPoppedItem(Read read)
    {
        Action<LockFreeStack<object>> observe = stack => Consume(read switch
        {
            Read.IsEmpty => stack.IsEmpty,
            Read.TryPeek => stack.TryPeek(out _),
            Read.Count => stack.Count,
            Read.ToArray => stack.ToArray().Length,
            Read.Enumeration => CountByEnumerating(stack),
            _ => null,
        });
        AssertReleased(new LockFreeStack<object>(), static (stack, item) => stack.Push(item), observe, static (stack, _) => stack.TryPop(out object? _));
        AssertReleased(new LockFreeStack<object>(), static (stack, item) => stack.Push(item), observe, static (stack, _) => stack.TryPopRange(new object[1]) == 1);
    }

    [Theory]
    [InlineData(false, Read.Nothing)]
    [InlineData(false, Read.IsEmpty)]
    [InlineData(false, Read.TryPeek)]
    [InlineData(false, Read.Count)]
    [InlineData(true, Read.Nothing)]
    [InlineData(true, Read.IsEmpty)]
    [InlineData(true, Read.TryPeek)]
    [InlineData(true, Read.Count)]
    public void BoundedQueue_ReleasesADequeuedItem(bool singleProducerSingleConsumer, Read read)
    {
        Action<LockFreeBoundedQueue<object>> observe = queue => Consume(read switch
        {
            Read.IsEmpty => queue.IsEmpty,
            Read.TryPeek => queue.TryPeek(out _),
            Read.Count => queue.Count,
            _ => null,
        });
        AssertReleased(new LockFreeBoundedQueue<object>(8, singleProducerSingleConsumer), static (queue, item) => Assert.True(queue.TryEnqueue(item)), observe, static (queue, _) => queue.TryDequeue(out object? _));
        AssertReleased(new LockFreeBoundedQueue<object>(8, singleProducerSingleConsumer), static (queue, item) => Assert.True(queue.TryEnqueue(item)), observe, static (queue, _) => queue.TryDequeueRange(new object[1]) == 1);
    }

    /// <summary>A dictionary lets go of a removed value at once, though its key's entry stays.</summary>
    [Theory]
    [InlineData(Read.Nothing)]
    [InlineData(Read.IsEmpty)]
    [InlineData(Read.TryPeek)]
    [InlineData(Read.Count)]
    [InlineData(Read.ToArray)]
    [InlineData(Read.Enumeration)]
    public void Dictionary_ReleasesARemovedOrReplacedValue(Read read)
    {
        Action<LockFreeDictionary<int, object>> observe = dictionary => Consume(read switch
        {
            Read.IsEmpty => dictionary.IsEmpty,
            Read.TryPeek => dictionary.TryGetValue(1, out _),
            Read.Count => dictionary.Count,
            Read.ToArray => dictionary.ToArray().Length + dictionary.Keys.Count + dictionary.Values.Count,
            Read.Enumeration => CountByEnumerating(dictionary),
            _ => null,
        });
        AssertReleased(new LockFreeDictionary<int, object>(), static (dictionary, item) => dictionary[1] = item, observe, static (dictionary, _) => dictionary.TryRemove(1, out object? _));
        AssertReleased(new LockFreeDictionary<int, object>(), static (dictionary, item) => dictionary[1] = item, observe, static (dictionary, item) => dictionary.TryUpdate(1, "new", item));
    }

    // ---- Released later, as documented ----

    /// <summary>Peeks and snapshots preserve the segment they read. Its items go when the queue moves past it.</summary>
    [Theory]
    [InlineData(Read.TryPeek)]
    [InlineData(Read.ToArray)]
    [InlineData(Read.Enumeration)]
    public void Queue_ReleasesAnItemAPeekOrSnapshotSaw_OnceItMovesPastTheSegment(Read read) =>
        AssertReleased(
            new LockFreeQueue<object>(),
            static (queue, item) => queue.Enqueue(item),
            queue => ReadQueue(queue, read),
            static (queue, _) =>
            {
                bool removed = queue.TryDequeue(out object? _);

                // The first segment has 32 cells.
                for (int i = 0; i < 100; i++)
                {
                    queue.Enqueue("later");
                    Assert.True(queue.TryDequeue(out object? _));
                }

                return removed;
            });

    /// <summary>A removed item keeps its entry until the table is next copied: here, because it grows.</summary>
    [Theory]
    [InlineData(Read.Nothing)]
    [InlineData(Read.IsEmpty)]
    [InlineData(Read.TryPeek)]
    [InlineData(Read.Count)]
    [InlineData(Read.ToArray)]
    [InlineData(Read.Enumeration)]
    public void HashSet_ReleasesARemovedItem_OnceTheTableIsCopied(Read read) =>
        AssertReleased(
            new LockFreeHashSet<object>(),
            static (set, item) => Assert.True(set.Add(item)),
            set => Consume(read switch
            {
                Read.IsEmpty => set.IsEmpty,
                Read.TryPeek => set.Contains("absent"),
                Read.Count => set.Count,
                Read.ToArray => set.ToArray().Length,
                Read.Enumeration => CountByEnumerating(set),
                _ => null,
            }),
            static (set, item) =>
            {
                bool removed = set.Remove(item);
                for (int i = 0; i < 100; i++)
                {
                    Assert.True(set.Add(i));
                }

                return removed;
            });

    [Theory]
    [InlineData(Read.Nothing)]
    [InlineData(Read.IsEmpty)]
    [InlineData(Read.TryPeek)]
    [InlineData(Read.Count)]
    [InlineData(Read.ToArray)]
    [InlineData(Read.Enumeration)]
    public void Dictionary_ReleasesARemovedKey_OnceTheTableIsCopied(Read read)
    {
        AssertKeyReleased(1);        // packed values
        AssertKeyReleased("value");  // boxed values

        void AssertKeyReleased<TValue>(TValue value) =>
            AssertReleased(
                new LockFreeDictionary<object, TValue>(),
                (dictionary, item) => Assert.True(dictionary.TryAdd(item, value)),
                dictionary => Consume(read switch
                {
                    Read.IsEmpty => dictionary.IsEmpty,
                    Read.TryPeek => dictionary.ContainsKey("absent"),
                    Read.Count => dictionary.Count,
                    Read.ToArray => dictionary.ToArray().Length + dictionary.Keys.Count + dictionary.Values.Count,
                    Read.Enumeration => CountByEnumerating(dictionary),
                    _ => null,
                }),
                (dictionary, item) =>
                {
                    bool removed = dictionary.TryRemove(item, out _);
                    for (int i = 0; i < 100; i++)
                    {
                        Assert.True(dictionary.TryAdd(i, value));
                    }

                    return removed;
                });
    }

    // ---- Helpers ----

    private static void ReadQueue(LockFreeQueue<object> queue, Read read) => Consume(read switch
    {
        Read.IsEmpty => queue.IsEmpty,
        Read.TryPeek => queue.TryPeek(out _),
        Read.Count => queue.Count,
        Read.ToArray => queue.ToArray().Length,
        Read.Enumeration => CountByEnumerating(queue),
        _ => null,
    });

    /// <summary>
    /// Adds a new object to <paramref name="collection"/>, reads, removes the object, and asserts that nothing holds
    /// it any more while the collection lives on.
    /// </summary>
    private static void AssertReleased<TCollection>(
        TCollection collection,
        Action<TCollection, object> add,
        Action<TCollection> read,
        Func<TCollection, object, bool> remove)
        where TCollection : class
    {
        WeakReference item = AddReadRemove(collection, add, read, remove);
        for (int i = 0; i < 3 && item.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(item.IsAlive, "The collection still refers to an item that was removed from it.");
        GC.KeepAlive(collection);
    }

    /// <summary>A method of its own, never inlined, so that no local or register of the test keeps the object alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddReadRemove<TCollection>(
        TCollection collection,
        Action<TCollection, object> add,
        Action<TCollection> read,
        Func<TCollection, object, bool> remove)
    {
        var item = new object();
        add(collection, item);
        read(collection);
        Assert.True(remove(collection, item));
        return new WeakReference(item);
    }

    private static int CountByEnumerating<TItem>(IEnumerable<TItem> items)
    {
        int count = 0;
        foreach (TItem item in items)
        {
            count++;
        }

        return count;
    }

    /// <summary>Uses a result, so that the read that made it is called.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume(object? result) => GC.KeepAlive(result);
}
