namespace Lacuna.Collections;

public sealed partial class LockFreeDictionary<TKey, TValue>
{
    private const string Name = "Lock-free dictionary";

    /// <summary>
    /// Checks the dictionary's structure and throws <see cref="InvalidOperationException"/> if it is broken. Call it
    /// only while no other thread uses the dictionary. A migration may be under way.
    /// </summary>
    internal void CheckInvariants()
    {
        if (Packed)
        {
            _packed.CheckInvariants(Name, Count, static state => PackedStates.IsWellFormed(state));
        }
        else
        {
            _boxed.CheckInvariants(Name, Count, static state => BoxedStates.IsWellFormed(state));
        }
    }

    /// <summary>For tests: whether values are packed into 64-bit states rather than held in state objects.</summary>
    internal static bool PacksValues => Packed;

    /// <summary>For tests: the current table's length, and how far its entries sit from their homes.</summary>
    internal (int Length, int Entries, int MaxDistance, double MeanDistance) ProbeStatistics() =>
        Packed ? _packed.ProbeStatistics() : _boxed.ProbeStatistics();

    /// <summary>For tests: the number of tables from the current one to the newest (1 when no migration is under way).</summary>
    internal int TableChainLength() => Packed ? _packed.TableChainLength() : _boxed.TableChainLength();

    /// <summary>For tests: starts a migration without copying anything; writes then copy it chunk by chunk.</summary>
    internal void BeginMigration(bool grow)
    {
        if (Packed)
        {
            _packed.BeginMigration(grow);
        }
        else
        {
            _boxed.BeginMigration(grow);
        }
    }

    /// <summary>For tests: copies one slot of the oldest migrating table, as a write's help would.</summary>
    internal void CopySlot(int index)
    {
        if (Packed)
        {
            _packed.CopySlot(_packed.Root, index & _packed.Root.Mask);
        }
        else
        {
            _boxed.CopySlot(_boxed.Root, index & _boxed.Root.Mask);
        }
    }
}
