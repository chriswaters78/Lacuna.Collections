using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

// How the dictionary keeps each key's state, and the operations on one key, generic over that representation.
//
// A state holds the value, whether the key is present, and its generation (see ILockFreeHashPolicy), and these must
// change together in one compare-and-swap. A value of up to 4 bytes with no references fits in a 64-bit state with
// them (PackedStates), so a write allocates nothing and a lookup reads the value from the entry. Any other value
// lives in an immutable object (ValueState) that each write replaces. The generation can't live in a separate field
// of the entry: a copier deciding between "dead, so mark it moved" and "live, so raise its generation" would then
// read two fields, and a write landing between them could leave a moved entry in a table with no next one.

public sealed partial class LockFreeDictionary<TKey, TValue>
{
    /// <summary>
    /// Whether values are packed into a 64-bit state: values of at most 4 bytes that hold no references. A JIT-time
    /// constant, so each instantiation compiles only one representation.
    /// </summary>
    private static bool Packed
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => !RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() && Unsafe.SizeOf<TValue>() <= sizeof(int);
    }

    /// <summary>A representation of states, with how to make them and read their value.</summary>
    internal interface IStates<TState> : ILockFreeHashPolicy<TState>
    {
        /// <summary>A present state with a value.</summary>
        static abstract TState Live(TValue value, int generation);

        /// <summary>A removed state.</summary>
        static abstract TState Removed(int generation);

        /// <summary>The value of a present state.</summary>
        static abstract TValue ValueOf(TState state);

        /// <summary>For <c>CheckInvariants</c>: whether a state that isn't moved is well formed.</summary>
        static abstract bool IsWellFormed(TState state);
    }

    /// <summary>
    /// States packed in a <see cref="long"/>: bit 0 is "present", bit 1 marks <c>Moved</c> (exactly 2), bits 2 to 31
    /// hold the generation, and bits 32 to 63 the value's bytes (zero when removed).
    /// </summary>
    internal struct PackedStates : IStates<long>
    {
        private const long ValueAndPresent = unchecked((long)0xFFFF_FFFF_0000_0001UL);

        public static long Moved => 2;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Read(ref long location) => Volatile.Read(ref location);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long CompareExchange(ref long location, long value, long comparand) =>
            Interlocked.CompareExchange(ref location, value, comparand);

        public static bool Same(long a, long b) => a == b;

        public static bool IsLive(long state) => (state & 1) != 0;

        public static bool IsMoved(long state) => state == 2;

        public static int Generation(long state) => (int)((uint)state >> 2);

        public static long WithGeneration(long state, int generation) => (state & ValueAndPresent) | ((long)(uint)generation << 2);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Live(TValue value, int generation)
        {
            int bits = 0;
            Unsafe.WriteUnaligned(ref Unsafe.As<int, byte>(ref bits), value);
            return ((long)bits << 32) | ((long)(uint)generation << 2) | 1;
        }

        public static long Removed(int generation) => (long)(uint)generation << 2;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static TValue ValueOf(long state)
        {
            int bits = (int)(state >> 32);
            return Unsafe.ReadUnaligned<TValue>(ref Unsafe.As<int, byte>(ref bits));
        }

        public static bool IsWellFormed(long state) => (state & 2) == 0 && ((state & 1) != 0 || (state >> 32) == 0);
    }

    /// <summary>
    /// A key's state as an object: its value, whether it is present, and its generation. Immutable, so a
    /// compare-and-swap of the entry's reference changes all three together; every write makes a new one.
    /// </summary>
    internal sealed class ValueState
    {
        /// <summary>The terminal state of an entry a migration didn't carry on.</summary>
        internal static readonly ValueState Moved = new(default!, 0);

        internal readonly TValue Value;

        /// <summary>Bit 0 is "present"; bits 1 to 30 hold the generation.</summary>
        internal readonly int Bits;

        internal ValueState(TValue value, int bits)
        {
            Value = value;
            Bits = bits;
        }

        internal bool IsLive => (Bits & 1) != 0;

        internal int Generation => (int)((uint)Bits >> 1);

        public override string ToString() =>
            ReferenceEquals(this, Moved) ? "Moved" : $"{(IsLive ? $"Present({Value})" : "Removed")}, generation {Generation}";
    }

    internal struct BoxedStates : IStates<ValueState>
    {
        public static ValueState Moved => ValueState.Moved;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ValueState Read(ref ValueState location) => Volatile.Read(ref location);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ValueState CompareExchange(ref ValueState location, ValueState value, ValueState comparand) =>
            Interlocked.CompareExchange(ref location, value, comparand);

        public static bool Same(ValueState a, ValueState b) => ReferenceEquals(a, b);

        public static bool IsLive(ValueState state) => state.IsLive;

        public static bool IsMoved(ValueState state) => ReferenceEquals(state, ValueState.Moved);

        public static int Generation(ValueState state) => state.Generation;

        public static ValueState WithGeneration(ValueState state, int generation) =>
            state.IsLive ? Live(state.Value, generation) : Removed(generation);

        public static ValueState Live(TValue value, int generation) => new(value, (generation << 1) | 1);

        /// <summary>
        /// A removed state, shared per generation for the first <see cref="SharedRemovedGenerations"/> generations, so
        /// a remove allocates nothing. Sharing is safe because two removed states of one generation are equal in
        /// content, and the engine treats equal states as interchangeable: the packed representation compares them by
        /// value, so a compare-and-swap that succeeds against an equal state from an earlier remove (ABA) does what it
        /// would have done against the original.
        /// </summary>
        public static ValueState Removed(int generation) =>
            (uint)generation < SharedRemovedGenerations ? SharedRemoved[generation] : new(default!, generation << 1);

        /// <summary>How many generations have a shared removed state; later ones (after 63 migrations) allocate one.</summary>
        internal const int SharedRemovedGenerations = 64;

        private static readonly ValueState[] SharedRemoved = CreateSharedRemoved();

        private static ValueState[] CreateSharedRemoved()
        {
            var states = new ValueState[SharedRemovedGenerations];
            for (int generation = 0; generation < states.Length; generation++)
            {
                states[generation] = new ValueState(default!, generation << 1);
            }

            return states;
        }

        public static TValue ValueOf(ValueState state) => state.Value;

        public static bool IsWellFormed(ValueState state) =>
            state.IsLive || EqualityComparer<TValue>.Default.Equals(state.Value, default!);
    }

    // ---- Operations on one key ----

    private static bool TryFindCore<TState, TStates, TMatch>(
        ref LockFreeHashTable<TKey, TState, TStates> table,
        scoped ref TMatch match,
        [MaybeNullWhen(false)] out TKey actualKey,
        [MaybeNullWhen(false)] out TValue value)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        if (table.TryFind(ref match, out var entry, out TState state))
        {
            actualKey = entry!.Key;
            value = TStates.ValueOf(state);
            return true;
        }

        actualKey = default;
        value = default;
        return false;
    }

    private static bool TryAddCore<TState, TStates, TMatch>(ref LockFreeHashTable<TKey, TState, TStates> table, scoped ref TMatch match, TValue value)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        var update = new AddUpdate<TState, TStates>(value);
        return table.Write(ref match, ref update, out _) is LockFreeHashWrite.Created or LockFreeHashWrite.Updated;
    }

    private static void SetCore<TState, TStates, TMatch>(ref LockFreeHashTable<TKey, TState, TStates> table, scoped ref TMatch match, TValue value)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        var update = new SetUpdate<TState, TStates>(value);
        table.Write(ref match, ref update, out _);
    }

    private static bool TryUpdateCore<TState, TStates, TMatch>(
        ref LockFreeHashTable<TKey, TState, TStates> table,
        scoped ref TMatch match,
        TValue value,
        TValue comparison)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        var update = new CompareUpdate<TState, TStates>(value, comparison);
        return table.Write(ref match, ref update, out _) is LockFreeHashWrite.Updated;
    }

    private static bool TryRemoveCore<TState, TStates, TMatch>(
        ref LockFreeHashTable<TKey, TState, TStates> table,
        scoped ref TMatch match,
        TValue expected,
        bool matchValue,
        [MaybeNullWhen(false)] out TKey actualKey,
        [MaybeNullWhen(false)] out TValue value)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
    {
        var update = new RemoveUpdate<TState, TStates>(expected, matchValue);
        if (table.Write(ref match, ref update, out var entry) is LockFreeHashWrite.Updated)
        {
            actualKey = entry!.Key;
            value = TStates.ValueOf(update.Previous);
            return true;
        }

        actualKey = default;
        value = default;
        return false;
    }

    private static TValue GetOrAddCore<TState, TStates, TMatch, TFactories>(
        ref LockFreeHashTable<TKey, TState, TStates> table,
        scoped ref TMatch match,
        TKey key,
        TFactories factories)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
        where TFactories : struct, IValueFactories, allows ref struct
    {
        if (table.TryFind(ref match, out _, out TState found))
        {
            return TStates.ValueOf(found);
        }

        // The factory runs once, outside the table; if another thread adds the key first, its value wins.
        TValue value = factories.Add(key);
        var update = new AddUpdate<TState, TStates>(value);
        return table.Write(ref match, ref update, out _) is LockFreeHashWrite.Created or LockFreeHashWrite.Updated
            ? value
            : TStates.ValueOf(update.Existing);
    }

    private static TValue AddOrUpdateCore<TState, TStates, TMatch, TFactories>(
        ref LockFreeHashTable<TKey, TState, TStates> table,
        scoped ref TMatch match,
        TKey key,
        TFactories factories)
        where TStates : struct, IStates<TState>
        where TMatch : ILockFreeHashKey<TKey>, allows ref struct
        where TFactories : struct, IValueFactories, allows ref struct
    {
        // Each round runs a factory outside the table, then writes only if the key's state is still the one the
        // factory saw: absent, or that exact present state. Otherwise the write records what it found instead.
        bool present = table.TryFind(ref match, out _, out TState current);
        while (true)
        {
            if (!present)
            {
                TValue value = factories.Add(key);
                var add = new AddUpdate<TState, TStates>(value);
                if (table.Write(ref match, ref add, out _) is LockFreeHashWrite.Created or LockFreeHashWrite.Updated)
                {
                    return value;
                }

                present = true;
                current = add.Existing;
            }
            else
            {
                TValue value = factories.Update(key, TStates.ValueOf(current));
                var replace = new ReplaceUpdate<TState, TStates>(current, value);
                if (table.Write(ref match, ref replace, out _) is LockFreeHashWrite.Updated)
                {
                    return value;
                }

                present = replace.FoundPresent;
                current = replace.Found;
            }
        }
    }

    // ---- Updates ----

    /// <summary>
    /// Makes a present state for a value, reusing the one made on an earlier attempt of the same write when the
    /// generation matches (an attempt that failed never published it).
    /// </summary>
    private struct StateMaker<TState, TStates>(TValue value)
        where TStates : struct, IStates<TState>
    {
        private TState _made = default!;
        private bool _has;

        public TState Make(int generation)
        {
            if (!_has || TStates.Generation(_made) != generation)
            {
                _made = TStates.Live(value, generation);
                _has = true;
            }

            return _made;
        }
    }

    /// <summary>Adds: creates a present entry or revives a removed one; leaves a present one, and records it.</summary>
    private struct AddUpdate<TState, TStates>(TValue value) : ILockFreeHashUpdate<TState>
        where TStates : struct, IStates<TState>
    {
        private StateMaker<TState, TStates> _maker = new(value);

        /// <summary>The present state found instead, if the add didn't happen.</summary>
        public TState Existing { get; private set; } = default!;

        public bool TryCreate(int generation, out TState state)
        {
            state = _maker.Make(generation);
            return true;
        }

        public bool TryUpdate(TState current, out TState next)
        {
            if (TStates.IsLive(current))
            {
                Existing = current;
                next = default!;
                return false;
            }

            next = _maker.Make(TStates.Generation(current));
            return true;
        }
    }

    /// <summary>Sets: creates a present entry, or replaces any state with the value.</summary>
    private struct SetUpdate<TState, TStates>(TValue value) : ILockFreeHashUpdate<TState>
        where TStates : struct, IStates<TState>
    {
        private StateMaker<TState, TStates> _maker = new(value);

        public bool TryCreate(int generation, out TState state)
        {
            state = _maker.Make(generation);
            return true;
        }

        public bool TryUpdate(TState current, out TState next)
        {
            next = _maker.Make(TStates.Generation(current));
            return true;
        }
    }

    /// <summary>Replaces a present value that equals a comparison value; never creates an entry.</summary>
    private struct CompareUpdate<TState, TStates>(TValue value, TValue comparison) : ILockFreeHashUpdate<TState>
        where TStates : struct, IStates<TState>
    {
        private StateMaker<TState, TStates> _maker = new(value);

        public readonly bool TryCreate(int generation, out TState state)
        {
            state = default!;
            return false;
        }

        public bool TryUpdate(TState current, out TState next)
        {
            if (TStates.IsLive(current) && EqualityComparer<TValue>.Default.Equals(TStates.ValueOf(current), comparison))
            {
                next = _maker.Make(TStates.Generation(current));
                return true;
            }

            next = default!;
            return false;
        }
    }

    /// <summary>
    /// Replaces one present state (the one an update factory was given) and nothing else; records what it found
    /// instead. For packed states "the same" means the same value, presence and generation, which is as good: the
    /// factory's input is the key's value at the instant of the write.
    /// </summary>
    private struct ReplaceUpdate<TState, TStates>(TState expected, TValue value) : ILockFreeHashUpdate<TState>
        where TStates : struct, IStates<TState>
    {
        private StateMaker<TState, TStates> _maker = new(value);

        /// <summary>Whether the state found instead is present.</summary>
        public bool FoundPresent { get; private set; }

        /// <summary>The state found instead.</summary>
        public TState Found { get; private set; } = default!;

        public bool TryCreate(int generation, out TState state)
        {
            FoundPresent = false;
            state = default!;
            return false;
        }

        public bool TryUpdate(TState current, out TState next)
        {
            if (TStates.Same(current, expected))
            {
                next = _maker.Make(TStates.Generation(current));
                return true;
            }

            FoundPresent = TStates.IsLive(current);
            Found = current;
            next = default!;
            return false;
        }
    }

    /// <summary>Removes a present entry (only if its value equals a given one, when asked); records the state removed.</summary>
    private struct RemoveUpdate<TState, TStates>(TValue expected, bool matchValue) : ILockFreeHashUpdate<TState>
        where TStates : struct, IStates<TState>
    {
        /// <summary>The present state the remove replaced.</summary>
        public TState Previous { get; private set; } = default!;

        public readonly bool TryCreate(int generation, out TState state)
        {
            state = default!;
            return false;
        }

        public bool TryUpdate(TState current, out TState next)
        {
            if (TStates.IsLive(current) && (!matchValue || EqualityComparer<TValue>.Default.Equals(TStates.ValueOf(current), expected)))
            {
                Previous = current;
                next = TStates.Removed(TStates.Generation(current));
                return true;
            }

            next = default!;
            return false;
        }
    }

    // ---- Value factories ----

    /// <summary>How <c>GetOrAdd</c> and <c>AddOrUpdate</c> make values; a struct per overload, so each is compiled on its own.</summary>
    private interface IValueFactories
    {
        TValue Add(TKey key);

        TValue Update(TKey key, TValue current);
    }

    private readonly struct FixedValue(TValue value) : IValueFactories
    {
        public TValue Add(TKey key) => value;

        public TValue Update(TKey key, TValue current) => value;
    }

    private readonly struct ValueAndFactory(TValue addValue, Func<TKey, TValue, TValue> update) : IValueFactories
    {
        public TValue Add(TKey key) => addValue;

        public TValue Update(TKey key, TValue current) => update(key, current);
    }

    private readonly struct TwoFactories(Func<TKey, TValue> add, Func<TKey, TValue, TValue> update) : IValueFactories
    {
        public TValue Add(TKey key) => add(key);

        public TValue Update(TKey key, TValue current) => update(key, current);
    }

    private readonly ref struct FactoriesWithArgument<TArg> : IValueFactories
        where TArg : allows ref struct
    {
        private readonly Func<TKey, TArg, TValue> _add;
        private readonly Func<TKey, TValue, TArg, TValue> _update;
        private readonly TArg _argument;

        public FactoriesWithArgument(Func<TKey, TArg, TValue> add, Func<TKey, TValue, TArg, TValue> update, TArg argument)
        {
            _add = add;
            _update = update;
            _argument = argument;
        }

        public TValue Add(TKey key) => _add(key, _argument);

        public TValue Update(TKey key, TValue current) => _update(key, current, _argument);
    }
}
