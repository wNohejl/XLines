namespace XLines.Core.Analytics;

/// <summary>
/// How long, in the one form the desk writes it: "12m", "2h 14m", "3d 4h", "122d".
/// <para>
/// One age used to read "12 min", "12m", "2h 14m" or "2.2h" depending on which window said it,
/// and a tenth of a day ("61.0d") is not a unit anybody reads. Whole units, the two largest, and
/// days alone from two weeks on, where the hours have stopped mattering. Whole minutes are
/// counted down, not rounded, so a threshold ("30m") reads on screen as it does in the rule.
/// </para>
/// </summary>
public static class Durations
{
    /// <summary>Under a minute is "0m": a caller with a word for that ("just now") says it first.</summary>
    public static string Short(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
            span = TimeSpan.Zero;

        var minutes = (long)Math.Floor(span.TotalMinutes);

        if (minutes < 60)
            return $"{minutes}m";

        var hours = minutes / 60;

        if (hours < 24)
            return minutes % 60 == 0 ? $"{hours}h" : $"{hours}h {minutes % 60}m";

        var days = hours / 24;

        return days >= 14 || hours % 24 == 0 ? $"{days}d" : $"{days}d {hours % 24}h";
    }

    /// <summary><see cref="Short(TimeSpan)"/> for an age kept in minutes.</summary>
    public static string Short(double minutes) => Short(TimeSpan.FromMinutes(Math.Max(0, minutes)));
}
