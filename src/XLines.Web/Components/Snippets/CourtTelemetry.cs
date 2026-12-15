using System.Globalization;
using System.Text.RegularExpressions;
using XLines.Core.Analytics;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>A field goal on the court: its play, its side, whether it went in, what it was worth and where it is drawn.</summary>
public sealed record CourtShot(long Sequence, long Id, int? Period, bool Home, bool Made, bool Three, double X, double Y);

/// <summary>One side's shooting over the plays shown: field goals and threes made and attempted, and free throws.</summary>
public sealed record ShotTotals(int Made, int Attempted, int ThreesMade, int Threes, int FreeMade, int Free);

/// <summary>Which shots the court shows by outcome.</summary>
public enum ShotFilter { All, Made, Missed }

/// <summary>
/// The basketball Gamecast's numbers, from the plays the window already holds and the box score:
/// the shots placed on the court, the period a filter keeps, each side's shooting, the line under
/// the court, the big swings named on it, and the two teams compared. Nothing here reads anything.
/// </summary>
public static partial class CourtTelemetry
{
    /// <summary>The filter's value for every overtime: all of them are one position, "OT".</summary>
    public const int Overtime = 5;

    /// <summary>The filter's value for the whole game.</summary>
    public const int AllPeriods = 0;

    /// <summary>
    /// The field goals ESPN placed, in play order, each drawn at its side's basket
    /// (<see cref="CourtGeometry.Place"/>). Left out: a free throw (it has no place, and its place
    /// is always the line), a shot with no place or ESPN's no-place sentinel, and one by neither of
    /// the game's two sides.
    /// </summary>
    public static IReadOnlyList<CourtShot> Shots(IEnumerable<GamecastPlay> plays, int homeTeamId, int awayTeamId)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var shots = new List<CourtShot>();
        foreach (var play in plays.OrderBy(p => p.Sequence).ThenBy(p => p.Id))
        {
            if (!CourtHeadline.IsFieldGoal(play) || !CourtGeometry.Located(play.CoordX, play.CoordY))
                continue;

            bool home;
            if (play.TeamId == homeTeamId)
                home = true;
            else if (play.TeamId == awayTeamId)
                home = false;
            else
                continue;

            var (x, y) = CourtGeometry.Place(play.CoordX!.Value, play.CoordY!.Value, home);
            shots.Add(new CourtShot(play.Sequence, play.Id, play.Period, home, CourtHeadline.Made(play), CourtHeadline.IsThree(play), x, y));
        }

        return shots;
    }

    /// <summary>
    /// The team fouls a side may commit in a quarter, and in an overtime, without penalty: with
    /// that many on it, its next is shot, and the other side is in the bonus.
    /// </summary>
    public const int BonusFouls = 4, OvertimeBonusFouls = 3;

    /// <summary>Inside the last two minutes of a period a side has one foul to give, whatever it had before.</summary>
    public const int LateSeconds = 120, LateBonusFouls = 1;

    /// <summary>
    /// Each side's team fouls in the period being played — the latest a play is held for — counted
    /// from the plays, and whether the other side is in the bonus for them — shooting on this
    /// side's next foul: after four in a quarter (three in an overtime), or one inside its last two
    /// minutes. A foul that
    /// is not a team foul is left out: an offensive foul, a technical and a double foul. Null with
    /// no play of a period held. A count from the plays, not the scorer's sheet: a foul ESPN
    /// types some other way is not in it, and the strip that shows it names it "Fouls" for that reason.
    /// </summary>
    public static TeamFouls? Fouls(IReadOnlyList<GamecastPlay> plays, int homeTeamId, int awayTeamId)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var period = 0;
        foreach (var play in plays)
            period = Math.Max(period, play.Period ?? 0);
        if (period == 0)
            return null;

        int home = 0, away = 0, homeLate = 0, awayLate = 0;
        foreach (var play in plays)
        {
            if (play.Period != period || !IsTeamFoul(play))
                continue;

            var late = play.ClockSeconds is { } left && left <= LateSeconds;
            if (play.TeamId == homeTeamId)
            {
                home++;
                if (late) homeLate++;
            }
            else if (play.TeamId == awayTeamId)
            {
                away++;
                if (late) awayLate++;
            }
        }

        var limit = period >= Overtime ? OvertimeBonusFouls : BonusFouls;
        return new TeamFouls(period, away, home,
            AwayBonus: home >= limit || homeLate >= LateBonusFouls,
            HomeBonus: away >= limit || awayLate >= LateBonusFouls);
    }

    /// <summary>Whether a play is a foul that counts toward its side's team fouls: any foul but an offensive, technical or double one.</summary>
    public static bool IsTeamFoul(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);

        return play.Type is { } type
               && type.Contains("Foul", StringComparison.OrdinalIgnoreCase)
               && !type.Contains("Offensive", StringComparison.OrdinalIgnoreCase)
               && !type.Contains("Technical", StringComparison.OrdinalIgnoreCase)
               && !type.Contains("Double", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a period is kept by the period filter: every period for <see cref="AllPeriods"/>, every overtime for <see cref="Overtime"/>.</summary>
    public static bool InPeriod(int? period, int filter)
        => filter == AllPeriods || (filter >= Overtime ? period >= Overtime : period == filter);

    /// <summary>Whether a shot is kept by the outcome filter.</summary>
    public static bool Kept(CourtShot shot, ShotFilter filter) => filter switch
    {
        ShotFilter.Made => shot.Made,
        ShotFilter.Missed => !shot.Made,
        _ => true,
    };

    /// <summary>
    /// The period filter's positions: the whole game, the four quarters, and "OT" once a play of an
    /// overtime is held. A quarter not yet reached is still a position, so the control does not move
    /// as the game goes on.
    /// </summary>
    public static IReadOnlyList<(int Value, string Label, string Title)> PeriodOptions(IEnumerable<GamecastPlay> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var options = new List<(int, string, string)> { (AllPeriods, "All", "The whole game") };
        for (var q = 1; q <= 4; q++)
            options.Add((q, Periods.Mark(GamecastSports.Nba, q)!, Periods.Name(GamecastSports.Nba, q)));

        if (plays.Any(p => p.Period >= Overtime))
            options.Add((Overtime, "OT", "Overtime"));

        return options;
    }

    /// <summary>
    /// Each side's shooting over the <paramref name="plays"/> in the period filter, whatever the
    /// outcome filter: field goals and threes made and attempted, from every field goal whether ESPN
    /// placed it or not, and free throws, which the court does not draw.
    /// </summary>
    public static (ShotTotals Away, ShotTotals Home) Totals(IEnumerable<GamecastPlay> plays, int homeTeamId, int awayTeamId, int period = AllPeriods)
    {
        ArgumentNullException.ThrowIfNull(plays);

        int[] away = new int[6], home = new int[6];
        foreach (var play in plays)
        {
            if (!InPeriod(play.Period, period))
                continue;

            var side = play.TeamId == homeTeamId ? home : play.TeamId == awayTeamId ? away : null;
            if (side is null)
                continue;

            var made = CourtHeadline.Made(play);
            if (CourtHeadline.IsFreeThrow(play))
            {
                side[5]++;
                if (made)
                    side[4]++;
            }
            else if (CourtHeadline.IsFieldGoal(play))
            {
                side[1]++;
                if (made)
                    side[0]++;
                if (CourtHeadline.IsThree(play))
                {
                    side[3]++;
                    if (made)
                        side[2]++;
                }
            }
        }

        return (Of(away), Of(home));

        static ShotTotals Of(int[] s) => new(s[0], s[1], s[2], s[3], s[4], s[5]);
    }

    /// <summary>A side's shooting in one line: "FG 18–40 · 3PT 6–17 · FT 9–11"; a free-throw figure only once one is taken.</summary>
    public static string TotalsLine(ShotTotals totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        var line = $"FG {Int(totals.Made)}–{Int(totals.Attempted)} · 3PT {Int(totals.ThreesMade)}–{Int(totals.Threes)}";
        return totals.Free > 0 ? $"{line} · FT {Int(totals.FreeMade)}–{Int(totals.Free)}" : line;
    }

    /// <summary>
    /// A shot in a line, for under the court and the slider's value: when, who, what and how far
    /// (<see cref="CourtHeadline"/>), the score it left, and its swing when that is notable —
    /// "Q3 4:12 · Derrick White · 3PT made · 23 ft · BOS 54–50 LAL · BOS +6 win".
    /// </summary>
    public static string ShotWords(GamecastPlay play, double? homeSwing, string? homeAbbrev, string? awayAbbrev)
    {
        ArgumentNullException.ThrowIfNull(play);

        var parts = new List<string>(6);
        if (PlayLog.When(GamecastSports.Nba, play) is { Length: > 0 } when)
            parts.Add(when);
        if (CourtHeadline.Who(play) is { } who)
            parts.Add(who);
        parts.Add(CourtHeadline.For(play) ?? (play.Text ?? play.Type ?? "Shot").Trim());
        if (play.AwayScore is { } a && play.HomeScore is { } h)
            parts.Add($"{awayAbbrev} {Int(a)}–{Int(h)} {homeAbbrev}".Trim());
        if (homeSwing is { } s && GamecastTelemetry.IsNotable(s) && GamecastTelemetry.SwingText(s, homeAbbrev, awayAbbrev) is { } swing)
            parts.Add($"{swing} win");

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The swings named on the court: the shots shown whose swing is big (<see cref="GamecastTelemetry.BigSwing"/>
    /// or more), set by their marks with the field's own layout (<see cref="GamecastTelemetry.PlaceSwingLabels"/>),
    /// at most three, none on another, inside the court's lines.
    /// </summary>
    public static IReadOnlyList<SwingLabel> SwingLabels(
        IReadOnlyList<CourtShot> shots, IReadOnlyDictionary<long, double> swings, string? homeAbbrev, string? awayAbbrev)
    {
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(swings);

        var candidates = shots
            .Where(s => swings.TryGetValue(s.Id, out var swing) && GamecastTelemetry.IsBig(swing))
            .Select(s => new SwingCandidate(s.Sequence, swings[s.Id], s.X, s.Y));

        var area = new LabelArea(
            CourtGeometry.X(GamecastTelemetry.SwingInset), CourtGeometry.Y(1.5),
            CourtGeometry.X(CourtGeometry.Length - GamecastTelemetry.SwingInset), CourtGeometry.Y(CourtGeometry.Breadth - 1.5));

        return GamecastTelemetry.PlaceSwingLabels(candidates, [], homeAbbrev, awayAbbrev, area, sameAlong: 1, sameAcross: 1);
    }

    // ---- The two teams compared ------------------------------------------------------------

    /// <summary>
    /// The two teams side by side, basketball's rows, each only where the data says it for both:
    /// <list type="bullet">
    /// <item>"Field goals", "Threes", "Free throws" — made of attempted and the percentage: from the
    /// box score's <c>FG</c>, <c>3PT</c> and <c>FT</c> ("9-17") summed over each side's players when
    /// both sides' lines carry it, else counted from the plays (<see cref="Totals"/>). The bar is
    /// split by the percentages, so the better shooting side has the longer half.</item>
    /// <item>"Rebounds", "Assists" — the box score's <c>REB</c> and <c>AST</c>.</item>
    /// <item>"Turnovers" — the box score's <c>TO</c>, else the plays with <see cref="GamecastPlay.IsTurnover"/>
    /// charged to the side that made them. Lower is better.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<ComparisonRow> Compare(GamecastHeader header, IReadOnlyList<GamecastPlay>? plays, GameBoxScore? box)
    {
        ArgumentNullException.ThrowIfNull(header);

        var rows = new List<ComparisonRow>();
        var held = plays ?? [];
        var (awayPlays, homePlays) = Totals(held, header.Home.Id, header.Away.Id);
        var counted = held.Count > 0 && (awayPlays.Attempted + homePlays.Attempted + awayPlays.Free + homePlays.Free) > 0;

        foreach (var (label, key, fromPlays) in new (string, string, Func<ShotTotals, (int, int)>)[]
                 {
                     ("Field goals", "FG", t => (t.Made, t.Attempted)),
                     ("Threes", "3PT", t => (t.ThreesMade, t.Threes)),
                     ("Free throws", "FT", t => (t.FreeMade, t.Free)),
                 })
        {
            (int Made, int Of)? a = box is null ? null : SumPair(box.Away, key);
            (int Made, int Of)? h = box is null ? null : SumPair(box.Home, key);

            if ((a is null || h is null) && counted)
                (a, h) = (fromPlays(awayPlays), fromPlays(homePlays));

            if (a is { } av && h is { } hv && av.Of + hv.Of > 0)
                rows.Add(PercentRow(label, av, hv));
        }

        if (box is not null)
        {
            foreach (var (label, key) in new[] { ("Rebounds", "REB"), ("Assists", "AST") })
            {
                if (GamecastTelemetry.SumStat(box.Away, key) is { } a && GamecastTelemetry.SumStat(box.Home, key) is { } h)
                    rows.Add(Row(label, a, h, higherIsBetter: true));
            }
        }

        if (box is not null && GamecastTelemetry.SumStat(box.Away, "TO") is { } ta && GamecastTelemetry.SumStat(box.Home, "TO") is { } th)
        {
            rows.Add(Row("Turnovers", ta, th, higherIsBetter: false));
        }
        else if (held.Any(p => p.TeamId == header.Home.Id || p.TeamId == header.Away.Id))
        {
            var a = held.Count(p => p.IsTurnover && p.TeamId == header.Away.Id);
            var h = held.Count(p => p.IsTurnover && p.TeamId == header.Home.Id);
            rows.Add(Row("Turnovers", a, h, higherIsBetter: false));
        }

        return rows;
    }

    /// <summary>A side's made-of-attempted stat summed, "9-17" a line; null when no line carries it, or one does not read.</summary>
    public static (int Made, int Of)? SumPair(IReadOnlyList<BoxScoreLine>? side, string key)
    {
        (int, int)? total = null;
        foreach (var line in side ?? [])
        {
            if (!line.Stats.TryGetValue(key, out var raw))
                continue;

            if (Pair().Match(raw.Trim()) is not { Success: true } m)
                return null;

            var made = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
            var of = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
            total = total is { } t ? (t.Item1 + made, t.Item2 + of) : (made, of);
        }

        return total;
    }

    /// <summary>"38/84 · 45%": the share rounded to a whole percent; "0/0" with no attempt.</summary>
    public static string Shooting(int made, int of)
        => of == 0
            ? "0/0"
            : $"{Int(made)}/{Int(of)} · {Int((int)Math.Round(100.0 * made / of, MidpointRounding.AwayFromZero))}%";

    private static ComparisonRow PercentRow(string label, (int Made, int Of) away, (int Made, int Of) home)
    {
        var a = away.Of == 0 ? 0 : 100.0 * away.Made / away.Of;
        var h = home.Of == 0 ? 0 : 100.0 * home.Made / home.Of;
        var (sa, sh) = GamecastTelemetry.Shares(a, h);
        return new ComparisonRow(label, Shooting(away.Made, away.Of), Shooting(home.Made, home.Of), sa, sh);
    }

    private static ComparisonRow Row(string label, int away, int home, bool higherIsBetter)
    {
        var (a, h) = GamecastTelemetry.Shares(away, home);
        return new ComparisonRow(label, Int(away), Int(home), a, h, higherIsBetter);
    }

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<m>\d+)-(?<a>\d+)$")]
    private static partial Regex Pair();
}

/// <summary>
/// Each side's team fouls in <see cref="Period"/>, and whether each side is in the bonus — shooting
/// on the other's next foul (<see cref="CourtTelemetry.Fouls"/>).
/// </summary>
public readonly record struct TeamFouls(int Period, int Away, int Home, bool AwayBonus, bool HomeBonus);
