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
/// Two thresholds, both read on the whole points a swing is printed in, so a label never prints a
/// ten that is not weighted as one. <see cref="NotableSwing"/> (5 points) is told in words: the line under the
/// field and the play log's row end with it. <see cref="BigSwing"/> (10 points) is also marked on
/// the field, at the play's end, as is the single biggest swing of the drive when it is at least
/// <see cref="DriveTopSwing"/> (5 points), so a drive whose biggest play moved the game seven
/// points still shows which play that was. Ten points is about a touchdown's worth in a tied third
/// quarter and a long completion late; five is a third-down conversion that mattered.
/// </para>
///
/// <para>
/// The field's labels are laid out for the whole drive shown at once (<see cref="SwingLabels"/>),
/// not a play at a time, because plays end on top of one another: a last drive's completion and
/// the spike after it end on the same spot, and the field goal's result is named there too. The
/// flagged plays are taken biggest swing first, at most <see cref="MaxSwingLabels"/> a drive, each
/// set under its end, else over it, else twice as far out, wherever its box (estimated from its
/// characters at the sheet's size, <see cref="TextBox"/>) clears every label already kept, the
/// drive's result word and a conversion's down; one that fits nowhere, or whose play ended on the
/// spot of a bigger one, is left off. A snap for nothing — a spike, a kneel, a run stopped where it
/// started — carries no label (<see cref="CarriesSwing"/>): it is drawn as a dot or a short line on
/// the end of the play before, and its swing is mostly the clock's. Only the field thins out: the
/// line under the field and the play log still tell every notable swing.
/// </para>
/// </summary>
public static partial class GamecastTelemetry
{
    /// <summary>A swing this large or larger, in points either way, is told in words: under the field and on its row in the play log.</summary>
    public const double NotableSwing = 5;

    /// <summary>A swing this large or larger is marked on the field at the play's end.</summary>
    public const double BigSwing = 10;

    /// <summary>The drive's single biggest swing is marked on the field when it is at least this, even under <see cref="BigSwing"/>.</summary>
    public const double DriveTopSwing = 5;

    /// <summary>How far from a play's end its swing is set, under it or over it, or twice this further out (<see cref="SwingLabels"/>).</summary>
    public const double SwingGap = 3;

    /// <summary>A swing's label is centred at least this far in from either end of the field, so it is not cut off.</summary>
    public const double SwingInset = 6;

    /// <summary>
    /// The most swings labelled on the field for one drive: the biggest three. A drive's fourth
    /// big swing is still in the line under the field and in the log; on the turf it would be noise.
    /// </summary>
    public const int MaxSwingLabels = 3;

    /// <summary>
    /// The size, in the viewBox's units, the sheet sets the turf's small words at — a swing, the
    /// result and a conversion's down (FieldGraphic.razor.css, 2.2px on a card wider than 480px).
    /// A narrower card sets them larger and shows only the lead label, so this size is the one laid out.
    /// </summary>
    public const double LabelFontSize = 2.2;

    /// <summary>
    /// A character's advance as a share of the font size: the UI face's capitals and tabular figures
    /// run about 0.55–0.62 em, so this errs wide and a box is never estimated short of its letters.
    /// </summary>
    public const double LabelGlyphEm = 0.62;

    /// <summary>
    /// A label's height as a share of the font size, centred on its y (the sheet's
    /// <c>dominant-baseline: central</c>): capitals and figures stand about 0.7 em, and a whole em
    /// leaves them room without letting two rows <see cref="SwingGap"/> apart touch.
    /// </summary>
    public const double LabelLineEm = 1;

    /// <summary>Half the halo of the field's fill a swing is drawn over (the sheet's 0.6 stroke), added round every box.</summary>
    public const double LabelHalo = 0.3;

    /// <summary>
    /// Two plays end on the same spot when their ends are within a yard along the field and a hash's
    /// gap across it: one label there, the bigger swing's.
    /// </summary>
    public const double SameSpotAlong = 1;

    private const double Tolerance = 1e-6;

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
    /// Whether a swing is marked on the field whatever the drive's others were, and weighted as big:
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
    /// The plays of a drive whose swing is marked on the field, by sequence: every one of
    /// <see cref="BigSwing"/> or more, and the drive's single biggest (the first of equals) when it
    /// is <see cref="DriveTopSwing"/> or more. A play with no swing is never marked.
    /// </summary>
    public static HashSet<long> FlaggedSwings(IEnumerable<(long Sequence, double? Swing)> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var flagged = new HashSet<long>();
        long? top = null;
        var topSize = 0d;

        foreach (var (sequence, swing) in plays)
        {
            if (swing is not { } s)
                continue;

            if (IsBig(s))
                flagged.Add(sequence);

            if (Math.Abs(s) > topSize + Tolerance)
            {
                top = sequence;
                topSize = Math.Abs(s);
            }
        }

        if (top is { } t && Math.Abs(SwingPoints(topSize)) >= DriveTopSwing)
            flagged.Add(t);

        return flagged;
    }

    /// <summary>Where along the field a play's swing is centred: its end, kept <see cref="SwingInset"/> in from either edge.</summary>
    public static double SwingLabelX(double toX) => Math.Clamp(toX, SwingInset, FieldGeometry.Width - SwingInset);

    /// <summary>
    /// Whether a drawn play may carry a swing's label on the field: every one but a snap for nothing
    /// (<see cref="DriveArcKind.NoGain"/> — a spike, a kneel, a run stopped where it started), which
    /// is drawn as a dot or a short line across on the end of the play before it, so its label would
    /// sit on that play's, and whose swing is mostly the clock running. Plays that are not drawn at
    /// all — timeouts, kickoffs, the ends of periods — are not among the arcs to begin with.
    /// </summary>
    public static bool CarriesSwing(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);
        return arc.Kind != DriveArcKind.NoGain;
    }

    /// <summary>
    /// Where a play's swing is set by: the end it is drawn to — where the ball ended, or for an
    /// incompletion, whose ball stays at the snap, the cross its throw is drawn to
    /// (<see cref="DriveArc.ThrowX"/>), so the label sits by the play it names and not by the end
    /// of the play before.
    /// </summary>
    public static (double X, double Y) SwingAnchor(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);
        return arc.Kind == DriveArcKind.Incomplete && arc.ThrowX is { } x && arc.ThrowY is { } y ? (x, y) : (arc.To, arc.ToY);
    }

    /// <summary>
    /// The box a line of the turf's small words covers, centred on (<paramref name="x"/>,
    /// <paramref name="y"/>) as the sheet anchors them (<c>text-anchor: middle</c>,
    /// <c>dominant-baseline: central</c>): its characters at <see cref="LabelGlyphEm"/> of the size
    /// across, <see cref="LabelLineEm"/> down, and the halo round both.
    /// </summary>
    public static LabelBox TextBox(string text, double x, double y, double fontSize = LabelFontSize)
    {
        ArgumentNullException.ThrowIfNull(text);

        var halfWidth = text.Length * LabelGlyphEm * fontSize / 2 + LabelHalo;
        var halfHeight = LabelLineEm * fontSize / 2 + LabelHalo;
        return new LabelBox(x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight);
    }

    /// <summary>
    /// The swings named on the field for the drive shown, laid out together so no two collide.
    /// Candidates are the <paramref name="arcs"/> in <paramref name="flagged"/> (<see cref="FlaggedSwings"/>,
    /// over the whole drive) that <see cref="CarriesSwing"/> and whose swing rounds to something.
    /// Taken biggest swing first (the earlier of equals), each is set at its end
    /// (<see cref="SwingAnchor"/>, an incompletion's at its cross; <see cref="SwingLabelX"/>) and, across, <see cref="SwingGap"/> under it, else over it, else
    /// twice the gap over, else twice under — the first of those inside the field (clear of the top
    /// sideline and the bottom one's band) whose <see cref="TextBox"/> meets no label already kept,
    /// no conversion's down and not <paramref name="result"/>, the finished drive's word. A candidate
    /// that fits nowhere is left off; so is one whose play ended on the spot of a bigger one kept
    /// (<see cref="SameSpotAlong"/> along, <see cref="HashGap"/> across), since two labels at one end
    /// cannot say which is whose. At most <see cref="MaxSwingLabels"/> are kept. Returned in play
    /// order; the biggest is <see cref="SwingLabel.Lead"/>, the one a narrow card keeps.
    /// </summary>
    public static IReadOnlyList<SwingLabel> SwingLabels(
        IReadOnlyList<DriveArc> arcs,
        IReadOnlySet<long> flagged,
        Func<long, double?> swingOf,
        string? homeAbbrev,
        string? awayAbbrev,
        (string Text, double X, double Y)? result = null)
    {
        ArgumentNullException.ThrowIfNull(arcs);
        ArgumentNullException.ThrowIfNull(flagged);
        ArgumentNullException.ThrowIfNull(swingOf);

        // What is already on the turf that a label must not cover: the result, and each conversion's down.
        var taken = new List<LabelBox>();
        if (result is { } r && !string.IsNullOrWhiteSpace(r.Text))
            taken.Add(TextBox(r.Text.Trim(), r.X, r.Y));
        foreach (var arc in arcs)
        {
            if (arc.FirstDownOn is { } down and (3 or 4))
                taken.Add(TextBox(down.ToString(CultureInfo.InvariantCulture), arc.To, arc.ToY - ConversionGap));
        }

        var candidates = arcs
            .Where(a => flagged.Contains(a.Sequence) && CarriesSwing(a))
            .Select(a => (Arc: a, Swing: swingOf(a.Sequence)))
            .Where(c => c.Swing is not null)
            .Select(c =>
            {
                var (x, y) = SwingAnchor(c.Arc);
                return new SwingCandidate(c.Arc.Sequence, c.Swing!.Value, x, y);
            });

        return PlaceSwingLabels(candidates, taken, homeAbbrev, awayAbbrev,
            new LabelArea(SwingInset, 1.5, FieldGeometry.Width - SwingInset, BandTop - 1),
            SameSpotAlong, HashGap);
    }

    /// <summary>
    /// The layout every picture's swing labels share — the field's (<see cref="SwingLabels"/>) and the
    /// court's (CourtTelemetry.SwingLabels): the <paramref name="candidates"/> taken biggest swing first
    /// (the earlier of equals), each centred along at its anchor kept inside <paramref name="area"/>'s
    /// left and right, and across <see cref="SwingGap"/> under it, else over it, else twice the gap
    /// over, else twice under — the first of those rows inside the area whose <see cref="TextBox"/>
    /// meets nothing in <paramref name="taken"/> and no label already kept. One whose anchor is within
    /// <paramref name="sameAlong"/> along and <paramref name="sameAcross"/> across of a bigger one kept
    /// is left off, since two labels on one spot cannot say which is whose; so is one that fits
    /// nowhere, or that rounds to no swing. At most <paramref name="max"/> are kept. Returned in play
    /// order; the biggest is <see cref="SwingLabel.Lead"/>, the one a narrow card keeps.
    /// </summary>
    public static IReadOnlyList<SwingLabel> PlaceSwingLabels(
        IEnumerable<SwingCandidate> candidates,
        IReadOnlyList<LabelBox> taken,
        string? homeAbbrev,
        string? awayAbbrev,
        LabelArea area,
        double sameAlong,
        double sameAcross,
        int max = MaxSwingLabels)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(area);

        var ordered = candidates
            .Select(c => (Candidate: c, Text: SwingText(c.Swing, homeAbbrev, awayAbbrev)))
            .Where(c => c.Text is not null)
            .OrderByDescending(c => Math.Abs(c.Candidate.Swing))
            .ThenBy(c => c.Candidate.Sequence);

        var kept = new List<(double EndX, double EndY, SwingLabel Label, LabelBox Box)>();
        foreach (var (candidate, text) in ordered)
        {
            if (kept.Count >= max)
                break;

            var (endX, endY) = (candidate.X, candidate.Y);
            if (kept.Any(k => Math.Abs(k.EndX - endX) < sameAlong && Math.Abs(k.EndY - endY) <= sameAcross))
                continue;

            var x = Math.Clamp(endX, area.Left, area.Right);
            double[] rows = [endY + SwingGap, endY - SwingGap, endY - 2 * SwingGap, endY + 2 * SwingGap];
            foreach (var y in rows)
            {
                if (y < area.Top || y > area.Bottom)
                    continue;

                var box = TextBox(text!, x, y);
                if (taken.Any(t => t.Intersects(box)) || kept.Any(k => k.Box.Intersects(box)))
                    continue;

                kept.Add((endX, endY, new SwingLabel(candidate.Sequence, text!, x, y, IsBig(candidate.Swing), Lead: kept.Count == 0), box));
                break;
            }
        }

        return kept.Select(k => k.Label).OrderBy(l => l.Sequence).ToList();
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

/// <summary>A box on the field, in the viewBox's units: left and top edges, then right and bottom.</summary>
public sealed record LabelBox(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Whether the two boxes share any area (touching edges do not).</summary>
    public bool Intersects(LabelBox other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
    }
}

/// <summary>
/// A play that may carry a swing's label (<see cref="GamecastTelemetry.PlaceSwingLabels"/>): its
/// sequence, its swing home's way in points, and the point in the picture's own units it is set by.
/// </summary>
public sealed record SwingCandidate(long Sequence, double Swing, double X, double Y);

/// <summary>Where a picture's swing labels may sit: the range their centres are kept in along, and the rows across.</summary>
public sealed record LabelArea(double Left, double Top, double Right, double Bottom);

/// <summary>
/// A swing named on the field (<see cref="GamecastTelemetry.SwingLabels"/>): the play's sequence,
/// the words ("WSH +14"), where they are centred, whether the swing is big (a weight heavier), and
/// whether it is the drive's lead label, the one a narrow card keeps.
/// </summary>
public sealed record SwingLabel(long Sequence, string Text, double X, double Y, bool Big, bool Lead);
