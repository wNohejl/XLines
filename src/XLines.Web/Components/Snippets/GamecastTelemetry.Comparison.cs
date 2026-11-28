using System.Globalization;
using System.Text.RegularExpressions;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>The team comparison's numbers: each row the data can say for both sides, and its shares.</summary>
public static partial class GamecastTelemetry
{
    /// <summary>
    /// The two teams side by side, in a fixed order, each row only where the data the window
    /// holds can say it for both sides:
    /// <list type="bullet">
    /// <item>"Time of possession" — each side's drives' <see cref="GamecastDrive.TimeElapsed"/>
    /// ("m:ss") summed; a drive whose time does not read is skipped.</item>
    /// <item>"Total yards" — each side's drives' <see cref="GamecastDrive.Yards"/> summed.</item>
    /// <item>"Passing yards", "Rushing yards" — the box score's <c>passing.YDS</c> and
    /// <c>rushing.YDS</c> (see <see cref="SumStat"/>); only when both sides have a line carrying
    /// the key.</item>
    /// <item>"Drives" and "Scoring drives" — the drives each side has had, and those with
    /// <see cref="GamecastDrive.IsScore"/>.</item>
    /// <item>"Turnovers" — plays with <see cref="GamecastPlay.IsTurnover"/>, charged to the side
    /// that had the ball (<see cref="GamecastPlay.TeamId"/>, else the start's). Lower is better.</item>
    /// </list>
    /// Penalties are not compared: a play says it drew a flag, not on whom, and the side with the
    /// ball is as often the one who gained by it.
    /// </summary>
    public static IReadOnlyList<ComparisonRow> Compare(
        GamecastHeader header,
        IReadOnlyList<GamecastDrive>? drives,
        IReadOnlyList<GamecastPlay>? plays,
        GameBoxScore? box)
    {
        var rows = new List<ComparisonRow>();
        var home = header.Home.Id;
        var away = header.Away.Id;

        var owned = (drives ?? [])
            .Where(d => d.TeamId == home || d.TeamId == away)
            .ToList();

        // Time of possession: seconds, so the shares are of the clock and not of minutes.
        var timed = owned
            .Select(d => (d.TeamId, Seconds: Seconds(d.TimeElapsed)))
            .Where(d => d.Seconds is not null)
            .ToList();

        if (timed.Count > 0)
        {
            var a = timed.Where(d => d.TeamId == away).Sum(d => d.Seconds!.Value);
            var h = timed.Where(d => d.TeamId == home).Sum(d => d.Seconds!.Value);
            rows.Add(Row("Time of possession", Clock(a), Clock(h), a, h));
        }

        var yarded = owned.Where(d => d.Yards is not null).ToList();
        if (yarded.Count > 0)
        {
            var a = yarded.Where(d => d.TeamId == away).Sum(d => d.Yards!.Value);
            var h = yarded.Where(d => d.TeamId == home).Sum(d => d.Yards!.Value);
            rows.Add(Row("Total yards", Int(a), Int(h), a, h));
        }

        if (box is not null)
        {
            foreach (var (label, key) in new[] { ("Passing yards", "passing.YDS"), ("Rushing yards", "rushing.YDS") })
            {
                if (SumStat(box.Away, key) is { } a && SumStat(box.Home, key) is { } h)
                    rows.Add(Row(label, Int(a), Int(h), a, h));
            }
        }

        if (owned.Count > 0)
        {
            var a = owned.Count(d => d.TeamId == away);
            var h = owned.Count(d => d.TeamId == home);
            rows.Add(Row("Drives", Int(a), Int(h), a, h));

            var sa = owned.Count(d => d.TeamId == away && d.IsScore);
            var sh = owned.Count(d => d.TeamId == home && d.IsScore);
            rows.Add(Row("Scoring drives", Int(sa), Int(sh), sa, sh));
        }

        var run = (plays ?? [])
            .Select(p => (Team: p.TeamId ?? p.Start?.TeamId, p.IsTurnover))
            .Where(p => p.Team == home || p.Team == away)
            .ToList();

        if (run.Count > 0)
        {
            var a = run.Count(p => p.Team == away && p.IsTurnover);
            var h = run.Count(p => p.Team == home && p.IsTurnover);
            rows.Add(Row("Turnovers", Int(a), Int(h), a, h, higherIsBetter: false));
        }

        return rows;
    }

    /// <summary>
    /// One side's total of a box-score stat, summed over its players' lines; null when no line
    /// on that side carries the key, or one that does cannot be read as a whole number.
    ///
    /// <para>
    /// The keys are the ESPN parser's (<c>EspnStatsAdapter.ParseBoxScore</c>) as the box-score
    /// read hands them over (<see cref="StatLineKeys.Canonical"/>): a bare <c>YDS</c> is always
    /// qualified with the groups on its line that print it, so <c>passing.YDS</c> is a passer's
    /// yards and <c>rushing.YDS</c> a runner's, whatever else the player did. Team passing yards
    /// here are the sum of every passer's <c>passing.YDS</c> — the yards the passes gained, before
    /// the yards lost to sacks, which ESPN's team line nets off — and rushing yards the sum of
    /// every runner's <c>rushing.YDS</c>.
    /// </para>
    /// </summary>
    public static int? SumStat(IReadOnlyList<BoxScoreLine>? side, string key)
    {
        int? total = null;

        foreach (var line in side ?? [])
        {
            if (!line.Stats.TryGetValue(key, out var raw))
                continue;

            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                return null;

            total = (total ?? 0) + value;
        }

        return total;
    }

    /// <summary>A drive's "m:ss" as seconds; null when it does not read as one.</summary>
    public static int? Seconds(string? elapsed)
    {
        if (elapsed is null || ClockPattern().Match(elapsed.Trim()) is not { Success: true } m)
            return null;

        return int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) * 60
               + int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The away side's share of a pair, 0–100, the home side's the rest; both zero when neither
    /// side has any, rather than an even split nobody earned. A negative figure (a side that has
    /// lost yards) counts as none toward the bar; its number still says what it is.
    /// </summary>
    public static (double Away, double Home) Shares(double away, double home)
    {
        away = Math.Max(away, 0);
        home = Math.Max(home, 0);

        if (away + home <= 0)
            return (0, 0);

        var a = Math.Round(100 * away / (away + home), 1);
        return (a, 100 - a);
    }

    private static ComparisonRow Row(string label, string awayText, string homeText, double away, double home, bool higherIsBetter = true)
    {
        var (a, h) = Shares(away, home);
        return new ComparisonRow(label, awayText, homeText, a, h, higherIsBetter);
    }

    private static string Clock(int seconds)
        => $"{seconds / 60}:{(seconds % 60).ToString("00", CultureInfo.InvariantCulture)}";

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<m>\d{1,3}):(?<s>[0-5]\d)$")]
    private static partial Regex ClockPattern();
}

/// <summary>
/// One line of the team comparison: the label, each side's figure as it is shown, and each
/// side's share of the bar, 0–100 (both zero when neither side has any).
/// <see cref="HigherIsBetter"/> is false for a count a side wants fewer of (turnovers), so
/// nothing reads the longer bar as a lead.
/// </summary>
public sealed record ComparisonRow(
    string Label,
    string AwayText,
    string HomeText,
    double AwayShare,
    double HomeShare,
    bool HigherIsBetter = true);
