using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

/// <summary>
/// A dictionary that any number of threads can read and write at once, without locks and without any thread ever
/// waiting for another. A drop-in alternative to <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>
/// whose writes, resizes and <see cref="Count"/> never stop other threads.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <remarks>
/// <para>
/// Cliff Click's lock-free open-addressing table, shared with <see cref="LockFreeHashSet{T}"/>: a power-of-two array
/// of slots probed linearly from a mixed hash, where a slot is claimed once by compare-and-swap and its key never
/// changes. Each key's entry holds a state (its value, whether it is present, and which table is newest for it), and
/// every write replaces the state with one compare-and-swap.
/// </para>
/// <para>
/// <b>Thread safety and linearizability.</b> Every member is thread safe. The members that read or write one key
/// (<see cref="TryAdd"/>, <see cref="TryGetValue"/>, <see cref="TryUpdate"/>, <see cref="TryRemove(TKey, out TValue)"/>,
/// <see cref="GetOrAdd(TKey, TValue)"/>, <see cref="AddOrUpdate(TKey, TValue, Func{TKey, TValue, TValue})"/>, the
/// indexer and <see cref="ContainsKey"/>) are linearizable: each takes effect at one instant between its call and its
/// return. <see cref="Count"/> and <see cref="IsEmpty"/> are not: they read a counter spread over many cells, one after
/// another, so they are exact only when no write is in flight. <see cref="Clear"/> removes each
/// key at an instant during the call, not all at once. Enumeration, <see cref="Keys"/>, <see cref="Values"/> and
/// <see cref="ToArray"/> are weakly consistent.
/// </para>
/// <para>
/// <b>Copying.</b> While other threads write, copy the dictionary with <see cref="ToArray"/>, <see cref="ToList"/>,
/// <see cref="Keys"/> or <see cref="Values"/>, or with <c>foreach</c>. Code that takes any
/// <see cref="ICollection{T}"/> or any collection with a <c>Count</c> reads the count first and copies second, and the
/// two needn't agree here: it can throw, or leave empty pairs at the end. That is so of <c>new List&lt;T&gt;(dictionary)</c>,
/// of <c>OrderBy</c> and other LINQ methods that copy their source, of LINQ's own <c>ToArray</c> and <c>ToList</c> on a
/// variable of an interface type, and of a spread such as <c>[one, .. dictionary]</c>. Give them a copy instead:
/// <c>dictionary.ToArray().OrderBy(…)</c>, <c>[.. dictionary.ToArray()]</c>.
/// </para>
/// <para>
/// <b>Progress.</b> No member takes a lock, blocks, or waits for another thread, including while the table grows.
/// Growing copies the table in chunks of 1,024 slots, shared by the threads that write; a key's entry is shared by the
/// old table and the new one, so readers use it at once and never write. Every member is lock-free: a thread can
/// retry only because another thread's write succeeded.
/// </para>
/// <para>
/// <b>Factories</b> run outside the dictionary, as in <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>,
/// and may run more than once: <see cref="AddOrUpdate(TKey, Func{TKey, TValue}, Func{TKey, TValue, TValue})"/> calls
/// a factory again when another thread changed the key between the call and the write, and a value a factory made
/// can be thrown away. <see cref="AddOrUpdate(TKey, Func{TKey, TValue}, Func{TKey, TValue, TValue})"/> replaces only
/// the exact value its update factory was given, so no write is ever lost.
/// </para>
/// <para>
/// <b>Memory.</b> The value, its presence and the table generation have to change together in one
/// compare-and-swap, so how a state is kept depends on <typeparamref name="TValue"/>:
/// </para>
/// <list type="bullet">
/// <item><description>
/// A value of at most 4 bytes that holds no references (<see cref="int"/>, <see cref="float"/>, <see cref="bool"/>,
/// <see cref="char"/>, most enums) is <b>packed</b> into a 64-bit state in the entry. Writes allocate nothing, and
/// growing allocates only the new table.
/// </description></item>
/// <item><description>
/// Any other value (a <see cref="long"/>, a <see cref="double"/>, a reference, a larger struct) lives in an
/// immutable <b>state object</b> of 24 bytes or more, and every write that sets a value allocates a new one, as
/// growing does for each live key it moves. A remove allocates nothing: removed states are shared. <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>
/// writes such values in place under a lock (or replaces its node), so with them this dictionary is several times
/// slower than it, on reads as well as writes, through the garbage collection those objects cause.
/// </description></item>
/// </list>
/// <para>
/// Each key also has an entry (its hash, the key and the state: 32 bytes for <see cref="int"/> keys and values) and
/// a slot of 8 bytes. The table is kept at most half full, so it has 2 to 4 slots per key, or up to 8 once keys have
/// come and gone. Removed keys keep their entry until the table is next copied. The table never shrinks on its own;
/// <see cref="Clear"/> returns it to its starting size.
/// </para>
/// <para>
/// <b>Hashing.</b> Hash codes are mixed (multiplied by 2⁶⁴/φ) before they pick a slot, so sequential integers don't
/// cluster. Keys whose hash codes are all equal still share one probe sequence: each table holds only so many of
/// them, so a comparer with a poor hash makes the table grow far beyond the key count.
/// </para>
/// </remarks>
[DebuggerDisplay("Count = {Count}")]
[DebuggerTypeProxy(typeof(DictionaryDebugView<,>))]
public sealed partial class LockFreeDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    where TKey : notnull
{
    // One of the two is used, chosen per TValue when the JIT compiles the class (see Packed): small unmanaged values
    // live inside a 64-bit state, others in an immutable state object.
    private LockFreeHashTable<TKey, long, PackedStates> _packed;
    private LockFreeHashTable<TKey, ValueState, BoxedStates> _boxed;

    /// <summary>Initializes an empty dictionary that uses the default equality comparer.</summary>
    /// <remarks>Allocates the smallest table (8 slots).</remarks>
    public LockFreeDictionary()
        : this(0, (IEqualityComparer<TKey>?)null)
    {
    }

    /// <summary>Initializes an empty dictionary that uses the given equality comparer.</summary>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    public LockFreeDictionary(IEqualityComparer<TKey>? comparer)
        : this(0, comparer)
    {
    }

    /// <summary>Initializes an empty dictionary with room for <paramref name="capacity"/> keys before it grows.</summary>
    /// <param name="capacity">The number of keys to make room for.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeDictionary(int capacity)
        : this(capacity, (IEqualityComparer<TKey>?)null)
    {
    }

    /// <summary>
    /// Initializes an empty dictionary with room for <paramref name="capacity"/> keys before it grows, using the given
    /// equality comparer.
    /// </summary>
    /// <param name="capacity">The number of keys to make room for. <see cref="Clear"/> returns the table to this size.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeDictionary(int capacity, IEqualityComparer<TKey>? comparer)
    {
        if (Packed)
        {
            _packed = new LockFreeHashTable<TKey, long, PackedStates>(capacity, comparer);
        }
        else
        {
            _boxed = new LockFreeHashTable<TKey, ValueState, BoxedStates>(capacity, comparer);
        }
    }

    /// <summary>Initializes a dictionary that holds the pairs of a collection.</summary>
    /// <param name="collection">The pairs to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> holds a key twice.</exception>
    public LockFreeDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        : this(collection, null)
    {
    }

    /// <summary>Initializes a dictionary that holds the pairs of a collection, using the given equality comparer.</summary>
    /// <param name="collection">The pairs to add.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> holds a key twice.</exception>
    public LockFreeDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
        : this(CountOf(collection), comparer)
    {
        foreach (KeyValuePair<TKey, TValue> pair in collection)
        {
            if (!TryAdd(pair.Key, pair.Value))
            {
                ThrowHelper.ThrowDuplicateKey(pair.Key, nameof(collection));
            }
        }
    }

    /// <summary>
    /// Initializes an empty dictionary with room for <paramref name="capacity"/> keys, as
    /// <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>'s constructor of the same shape does.
    /// </summary>
    /// <param name="concurrencyLevel">Ignored: there are no locks to stripe. -1 or a positive number, as the class library checks.</param>
    /// <param name="capacity">The number of keys to make room for.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="concurrencyLevel"/> is 0 or below -1, or <paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeDictionary(int concurrencyLevel, int capacity)
        : this(concurrencyLevel, capacity, null)
    {
    }

    /// <summary>
    /// Initializes an empty dictionary with room for <paramref name="capacity"/> keys, using the given equality
    /// comparer, as <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>'s constructor of the same shape does.
    /// </summary>
    /// <param name="concurrencyLevel">Ignored: there are no locks to stripe. -1 or a positive number, as the class library checks.</param>
    /// <param name="capacity">The number of keys to make room for.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="concurrencyLevel"/> is 0 or below -1, or <paramref name="capacity"/> is negative or above 2²⁹.</exception>
    public LockFreeDictionary(int concurrencyLevel, int capacity, IEqualityComparer<TKey>? comparer)
        : this(CheckConcurrencyLevel(concurrencyLevel, capacity), comparer)
    {
    }

    /// <summary>
    /// Initializes a dictionary that holds the pairs of a collection, as
    /// <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>'s constructor of the same shape does.
    /// </summary>
    /// <param name="concurrencyLevel">Ignored: there are no locks to stripe. -1 or a positive number, as the class library checks.</param>
    /// <param name="collection">The pairs to add.</param>
    /// <param name="comparer">The comparer, or <see langword="null"/> for <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="concurrencyLevel"/> is 0 or below -1.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> or one of its keys is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collection"/> holds a key twice.</exception>
    public LockFreeDictionary(int concurrencyLevel, IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
        : this(collection, comparer) => CheckConcurrencyLevel(concurrencyLevel, 0);

    private static int CountOf(IEnumerable<KeyValuePair<TKey, TValue>> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return Math.Min(CollectionHelpers.GetCountIfKnown(collection), LockFreeHashTable<TKey, long, PackedStates>.MaxLength / 2);
    }

    private static int CheckConcurrencyLevel(int concurrencyLevel, int capacity)
    {
        if (concurrencyLevel is 0 or < -1)
        {
            throw new ArgumentOutOfRangeException(nameof(concurrencyLevel), concurrencyLevel, null);
        }

        return capacity;
    }

    /// <summary>The comparer that decides whether two keys are equal.</summary>
    /// <remarks>Wait-free; doesn't allocate.</remarks>
    public IEqualityComparer<TKey> Comparer => Packed ? _packed.Comparer : _boxed.Comparer;

    /// <summary>The number of keys: exact when no write is in flight, otherwise an estimate.</summary>
    /// <remarks>
    /// <para>
    /// The sum of a striped counter (one padded cell per processor), read cell by cell. Not linearizable: it can be off
    /// by about the number of adds and removes that other threads make while it is read, and by more if they race for the
    /// same key. That is usually a few, but many if the reading thread loses its processor halfway. It is never more than
    /// the number of slots in the table (two tables while one is copied into the next), and 0 only if the dictionary was
    /// empty at an instant during the call. Use it for monitoring; to act on one key, use the members that take a key,
    /// whose answers are exact.
    /// </para>
    /// <para>
    /// Wait-free (a read of each cell); doesn't allocate. Unlike
    /// <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}.Count"/>, it takes no locks, so
    /// writers don't slow down while it is read.
    /// </para>
    /// </remarks>
    public int Count => Packed ? _packed.CountEstimate : _boxed.CountEstimate;

    /// <summary>Whether the dictionary is empty.</summary>
    /// <remarks>
    /// <see langword="true"/> means the dictionary was empty at an instant during the call, so it is never
    /// <see langword="true"/> while some key is present throughout. <see langword="false"/> can also mean that a write
    /// is in flight, or finished during the call. Wait-free; doesn't allocate.
    /// </remarks>
    public bool IsEmpty => Packed ? _packed.IsEmpty : _boxed.IsEmpty;

    /// <summary>Gets or sets the value of a key.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The key's value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">Getting, and the key is absent.</exception>
    /// <remarks>
    /// <para>
    /// Linearizable. Getting is lock-free and writes nothing; setting adds the key or replaces its value, and is
    /// lock-free.
    /// </para>
    /// <para>
    /// Setting allocates an entry when the key has no slot yet, and a state object unless values are packed (see the
    /// class remarks). While the table grows, it may also copy one chunk of the table (up to 1,024 slots).
    /// </para>
    /// </remarks>
    public TValue this[TKey key]
    {
        get
        {
            if (!TryGetValue(key, out TValue? value))
            {
                ThrowHelper.ThrowKeyNotFound(key);
            }

            return value;
        }

        set
        {
            ThrowHelper.ThrowIfNull(key, nameof(key));
            if (Packed)
            {
                var match = _packed.Match(key);
                SetCore(ref _packed, ref match, value);
            }
            else
            {
                var match = _boxed.Match(key);
                SetCore(ref _boxed, ref match, value);
            }
        }
    }

    /// <summary>Adds a key and its value, unless the key is present.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">Its value.</param>
    /// <returns><see langword="true"/> if it was added; <see langword="false"/> if the key was present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>Linearizable. A <see langword="false"/> means the key was present at an instant during the call.</para>
    /// <para>
    /// Lock-free. Allocates an entry when the key has no slot yet (adding a key that was removed reuses its entry), and
    /// a state object unless values are packed. While the table grows, a call may also copy one chunk of it.
    /// </para>
    /// </remarks>
    public bool TryAdd(TKey key, TValue value)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return TryAddCore(ref _packed, ref match, value);
        }
        else
        {
            var match = _boxed.Match(key);
            return TryAddCore(ref _boxed, ref match, value);
        }
    }

    /// <summary>Gets the value of a key, if it is present.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">Its value, or the default value if it is absent.</param>
    /// <returns><see langword="true"/> if the key is present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>Linearizable.</para>
    /// <para>Lock-free; never waits for another thread. Writes nothing to shared memory and doesn't allocate, even while the table grows.</para>
    /// </remarks>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return TryFindCore(ref _packed, ref match, out _, out value);
        }
        else
        {
            var match = _boxed.Match(key);
            return TryFindCore(ref _boxed, ref match, out _, out value);
        }
    }

    /// <summary>Whether the key is present.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> if it is present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>Linearizable. Lock-free; writes nothing and doesn't allocate.</remarks>
    public bool ContainsKey(TKey key) => TryGetValue(key, out _);

    /// <summary>Replaces a key's value with <paramref name="newValue"/> if it equals <paramref name="comparisonValue"/>.</summary>
    /// <param name="key">The key.</param>
    /// <param name="newValue">The value to store.</param>
    /// <param name="comparisonValue">The value the key must have, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the value was replaced; <see langword="false"/> if the key was absent or had another value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>Linearizable: the comparison and the replacement happen at one instant.</para>
    /// <para>Lock-free. Allocates a state object when it replaces the value, unless values are packed.</para>
    /// </remarks>
    public bool TryUpdate(TKey key, TValue newValue, TValue comparisonValue)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return TryUpdateCore(ref _packed, ref match, newValue, comparisonValue);
        }
        else
        {
            var match = _boxed.Match(key);
            return TryUpdateCore(ref _boxed, ref match, newValue, comparisonValue);
        }
    }

    /// <summary>Removes a key, and returns its value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value it had, or the default value if it was absent.</param>
    /// <returns><see langword="true"/> if the key was removed; <see langword="false"/> if it was absent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>Linearizable.</para>
    /// <para>
    /// Lock-free. Allocates a small state object marking the key removed, unless values are packed. The key's entry
    /// stays in the table until the table is next copied.
    /// </para>
    /// </remarks>
    public bool TryRemove(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return TryRemoveCore(ref _packed, ref match, default!, matchValue: false, out _, out value);
        }
        else
        {
            var match = _boxed.Match(key);
            return TryRemoveCore(ref _boxed, ref match, default!, matchValue: false, out _, out value);
        }
    }

    /// <summary>Removes a key only if it has the given value.</summary>
    /// <param name="item">The key and the value it must have, compared with <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <returns><see langword="true"/> if the key was removed.</returns>
    /// <exception cref="ArgumentNullException">The key is <see langword="null"/>.</exception>
    /// <remarks>Linearizable: the comparison and the removal happen at one instant. Lock-free.</remarks>
    public bool TryRemove(KeyValuePair<TKey, TValue> item)
    {
        ThrowHelper.ThrowIfNull(item.Key, nameof(item));
        if (Packed)
        {
            var match = _packed.Match(item.Key);
            return TryRemoveCore(ref _packed, ref match, item.Value, matchValue: true, out _, out _);
        }
        else
        {
            var match = _boxed.Match(item.Key);
            return TryRemoveCore(ref _boxed, ref match, item.Value, matchValue: true, out _, out _);
        }
    }

    /// <summary>Returns a key's value, adding the key with <paramref name="value"/> first if it is absent.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value to add if the key is absent.</param>
    /// <returns>The key's value: the one present, or <paramref name="value"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <remarks>Linearizable. Lock-free. Allocates only when it adds the key.</remarks>
    public TValue GetOrAdd(TKey key, TValue value) => GetOrAddWith(key, new FixedValue(value));

    /// <summary>Returns a key's value, adding the key with a value from <paramref name="valueFactory"/> first if it is absent.</summary>
    /// <param name="key">The key.</param>
    /// <param name="valueFactory">Makes the value to add.</param>
    /// <returns>The key's value: the one present, or the one the factory made.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="valueFactory"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Linearizable. Lock-free. The factory runs at most once per call, outside the dictionary, and only if the key
    /// was absent; if another thread adds the key first, that value is returned and the factory's is dropped.
    /// </remarks>
    public TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)
    {
        ArgumentNullException.ThrowIfNull(valueFactory);
        return GetOrAddWith(key, new TwoFactories(valueFactory, null!));
    }

    /// <summary>
    /// Returns a key's value, adding the key with a value from <paramref name="valueFactory"/> first if it is absent.
    /// </summary>
    /// <typeparam name="TArg">The type of the factory's argument.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="valueFactory">Makes the value to add.</param>
    /// <param name="factoryArgument">Passed to the factory, so it needn't capture anything.</param>
    /// <returns>The key's value: the one present, or the one the factory made.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="valueFactory"/> is <see langword="null"/>.</exception>
    /// <remarks>As <see cref="GetOrAdd(TKey, Func{TKey, TValue})"/>.</remarks>
    public TValue GetOrAdd<TArg>(TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
        where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(valueFactory);
        return GetOrAddWith(key, new FactoriesWithArgument<TArg>(valueFactory, null!, factoryArgument));
    }

    private TValue GetOrAddWith<TFactories>(TKey key, TFactories factories)
        where TFactories : struct, IValueFactories, allows ref struct
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return GetOrAddCore(ref _packed, ref match, key, factories);
        }
        else
        {
            var match = _boxed.Match(key);
            return GetOrAddCore(ref _boxed, ref match, key, factories);
        }
    }

    /// <summary>Adds a key with <paramref name="addValue"/>, or replaces its value with one from <paramref name="updateValueFactory"/>.</summary>
    /// <param name="key">The key.</param>
    /// <param name="addValue">The value to add if the key is absent.</param>
    /// <param name="updateValueFactory">Makes the new value from the key and its present value.</param>
    /// <returns>The value stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="updateValueFactory"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Linearizable: the value the factory was given is the one replaced, at one instant. Lock-free. The factory runs
    /// outside the dictionary, and again whenever another thread changed the key before the write.
    /// </remarks>
    public TValue AddOrUpdate(TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory)
    {
        ArgumentNullException.ThrowIfNull(updateValueFactory);
        return AddOrUpdateWith(key, new ValueAndFactory(addValue, updateValueFactory));
    }

    /// <summary>
    /// Adds a key with a value from <paramref name="addValueFactory"/>, or replaces its value with one from
    /// <paramref name="updateValueFactory"/>.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="addValueFactory">Makes the value to add if the key is absent.</param>
    /// <param name="updateValueFactory">Makes the new value from the key and its present value.</param>
    /// <returns>The value stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or a factory is <see langword="null"/>.</exception>
    /// <remarks>As <see cref="AddOrUpdate(TKey, TValue, Func{TKey, TValue, TValue})"/>; either factory may run more than once.</remarks>
    public TValue AddOrUpdate(TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
    {
        ArgumentNullException.ThrowIfNull(addValueFactory);
        ArgumentNullException.ThrowIfNull(updateValueFactory);
        return AddOrUpdateWith(key, new TwoFactories(addValueFactory, updateValueFactory));
    }

    /// <summary>
    /// Adds a key with a value from <paramref name="addValueFactory"/>, or replaces its value with one from
    /// <paramref name="updateValueFactory"/>.
    /// </summary>
    /// <typeparam name="TArg">The type of the factories' argument.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="addValueFactory">Makes the value to add if the key is absent.</param>
    /// <param name="updateValueFactory">Makes the new value from the key and its present value.</param>
    /// <param name="factoryArgument">Passed to the factories, so they needn't capture anything.</param>
    /// <returns>The value stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or a factory is <see langword="null"/>.</exception>
    /// <remarks>As <see cref="AddOrUpdate(TKey, Func{TKey, TValue}, Func{TKey, TValue, TValue})"/>.</remarks>
    public TValue AddOrUpdate<TArg>(TKey key, Func<TKey, TArg, TValue> addValueFactory, Func<TKey, TValue, TArg, TValue> updateValueFactory, TArg factoryArgument)
        where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(addValueFactory);
        ArgumentNullException.ThrowIfNull(updateValueFactory);
        return AddOrUpdateWith(key, new FactoriesWithArgument<TArg>(addValueFactory, updateValueFactory, factoryArgument));
    }

    private TValue AddOrUpdateWith<TFactories>(TKey key, TFactories factories)
        where TFactories : struct, IValueFactories, allows ref struct
    {
        ThrowHelper.ThrowIfNull(key, nameof(key));
        if (Packed)
        {
            var match = _packed.Match(key);
            return AddOrUpdateCore(ref _packed, ref match, key, factories);
        }
        else
        {
            var match = _boxed.Match(key);
            return AddOrUpdateCore(ref _boxed, ref match, key, factories);
        }
    }

    /// <summary>Removes every key.</summary>
    /// <remarks>
    /// <para>
    /// Not atomic: each key is removed at an instant during the call, so a concurrent reader can see some keys gone
    /// and others not yet. A write that races with it is either removed with the rest or kept; it is never lost
    /// halfway. Once <see cref="Clear"/> returns, every key written before it was called and not written again since
    /// is gone.
    /// </para>
    /// <para>
    /// Lock-free; never waits for another thread. O(capacity): it finishes any growth under way, then copies the table
    /// into an empty one of the starting size, dropping every entry. Allocates that table.
    /// </para>
    /// </remarks>
    public void Clear()
    {
        if (Packed)
        {
            _packed.Clear();
        }
        else
        {
            _boxed.Clear();
        }
    }

    /// <summary>Gets an object that reads and writes keys by an alternate type, such as a span for a string.</summary>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <returns>The lookup.</returns>
    /// <exception cref="InvalidOperationException">The comparer doesn't implement <see cref="IAlternateEqualityComparer{TAlternate, T}"/>.</exception>
    /// <remarks>
    /// The default comparer for <see cref="string"/> supports <see cref="ReadOnlySpan{T}"/> of <see cref="char"/>, as
    /// <see cref="Dictionary{TKey, TValue}"/>'s does.
    /// </remarks>
    public AlternateLookup<TAlternateKey> GetAlternateLookup<TAlternateKey>()
        where TAlternateKey : notnull, allows ref struct
    {
        if (!TryGetAlternateLookup(out AlternateLookup<TAlternateKey> lookup))
        {
            throw new InvalidOperationException(SR.IncompatibleComparer);
        }

        return lookup;
    }

    /// <summary>Gets an object that reads and writes keys by an alternate type, if the comparer supports it.</summary>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <param name="lookup">The lookup, if the comparer supports <typeparamref name="TAlternateKey"/>.</param>
    /// <returns>Whether the comparer implements <see cref="IAlternateEqualityComparer{TAlternate, T}"/>.</returns>
    public bool TryGetAlternateLookup<TAlternateKey>(out AlternateLookup<TAlternateKey> lookup)
        where TAlternateKey : notnull, allows ref struct
    {
        IAlternateEqualityComparer<TAlternateKey, TKey>? comparer = AlternateComparer<TAlternateKey>();
        lookup = comparer is null ? default : new AlternateLookup<TAlternateKey>(this, comparer);
        return comparer is not null;
    }

    private IAlternateEqualityComparer<TAlternateKey, TKey>? AlternateComparer<TAlternateKey>()
        where TAlternateKey : notnull, allows ref struct
    {
        IEqualityComparer<TKey> comparer = Comparer;
        if (comparer is IAlternateEqualityComparer<TAlternateKey, TKey> alternate)
        {
            return alternate;
        }

        // The default string comparer hashes and compares exactly as StringComparer.Ordinal, which supports spans.
        if (typeof(TKey) == typeof(string) && ReferenceEquals(comparer, EqualityComparer<string>.Default))
        {
            return StringComparer.Ordinal as IAlternateEqualityComparer<TAlternateKey, TKey>;
        }

        return null;
    }

    /// <summary>Reads and writes the keys of a <see cref="LockFreeDictionary{TKey, TValue}"/> by an alternate type.</summary>
    /// <typeparam name="TAlternateKey">The alternate key type.</typeparam>
    /// <remarks>Each member has the same guarantees as its counterpart on the dictionary.</remarks>
    public readonly struct AlternateLookup<TAlternateKey>
        where TAlternateKey : notnull, allows ref struct
    {
        private readonly IAlternateEqualityComparer<TAlternateKey, TKey> _comparer;

        internal AlternateLookup(LockFreeDictionary<TKey, TValue> dictionary, IAlternateEqualityComparer<TAlternateKey, TKey> comparer)
        {
            Dictionary = dictionary;
            _comparer = comparer;
        }

        /// <summary>The dictionary this lookup reads and writes.</summary>
        public LockFreeDictionary<TKey, TValue> Dictionary { get; }

        /// <summary>Gets or sets the value of the key <paramref name="key"/> stands for.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <returns>Its value.</returns>
        /// <exception cref="KeyNotFoundException">Getting, and the key is absent.</exception>
        /// <remarks>Setting creates the key with the comparer's <c>Create</c> only when it gets a new slot.</remarks>
        public TValue this[TAlternateKey key]
        {
            get
            {
                if (!TryGetValue(key, out TValue? value))
                {
                    ThrowHelper.ThrowKeyNotFound(_comparer.Create(key));
                }

                return value;
            }

            set
            {
                var match = new AlternateMatch(key, _comparer);
                if (Packed)
                {
                    SetCore(ref Dictionary._packed, ref match, value);
                }
                else
                {
                    SetCore(ref Dictionary._boxed, ref match, value);
                }
            }
        }

        /// <summary>Whether the key <paramref name="key"/> stands for is present.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <returns><see langword="true"/> if it is present.</returns>
        public bool ContainsKey(TAlternateKey key) => TryGetValue(key, out _, out _);

        /// <summary>Adds the key <paramref name="key"/> stands for, unless it is present.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <param name="value">Its value.</param>
        /// <returns><see langword="true"/> if it was added.</returns>
        /// <remarks>Creates the key with the comparer's <c>Create</c> only when it gets a new slot.</remarks>
        public bool TryAdd(TAlternateKey key, TValue value)
        {
            var match = new AlternateMatch(key, _comparer);
            return Packed ? TryAddCore(ref Dictionary._packed, ref match, value) : TryAddCore(ref Dictionary._boxed, ref match, value);
        }

        /// <summary>Gets the value of the key <paramref name="key"/> stands for.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <param name="value">Its value, or the default value.</param>
        /// <returns><see langword="true"/> if it is present.</returns>
        public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) => TryGetValue(key, out _, out value);

        /// <summary>Gets the key <paramref name="key"/> stands for, as the dictionary holds it, and its value.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <param name="actualKey">The key the dictionary holds, or the default value.</param>
        /// <param name="value">Its value, or the default value.</param>
        /// <returns><see langword="true"/> if it is present.</returns>
        public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey, [MaybeNullWhen(false)] out TValue value)
        {
            var match = new AlternateMatch(key, _comparer);
            return Packed
                ? TryFindCore(ref Dictionary._packed, ref match, out actualKey, out value)
                : TryFindCore(ref Dictionary._boxed, ref match, out actualKey, out value);
        }

        /// <summary>Removes the key <paramref name="key"/> stands for, and returns its value.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <param name="value">The value it had, or the default value.</param>
        /// <returns><see langword="true"/> if it was removed.</returns>
        public bool TryRemove(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) => TryRemove(key, out _, out value);

        /// <summary>Removes the key <paramref name="key"/> stands for, and returns the key as the dictionary held it, and its value.</summary>
        /// <param name="key">The alternate form of the key.</param>
        /// <param name="actualKey">The key the dictionary held, or the default value.</param>
        /// <param name="value">The value it had, or the default value.</param>
        /// <returns><see langword="true"/> if it was removed.</returns>
        public bool TryRemove(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey, [MaybeNullWhen(false)] out TValue value)
        {
            var match = new AlternateMatch(key, _comparer);
            return Packed
                ? TryRemoveCore(ref Dictionary._packed, ref match, default!, matchValue: false, out actualKey, out value)
                : TryRemoveCore(ref Dictionary._boxed, ref match, default!, matchValue: false, out actualKey, out value);
        }

        private readonly ref struct AlternateMatch : ILockFreeHashKey<TKey>
        {
            private readonly TAlternateKey _key;
            private readonly IAlternateEqualityComparer<TAlternateKey, TKey> _comparer;

            public AlternateMatch(TAlternateKey key, IAlternateEqualityComparer<TAlternateKey, TKey> comparer)
            {
                _key = key;
                _comparer = comparer;
                Hash = comparer.GetHashCode(key);
            }

            public int Hash { get; }

            public bool Matches(TKey stored) => _comparer.Equals(_key, stored);

            public TKey ToKey() => _comparer.Create(_key);
        }
    }
}
