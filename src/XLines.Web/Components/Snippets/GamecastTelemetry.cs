using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The numbers behind the Gamecast's field graphic and its team comparison, worked out apart
/// from the markup so a test can pin them without parsing SVG — as <see cref="FieldGeometry"/>
/// does for the strip.
///
/// <para>
/// Every position is in the field graphic's own units: the viewBox is
/// <see cref="FieldGeometry.Width"/> (120) wide and <see cref="Height"/> tall, the away end zone
/// 0–10 on the left, the field 10–110, the home end zone 110–120, and a spot <c>y</c> yards from
/// the <b>home</b> goal line at <c>10 + 100 - y</c> (<see cref="FieldGeometry.X"/>). The home side
/// attacks leftward, toward a higher yard line on the home-goal frame. The field is seen from
/// above: its height is the width of the field, sideline to sideline, the top sideline at 0 and
/// the bottom at <see cref="Height"/>. Every share is 0–100.
/// </para>
///
/// <para>
/// Nothing here is derived from a new read: the comparison is the header, drives, plays and box
/// score the window already holds, and a figure the data does not carry is left out rather than
/// drawn as a zero or split down the middle.
/// </para>
/// </summary>
public static partial class GamecastTelemetry
{
    /// <summary>
    /// The field graphic's height in its viewBox units (its width is <see cref="FieldGeometry.Width"/>):
    /// the field's width, sideline to sideline, seen from above. A real field is 53⅓ yards wide to
    /// its 120 long; 48 keeps the shape of one while a card two tracks wide stays under half a
    /// window tall, and gives a pass thrown outside the numbers room to read as one.
    /// </summary>
    public const double Height = 48;

    /// <summary>The middle of the field across its width: where the first snap of a drive is spotted, and the end zones' names sit.</summary>
    public const double Middle = Height / 2;

    /// <summary>How far each row of hash marks sits from <see cref="Middle"/>: the ball is spotted between them.</summary>
    public const double HashGap = 3;

    /// <summary>The hash row nearer the top sideline.</summary>
    public const double HashTop = Middle - HashGap;

    /// <summary>The hash row nearer the bottom sideline.</summary>
    public const double HashBottom = Middle + HashGap;

    /// <summary>Half a hash mark's length, and of the sidelines' yard ticks.</summary>
    public const double HashTick = 0.6;

    /// <summary>
    /// How far a lane of ±1 (<see cref="PlayLanes"/>) reaches from <see cref="Middle"/>: a pass
    /// thrown outside the numbers lands near them, clear of the sidelines' yard ticks.
    /// </summary>
    public const double LaneHalf = 15;

    /// <summary>The ground the drive has covered, a quiet strip this thick along the bottom sideline.</summary>
    public const double BandThickness = 1.2;

    /// <summary>The top of that strip.</summary>
    public const double BandTop = Height - 2.4;

    /// <summary>The fifty's x.</summary>
    public const double Midfield = FieldGeometry.EndZone + 50;

    /// <summary>The square the home club's crest is painted in at midfield, in the viewBox's units: between the hashes' rows of numbers.</summary>
    public const double CrestSize = 15;

    /// <summary>The crest's file, a square of this many pixels: sharp when the broadcast camera stands close on midfield.</summary>
    public const int CrestPixels = 256;

    /// <summary>Half the crossbar: the uprights stand 18 ft 6 in apart, 6.17 yards.</summary>
    public const double PostHalfWidth = 3.08;

    /// <summary>How far in from the image's edge a goal post is drawn, so its stroke is whole: the end line, near enough.</summary>
    public const double PostInset = 0.7;

    /// <summary>The x of the goal post behind an end zone: the away side's on the left, the home side's on the right.</summary>
    public static double PostX(bool home) => home ? FieldGeometry.Width - PostInset : PostInset;

    /// <summary>A goal post's crossbar from above, across the end line.</summary>
    public static string CrossbarPath(bool home)
        => string.Create(CultureInfo.InvariantCulture, $"M{PostX(home):0.##} {Middle - PostHalfWidth:0.##}V{Middle + PostHalfWidth:0.##}");

    /// <summary>A goal post's two uprights from above: a dot at each end of the crossbar (a stroke of no length, round-capped).</summary>
    public static string UprightDots(bool home)
        => string.Create(CultureInfo.InvariantCulture,
            $"M{PostX(home):0.##} {Middle - PostHalfWidth:0.##}h0.01M{PostX(home):0.##} {Middle + PostHalfWidth:0.##}h0.01");

    /// <summary>The centres of the yard numbers, a row in from each sideline.</summary>
    public const double TopNumberY = 6.5;

    /// <inheritdoc cref="TopNumberY"/>
    public const double BottomNumberY = Height - 6.5;

    /// <summary>The ends of the line of scrimmage and the line to gain, just inside the sidelines.</summary>
    public const double LineTop = 0.5;

    /// <inheritdoc cref="LineTop"/>
    public const double LineBottom = Height - 0.5;

    /// <summary>The middle of each end zone, where its side's abbreviation is set.</summary>
    public const double AwayMarkX = FieldGeometry.EndZone / 2;

    /// <inheritdoc cref="AwayMarkX"/>
    public const double HomeMarkX = FieldGeometry.EndZone * 1.5 + 100;

    /// <summary>The covered ground is never drawn narrower than this, so a drive that went nowhere still shows where it was.</summary>
    public const double MinSegment = 0.6;

    // ---- The plays' shapes --------------------------------------------------------------------
    // Each play is drawn from its snap to where the ball ended, seen from above: down the field by
    // its yards and across it toward its lane. A pass is a curve, bowed outward from the middle of
    // the field, the ball in the air; a carry is angular — across to its gap within a yard and a
    // half of the line, then straight down the field along it; a loss is the same shape going back,
    // with a short bar where it was stopped; a penalty a dashed straight line along its row; a kick
    // a long, faint dotted curve. An incompletion has no end spot, so it is drawn as far as it was
    // thrown — short, deep, or a plain length when the sentence does not say — dashed and faint,
    // ending in a small cross. A completed pass whose yards after the catch ESPN states is two parts:
    // the curve of the throw to where it was caught, a small dot there, and the run after the catch
    // a straight line along its lane to where the play ended.

    /// <summary>How far an incompletion thrown short is drawn, in yards past its spot.</summary>
    public const double ShortThrow = 8;

    /// <summary>How far an incompletion thrown deep is drawn.</summary>
    public const double DeepThrow = 22;

    /// <summary>How far an incompletion is drawn when its sentence says neither.</summary>
    public const double PlainThrow = 12;

    /// <summary>A pass's bow, at its middle: <see cref="PassBowPerYard"/> of its length, between <see cref="PassBowMin"/> and <see cref="PassBowMax"/>.</summary>
    public const double PassBowPerYard = 0.12;

    /// <inheritdoc cref="PassBowPerYard"/>
    public const double PassBowMin = 1;

    /// <inheritdoc cref="PassBowPerYard"/>
    public const double PassBowMax = 3.5;

    /// <summary>A kick's bow toward the top sideline: <see cref="KickBowPerYard"/> of its length, at most <see cref="KickBowMax"/>.</summary>
    public const double KickBowPerYard = 0.08;

    /// <inheritdoc cref="KickBowPerYard"/>
    public const double KickBowMax = 5;

    /// <summary>How far down the field a carry reaches its gap: it goes across within this many yards of its snap.</summary>
    public const double RunGap = 1.5;

    /// <summary>Half the bar across the end of a loss, where the ball carrier was stopped.</summary>
    public const double StopHalf = 1.2;

    /// <summary>Half each stroke of the cross that ends an incompletion.</summary>
    public const double CrossHalf = 0.9;

    /// <summary>The dot a play for nothing leaves at its spot, and the last play's landing dot.</summary>
    public const double SpotRadius = 0.7;

    /// <summary>A penalty's flag and a timeout's "T" (FieldGraphic's events): how tall, in the viewBox's units.</summary>
    public const double EventSize = 2.4;

    /// <summary>How far above its spot an event's mark stands, so it sits over the path and not on it.</summary>
    public const double EventLift = 3.2;

    /// <summary>A small flag's cloth, off the top of its pole at the origin.</summary>
    public const string FlagPath = "M0 0 L1.6 0.45 L0 0.9 Z";

    /// <summary>A "T", its bar across the origin and its stem down: drawn, so it needs no font.</summary>
    public const string TeePath = "M-1 0 H1 M0 0 V2.4";

    /// <summary>The small dot where a completed pass was caught, between the throw and the run after it.</summary>
    public const double CatchRadius = 0.45;

    /// <summary>The drive's start, an upright across the hashes, reaching this far beyond each row.</summary>
    public const double StartMarkReach = 2;

    /// <summary>The ring at the end of a finished drive.</summary>
    public const double EndMarkRadius = 1.1;

    /// <summary>How far from the end mark the finished drive's result is set, under it or, near the bottom sideline, over it.</summary>
    public const double ResultGap = 3.4;

    /// <summary>
    /// The result's centre is kept this far in from either edge, so the longest of ESPN's results
    /// ("Interception Touchdown", about 26 units at its size) can end on a goal line without
    /// running off the field.
    /// </summary>
    public const double ResultInset = 13;

    /// <summary>Half the tick that marks a first down at its spot.</summary>
    public const double DownTickHalf = 1.6;

    /// <summary>How far above a third- or fourth-down conversion's tick its down is set.</summary>
    public const double ConversionGap = 3;

    /// <summary>The ball's arrow, about the ball at (0, 0): its back edge's offset, its nose's, and its half-height.</summary>
    public const double ArrowBack = 1.4;

    /// <inheritdoc cref="ArrowBack"/>
    public const double ArrowNose = 4;

    /// <inheritdoc cref="ArrowBack"/>
    public const double ArrowHalf = 1.8;

    /// <summary>The ball's arrow pointing left (home attacking) or right, about the ball at (0, 0).</summary>
    public static string ArrowPoints(bool leftward)
    {
        var s = leftward ? -1 : 1;
        return string.Join(' ', Pt(s * ArrowBack, -ArrowHalf), Pt(s * ArrowNose, 0), Pt(s * ArrowBack, ArrowHalf));
    }

    /// <summary>Where a finished drive's result is centred across: the end's x, kept <see cref="ResultInset"/> in from either edge.</summary>
    public static double ResultX(double endX) => Math.Clamp(endX, ResultInset, FieldGeometry.Width - ResultInset);

    /// <summary>Where it is centred down: <see cref="ResultGap"/> under the end, or over it when under would reach the bottom sideline's band.</summary>
    public static double ResultY(double endY) => endY + ResultGap < BandTop - 1 ? endY + ResultGap : endY - ResultGap;

    // ---- The drive, play by play --------------------------------------------------------------

    /// <summary>
    /// One path per play of the drive, as a map of where the ball went: from each play's
    /// <see cref="GamecastPlay.Start"/> yard line to its <see cref="GamecastPlay.End"/> down the
    /// field, and across it toward the lane its sentence names (<see cref="PlayLanes"/>), so the
    /// drive reads as the ball going down the field and across it.
    ///
    /// <para>
    /// <paramref name="homeOffence"/> is the side with the ball on this drive: it says which way
    /// is a gain, and which sideline is the offence's left (<see cref="LaneY"/>). The play store's
    /// yard lines are all on the home-goal frame — the start, the end, a punt's landing and an
    /// interception's return alike (checked against game 2049's 181 plays and the store's
    /// turnovers) — so nothing is flipped per side. Both ends are clamped to the field.
    /// </para>
    ///
    /// <para>
    /// The plays connect as the officials spot the ball: a drive's first snap in the middle of the
    /// field, and each later one where the play before it ended, brought in to the nearer hash
    /// (<see cref="SnapY"/>). An incompletion, a penalty and a snap for nothing that went nowhere
    /// leave the ball where it was.
    /// </para>
    ///
    /// <para>
    /// What is left out: a play lacking either end, and the rows that are not the offence moving
    /// the ball — timeouts (ESPN's "Timeout" and "Official Timeout", which repeat the spot, and an
    /// Official Timeout after a punt sits at the <i>next</i> drive's spot under this one), the
    /// two-minute warning, every "End …" of a period, half or game, and every kickoff. A kickoff
    /// opens the receiving side's drive in ESPN's store (its <c>TeamId</c> is the receiver), but
    /// its ball travels from the kicking side's 35 toward the receiver's own goal: drawn, it would
    /// read as the drive's first play losing sixty yards. The drive starts where the return ended,
    /// which is <see cref="GamecastDrive.StartYardLine"/>, and the start mark says so.
    /// </para>
    ///
    /// <para>
    /// A punt or a field goal is a <see cref="DriveArcKind.Kick"/>: drawn, faint and dotted, as
    /// the long ball it was — a punt to where the receiving side took it, a field goal to the goal
    /// line it was kicked at (ESPN ends a good one there and a missed one at its own spot; the
    /// kick went at the posts either way), both to the middle of the field, where the posts are and
    /// where a punt's landing is drawn for want of a lane. It is the drive's last word, so it is
    /// drawn rather than left to the result's mark alone, but quietly.
    /// </para>
    ///
    /// <para>
    /// The kind is what the play was: a pass (any play ESPN typed as one, or whose words say
    /// "pass", as a fumble after a catch does) that gained; a carry, or anything else that gained;
    /// anything that lost ground; a penalty; an incompletion (a pass that went nowhere, and not a
    /// spike); a snap for nothing (a spike, a run for none). A turnover is drawn as what it was
    /// thrown or run as, whichever way the return went, and is <see cref="DriveArc.Turnover"/>; a
    /// play that scored for the offence is <see cref="DriveArc.Score"/> (a safety scores for the
    /// defence and is not). A play that earned a first down carries the down it was earned on
    /// (<see cref="FirstDownOn"/>). The last path is <see cref="DriveArc.Latest"/>: the play that
    /// put the ball where it is, or ended the drive.
    /// </para>
    ///
    /// <para>
    /// A completed pass that ESPN gives its yards after the catch (<see cref="GamecastPlay.YardsAfterCatch"/>)
    /// is split where it was caught (<see cref="CatchYardLine"/>): the throw, bowed as any pass,
    /// from the snap to the catch on its lane — a straight line when the catch is within a yard of
    /// the snap, as a screen's is — and the run after the catch along the lane to the end
    /// (<see cref="DriveArc.AfterCatch"/>). Without it a pass is drawn whole, snap to end, as before.
    /// </para>
    /// </summary>
    public static IReadOnlyList<DriveArc> DriveArcs(IReadOnlyList<GamecastPlay>? plays, bool homeOffence)
    {
        if (plays is null || plays.Count == 0)
            return [];

        var arcs = new List<DriveArc>();
        double? lastY = null;

        foreach (var play in plays)
        {
            if (play.Start?.YardLine is not { } start || play.End?.YardLine is not { } end)
                continue;

            if (IsNotAMove(play.Type))
                continue;

            start = Math.Clamp(start, 0, 100);
            end = Math.Clamp(end, 0, 100);

            var type = play.Type ?? string.Empty;
            var kick = IsKick(type);

            // A field goal goes at the posts: the goal the offence attacks, 100 for home, 0 for away.
            var atPosts = kick && Has(type, "Field Goal") && !Has(type, "Blocked");
            if (atPosts)
                end = homeOffence ? 100 : 0;

            // Home attacks the away goal: a gain takes its yard line up the home-goal frame.
            var gained = homeOffence ? end - start : start - end;
            var passing = Has(type, "Pass") || Has(type, "Interception") || Has(play.Text, " pass ");

            var kind = kick ? DriveArcKind.Kick
                : play.IsTurnover ? (passing ? DriveArcKind.Pass : DriveArcKind.Run)
                : play.IsPenalty || Has(type, "Penalty") ? DriveArcKind.Penalty
                : gained == 0 && Has(play.Text, "spiked") ? DriveArcKind.NoGain
                : gained == 0 && (Has(type, "Incomplet") || Has(play.Text, "incomplete")) ? DriveArcKind.Incomplete
                : gained == 0 ? DriveArcKind.NoGain
                : gained < 0 ? DriveArcKind.Loss
                : passing ? DriveArcKind.Pass
                : DriveArcKind.Run;

            var lane = kind is DriveArcKind.Kick or DriveArcKind.Penalty ? null : PlayLanes.Of(play.Text);
            var x0 = FieldGeometry.X(start);
            // And through them: the posts stand on the end line, ten yards behind the goal line
            // (FieldStage stands them there), so the kick is drawn all the way to them.
            var x1 = atPosts ? PostX(!homeOffence) : FieldGeometry.X(end);
            var y0 = SnapY(lastY);
            var laneY = lane is { } l ? LaneY(l.Lateral, homeOffence) : y0;

            string? path;
            string? mark = null;
            string? afterCatch = null;
            double? catchX = null;
            (double X, double Y)? thrown = null;
            double y1;

            switch (kind)
            {
                case DriveArcKind.Kick:
                    y1 = Middle;
                    path = Bowed(x0, y0, x1, y1, -Math.Min(KickBowMax, KickBowPerYard * Distance(x0, y0, x1, y1)));
                    break;

                case DriveArcKind.Penalty:
                    y1 = y0;
                    path = Line(x0, y0, x1, y1);
                    break;

                case DriveArcKind.Incomplete:
                    {
                        var (tx, ty) = ThrowTarget(x0, y0, lane, homeOffence);
                        y1 = y0;
                        path = Bowed(x0, y0, tx, ty, PassBow(x0, y0, tx, ty));
                        mark = Cross(tx, ty);
                        thrown = (tx, ty);
                        break;
                    }

                case DriveArcKind.NoGain:
                    // A run for nothing still went somewhere across the field: across to its lane.
                    y1 = laneY;
                    path = Math.Abs(y1 - y0) < 1e-9 ? null : Line(x0, y0, x0, y1);
                    break;

                case DriveArcKind.Pass when CatchYardLine(play, start, end, homeOffence) is { } caught:
                    {
                        // The throw to the catch, then the run after it along the lane.
                        y1 = laneY;
                        catchX = FieldGeometry.X(caught);
                        path = Math.Abs(catchX.Value - x0) < 1
                            ? Line(x0, y0, catchX.Value, y1)
                            : Bowed(x0, y0, catchX.Value, y1, PassBow(x0, y0, catchX.Value, y1));
                        afterCatch = Line(catchX.Value, y1, x1, y1);
                        break;
                    }

                case DriveArcKind.Pass:
                    y1 = laneY;
                    path = Bowed(x0, y0, x1, y1, PassBow(x0, y0, x1, y1));
                    break;

                case DriveArcKind.Loss:
                    y1 = laneY;
                    path = Angled(x0, y0, x1, y1);
                    mark = $"M {N(x1)} {N(y1 - StopHalf)} L {N(x1)} {N(y1 + StopHalf)}";
                    break;

                default:
                    y1 = laneY;
                    path = Angled(x0, y0, x1, y1);
                    break;
            }

            lastY = y1;

            var score = play.IsScoring && !play.IsTurnover && !Has(type, "Safety");

            arcs.Add(new DriveArc(play.Sequence, x0, x1, y0, y1, kind, score, play.IsTurnover, Latest: false, path, mark,
                FirstDownOn(play, homeOffence), afterCatch, catchX, thrown?.X, thrown?.Y));
        }

        if (arcs.Count > 0)
            arcs[^1] = arcs[^1] with { Latest = true };

        return arcs;
    }

    /// <summary>
    /// Where a completed pass was caught, on the home-goal frame, from ESPN's
    /// <see cref="GamecastPlay.YardsAfterCatch"/>: the snap plus the yards in the air (the gain less
    /// the yards after the catch), toward the goal attacked. The air yards are never taken below
    /// nought, so a screen caught behind the line is caught at the snap by this arithmetic — the
    /// throw is drawn short, across to its lane — and the run after it is the whole gain. Null when
    /// the yards after the catch are unknown or none, the pass gained nothing, or the ball was
    /// given away (a fumble after the catch is drawn whole, as its return is).
    /// </summary>
    public static int? CatchYardLine(GamecastPlay play, int start, int end, bool homeOffence)
    {
        ArgumentNullException.ThrowIfNull(play);

        if (play.YardsAfterCatch is not { } after || after <= 0 || play.IsTurnover)
            return null;

        var gained = homeOffence ? end - start : start - end;
        if (gained <= 0)
            return null;

        var air = Math.Clamp(gained - after, 0, gained);
        return homeOffence ? start + air : start - air;
    }

    /// <summary>
    /// The drive as far as its play at <paramref name="index"/>, that play the latest — what the
    /// field's play stepper shows. An index past either end is brought back to it; no plays is no plays.
    /// </summary>
    public static IReadOnlyList<DriveArc> Through(IReadOnlyList<DriveArc> arcs, int index)
    {
        if (arcs.Count == 0)
            return arcs;

        index = Math.Clamp(index, 0, arcs.Count - 1);
        var through = new List<DriveArc>(index + 1);
        for (var i = 0; i <= index; i++)
            through.Add(arcs[i] with { Latest = i == index });

        return through;
    }

    /// <summary>
    /// The down on which <paramref name="play"/> earned a first down, 1 to 4, or null when it did
    /// not: it left the offence at first down (<see cref="GamecastSituation.Down"/> 1 at its end)
    /// with the ball still its own, and did not score, turn the ball over or kick it away. A first
    /// down by penalty counts, as it does in football. A play on first down counts only when it
    /// gained at least the distance it needed, since a flag that moves a first down back or forward
    /// short of the line ("1st and 15") leaves the offence at first down without earning a new
    /// set — and a defensive foul that hands a new set of downs on first down for fewer yards is
    /// left unmarked, a rare case kept simple.
    /// </summary>
    public static int? FirstDownOn(GamecastPlay play, bool homeOffence)
    {
        ArgumentNullException.ThrowIfNull(play);

        if (play.Start is not { Down: { } before } from || before is < 1 or > 4 || play.End is not { Down: 1 } to)
            return null;

        if (play.IsScoring || play.IsTurnover || IsNotAMove(play.Type) || IsKick(play.Type ?? string.Empty))
            return null;

        if (from.TeamId is { } had && to.TeamId is { } has && had != has)
            return null;

        if (before == 1)
        {
            if (from.YardLine is not { } a || to.YardLine is not { } b || from.Distance is not { } needed)
                return null;

            var gained = homeOffence ? b - a : a - b;
            if (gained < needed)
                return null;
        }

        return before;
    }

    /// <summary>
    /// A play in a line, as the caption under the field says it: the down and the spot it was
    /// snapped on, then its headline — "3rd &amp; 4 at PHI 34 · 16-yard pass". The headline falls back
    /// to ESPN's type, then its sentence; null when the play holds no words at all. A completed pass
    /// whose yards after the catch are known says how they split after its headline: "16-yard pass
    /// (9 air, 7 after catch)" (<see cref="AirAndAfter"/>).
    /// </summary>
    public static string? PlayWords(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return PlayCallCache.Line(play, ReadWords);
    }

    private static string? ReadWords(GamecastPlay play)
    {
        var what = PlayHeadline.For(play) ?? Blank(play.Type) ?? Blank(play.Text);
        if (what is not null && AirAndAfter(play) is { } split)
            what = $"{what} ({split})";

        var situation = Blank(play.Start?.DownDistanceText);

        return (situation, what) switch
        {
            ({ } s, { } w) => $"{s} · {w}",
            ({ } s, null) => s,
            (null, { } w) => w,
            _ => null,
        };
    }

    /// <summary>
    /// A completed pass's yards in the air and after the catch, "9 air, 7 after catch", from ESPN's
    /// <see cref="GamecastPlay.YardsAfterCatch"/> and the play's yards; a screen's air yards may be
    /// nought or fewer ("−3 air, 6 after catch"). Null where either is unknown, the yards after the
    /// catch are none, or the ball was given away.
    /// </summary>
    public static string? AirAndAfter(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);

        if (play.YardsAfterCatch is not { } after || after <= 0 || play.Yardage is not { } gain || play.IsTurnover)
            return null;

        var air = gain - after;
        var airText = air < 0
            ? "−" + (-air).ToString(CultureInfo.InvariantCulture)
            : air.ToString(CultureInfo.InvariantCulture);

        return $"{airText} air, {after.ToString(CultureInfo.InvariantCulture)} after catch";
    }

    /// <summary>
    /// The style that tints an end zone with its club's colour: the custom property the field's
    /// sheet mixes into the zone's token fill (<c>--zone-club: #5a1414</c>), built only from a value
    /// that is six hex digits (<see cref="XLines.Core.Entities.Team.ValidColor"/>), checked again
    /// here at the boundary where it becomes markup. Null for anything else, which draws the
    /// zone's token fill unchanged.
    /// </summary>
    public static string? ZoneStyle(string? color)
        => XLines.Core.Entities.Team.ValidColor(color) is { } hex ? $"--zone-club: #{hex}" : null;

    internal static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static double Distance(double x0, double y0, double x1, double y1)
        => Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));

    /// <summary>A pass's bow: outward from the middle of the field, the way it was thrown, toward the top sideline when it stays in the middle.</summary>
    private static double PassBow(double x0, double y0, double x1, double y1)
    {
        var bow = Math.Clamp(PassBowPerYard * Distance(x0, y0, x1, y1), PassBowMin, PassBowMax);
        return y1 > Middle + 1e-9 ? bow : -bow;
    }

    private static string Line(double x0, double y0, double x1, double y1)
        => $"M {N(x0)} {N(y0)} L {N(x1)} {N(y1)}";

    /// <summary>
    /// A quadratic from one point to the other whose middle stands <paramref name="bow"/> off
    /// their line down the screen (negative: up). A quadratic's middle is halfway between its
    /// ends' line and its control point, so the control sits twice the bow off.
    /// </summary>
    private static string Bowed(double x0, double y0, double x1, double y1, double bow)
        => $"M {N(x0)} {N(y0)} Q {N((x0 + x1) / 2)} {N((y0 + y1) / 2 + 2 * bow)} {N(x1)} {N(y1)}";

    /// <summary>A carry: across to its lane within <see cref="RunGap"/> of the snap, then straight down the field along it.</summary>
    private static string Angled(double x0, double y0, double x1, double y1)
    {
        var run = x1 - x0;
        var gap = x0 + Math.Sign(run) * Math.Min(Math.Abs(run), RunGap);

        return Math.Abs(y1 - y0) < 1e-9 || Math.Abs(gap - x1) < 1e-9
            ? Line(x0, y0, x1, y1)
            : $"M {N(x0)} {N(y0)} L {N(gap)} {N(y1)} L {N(x1)} {N(y1)}";
    }

    private static string Cross(double x, double y)
        => $"M {N(x - CrossHalf)} {N(y - CrossHalf)} L {N(x + CrossHalf)} {N(y + CrossHalf)} "
           + $"M {N(x - CrossHalf)} {N(y + CrossHalf)} L {N(x + CrossHalf)} {N(y - CrossHalf)}";

    /// <summary>
    /// Whether the field draws the play (<see cref="DriveArcs"/>): a snap with a spot either side. A
    /// timeout, a kickoff, the two-minute warning and the end of a quarter are not moves, and a play
    /// ESPN gave no spot has nowhere to be drawn.
    /// </summary>
    public static bool Draws(GamecastPlay play)
        => play.Start?.YardLine is not null && play.End?.YardLine is not null && !IsNotAMove(play.Type);

    /// <summary>A timeout, as ESPN types one ("Timeout", "Official Timeout").</summary>
    public static bool IsTimeout(GamecastPlay play) => Has(play.Type, "Timeout");

    private static bool IsNotAMove(string? type)
        => type is not null
           && (Has(type, "Timeout")
               || Has(type, "Kickoff")
               || Has(type, "Two-minute warning")
               || type.StartsWith("End ", StringComparison.OrdinalIgnoreCase));

    internal static bool IsKick(string type) => Has(type, "Punt") || Has(type, "Field Goal");

    private static bool Has(string? text, string part)
        => text is not null && text.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Pt(double x, double y) => $"{N(x)},{N(y)}";
}
