using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>The drive chart's numbers: each drive's bar, the weight of its mark and its short result.</summary>
public static partial class GamecastTelemetry
{
    /// <summary>
    /// One drive as the drive chart draws it: a bar from its start yard line to its end, in
    /// percent of the whole field's width (<see cref="FieldGeometry.Width"/>, end zones included,
    /// so a touchdown's end — 0 or 100 on the home-goal frame, as ESPN stores it — lands on the
    /// goal line and not off the row). Null when either end is unknown. A drive that went nowhere
    /// is still <see cref="MinChartBar"/> wide, so it leaves a mark at its spot.
    /// <see cref="DriveBar.Leftward"/> is the way it went: a home drive goes left, an away drive
    /// right, and a drive that lost ground the other way, as its numbers say.
    /// </summary>
    public static DriveBar? ChartBar(int? startYardLine, int? endYardLine, bool homeSide)
    {
        if (startYardLine is not { } start || endYardLine is not { } end)
            return null;

        var a = FieldGeometry.X(Math.Clamp(start, 0, 100));
        var b = FieldGeometry.X(Math.Clamp(end, 0, 100));
        var leftward = b == a ? homeSide : b < a;
        var width = Math.Max(Math.Abs(b - a), MinChartBar);
        var left = Math.Min(Math.Min(a, b), FieldGeometry.Width - width);

        return new DriveBar(Pct(left), Pct(width), Pct(b), leftward);
    }

    /// <summary>The narrowest a drive's bar is drawn, in the field's units (yards).</summary>
    public const double MinChartBar = 1;

    private static double Pct(double x) => Math.Round(100 * x / FieldGeometry.Width, 3);

    /// <summary>
    /// What a drive's <see cref="GamecastDrive.Result"/> was, for the weight of its mark: a
    /// touchdown or a field goal for the offence is a <see cref="DriveOutcome.Score"/>; an
    /// interception, a fumble, a safety, a blocked kick or a punt returned for a score is a
    /// <see cref="DriveOutcome.Turnover"/> — ESPN marks a pick-six <c>IsScore</c>, but the points
    /// were the other side's; anything else (a punt, downs, the clock) is <see cref="DriveOutcome.Other"/>.
    /// </summary>
    public static DriveOutcome Outcome(string? result, bool isScore)
    {
        if (result is null)
            return isScore ? DriveOutcome.Score : DriveOutcome.Other;

        if (Has(result, "Interception") || Has(result, "Fumble") || Has(result, "Safety")
            || Has(result, "Blocked") || Has(result, "Punt Touchdown"))
            return DriveOutcome.Turnover;

        return isScore || Has(result, "Touchdown") || result.Equals("Field Goal", StringComparison.OrdinalIgnoreCase)
            ? DriveOutcome.Score
            : DriveOutcome.Other;
    }

    /// <summary>
    /// A drive's result as a short mark for the drive chart's narrow trailing column — "TD", "FG",
    /// "Punt", "INT", "Downs" — as NFL.com and ESPN abbreviate them; a result this does not know is
    /// kept as ESPN wrote it, and the row's accessible name always says it in full. No result is
    /// "Now" for the drive in progress and nothing otherwise.
    /// </summary>
    public static string? ShortResult(string? result, bool isCurrent)
    {
        if (string.IsNullOrWhiteSpace(result))
            return isCurrent ? "Now" : null;

        return result.Trim() switch
        {
            "Touchdown" => "TD",
            "Field Goal" => "FG",
            "Missed FG" => "FG miss",
            "Interception" => "INT",
            "Interception Touchdown" => "INT TD",
            "Fumble" => "Fumble",
            "Fumble Touchdown" or "Fumble Return Touchdown" => "Fum TD",
            "End of Game" => "End",
            "End of Half" => "Half",
            "Punt Touchdown" => "Punt TD",
            "Blocked Punt Touchdown" or "Blocked FG Touchdown" => "Blk TD",
            var r when r.StartsWith("Blocked FG", StringComparison.OrdinalIgnoreCase) => "Blk FG",
            var r when r.StartsWith("Blocked Punt", StringComparison.OrdinalIgnoreCase) => "Blk punt",
            var r => r,
        };
    }
}

/// <summary>
/// A drive on the drive chart, in percent of the field's whole width (end zones included):
/// <see cref="Left"/> and <see cref="Width"/> the bar, <see cref="End"/> where it finished, and
/// <see cref="Leftward"/> the way it went.
/// </summary>
public sealed record DriveBar(double Left, double Width, double End, bool Leftward);

/// <summary>What a drive came to, for the weight of its mark on the drive chart.</summary>
public enum DriveOutcome
{
    Other,
    Score,
    Turnover,
}
