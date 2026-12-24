using System.Runtime.InteropServices;

namespace Lacuna.Collections.Internal;

/// <summary>
/// The padding that keeps fields written by different threads on different cache lines, so that a write to one
/// doesn't take the line away from cores reading the other (false sharing).
/// </summary>
/// <remarks>
/// <para>
/// The padding is 128 bytes on every architecture. ARM64 cores have 64- or 128-byte lines (the BCL pads to 128
/// there). x64 lines are 64 bytes, but Intel's spatial prefetcher fetches lines in aligned pairs, so two hot fields
/// 64 bytes apart still interfere; crossbeam's <c>CachePadded</c> and Java's <c>@Contended</c> use 128 bytes on x64
/// for that reason. The library is built once for every architecture, and
/// <see cref="StructLayoutAttribute.Size"/> must be a constant, so it can't pick 64 on x64 and 128 on ARM64 the
/// way the BCL's per-architecture <c>CACHE_LINE_SIZE</c> does.
/// </para>
/// <para>
/// A managed object isn't aligned to a cache line, so a padded field needs a full <see cref="Size"/> of padding on
/// each side: then nothing else can share its line, wherever the object starts.
/// </para>
/// </remarks>
internal static class CacheLine
{
    /// <summary>The padding between hot fields, in bytes.</summary>
    internal const int Size = 128;
}

/// <summary>What has been added to a counter and what has been subtracted from it. Both only grow.</summary>
internal struct Totals
{
    /// <summary>The sum of the amounts added.</summary>
    public long Added;

    /// <summary>The sum of the amounts subtracted.</summary>
    public long Subtracted;
}

/// <summary>A <see cref="Totals"/> with <see cref="CacheLine.Size"/> bytes to itself, for an array of counters.</summary>
/// <remarks>
/// In an array, element <c>k</c>'s value is <see cref="CacheLine.Size"/> bytes from its neighbours' values. Leave
/// element 0 unused: its value would share a line with the array's length, which every bounds check reads.
/// </remarks>
[StructLayout(LayoutKind.Explicit, Size = CacheLine.Size)]
internal struct PaddedTotals
{
    [FieldOffset(0)]
    public Totals Value;
}

/// <summary>
/// A ring buffer's head and tail positions, each on its own cache line, with padding before, between and after,
/// as in the BCL's <c>PaddedHeadAndTail</c>.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 3 * CacheLine.Size)]
internal struct PaddedHeadAndTail
{
    /// <summary>The next position to dequeue from.</summary>
    [FieldOffset(1 * CacheLine.Size)]
    public long Head;

    /// <summary>The next position to enqueue at.</summary>
    [FieldOffset(2 * CacheLine.Size)]
    public long Tail;
}
