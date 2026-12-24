using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

/// <summary>The queue's API, one thread at a time: results, arguments, segments, snapshots and parity with <see cref="ConcurrentQueue{T}"/>.</summary>
public class LockFreeQueueTests
{
    [Fact]
    public void NewQueue_IsEmpty()
    {
        var queue = new LockFreeQueue<int>();
        Assert.True(queue.IsEmpty);
        Assert.Empty(queue);
        Assert.False(queue.TryDequeue(out _));
        Assert.False(queue.TryPeek(out _));
        Assert.Empty(queue.ToArray());
        queue.CheckInvariants();
    }

    [Fact]
    public void Items_ComeOut_FirstInFirstOut()
    {
        var queue = new LockFreeQueue<int>();
        queue.Enqueue(1);
        queue.Enqueue(2);
        queue.Enqueue(3);

        Assert.False(queue.IsEmpty);
        Assert.Equal(3, queue.Count);
        Assert.True(queue.TryPeek(out int peeked));
        Assert.Equal(1, peeked);
        Assert.Equal([1, 2, 3], queue.ToArray());
        Assert.True(queue.TryDequeue(out int first));
        Assert.Equal(1, first);
        Assert.True(queue.TryDequeue(out int second));
        Assert.Equal(2, second);
        queue.Enqueue(4);
        Assert.Equal([3, 4], queue);
        queue.CheckInvariants();
    }

    [Fact]
    public void CollectionConstructor_KeepsTheOrder()
    {
        var queue = new LockFreeQueue<int>(Enumerable.Range(1, 5_000));
        Assert.Equal(5_000, queue.Count);
        Assert.Equal(Enumerable.Range(1, 5_000), queue.ToArray());
        Assert.True(queue.SegmentCount > 1);
        queue.CheckInvariants();
        Assert.Throws<ArgumentNullException>(() => new LockFreeQueue<int>(null!));
    }

    [Fact]
    public void NullItems_AreOrdinaryItems()
    {
        var queue = new LockFreeQueue<string?>();
        queue.Enqueue(null);
        queue.Enqueue("x");
        Assert.Equal(new string?[] { null, "x" }, queue.ToArray());
        Assert.True(queue.TryPeek(out string? peeked));
        Assert.Null(peeked);
        Assert.True(queue.TryDequeue(out string? item));
        Assert.Null(item);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1024)]
    public void ManySegments_KeepTheOrder(int maxSegmentSize)
    {
        // Tiny segments: an item at every segment boundary, a segment linked early at every middle.
        var queue = new LockFreeQueue<int>(maxSegmentSize);
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < 100; i++)
            {
                queue.Enqueue(i);
            }

            queue.CheckInvariants();
            Assert.Equal(100, queue.Count);
            Assert.Equal(Enumerable.Range(0, 100), queue.ToArray());
            for (int i = 0; i < 100; i++)
            {
                Assert.True(queue.TryPeek(out int peeked));
                Assert.Equal(i, peeked);
                Assert.True(queue.TryDequeue(out int item));
                Assert.Equal(i, item);
            }

            Assert.True(queue.IsEmpty);
            Assert.False(queue.TryDequeue(out _));
            queue.CheckInvariants();
        }
    }

    [Fact]
    public void Segments_StartSmall_AndDoubleUpTo1024()
    {
        var queue = new LockFreeQueue<int>();
        Assert.Equal(1, queue.SegmentCount);

        // 32 + 64 + 128 + 256 + 512 = 992 items fill five segments, and the next 1,024 fill a sixth. Each segment's
        // successor is linked by the enqueue at its middle, so the sixth already has a seventh.
        for (int i = 0; i < 992 + 1024; i++)
        {
            queue.Enqueue(i);
        }

        Assert.Equal([32, 64, 128, 256, 512, 1024, 1024], queue.SegmentSizes());

        // Linked at the middle, not before.
        var small = new LockFreeQueue<int>();
        for (int i = 0; i < 16; i++)
        {
            small.Enqueue(i);
        }

        Assert.Equal(1, small.SegmentCount);
        small.Enqueue(16);
        Assert.Equal(2, small.SegmentCount);
        queue.CheckInvariants();
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var queue = new LockFreeQueue<int>(Enumerable.Range(0, 3_000));
        queue.Clear();
        Assert.True(queue.IsEmpty);
        Assert.Empty(queue);
        queue.Enqueue(7);
        Assert.Equal([7], queue.ToArray());
        queue.CheckInvariants();
    }

    [Fact]
    public void Enumeration_IsASnapshot()
    {
        var queue = new LockFreeQueue<int>([1, 2, 3]);
        var seen = new List<int>();
        foreach (int item in queue)
        {
            seen.Add(item);
            queue.Enqueue(item * 10);   // not seen: the enumeration copied the queue first
        }

        Assert.Equal([1, 2, 3], seen);
        Assert.Equal([1, 2, 3, 10, 20, 30], queue.ToArray());

        IEnumerator nonGeneric = ((IEnumerable)queue).GetEnumerator();
        Assert.True(nonGeneric.MoveNext());
        Assert.Equal(1, nonGeneric.Current);
    }

    [Fact]
    public void CopyTo_CopiesHeadFirst_AndChecksItsArguments()
    {
        var queue = new LockFreeQueue<int>([1, 2, 3]);
        int[] array = new int[5];
        queue.CopyTo(array, 1);
        Assert.Equal([0, 1, 2, 3, 0], array);

        var reference = new ConcurrentQueue<int>([1, 2, 3]);
        foreach ((Type expected, Action ours, Action theirs) in new (Type, Action, Action)[]
        {
            (typeof(ArgumentNullException), () => queue.CopyTo(null!, 0), () => reference.CopyTo(null!, 0)),
            (typeof(ArgumentOutOfRangeException), () => queue.CopyTo(new int[5], -1), () => reference.CopyTo(new int[5], -1)),
            (typeof(ArgumentException), () => queue.CopyTo(new int[4], 2), () => reference.CopyTo(new int[4], 2)),
        })
        {
            Assert.IsType(expected, Record.Exception(ours), exactMatch: false);
            Assert.IsType(expected, Record.Exception(theirs), exactMatch: false);
        }

        object[] objects = new object[3];
        ((ICollection)queue).CopyTo(objects, 0);
        Assert.Equal(new object[] { 1, 2, 3 }, objects);
    }

    [Fact]
    public void Interfaces_BehaveAsConcurrentQueues()
    {
        IProducerConsumerCollection<int> collection = new LockFreeQueue<int>();
        Assert.True(collection.TryAdd(1));
        Assert.True(collection.TryAdd(2));
        Assert.True(collection.TryTake(out int item));
        Assert.Equal(1, item);
        Assert.Single(collection);
        Assert.Equal([2], collection.ToArray());

        ICollection nonGeneric = new LockFreeQueue<int>();
        Assert.False(nonGeneric.IsSynchronized);
        Assert.Throws<NotSupportedException>(() => nonGeneric.SyncRoot);
        Assert.Throws<NotSupportedException>(() => ((ICollection)new ConcurrentQueue<int>()).SyncRoot);

        IReadOnlyCollection<int> readOnly = new LockFreeQueue<int>([1, 2]);
        Assert.Equal(2, readOnly.Count);
    }

    [Fact]
    public void PublicSurface_CoversConcurrentQueues()
    {
        static string Signature(MemberInfo member) => member switch
        {
            MethodBase method => $"{(method.IsConstructor ? ".ctor" : method.Name)}({string.Join(", ", method.GetParameters().Select(p => Name(p.ParameterType)))})",
            PropertyInfo property => property.Name,
            _ => member.Name,
        };

        static string Name(Type type) =>
            type.IsByRef ? Name(type.GetElementType()!) + "&"
            : type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
            : type.Name;

        static HashSet<string> Surface(Type type) =>
        [
            .. type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m is MethodBase { IsSpecialName: false } or ConstructorInfo or PropertyInfo)
                .Select(Signature),
        ];

        HashSet<string> ours = Surface(typeof(LockFreeQueue<>));
        HashSet<string> theirs = Surface(typeof(ConcurrentQueue<>));
        Assert.Contains("TryPeek(T&)", theirs);
        Assert.Contains(".ctor(IEnumerable<T>)", theirs);
        Assert.Contains("IsEmpty", theirs);
        Assert.True(theirs.Count >= 11, $"Only {theirs.Count} members compared.");
        string[] missing = [.. theirs.Where(s => !ours.Contains(s)).Order()];
        Assert.True(missing.Length == 0, "Missing: " + string.Join("; ", missing));
        Assert.True(typeof(IProducerConsumerCollection<int>).IsAssignableFrom(typeof(LockFreeQueue<int>)));
        Assert.True(typeof(IReadOnlyCollection<int>).IsAssignableFrom(typeof(LockFreeQueue<int>)));
    }

    [Fact]
    public void Debugger_ShowsCountAndItems()
    {
        Assert.Equal("Count = {Count}", typeof(LockFreeQueue<int>).GetCustomAttribute<DebuggerDisplayAttribute>()!.Value);
        Type proxy = Type.GetType(typeof(LockFreeQueue<int>).GetCustomAttribute<DebuggerTypeProxyAttribute>()!.ProxyTypeName)!;
        Assert.Equal(typeof(CollectionDebugView<>), proxy);
        Assert.Equal([1, 2], new CollectionDebugView<int>(new LockFreeQueue<int>([1, 2])).Items);
    }
}
