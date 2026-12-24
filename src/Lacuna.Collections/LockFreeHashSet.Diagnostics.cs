using Lacuna.Collections.Internal;

namespace Lacuna.Collections;

public sealed partial class LockFreeHashSet<T>
{
    /// <summary>
    /// Checks the set's structure and throws <see cref="InvalidOperationException"/> if it is broken. Call it only
    /// while no other thread uses the set. A migration may be under way (the tests stop threads mid-way through one).
    /// </summary>
    internal void CheckInvariants() =>
        _table.CheckInvariants("Lock-free hash set", Count, static state => state == SetPolicy.MovedState || (state & SetPolicy.MovedState) == 0);

    /// <summary>For tests: the current table's length, and how far its entries sit from their homes.</summary>
    internal (int Length, int Entries, int MaxDistance, double MeanDistance) ProbeStatistics() => _table.ProbeStatistics();

    /// <summary>For tests: the number of tables from the current one to the newest (1 when no migration is under way).</summary>
    internal int TableChainLength() => _table.TableChainLength();

    /// <summary>For tests: starts a migration without copying anything; writes then copy it chunk by chunk.</summary>
    internal void BeginMigration(bool grow) => _table.BeginMigration(grow);

    /// <summary>For tests: copies one slot of the oldest migrating table, as a write's help would.</summary>
    internal void CopySlot(int index) => _table.CopySlot(_table.Root, index & _table.Root.Mask);
}
