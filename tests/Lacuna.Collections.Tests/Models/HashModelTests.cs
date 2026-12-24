using Xunit.Abstractions;
using static Lacuna.Collections.Tests.Models.HashExplorer;
using Change = Lacuna.Collections.Tests.Models.HashPrograms.Change;

namespace Lacuna.Collections.Tests.Models;

/// <summary>
/// Every state that the lock-free hash table can reach with a few threads and tables (see <see cref="HashExplorer"/>), for
/// the engine as it is, as it was before a fault was fixed, and for the simpler design that docs/design/proofs/hash-table.md
/// compares it with.
/// </summary>
public class HashReachabilityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(HashDesign.Current, 2, 2, 1, true)]
    [InlineData(HashDesign.Current, 3, 1, 1, true)]
    [InlineData(HashDesign.Current, 3, 1, 2, false)]
    [InlineData(HashDesign.Current, 3, 2, 1, false)]
    [InlineData(HashDesign.OneMigration, 3, 2, 1, false)]
    [InlineData(HashDesign.OneMigration, 2, 2, 1, true)]
    public void EveryReachableState_IsRight(HashDesign design, int tables, int slots, int writers, bool reader)
    {
        string? failure = Run(new HashPrograms(design, new HashShape(tables, slots)), writers, out string summary, reader: reader);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>Two keys that are both modelled, and nothing left out: what one key sees of the other is as assumed.</summary>
    [Fact]
    public void TwoKeysOnOnePath_AreRight()
    {
        string? failure = Run(new HashPrograms(HashDesign.Current, new HashShape(Tables: 3, Slots: 2, Keys: 2)), writers: 1, out string summary, reader: false);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>The counter is the live keys and those that a write under way has counted, so "empty" is right.</summary>
    [Theory]
    [InlineData(2, 2, 1)]
    [InlineData(2, 1, 2)]
    public void TheCounter_IsNeverTooLow(int tables, int slots, int writers)
    {
        string? failure = Run(new HashPrograms(HashDesign.Current, new HashShape(tables, slots), counts: true), writers, out string summary, counts: true);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>No call can be kept waiting: each finishes alone, and calls can't go round without any of them finishing.</summary>
    [Theory]
    [InlineData(HashDesign.Current)]
    [InlineData(HashDesign.OneMigration)]
    public void EveryDesign_IsLockFree(HashDesign design)
    {
        string? failure = Run(new HashPrograms(design, new HashShape(3, 2)), writers: 1, out string summary, Checks.LockFree | Checks.EachCallFinishesAlone, reader: false);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>
    /// The fault the engine had: if the thread that finished a copy stopped before it moved the root, nobody else did, and
    /// no later table was copied. No answer was wrong. <see cref="LockFreeStalledCopierTests"/> checks the engine for it.
    /// </summary>
    [Fact]
    public void IfOnlyOneThreadMovesTheRoot_AndItStops_NobodyDoes()
    {
        string? failure = Run(new HashPrograms(HashDesign.OnlyOneMovesTheRoot, new HashShape(2, 2)), writers: 1, out _, Checks.OneThreadFinishesCopies, reader: false);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("nobody else moves the root", failure);
    }

    [Theory]
    [InlineData(HashDesign.Current)]
    [InlineData(HashDesign.OneMigration)]
    public void IfAnyoneMayMoveTheRoot_NoThreadThatStopsCanKeepIt(HashDesign design)
    {
        string? failure = Run(new HashPrograms(design, new HashShape(3, 2)), writers: 1, out string summary, Checks.OneThreadFinishesCopies, reader: false);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    /// <summary>Calls to nothing but <c>Clear</c> don't pile tables up behind a thread that has stopped.</summary>
    [Fact]
    public void Clear_MovesTheRootForAThreadThatStops()
    {
        string? failure = Run(new HashPrograms(HashDesign.Current, new HashShape(3, 2)), writers: 1, out string summary, Checks.ClearLeavesOneTable, reader: false);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Fact]
    public void IfClearLeavesTheRoot_TablesPileUp()
    {
        string? failure = Run(new HashPrograms(HashDesign.Current, new HashShape(3, 2), Change.ClearLeavesTheRoot), writers: 1, out _, Checks.ClearLeavesOneTable, reader: false);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("Clear leaves older tables in use", failure);
    }

    /// <summary>Bugs that give a wrong answer, found from the answers alone.</summary>
    [Theory]
    [InlineData("MovedIsAbsent", 3, 1, true)]
    [InlineData("LeaveNulls", 2, 2, true)]
    [InlineData("LeavePlacing", 3, 1, false)]
    [InlineData("IgnoreGenerations", 3, 1, false)]
    [InlineData("RaiseBlindly", 3, 1, false)]
    [InlineData("DropAtTheLimit", 3, 1, false)]
    [InlineData("ClearWithoutFinishing", 3, 1, false)]
    [InlineData("MarkFirst", 3, 1, false)]
    [InlineData("LookAheadAtTheLimit", 2, 1, true)]
    [InlineData("RemoveStopsAtTheLimit", 2, 1, false)]
    [InlineData("WalkWithoutLookingBack", 3, 1, true)]
    [InlineData("WalkTakesMovedForRemoved", 3, 1, true)]
    public void APlantedBug_GivesAWrongAnswer(string change, int tables, int slots, bool reader)
    {
        var programs = new HashPrograms(HashDesign.Current, new HashShape(tables, slots), Enum.Parse<Change>(change));
        string? failure = Run(programs, writers: reader ? 1 : 2, out _, Checks.None, reader: reader);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    [Fact]
    public void CountingAKeyAfterItIsAdded_IsFound()
    {
        string? failure = Run(new HashPrograms(HashDesign.Current, new HashShape(2, 1), Change.CountLate, counts: true), writers: 1, out _, counts: true);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }
}

/// <summary>
/// With one migration at a time, a table that is being copied into must keep room for every entry still to come. Here
/// every key is modelled, and a write that adds a key to such a table first reserves a slot that no entry will need.
/// </summary>
public class HashRoomTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(3, 1, new[] { 2, 2 })]
    [InlineData(3, 1, new[] { 1, 2, 2 })]
    [InlineData(3, 1, new[] { 2, 2, 2 })]
    public void EveryPlacement_FindsRoom(int keys, int writers, int[] rooms)
    {
        string? failure = Run(Programs(keys, rooms, Change.None), writers, out string summary, reader: false);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Fact]
    public void WithoutReserving_APlacementFindsNone()
    {
        string? failure = Run(Programs(3, [2, 2], Change.NoReservation), writers: 1, out _, Checks.None, reader: false);
        Assert.NotNull(failure);
        output.WriteLine(failure);
        Assert.Contains("no room", failure);
    }

    private static HashPrograms Programs(int keys, int[] rooms, Change change) =>
        new(HashDesign.OneMigration, new HashShape(rooms.Length, rooms.Max(), keys, Rooms: rooms), change);
}

/// <summary>The invariant is inductive (see <see cref="HashInduction"/>).</summary>
public class HashInductionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(HashDesign.Current, 2, 2, 0, 1)]
    [InlineData(HashDesign.Current, 2, 3, 2, 1)]
    [InlineData(HashDesign.Current, 3, 1, 0, 2)]
    [InlineData(HashDesign.OneMigration, 3, 2, 0, 1)]
    public void EveryStep_KeepsTheInvariant_WhateverOtherThreadsDo(HashDesign design, int tables, int slots, int limit, int values)
    {
        string? failure = HashInduction.Run(new HashPrograms(design, new HashShape(tables, slots, Limit: limit, Values: values)), out string summary);
        output.WriteLine(summary);
        Assert.True(failure is null, failure);
    }

    [Theory]
    [InlineData(HashDesign.Current)]
    [InlineData(HashDesign.OneMigration)]
    public void EveryStateThatCanBeReached_IsTried(HashDesign design)
    {
        string? missing = HashInduction.Missing(new HashPrograms(design, new HashShape(3, 1)), writers: 2);
        Assert.True(missing is null, missing);
    }

    [Theory]
    [InlineData(HashDesign.Current, "MovedIsAbsent")]
    [InlineData(HashDesign.Current, "LeaveNulls")]
    [InlineData(HashDesign.Current, "LeavePlacing")]
    [InlineData(HashDesign.Current, "IgnoreGenerations")]
    [InlineData(HashDesign.Current, "MoveOnWithoutRaising")]
    [InlineData(HashDesign.Current, "RaiseBlindly")]
    [InlineData(HashDesign.Current, "DropAtTheLimit")]
    [InlineData(HashDesign.Current, "ClearWithoutFinishing")]
    [InlineData(HashDesign.Current, "MarkFirst")]
    [InlineData(HashDesign.Current, "RemoveStopsAtTheLimit")]
    [InlineData(HashDesign.OneMigration, "LeavePlacing")]
    [InlineData(HashDesign.OneMigration, "IgnoreGenerations")]
    [InlineData(HashDesign.OneMigration, "GrowTooEarly")]
    public void APlantedBug_BreaksTheInduction(HashDesign design, string change)
    {
        string? failure = HashInduction.Run(new HashPrograms(design, new HashShape(3, 1), Enum.Parse<Change>(change)), out _);
        Assert.NotNull(failure);
        output.WriteLine(failure);
    }

    /// <summary>
    /// A write looks whether its table has a next one before it claims a slot. That keeps new keys out of a table that is
    /// being copied, but nothing relies on it: the copy finds the entry and moves it on.
    /// </summary>
    [Fact]
    public void ClaimingWithoutLookingForANextTable_IsRightToo()
    {
        string? failure = HashInduction.Run(new HashPrograms(HashDesign.Current, new HashShape(3, 1), Change.ClaimWithoutLooking), out _);
        Assert.True(failure is null, failure);
    }
}
