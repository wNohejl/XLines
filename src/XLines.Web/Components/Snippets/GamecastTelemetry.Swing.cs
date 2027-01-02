using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The plays that moved the game: each play's swing in the home side's win probability, the
/// thresholds at which the window tells one, and each drive's net swing for the side that had the
/// ball. All from <see cref="GamecastPlay.HomeWinPct"/> on the plays the window already holds; a
/// play or a drive the data cannot measure has no swing, never a zero.
///
/// <para>
/// A swing is in percentage points, signed for the home side: +14 is the home side's chance up
/// fourteen points, −14 the away side's up fourteen. Words never show a bare sign — they name the
/// side whose chance rose (<see cref="SwingText"/>: "WSH +14"), since a sign whose reference the
/// reader must guess says nothing.
/// </para>
///
/// <para>
/// Two thresholds, both read on the whole points a swing is printed in, so a row never prints a
/// ten that is not weighted as one. <see cref="NotableSwing"/> (5 points) is told in words: the line under the
/// field and the play log's row end with it. <see cref="BigSwing"/> (10 points) is set a weight
/// heavier in the play log. Ten points is about a touchdown's worth in a tied third quarter and a
/// long completion late; five is a third-down conversion that mattered. The turf itself names no
/// swing: the words under it and the log do.
/// </para>
/// </summary>
public static partial class GamecastTelemetry
{
    /// <summary>A swing this large or larger, in points either way, is told in words: under the field and on its row in the play log.</summary>
    public const double NotableSwing = 5;

    /// <summary>A swing this large or larger is weighted as big: its figure in the play log is set heavier.</summary>
    public const double BigSwing = 10;

    /// <summary>
    /// A character's advance as a share of the font size: the UI face's capitals and tabular figures
    /// run about 0.55–0.62 em, so this errs wide and a word's width on the turf is never estimated
    /// short of its letters.
    /// </summary>
    public const double LabelGlyphEm = 0.62;

    /// <summary>
    /// Every play's swing, by <see cref="GamecastPlay.Id"/>: the change in the home side's win
    /// probability, in points, from the latest earlier play that holds one (by sequence, ties by
    /// id) to this play. A play without a probability is skipped and has none; so has the first
    /// play that holds one, which has nothing before it to measure from.
    /// </summary>
    public static Dictionary<long, double> WinSwings(IEnumerable<GamecastPlay> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var swings = new Dictionary<long, double>();
        double? last = null;

        foreach (var play in plays.OrderBy(p => p.Sequence).ThenBy(p => p.Id))
        {
            if (play.HomeWinPct is not { } now)
                continue;

            if (last is { } before)
                swings[play.Id] = (now - before) * 100;

            last = now;
        }

        return swings;
    }

    /// <summary>A home-signed swing turned toward the side with the ball: positive when the offence's chance rose.</summary>
    public static double ForOffence(double homeSwing, bool homeOffence) => homeOffence ? homeSwing : -homeSwing;

    /// <summary>
    /// Whether a swing is told in words: <see cref="NotableSwing"/> or more either way in the whole
    /// points it is printed in (<see cref="SwingPoints"/>), so 4.6, printed "+5", is told as a five.
    /// </summary>
    public static bool IsNotable(double swing) => Math.Abs(SwingPoints(swing)) >= NotableSwing;

    /// <summary>
    /// Whether a swing is weighted as big:
    /// <see cref="BigSwing"/> or more either way in the whole points it is printed in, so 9.6, printed
    /// "+10", is as heavy as any other ten.
    /// </summary>
    public static bool IsBig(double swing) => Math.Abs(SwingPoints(swing)) >= BigSwing;

    /// <summary>A swing in whole points, halves away from zero.</summary>
    public static int SwingPoints(double swing) => (int)Math.Round(swing, MidpointRounding.AwayFromZero);

    /// <summary>A signed figure as the desk prints one: "+12", "−8" (a true minus), "0".</summary>
    public static string Signed(int points) => points switch
    {
        > 0 => $"+{points.ToString(CultureInfo.InvariantCulture)}",
        < 0 => $"−{(-points).ToString(CultureInfo.InvariantCulture)}",
        _ => "0",
    };

    /// <summary>
    /// A home-signed swing from the side whose chance rose: "WSH +14", "CIN +21". Null when it
    /// rounds to nothing. A side with no abbreviation is "Home" or "Away".
    /// </summary>
    public static string? SwingText(double homeSwing, string? homeAbbrev, string? awayAbbrev)
    {
        var points = SwingPoints(homeSwing);
        if (points == 0)
            return null;

        var side = points > 0
            ? (string.IsNullOrWhiteSpace(homeAbbrev) ? "Home" : homeAbbrev.Trim())
            : (string.IsNullOrWhiteSpace(awayAbbrev) ? "Away" : awayAbbrev.Trim());

        return $"{side} +{Math.Abs(points).ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// A play in a line (<see cref="PlayWords(GamecastPlay)"/>) with its swing after it when it is
    /// <see cref="NotableSwing"/> or more: "3rd &amp; 4 at PHI 34 · 16-yard pass · WSH +14 win".
    /// </summary>
    public static string? PlayWords(GamecastPlay play, double? homeSwing, string? homeAbbrev, string? awayAbbrev)
    {
        var words = PlayWords(play);
        var swing = homeSwing is { } s && IsNotable(s) ? SwingText(s, homeAbbrev, awayAbbrev) : null;

        return (words, swing) switch
        {
            ({ } w, { } t) => $"{w} · {t} win",
            ({ } w, null) => w,
            (null, { } t) => $"{t} win",
            _ => null,
        };
    }

    /// <summary>
    /// Each drive's net swing, by <see cref="GamecastDrive.Sequence"/>, for the side that had the
    /// ball: the home side's win probability after the drive's last play that holds one, less its
    /// value before the drive's first play (the latest earlier play that holds one), in points and
    /// turned toward the drive's side (<see cref="ForOffence"/>). The drive's plays are its sequence
    /// range (<see cref="GamecastDrive.FirstSequence"/> to <see cref="GamecastDrive.LastSequence"/>,
    /// set from the plays held), so a kickoff ESPN files under the receiving drive counts toward
    /// it. Left out: a drive with no side, no plays held, no probability among them, or none before it.
    /// </summary>
    public static Dictionary<int, double> DriveSwings(IEnumerable<GamecastPlay> plays, IEnumerable<GamecastDrive> drives, int homeTeamId)
    {
        ArgumentNullException.ThrowIfNull(plays);
        ArgumentNullException.ThrowIfNull(drives);

        var valued = plays.Where(p => p.HomeWinPct is not null)
            .OrderBy(p => p.Sequence).ThenBy(p => p.Id)
            .Select(p => (p.Sequence, Win: p.HomeWinPct!.Value))
            .ToList();

        var swings = new Dictionary<int, double>();
        if (valued.Count == 0)
            return swings;

        foreach (var drive in drives)
        {
            if (drive.TeamId is not { } team || drive.FirstSequence is not { } first || drive.LastSequence is not { } last)
                continue;

            double? before = null, after = null;
            foreach (var (sequence, win) in valued)
            {
                if (sequence < first)
                    before = win;
                else if (sequence <= last)
                    after = win;
                else
                    break;
            }

            if (before is { } b && after is { } a)
                swings.TryAdd(drive.Sequence, ForOffence((a - b) * 100, team == homeTeamId));
        }

        return swings;
    }

    /// <summary>
    /// Where each first down of a drive was earned (<see cref="FirstDownOn"/>), as yard lines on the
    /// home-goal frame, in play order: the drive chart's ticks. A play with no end spot is left out.
    /// </summary>
    public static IReadOnlyList<int> FirstDownSpots(IEnumerable<GamecastPlay> plays, bool homeOffence)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var spots = new List<int>();
        foreach (var play in plays)
        {
            if (play.End?.YardLine is { } spot && FirstDownOn(play, homeOffence) is not null)
                spots.Add(Math.Clamp(spot, 0, 100));
        }

        return spots;
    }

    /// <summary>A yard line on the home-goal frame as a percent of the drive chart's field (end zones included), where its tick is drawn.</summary>
    public static double ChartSpot(int yardLine) => Pct(FieldGeometry.X(Math.Clamp(yardLine, 0, 100)));
}
