namespace Lacuna.Collections;

/// <summary>Specifies whether an interval includes its end point.</summary>
/// <remarks>
/// The start point is always included. The choice decides whether intervals that only touch
/// (one ends where the next starts) overlap, and whether an interval whose start equals its end
/// holds any points.
/// </remarks>
public enum IntervalBounds
{
    /// <summary>
    /// <c>[start, end)</c>: the start is included and the end is not, like <see cref="Range"/> and most
    /// time ranges. Touching intervals such as 09:00–10:00 and 10:00–11:00 do not overlap, and an
    /// interval with <c>start == end</c> is empty.
    /// </summary>
    HalfOpen = 0,

    /// <summary>
    /// <c>[start, end]</c>: both ends are included, which suits integer ranges, IP address ranges and
    /// whole-day dates. Touching intervals such as 1–5 and 5–9 overlap at 5, and an interval with
    /// <c>start == end</c> holds a single point.
    /// </summary>
    Closed = 1,
}
