using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>A change of score: the play that made it, when in the game (seconds from the tip), and the score it left.</summary>
public sealed record FlowPoint(long Sequence, double Seconds, int Home, int Away)
{
    /// <summary>The home side's lead: positive ahead, negative behind.</summary>
    public int Margin => Home - Away;
}

/// <summary>A side's longest stretch of points the other side did not answer, and the score it began from.</summary>
public sealed record FlowRun(int Points, long FromSequence, long ToSequence);

/// <summary>What a change of score did to the lead: nothing, put the other side ahead, or drew the game level.</summary>
public enum FlowTurn { None, LeadChange, Tie }

/// <summary>
/// The game's momentum as of one change of score (<see cref="GameFlowModel.Moment"/>): the run it
/// is part of — the side (1 home, −1 away), its unanswered points and where it began — and whether
/// that change turned the lead.
/// </summary>
public sealed record FlowMoment(long Sequence, int RunSide, int RunPoints, long RunFrom, FlowTurn Turn, int Home, int Away)
{
    /// <summary>Whether the run is one the court names (<see cref="GameFlowModel.RunWorthNaming"/>).</summary>
    public bool NamedRun => RunPoints >= GameFlowModel.RunWorthNaming;
}

/// <summary>
/// A basketball game's flow (GameFlow): every change of score over game time, the time the chart
/// spans, where each period starts, and the figures a game story is told by — each side's largest
/// lead, the lead changes, the ties, and each side's longest run.
/// </summary>
public sealed record GameFlowModel(
    IReadOnlyList<FlowPoint> Points,
    double Length,
    double Drawn,
    IReadOnlyList<(int Period, double Start, double Seconds)> PeriodSpans,
    int HomeLargestLead,
    int AwayLargestLead,
    int LeadChanges,
    int Ties,
    FlowRun? HomeRun,
    FlowRun? AwayRun)
{
    /// <summary>A regulation quarter, in seconds.</summary>
    public const double Quarter = 12 * 60;

    /// <summary>An overtime, in seconds.</summary>
    public const double Overtime = 5 * 60;

    public static readonly GameFlowModel Empty = new([], 4 * Quarter, 0, Spans(4), 0, 0, 0, 0, null, null);

    /// <summary>A period's length: twelve minutes for the four quarters, five for each overtime.</summary>
    public static double PeriodLength(int period) => period <= 4 ? Quarter : Overtime;

    /// <summary>Seconds from the tip to a period's start.</summary>
    public static double PeriodStart(int period)
        => period <= 1 ? 0 : period <= 5 ? (period - 1) * Quarter : 4 * Quarter + (period - 5) * Overtime;

    /// <summary>
    /// The flow over the plays held. A play's time is its period's start and what has run of its
    /// period's clock (<see cref="GamecastPlay.ClockSeconds"/>, else its clock text, "4:12" or
    /// "45.2"). A play with neither is placed by its order in the period, evenly between the plays
    /// either side of it that have one — the period's start before the first, and its end after the
    /// last of a period that is over — and no play is ever placed before the one ahead of it.
    /// The chart spans the four quarters always, and every overtime played; <see cref="Drawn"/> is
    /// as far as the game has gone: the time of the last play held, or the whole of it once
    /// <paramref name="final"/>.
    /// </summary>
    public static GameFlowModel Build(IReadOnlyList<GamecastPlay> plays, bool final)
    {
        ArgumentNullException.ThrowIfNull(plays);

        var ordered = plays.Where(p => p.Period is > 0).OrderBy(p => p.Sequence).ThenBy(p => p.Id).ToList();
        if (ordered.Count == 0)
            return Empty;

        var lastPeriod = Math.Max(4, ordered.Max(p => p.Period!.Value));
        var length = PeriodStart(lastPeriod) + PeriodLength(lastPeriod);
        var times = Times(ordered);

        var points = new List<FlowPoint>();
        int home = 0, away = 0;
        int homeLead = 0, awayLead = 0, changes = 0, ties = 0;
        int? leader = null;

        // The side that led last, through any tie since: a lead change is the other side going ahead of it.
        int? lastLeader = null;
        (int Side, int Points, long From, long To)? run = null;
        FlowRun? homeRun = null, awayRun = null;

        for (var i = 0; i < ordered.Count; i++)
        {
            var play = ordered[i];
            if (play.HomeScore is not { } h || play.AwayScore is not { } a || (h == home && a == away))
                continue;

            var dh = h - home;
            var da = a - away;
            (home, away) = (h, a);
            points.Add(new FlowPoint(play.Sequence, times[i], home, away));

            // A run: points one side scored with none from the other. A score the feed took back
            // (a correction) or both sides at once ends any run.
            int? side = dh > 0 && da == 0 ? 1 : da > 0 && dh == 0 ? -1 : null;
            if (side is { } s)
            {
                var scored = s == 1 ? dh : da;
                run = run is { } r && r.Side == s ? (s, r.Points + scored, r.From, play.Sequence) : (s, scored, play.Sequence, play.Sequence);
                var flow = new FlowRun(run.Value.Points, run.Value.From, run.Value.To);
                if (s == 1 && flow.Points > (homeRun?.Points ?? 0))
                    homeRun = flow;
                else if (s == -1 && flow.Points > (awayRun?.Points ?? 0))
                    awayRun = flow;
            }
            else
            {
                run = null;
            }

            var margin = home - away;
            homeLead = Math.Max(homeLead, margin);
            awayLead = Math.Max(awayLead, -margin);

            if (margin == 0)
            {
                // A tie is the score drawn level after one side had led; the tip's 0–0 is not one.
                if (leader is not null)
                    ties++;
                leader = null;
            }
            else
            {
                var now = Math.Sign(margin);
                if (lastLeader is { } was && was != now)
                    changes++;
                leader = now;
                lastLeader = now;
            }
        }

        var drawn = final ? length : Math.Min(length, times.Count > 0 ? times.Max() : 0);
        return new GameFlowModel(points, length, drawn, Spans(lastPeriod), homeLead, awayLead, changes, ties, homeRun, awayRun);
    }

    /// <summary>
    /// The unanswered points the court names as a run. Eight: an NBA possession is worth about one
    /// point, so eight unanswered is four or five straight stops and scores — about where a
    /// broadcast starts calling a run and a coach reaches for a timeout — while a 6–0 is three
    /// baskets, which any game of two hundred points strings together many times a night.
    /// </summary>
    public const int RunWorthNaming = 8;

    /// <summary>
    /// The momentum as of the change of score at <paramref name="upTo"/> (its sequence or the last
    /// before it; the latest when null): the run it belongs to, counted back over the changes before
    /// it while only that side scored, and whether it turned the lead — a lead change is the other
    /// side going ahead of the one that led last, through any tie since, as <see cref="Build"/> counts
    /// them; a tie is a return to level after a lead. Null before the first score.
    /// </summary>
    public FlowMoment? Moment(long? upTo = null)
    {
        var last = -1;
        for (var i = 0; i < Points.Count; i++)
        {
            if (upTo is { } u && Points[i].Sequence > u)
                break;
            last = i;
        }

        if (last < 0)
            return null;

        int? lastLeader = null;
        var turn = FlowTurn.None;
        int runSide = 0, runPoints = 0;
        long runFrom = Points[last].Sequence;
        int home = 0, away = 0;

        for (var i = 0; i <= last; i++)
        {
            var point = Points[i];
            var (dh, da) = (point.Home - home, point.Away - away);
            (home, away) = (point.Home, point.Away);

            int side = dh > 0 && da == 0 ? 1 : da > 0 && dh == 0 ? -1 : 0;
            if (side != 0 && side == runSide)
            {
                runPoints += side == 1 ? dh : da;
            }
            else
            {
                (runSide, runPoints, runFrom) = side == 0 ? (0, 0, point.Sequence) : (side, side == 1 ? dh : da, point.Sequence);
            }

            var margin = point.Margin;
            turn = FlowTurn.None;
            if (margin == 0)
            {
                if (i > 0 && Points[i - 1].Margin != 0)
                    turn = FlowTurn.Tie;
            }
            else
            {
                var now = Math.Sign(margin);
                if (lastLeader is { } was && was != now)
                    turn = FlowTurn.LeadChange;
                lastLeader = now;
            }
        }

        return new FlowMoment(Points[last].Sequence, runSide, runPoints, runFrom, turn, home, away);
    }

    /// <summary>Every play's time in the game, seconds from the tip, in the order given (see <see cref="Build"/>).</summary>
    public static IReadOnlyList<double> Times(IReadOnlyList<GamecastPlay> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);

        var times = new double[ordered.Count];
        var lastPeriod = ordered.Count == 0 ? 0 : ordered.Max(p => p.Period ?? 0);
        var i = 0;
        double floor = 0;

        while (i < ordered.Count)
        {
            var period = ordered[i].Period ?? 0;
            var j = i;
            while (j < ordered.Count && (ordered[j].Period ?? 0) == period)
                j++;

            var start = PeriodStart(period);
            var length = PeriodLength(period);
            var known = new double?[j - i];
            for (var k = i; k < j; k++)
            {
                if (Remaining(ordered[k]) is { } left)
                    known[k - i] = start + Math.Clamp(length - left, 0, length);
            }

            // Placed in order: known times as read, the rest between their neighbours by index.
            var before = Math.Max(start, floor);
            var beforeIndex = -1;
            for (var k = 0; k < known.Length; k++)
            {
                double t;
                if (known[k] is { } read)
                {
                    t = read;
                }
                else
                {
                    var next = -1;
                    for (var n = k + 1; n < known.Length; n++)
                    {
                        if (known[n] is not null)
                        {
                            next = n;
                            break;
                        }
                    }

                    var (after, afterIndex) = next >= 0 ? (known[next]!.Value, next)
                        : period < lastPeriod ? (start + length, known.Length)
                        : (before, known.Length);
                    t = before + (after - before) * (k - beforeIndex) / (afterIndex - beforeIndex);
                }

                t = Math.Max(t, floor);
                times[i + k] = t;
                floor = t;
                if (known[k] is not null)
                {
                    before = t;
                    beforeIndex = k;
                }
            }

            i = j;
        }

        return times;
    }

    /// <summary>The seconds left on a play's clock: the feed's count, else its text read as "m:ss" or "ss.s"; null when neither reads.</summary>
    public static double? Remaining(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (play.ClockSeconds is { } seconds)
            return seconds;

        var clock = play.Clock?.Trim();
        if (string.IsNullOrEmpty(clock))
            return null;

        var colon = clock.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            return double.TryParse(clock, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) ? s : null;

        return int.TryParse(clock[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
               && double.TryParse(clock[(colon + 1)..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rest)
            ? m * 60 + rest
            : null;
    }

    private static IReadOnlyList<(int Period, double Start, double Seconds)> Spans(int periods)
        => Enumerable.Range(1, periods).Select(p => (p, PeriodStart(p), PeriodLength(p))).ToList();
}

/// <summary>
/// Where the game flow's marks go, in the chart's viewBox units: game time along, from the tip at
/// the plot's left to the end of the last period it spans at its right; the home side's lead up
/// from the centre line and the away side's down, both to one scale — the larger side's largest
/// lead rounded up to five, ten at least, so an even game is not blown up into a rout.
/// </summary>
public static class FlowChart
{
    public const double Width = 320;
    public const double Height = 140;

    /// <summary>The plot's edges: room on the left for the scale's figures, below for the periods' names.</summary>
    public const double Left = 26;
    public const double Right = 314;
    public const double Top = 8;
    public const double Bottom = 116;

    /// <summary>The centre line: level.</summary>
    public const double Mid = (Top + Bottom) / 2;

    /// <summary>Where the periods' names sit, under the plot.</summary>
    public const double PeriodLabelY = 129;

    /// <summary>The lead the plot's top and bottom stand for.</summary>
    public static int Scale(GameFlowModel flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var most = Math.Max(flow.HomeLargestLead, flow.AwayLargestLead);
        return Math.Max(10, (most + 4) / 5 * 5);
    }

    public static double X(double seconds, double length)
        => Left + (Right - Left) * Math.Clamp(seconds, 0, length) / Math.Max(1, length);

    public static double Y(int margin, int scale)
        => Mid - (Mid - Top) * Math.Clamp(margin, -scale, scale) / (double)Math.Max(1, scale);

    /// <summary>
    /// The margin as a step line: level from the tip, along to each change of score and straight
    /// up or down to its new margin, and along to as far as the game has gone (<see cref="GameFlowModel.Drawn"/>).
    /// </summary>
    public static string Step(GameFlowModel flow, int scale)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var path = new System.Text.StringBuilder(Lead(flow, scale, flow.Points.Count));
        path.Append(Tail(flow));
        return path.ToString();
    }

    /// <summary>
    /// The step line up to the change before the newest, stopping there: the newest step is drawn
    /// apart (<see cref="Newest"/>) so it can draw itself in as it lands. With one change of score,
    /// the tip's level start alone.
    /// </summary>
    public static string Settled(GameFlowModel flow, int scale)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return Lead(flow, scale, Math.Max(0, flow.Points.Count - 1));
    }

    /// <summary>
    /// The newest step alone: from the change before it (the tip, for the first) along to the newest,
    /// up or down to its margin, and along to as far as the game has gone. With <see cref="Settled"/>
    /// it is the whole of <see cref="Step"/>. Empty before a score.
    /// </summary>
    public static string Newest(GameFlowModel flow, int scale)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.Points.Count == 0)
            return string.Empty;

        var (x, y) = flow.Points.Count > 1
            ? (X(flow.Points[^2].Seconds, flow.Length), Y(flow.Points[^2].Margin, scale))
            : (X(0, flow.Length), Y(0, scale));
        var last = flow.Points[^1];
        return $"M {N(x)} {N(y)} H {N(X(last.Seconds, flow.Length))} V {N(Y(last.Margin, scale))}" + Tail(flow);
    }

    private static string Lead(GameFlowModel flow, int scale, int count)
    {
        var path = new System.Text.StringBuilder($"M {N(X(0, flow.Length))} {N(Y(0, scale))}");
        for (var i = 0; i < count; i++)
            path.Append($" H {N(X(flow.Points[i].Seconds, flow.Length))} V {N(Y(flow.Points[i].Margin, scale))}");
        return path.ToString();
    }

    private static string Tail(GameFlowModel flow)
    {
        var end = Math.Max(flow.Drawn, flow.Points.Count > 0 ? flow.Points[^1].Seconds : 0);
        return $" H {N(X(end, flow.Length))}";
    }

    /// <summary>The step line closed back along the centre line: the ground each side's lead covers, split by the centre line's clip.</summary>
    public static string Area(GameFlowModel flow, int scale)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return $"{Step(flow, scale)} V {N(Mid)} H {N(X(0, flow.Length))} Z";
    }

    /// <summary>
    /// Each change of score's band along the plot, for the pointer: from halfway back to the change
    /// before it to halfway on to the next, so every point of the plot is nearest one change.
    /// </summary>
    public static IReadOnlyList<(double From, double To)> Bands(GameFlowModel flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var xs = flow.Points.Select(p => X(p.Seconds, flow.Length)).ToList();
        var bands = new List<(double, double)>(xs.Count);
        for (var i = 0; i < xs.Count; i++)
        {
            var from = i == 0 ? Left : (xs[i - 1] + xs[i]) / 2;
            var to = i == xs.Count - 1 ? Right : (xs[i] + xs[i + 1]) / 2;
            bands.Add((from, Math.Max(from, to)));
        }

        return bands;
    }

    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
