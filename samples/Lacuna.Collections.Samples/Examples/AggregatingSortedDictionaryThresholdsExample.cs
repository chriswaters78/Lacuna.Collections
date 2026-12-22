namespace Lacuna.Collections.Samples;

/// <summary>
/// Threshold searches over readings keyed by time: when a river gauge first and last reached its flood-alert level,
/// and when it fell back to normal, from any moment, forwards or backwards, with a reading that arrives late; then
/// every reading at or above the alert level in a working day.
/// </summary>
/// <remarks>
/// <para>
/// The levels are kept twice, with <see cref="MaxMonoid{T}"/> and with <see cref="MinMonoid{T}"/>. A stretch of
/// readings has none at or above the alert level exactly when its maximum is below it, so the first reading that
/// reaches it is a search on the running maximum; "at or below" is the same search on the running minimum.
/// <see cref="ThresholdSearchExtensions"/> names these searches:
/// </para>
/// <list type="bullet">
///   <item><c>TryGetFirstAtLeast(level, fromTime, out entry)</c> is <c>MaxRight(LowerBound(fromTime), max =&gt; max &lt; level)</c>;</item>
///   <item><c>TryGetLastAtLeast(level, upToTime, out entry)</c> is the mirror image, with <c>MinLeft</c>;</item>
///   <item><c>TryGetFirstAtMost</c> and <c>TryGetLastAtMost</c> are the same with the minimum.</item>
/// </list>
/// <para>
/// Each is O(log n) however far it goes. The key to search from or through is inclusive and need not be a reading's time. There are
/// versions by index too, such as <c>IndexOfFirstAtLeast(level, startIndex)</c>, which return -1 when there is no
/// such reading, like <see cref="List{T}.FindIndex(int, Predicate{T})"/>.
/// </para>
/// <para>
/// <c>EnumerateAtLeastBetween(level, from, to)</c> lists every reading at or above the level in a window. It is
/// <c>EnumerateMatchesBetween(from, to, m =&gt; !(m &lt; level))</c>: the search skips every stretch whose maximum is
/// below the level, so it costs O(log n) per reading found rather than a scan of the window.
/// </para>
/// </remarks>
public static class AggregatingSortedDictionaryThresholdsExample
{
    public static void Run(TextWriter output)
    {
        var day = new DateTime(2026, 12, 18);
        const decimal Alert = 2.50m, Normal = 2.20m, Low = 2.00m;

        var highs = new AggregatingSortedDictionary<DateTime, decimal, MaxMonoid<decimal>>();
        var lows = new AggregatingSortedDictionary<DateTime, decimal, MinMonoid<decimal>>();

        void Record(DateTime time, decimal metres)
        {
            highs[time] = metres;
            lows[time] = metres;
        }

        // Half-hourly levels in metres from 06:00 to 14:00, rising after overnight rain.
        decimal[] metres = [1.80m, 1.85m, 1.95m, 2.10m, 2.25m, 2.40m, 2.55m, 2.70m, 2.65m, 2.48m, 2.45m, 2.52m, 2.40m, 2.30m, 2.20m, 2.15m, 2.10m];
        for (int i = 0; i < metres.Length; i++)
        {
            Record(day.AddHours(6).AddMinutes(30 * i), metres[i]);
        }

        DateTime At(int hour, int minute) => day.AddHours(hour).AddMinutes(minute);
        static string Time(bool found, KeyValuePair<DateTime, decimal> entry) => found ? $"{entry.Key:HH:mm}" : "none";

        string FirstFrom(DateTime time) => Time(highs.TryGetFirstAtLeast(Alert, time, out var entry), entry);
        string LastUpTo(DateTime time) => Time(highs.TryGetLastAtLeast(Alert, time, out var entry), entry);
        string Last() => Time(highs.TryGetLastAtLeast(Alert, out var entry), entry);

        output.WriteLine($"At or above the {Alert:F2} m alert level: first at {Time(highs.TryGetFirstAtLeast(Alert, out var first), first)}, last at {Last()}");
        output.WriteLine($"Back at the alert level after 10:15: {FirstFrom(At(10, 15))}");
        output.WriteLine($"Last at the alert level up to 11:00: {LastUpTo(At(11, 0))}");
        output.WriteLine($"At the alert level after 12:00: {FirstFrom(At(12, 0))}");

        // The first reading at the day's maximum is when it peaked. From there, the minimum finds the fall.
        highs.TryGetFirstAtLeast(highs.Aggregate(), out var peak);
        lows.TryGetFirstAtMost(Normal, peak.Key, out var normal);
        lows.TryGetLastAtMost(Low, peak.Key, out var rising);
        output.WriteLine($"Peak {peak.Value:F2} m at {peak.Key:HH:mm}; back to the {Normal:F2} m normal level at {normal.Key:HH:mm}; last at or below {Low:F2} m before the peak at {rising.Key:HH:mm}");

        // A buffered reading arrives late and lands in the past: a surge at 12:45.
        Record(day.AddHours(12.75), 2.58m);
        output.WriteLine($"After the late 12:45 reading: at the alert level after 12:00 at {FirstFrom(At(12, 0))}, last at {Last()}");

        // Every reading at or above the alert level in the working day, the late one included.
        var atAlert = highs.EnumerateAtLeastBetween(Alert, At(9, 0), At(17, 0)).Select(e => $"{e.Key:HH:mm} {e.Value:F2} m");
        output.WriteLine($"At or above the alert level from 09:00 to 17:00: {string.Join(", ", atAlert)}");
    }
}
