using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Tests;

/// <summary>The stack's API, one thread at a time: results, arguments, snapshots, the elimination path and parity with <see cref="ConcurrentStack{T}"/>.</summary>
public class LockFreeStackTests
{
    [Fact]
    public void NewStack_IsEmpty()
    {
        var stack = new LockFreeStack<int>();
        Assert.True(stack.IsEmpty);
        Assert.Empty(stack);
        Assert.False(stack.TryPop(out _));
        Assert.False(stack.TryPeek(out _));
        Assert.Equal(0, stack.TryPopRange(new int[3]));
        Assert.Empty(stack.ToArray());
        Assert.False(stack.HasEliminationArray);
        stack.CheckInvariants();
    }

    [Fact]
    public void PushAndPop_AreLastInFirstOut()
    {
        var stack = new LockFreeStack<int>();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        Assert.Equal(3, stack.Count);
        Assert.False(stack.IsEmpty);
        Assert.True(stack.TryPeek(out int top));
        Assert.Equal(3, top);
        Assert.Equal([3, 2, 1], stack.ToArray());
        Assert.Equal([3, 2, 1], stack);
        Assert.True(stack.TryPop(out int popped));
        Assert.Equal(3, popped);
        Assert.Equal([2, 1], stack);
        stack.CheckInvariants();
    }

    [Fact]
    public void FromCollection_PushesInOrder_LastOnTop()
    {
        var stack = new LockFreeStack<string>(["a", "b", "c"]);
        Assert.Equal(["c", "b", "a"], stack.ToArray());
        Assert.Equal(new ConcurrentStack<string>(["a", "b", "c"]).ToArray(), stack.ToArray());
        Assert.Throws<ArgumentNullException>(() => new LockFreeStack<int>(null!));
    }

    [Fact]
    public void NullItems_AreOrdinaryItems()
    {
        var stack = new LockFreeStack<string?>();
        stack.Push(null);
        stack.Push("x");
        Assert.Equal(new string?[] { "x", null }, stack.ToArray());
        Assert.True(stack.TryPop(out _));
        Assert.True(stack.TryPop(out string? item));
        Assert.Null(item);
    }

    [Fact]
    public void PushRange_PutsTheLastItemOnTop_AsConcurrentStackDoes()
    {
        var ours = new LockFreeStack<int>();
        var theirs = new ConcurrentStack<int>();
        ours.Push(0);
        theirs.Push(0);
        ours.PushRange([1, 2, 3]);
        theirs.PushRange([1, 2, 3]);
        ours.PushRange([9, 4, 5, 9], 1, 2);
        theirs.PushRange([9, 4, 5, 9], 1, 2);
        ours.PushRange(ReadOnlySpan<int>.Empty);
        ours.PushRange([], 0, 0);
        Assert.Equal(theirs.ToArray(), ours.ToArray());
        Assert.Equal([5, 4, 3, 2, 1, 0], ours.ToArray());
        ours.PushRange([6, 7]);
        Assert.Equal([7, 6, 5], ours.Take(3));
        ours.CheckInvariants();
    }

    [Fact]
    public void TryPopRange_TakesFromTheTop_AsConcurrentStackDoes()
    {
        var ours = new LockFreeStack<int>(Enumerable.Range(1, 5));
        var theirs = new ConcurrentStack<int>(Enumerable.Range(1, 5));
        int[] a = new int[4];
        int[] b = new int[4];
        Assert.Equal(theirs.TryPopRange(b, 1, 2), ours.TryPopRange(a, 1, 2));
        Assert.Equal(b, a);
        Assert.Equal([0, 5, 4, 0], a);
        Assert.Equal(theirs.TryPopRange(b), ours.TryPopRange(a));
        Assert.Equal(b, a);
        Assert.Equal([3, 2, 1, 0], a);
        Assert.True(ours.IsEmpty);
        Assert.Equal(0, ours.TryPopRange(a));
        ours.Push(8);
        Assert.Equal(0, ours.TryPopRange(a, 0, 0));
        Assert.Equal(0, ours.TryPopRange(Span<int>.Empty));
        Span<int> span = stackalloc int[2];
        Assert.Equal(1, ours.TryPopRange(span));
        Assert.Equal(8, span[0]);
    }

    [Fact]
    public void RangeArguments_AreCheckedAsConcurrentStacksAre()
    {
        var stack = new LockFreeStack<int>();
        foreach (var call in new (Action Ours, Action Theirs)[]
        {
            (() => stack.PushRange(null!), () => new ConcurrentStack<int>().PushRange(null!)),
            (() => stack.PushRange(null!, 0, 0), () => new ConcurrentStack<int>().PushRange(null!, 0, 0)),
            (() => stack.PushRange([1], -1, 1), () => new ConcurrentStack<int>().PushRange([1], -1, 1)),
            (() => stack.PushRange([1], 0, -1), () => new ConcurrentStack<int>().PushRange([1], 0, -1)),
            (() => stack.PushRange([1], 1, 1), () => new ConcurrentStack<int>().PushRange([1], 1, 1)),
            (() => stack.TryPopRange(null!), () => new ConcurrentStack<int>().TryPopRange(null!)),
            (() => stack.TryPopRange([1], -1, 1), () => new ConcurrentStack<int>().TryPopRange([1], -1, 1)),
            (() => stack.TryPopRange([1], 0, 2), () => new ConcurrentStack<int>().TryPopRange([1], 0, 2)),
        })
        {
            Exception theirs = Assert.ThrowsAny<Exception>(call.Theirs);
            Exception ours = Assert.ThrowsAny<Exception>(call.Ours);
            Assert.IsAssignableFrom(ours.GetType(), theirs);
        }

        Assert.True(stack.IsEmpty);
    }

    [Fact]
    public void Clear_EmptiesTheStack()
    {
        var stack = new LockFreeStack<int>(Enumerable.Range(0, 100));
        stack.Clear();
        Assert.True(stack.IsEmpty);
        Assert.Empty(stack);
        stack.Push(1);
        Assert.Equal([1], stack);
    }

    [Fact]
    public void Enumeration_IsASnapshot()
    {
        var stack = new LockFreeStack<int>([1, 2, 3]);
        LockFreeStack<int>.Enumerator e = stack.GetEnumerator();
        stack.Push(4);
        stack.TryPop(out _);
        stack.TryPop(out _);
        stack.Clear();
        var seen = new List<int>();
        while (e.MoveNext())
        {
            seen.Add(e.Current);
        }

        Assert.Equal([3, 2, 1], seen);
        Assert.False(e.MoveNext());
        e.Reset();
        Assert.True(e.MoveNext());
        Assert.Equal(3, e.Current);
        e.Dispose();

        IEnumerator boxed = ((IEnumerable)new LockFreeStack<int>([5])).GetEnumerator();
        Assert.True(boxed.MoveNext());
        Assert.Equal(5, boxed.Current);
    }

    [Fact]
    public void CopyTo_CopiesASnapshot_TopFirst()
    {
        var stack = new LockFreeStack<int>([1, 2, 3]);
        int[] array = new int[5];
        stack.CopyTo(array, 1);
        Assert.Equal([0, 3, 2, 1, 0], array);
        Assert.Throws<ArgumentNullException>(() => stack.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => stack.CopyTo(array, -1));
        Assert.Throws<ArgumentException>(() => stack.CopyTo(array, 3));

        object[] objects = new object[3];
        ((ICollection)stack).CopyTo(objects, 0);
        Assert.Equal([3, 2, 1], objects);
    }

    [Fact]
    public void Interfaces_BehaveAsConcurrentStacks()
    {
        IProducerConsumerCollection<int> collection = new LockFreeStack<int>();
        Assert.True(collection.TryAdd(1));
        Assert.True(collection.TryAdd(2));
        Assert.True(collection.TryTake(out int item));
        Assert.Equal(2, item);
        Assert.Single(collection);
        Assert.Equal([1], collection.ToArray());

        var nonGeneric = (ICollection)collection;
        Assert.False(nonGeneric.IsSynchronized);
        Assert.Throws<NotSupportedException>(() => nonGeneric.SyncRoot);
        Assert.Throws<NotSupportedException>(() => ((ICollection)new ConcurrentStack<int>()).SyncRoot);

        IReadOnlyCollection<int> readOnly = new LockFreeStack<int>([1, 2]);
        Assert.Equal(2, readOnly.Count);
    }

    [Fact]
    public void Elimination_HandsAPushedItemToAPop()
    {
        // One thread offers items in the elimination array; another pops through it. An offer that times out goes on
        // the top instead. Every item comes out exactly once, and the ones whose offer was taken came out of the array.
        //
        // An offer waits only a few microseconds, so on a busy machine 2,000 can go by while the popper has no processor.
        // The pusher then goes on until one is taken. It gives up well before the watchdog does, so that a stack that
        // never eliminates fails the assertion below, not by timing out.
        const int Offers = 2_000;
        const int Batch = 100;
        TimeSpan patience = Concurrency.Watchdog.DefaultLimit / 4;
        var stack = new LockFreeStack<int>();
        var popped = new ConcurrentQueue<(int Item, bool Eliminated)>();
        bool done = false;
        using var watchdog = Concurrency.Watchdog.Start("one pusher, one popper", 0);
        using var popping = new ManualResetEventSlim();
        var popper = watchdog.Worker("popper", () =>
        {
            popping.Set();
            while ((!Volatile.Read(ref done) || !stack.IsEmpty) && !watchdog.Expired)
            {
                if (stack.TryPopViaElimination(out int item, out bool eliminated))
                {
                    popped.Enqueue((item, eliminated));
                }
            }
        });
        popper.Start();

        var handedOver = new List<int>();
        int pushed = 0;
        var pusher = watchdog.Worker("pusher", () =>
        {
            popping.Wait(watchdog.Token);
            var clock = Stopwatch.StartNew();
            bool GoOn() => clock.Elapsed < patience && !watchdog.Expired;
            while (handedOver.Count < 20 && (pushed < Offers || (handedOver.Count == 0 && GoOn())))
            {
                if (stack.PushViaElimination(++pushed))
                {
                    handedOver.Add(pushed);
                }

                // Past the first offers, let the popper empty the stack after each batch, so it holds at most
                // Offers + Batch items however long the popper is kept waiting.
                if (pushed >= Offers && pushed % Batch == 0)
                {
                    do
                    {
                        Thread.Sleep(1);
                    }
                    while (!stack.IsEmpty && GoOn());
                }
            }

            Volatile.Write(ref done, true);
        });
        pusher.Start();
        watchdog.Join([pusher, popper]);

        Assert.True(handedOver.Count > 0, $"No pop took any of the {pushed:N0} items offered in the elimination array.");
        Assert.Equal(handedOver, popped.Where(p => p.Eliminated).Select(p => p.Item));
        int[] all = [.. popped.Select(p => p.Item).Order()];
        Assert.Equal(Enumerable.Range(1, pushed), all);
        Assert.True(stack.HasEliminationArray);
        stack.CheckInvariants();
    }

    [Fact]
    public void Elimination_WithNoPartner_PushesOnTheTop_AndShrinksTheWidth()
    {
        var stack = new LockFreeStack<int>();
        Assert.False(stack.PushViaElimination(7));
        Assert.Equal([7], stack.ToArray());
        (int width, int slots) = stack.EliminationWidth();
        Assert.Equal(1, width);
        Assert.InRange(slots, 1, 16);
        Assert.True(stack.TryPopViaElimination(out int item, out bool eliminated));
        Assert.Equal(7, item);
        Assert.False(eliminated);
        Assert.False(stack.TryPopViaElimination(out _, out _));
        stack.CheckInvariants();
    }

    [Fact]
    public void PublicSurface_CoversConcurrentStacks()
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
                .Where(m => m.Name != "GetEnumerator")   // ours returns a struct enumerator
                .Select(Signature),
        ];

        HashSet<string> ours = Surface(typeof(LockFreeStack<>));
        HashSet<string> theirs = Surface(typeof(ConcurrentStack<>));
        Assert.Contains("TryPopRange(T[], Int32, Int32)", theirs);
        Assert.Contains(".ctor(IEnumerable<T>)", theirs);
        Assert.Contains("IsEmpty", theirs);
        Assert.True(theirs.Count >= 14, $"Only {theirs.Count} members compared.");
        string[] missing = [.. theirs.Where(s => !ours.Contains(s)).Order()];
        Assert.True(missing.Length == 0, "Missing: " + string.Join("; ", missing));
        Assert.True(typeof(IProducerConsumerCollection<int>).IsAssignableFrom(typeof(LockFreeStack<int>)));
        Assert.True(typeof(IReadOnlyCollection<int>).IsAssignableFrom(typeof(LockFreeStack<int>)));
    }

    [Fact]
    public void Debugger_ShowsCountAndItems()
    {
        Assert.Equal("Count = {Count}", typeof(LockFreeStack<int>).GetCustomAttribute<DebuggerDisplayAttribute>()!.Value);
        Type proxy = Type.GetType(typeof(LockFreeStack<int>).GetCustomAttribute<DebuggerTypeProxyAttribute>()!.ProxyTypeName)!;
        Assert.Equal(typeof(CollectionDebugView<>), proxy);
        Assert.Equal([2, 1], new CollectionDebugView<int>(new LockFreeStack<int>([1, 2])).Items);
    }
}
