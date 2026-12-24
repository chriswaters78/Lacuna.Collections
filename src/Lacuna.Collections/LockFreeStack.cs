using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A last-in, first-out stack that any number of threads can push to and pop from at once, without locks, where a
/// push and a pop that collide can cancel out without touching the top of the stack.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// <para>
/// A Treiber stack, as <see cref="ConcurrentStack{T}"/> is: a linked list of immutable nodes whose top moves by
/// compare-and-swap. On top of it sits Hendler, Shavit and Yerushalmi's elimination array (SPAA 2004). A thread
/// goes there after losing a compare-and-swap on the top, and its next call goes there first. A push offers its node
/// in a random slot and waits for a pop to take it; a pop looks in a few slots and takes any node it finds. The pair
/// has then pushed and popped without touching the top, so under contention the stack keeps doing more work as
/// threads are added, where a plain Treiber stack serializes on one word. Uncontended, it does exactly what
/// <see cref="ConcurrentStack{T}"/> does.
/// </para>
/// <para>
/// <b>The wait.</b> A push in the array waits for a partner between about 1.4 and 6 µs: longer while offers are
/// being taken, shorter while they time out. While it waits, other threads have the top to themselves, so the
/// wait is also the push's backoff. It is the price of the throughput: measured with 2 to 4 threads, the slowest
/// 0.1% of calls took 11–12 µs, against about 4 µs with <see cref="ConcurrentStack{T}"/>; from 16 threads up the two
/// were alike. A thread that called a stack under contention may also make one such wait on its next call to any
/// stack.
/// </para>
/// <para>
/// <b>Thread safety and linearizability.</b> Every member is thread safe. <see cref="Push"/>, <see cref="TryPop"/>,
/// <see cref="TryPeek"/>, both range operations, <see cref="Clear"/>, <see cref="IsEmpty"/> and
/// <see cref="Count"/> are linearizable: each takes effect at one instant between its call and its return. A
/// push and a pop that meet in the elimination array take effect together, the push just before the pop, while both
/// are in flight. <see cref="ToArray"/>, <see cref="CopyTo"/> and enumeration see an exact snapshot: the stack as
/// it was at one instant, because nodes never change once pushed.
/// </para>
/// <para>
/// <b>Spreads.</b> While other threads use the stack, write <c>[one, .. stack.ToArray()]</c>, not <c>[one, .. stack]</c>, in a
/// collection expression: the compiler reads <see cref="Count"/> first and copies the items second, and if the two
/// disagree it throws or leaves empty items at the end.
/// </para>
/// <para>
/// <b>Progress.</b> Lock-free, with no exception: no member takes a lock or waits for another thread's operation
/// to finish. A thread retries only because another thread's compare-and-swap succeeded. A push waiting in the
/// elimination array waits for a partner only a bounded time, then withdraws and goes back to the top; nobody
/// waits for it.
/// </para>
/// <para>
/// <b>Memory.</b> Each push allocates a node (32 bytes for an <see cref="int"/>, 32 for a reference, more for a
/// larger struct), as <see cref="ConcurrentStack{T}"/> does. The first contended call allocates the elimination
/// array, about 2 KB, and nothing else ever is.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(CollectionDebugView<>))]
public sealed partial class LockFreeStack<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
{
    private Node? _head;

    /// <summary>The elimination array, made by the first call that loses a compare-and-swap on the top.</summary>
    private Exchanger? _exchanger;

    /// <summary>Initializes an empty stack.</summary>
    /// <remarks>Allocates nothing beyond the stack object.</remarks>
    public LockFreeStack()
    {
    }

    /// <summary>Initializes a stack holding the items of a collection, pushed in order: the last ends on top.</summary>
    /// <param name="collection">The items.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    public LockFreeStack(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        Node? head = null;
        foreach (T item in collection)
        {
            head = new Node(item) { Next = head };
        }

        _head = head;
    }

    /// <summary>The number of items: the length of the stack as it was at one instant during the call.</summary>
    /// <remarks>
    /// Linearizable. O(n): it counts the nodes of a snapshot, as <see cref="ConcurrentStack{T}.Count"/> does. To ask
    /// whether there is anything to pop, use <see cref="IsEmpty"/>, or just <see cref="TryPop"/>. Lock-free; doesn't
    /// allocate.
    /// </remarks>
    public int Count
    {
        get
        {
            int count = 0;
            for (Node? node = Volatile.Read(ref _head); node is not null; node = node.Next)
            {
                count++;
            }

            return count;
        }
    }

    /// <summary>Whether the stack is empty.</summary>
    /// <remarks>Linearizable. Wait-free: one read. Doesn't allocate.</remarks>
    public bool IsEmpty => Volatile.Read(ref _head) is null;

    bool ICollection.IsSynchronized => false;

    /// <summary>Not supported, as with <see cref="ConcurrentStack{T}"/>: the stack has no lock to share.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    object ICollection.SyncRoot => throw new NotSupportedException(SR.SyncRootNotSupported);

    /// <summary>Pushes an item onto the top.</summary>
    /// <param name="item">The item; <see langword="null"/> is allowed.</param>
    /// <remarks>
    /// <para>Linearizable. Lock-free. Allocates a node.</para>
    /// <para>
    /// Under contention, the push offers its node in the elimination array and waits up to about 6 µs for a pop to
    /// take it, before trying the top again (see the class remarks).
    /// </para>
    /// </remarks>
    public void Push(T item)
    {
        var node = new Node(item);
        if (ContentionHint.t_contended)
        {
            PushContended(node);
            return;
        }

        Node? head = Volatile.Read(ref _head);
        node.Next = head;
        if (Interlocked.CompareExchange(ref _head, node, head) != head)
        {
            ContentionHint.t_contended = true;
            PushContended(node);
        }
    }

    /// <summary>Pushes items onto the top in one step: the last item ends on top.</summary>
    /// <param name="items">The items.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Linearizable: other threads see all the items or none, adjacent and in order. Lock-free. Allocates a node per
    /// item. Range operations don't use the elimination array.
    /// </remarks>
    public void PushRange(T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        PushRange(new ReadOnlySpan<T>(items));
    }

    /// <summary>Pushes part of an array onto the top in one step: the last item ends on top.</summary>
    /// <param name="items">The array.</param>
    /// <param name="startIndex">The index of the first item to push.</param>
    /// <param name="count">The number of items to push.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startIndex"/> or <paramref name="count"/> is negative.</exception>
    /// <exception cref="ArgumentException">The range runs past the end of <paramref name="items"/>.</exception>
    /// <remarks>As <see cref="PushRange(T[])"/>.</remarks>
    public void PushRange(T[] items, int startIndex, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        CollectionHelpers.ValidateRange(startIndex, count, items.Length);
        PushRange(new ReadOnlySpan<T>(items, startIndex, count));
    }

    /// <summary>Pushes the items of a span onto the top in one step: the last item ends on top.</summary>
    /// <param name="items">The items.</param>
    /// <remarks>As <see cref="PushRange(T[])"/>.</remarks>
    public void PushRange(ReadOnlySpan<T> items)
    {
        if (items.IsEmpty)
        {
            return;
        }

        var bottom = new Node(items[0]);
        Node top = bottom;
        for (int i = 1; i < items.Length; i++)
        {
            top = new Node(items[i]) { Next = top };
        }

        var backoff = default(Backoff);
        while (true)
        {
            Node? head = Volatile.Read(ref _head);
            bottom.Next = head;
            ConcurrencyHooks.Point();
            if (Interlocked.CompareExchange(ref _head, top, head) == head)
            {
                return;
            }

            backoff.Spin();
        }
    }

    /// <summary>Pops the item on top, if there is one.</summary>
    /// <param name="result">The item, if the stack wasn't empty.</param>
    /// <returns><see langword="true"/> if an item was popped; <see langword="false"/> if the stack was empty.</returns>
    /// <remarks>
    /// <para>
    /// Linearizable: a <see langword="false"/> means the stack was empty at an instant during the call. Lock-free.
    /// Doesn't allocate.
    /// </para>
    /// <para>
    /// Under contention, the pop looks in the elimination array for a push waiting there, and takes its item if it
    /// finds one. It never waits there.
    /// </para>
    /// </remarks>
    public bool TryPop([MaybeNullWhen(false)] out T result)
    {
        if (ContentionHint.t_contended)
        {
            return TryPopContended(out result);
        }

        Node? head = Volatile.Read(ref _head);
        if (head is null)
        {
            result = default;
            return false;
        }

        if (Interlocked.CompareExchange(ref _head, head.Next, head) == head)
        {
            result = head.Value;
            return true;
        }

        ContentionHint.t_contended = true;
        return TryPopContended(out result);
    }

    /// <summary>Pops up to <paramref name="items"/>.Length items in one step, top first.</summary>
    /// <param name="items">Where the items go: the top item at index 0.</param>
    /// <returns>The number of items popped: 0 if the stack was empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Linearizable: the items were the top of the stack, adjacent and in order, at one instant. Lock-free. Doesn't
    /// allocate.
    /// </remarks>
    public int TryPopRange(T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return TryPopRange(new Span<T>(items));
    }

    /// <summary>Pops up to <paramref name="count"/> items in one step into part of an array, top first.</summary>
    /// <param name="items">The array.</param>
    /// <param name="startIndex">Where the top item goes.</param>
    /// <param name="count">The most items to pop.</param>
    /// <returns>The number of items popped: 0 if the stack was empty or <paramref name="count"/> is 0.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startIndex"/> or <paramref name="count"/> is negative.</exception>
    /// <exception cref="ArgumentException">The range runs past the end of <paramref name="items"/>.</exception>
    /// <remarks>As <see cref="TryPopRange(T[])"/>.</remarks>
    public int TryPopRange(T[] items, int startIndex, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        CollectionHelpers.ValidateRange(startIndex, count, items.Length);
        return TryPopRange(new Span<T>(items, startIndex, count));
    }

    /// <summary>Pops up to <paramref name="destination"/>.Length items in one step, top first.</summary>
    /// <param name="destination">Where the items go: the top item at index 0.</param>
    /// <returns>The number of items popped: 0 if the stack was empty or the span is.</returns>
    /// <remarks>As <see cref="TryPopRange(T[])"/>.</remarks>
    public int TryPopRange(Span<T> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        var backoff = default(Backoff);
        while (true)
        {
            Node? head = Volatile.Read(ref _head);
            if (head is null)
            {
                return 0;
            }

            int taken = 1;
            Node last = head;
            while (taken < destination.Length && last.Next is { } next)
            {
                last = next;
                taken++;
            }

            ConcurrencyHooks.Point();
            if (Interlocked.CompareExchange(ref _head, last.Next, head) == head)
            {
                Node node = head;
                for (int i = 0; i < taken; i++)
                {
                    destination[i] = node.Value;
                    node = node.Next!;
                }

                return taken;
            }

            backoff.Spin();
        }
    }

    /// <summary>Gets the item on top without popping it, if there is one.</summary>
    /// <param name="result">The item, if the stack wasn't empty.</param>
    /// <returns><see langword="true"/> if there was an item; <see langword="false"/> if the stack was empty.</returns>
    /// <remarks>Linearizable. Wait-free: one read. Doesn't allocate.</remarks>
    public bool TryPeek([MaybeNullWhen(false)] out T result)
    {
        Node? head = Volatile.Read(ref _head);
        if (head is null)
        {
            result = default;
            return false;
        }

        result = head.Value;
        return true;
    }

    /// <summary>Removes every item.</summary>
    /// <remarks>Linearizable: one atomic exchange of the top. Wait-free. Doesn't allocate.</remarks>
    public void Clear() => Interlocked.Exchange(ref _head, null);

    /// <summary>Copies the items to a new array, top first.</summary>
    /// <returns>The items as they were at one instant during the call.</returns>
    /// <remarks>An exact snapshot. Lock-free. Allocates the array.</remarks>
    public T[] ToArray()
    {
        Node? head = Volatile.Read(ref _head);
        int count = 0;
        for (Node? node = head; node is not null; node = node.Next)
        {
            count++;
        }

        var items = new T[count];
        int i = 0;
        for (Node? node = head; node is not null; node = node.Next)
        {
            items[i++] = node.Value;
        }

        return items;
    }

    /// <summary>Copies the items to an array, top first, starting at <paramref name="index"/>.</summary>
    /// <param name="array">The destination.</param>
    /// <param name="index">Where the top item goes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative or past the end.</exception>
    /// <exception cref="ArgumentException">The items don't fit.</exception>
    /// <remarks>An exact snapshot. Lock-free. Allocates a copy of the items when they fit, as <see cref="ToArray"/>.</remarks>
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        T[] items = ToArray();
        CollectionHelpers.ValidateCopyToArguments(items.Length, array, index);
        items.CopyTo(array, index);
    }

    void ICollection.CopyTo(Array array, int index)
    {
        T[] items = ToArray();
        CollectionHelpers.CopyTo(items, items.Length, array, index);
    }

    bool IProducerConsumerCollection<T>.TryAdd(T item)
    {
        Push(item);
        return true;
    }

    bool IProducerConsumerCollection<T>.TryTake([MaybeNullWhen(false)] out T item) => TryPop(out item);

    // ---- Contention: the elimination array ----

    private void PushContended(Node node)
    {
        var backoff = default(Backoff);
        while (true)
        {
            switch (Exchange().Offer(node))
            {
                case Offered.Taken:
                    return;
                case Offered.Collided:
                    backoff.Spin();
                    break;
                default:
                    // No pop came: contention has eased, so the next call tries the top first.
                    ContentionHint.t_contended = false;
                    break;
            }

            Node? head = Volatile.Read(ref _head);
            node.Next = head;
            ConcurrencyHooks.Point();
            if (Interlocked.CompareExchange(ref _head, node, head) == head)
            {
                return;
            }

            ContentionHint.t_contended = true;
        }
    }

    private bool TryPopContended([MaybeNullWhen(false)] out T result)
    {
        var backoff = default(Backoff);
        while (true)
        {
            if (Exchange().TryTake(out Node? offered))
            {
                result = offered.Value;
                return true;
            }

            Node? head = Volatile.Read(ref _head);
            if (head is null)
            {
                ContentionHint.t_contended = false;
                result = default;
                return false;
            }

            ConcurrencyHooks.Point();
            if (Interlocked.CompareExchange(ref _head, head.Next, head) == head)
            {
                ContentionHint.t_contended = false;
                result = head.Value;
                return true;
            }

            ContentionHint.t_contended = true;
            backoff.Spin();
        }
    }

    private Exchanger Exchange() =>
        Volatile.Read(ref _exchanger) ?? Interlocked.CompareExchange(ref _exchanger, new Exchanger(), null) ?? _exchanger!;

    /// <summary>A pushed item. Immutable once the push that made it has published it on the stack.</summary>
    private sealed class Node(T value)
    {
        internal readonly T Value = value;

        /// <summary>The node below. Set by its push before publishing it, and never changed afterwards.</summary>
        internal Node? Next;
    }

    private enum Offered
    {
        /// <summary>A pop took the node: the push is done.</summary>
        Taken,

        /// <summary>The slot was busy: no wait happened.</summary>
        Collided,

        /// <summary>No pop came in time, and the node was withdrawn.</summary>
        TimedOut,
    }

    /// <summary>
    /// The elimination array: slots, each on its own cache line, where a contended push offers its node and a
    /// contended pop takes one. Threads pick a random slot below <see cref="_width"/>, which grows when an offer
    /// finds its slot busy and shrinks when one times out, so the array spreads threads out only as far as needed.
    /// </summary>
    private sealed class Exchanger
    {
        /// <summary>References per cache line: slot <c>i</c> is at index <c>(i + 1) * Stride</c>.</summary>
        private const int Stride = CacheLine.Size / 8;

        /// <summary>
        /// The most times an offer checks its slot before withdrawing, with one <see cref="Thread.SpinWait(int)"/>
        /// between checks: about 6 µs on the machine the benchmarks ran on (45 ns a check). Chosen by measurement on
        /// the even push-and-pop mix: 32 or 64 checks halved the throughput at 4 and 8 threads, and 256 did no
        /// better than 128.
        /// </summary>
        private const int MaxWaitChecks = 128;

        /// <summary>
        /// The fewest checks an offer makes once offers keep timing out: about 1.4 µs. The wait is then mostly
        /// backoff, letting other threads at the top: with 2 or 16, a push that no pop pairs with ran at half
        /// <see cref="ConcurrentStack{T}"/>'s speed on 2 threads; with 64, it fell to its speed at 16.
        /// </summary>
        private const int MinWaitChecks = 32;

        /// <summary>How many adjacent slots a pop looks in for an offer.</summary>
        private const int PopProbes = 4;

        private readonly Node?[] _slots;

        private readonly int _slotCount;

        private int _width = 1;

        /// <summary>
        /// How many checks an offer makes now: doubled when an offer is taken, halved when one times out, between
        /// <see cref="MinWaitChecks"/> and <see cref="MaxWaitChecks"/>. Without it, pushes that no pop pairs with
        /// (pops of ranges, or no pops at all) each waited the full time, and ran at a third to a half of
        /// <see cref="ConcurrentStack{T}"/>'s speed at 8 and 16 threads.
        /// </summary>
        private int _waitChecks = MaxWaitChecks;

        internal Exchanger()
        {
            // One slot per processor, up to 16: half as many cost about half the throughput at 8 threads.
            _slotCount = Math.Clamp(Environment.ProcessorCount, 1, 16);
            _slots = new Node?[(_slotCount + 2) * Stride];
        }

        internal int SlotCount => _slotCount;

        internal int Width => Volatile.Read(ref _width);

        internal ref Node? Slot(int i) => ref _slots[(i + 1) * Stride];

        /// <summary>Offers a pushed node in a random slot, and waits a bounded time for a pop to take it.</summary>
        internal Offered Offer(Node node)
        {
            int width = Volatile.Read(ref _width);
            ref Node? slot = ref Slot(Pick(width));
            if (Volatile.Read(ref slot) is not null || Interlocked.CompareExchange(ref slot, node, null) is not null)
            {
                if (width < _slotCount)
                {
                    Interlocked.CompareExchange(ref _width, width + 1, width);
                }

                return Offered.Collided;
            }

            ConcurrencyHooks.Point();
            int checks = Volatile.Read(ref _waitChecks);
            for (int i = 0; i < checks; i++)
            {
                if (Volatile.Read(ref slot) != node)
                {
                    return Taken(checks);
                }

                Thread.SpinWait(1);
            }

            // Withdraw. Failing means a pop took the node after all.
            if (Interlocked.CompareExchange(ref slot, null, node) != node)
            {
                return Taken(checks);
            }

            if (width > 1)
            {
                Interlocked.CompareExchange(ref _width, width - 1, width);
            }

            if (checks > MinWaitChecks)
            {
                Interlocked.CompareExchange(ref _waitChecks, checks / 2, checks);
            }

            return Offered.TimedOut;
        }

        private Offered Taken(int checks)
        {
            if (checks < MaxWaitChecks)
            {
                Interlocked.CompareExchange(ref _waitChecks, checks * 2, checks);
            }

            return Offered.Taken;
        }

        /// <summary>Takes a node a push has offered in a random slot, if there is one.</summary>
        internal bool TryTake([NotNullWhen(true)] out Node? node)
        {
            int width = Volatile.Read(ref _width);
            int start = Pick(width);
            for (int p = 0; p < PopProbes; p++)
            {
                ref Node? slot = ref Slot((start + p) % width);
                node = Volatile.Read(ref slot);
                if (node is not null && Interlocked.CompareExchange(ref slot, null, node) == node)
                {
                    return true;
                }
            }

            node = null;
            return false;
        }

        /// <summary>A random slot below <paramref name="width"/>.</summary>
        private static int Pick(int width) => (int)(((ulong)ThreadRandom.Next() * (uint)width) >> 32);
    }
}
