using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// Where the broadcast view's camera stands (<see cref="GamecastTelemetry.Camera"/>): the x on the
/// field it is centred on, in the viewBox's units, and how close it is — one is the whole field,
/// <see cref="GamecastTelemetry.CameraClose"/> the play's stretch of it. <see cref="PullsBack"/>
/// is a long play in flight: the camera eases out and back as the ball travels.
/// </summary>
public sealed record FieldCamera(double Focus, double Zoom, bool PullsBack)
{
    /// <summary>How far the field is slid across so <see cref="Focus"/> is centred, as a share of its own width: "-12.5%".</summary>
    public string Pan => ((FieldGeometry.Width / 2 - Focus) / FieldGeometry.Width * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>The zoom as the sheet reads it: "1.45".</summary>
    public string Scale => Zoom.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>How much of the field a moment takes (<see cref="FieldMoment"/>): a line at its top, or its lower third.</summary>
public enum FieldMomentWeight
{
    /// <summary>A call worth a word: a first down, a sack, a punt, a flag.</summary>
    Chip,

    /// <summary>The game turning: a score, the ball given away, a long gain.</summary>
    Banner,
}

/// <summary>
/// A play's moment in the broadcast view (<see cref="GamecastTelemetry.MomentOf"/>): its title
/// ("Touchdown"), a line under it ("PHI 14–3 WSH"), the weight it is set in and the state it
/// carries, in words first.
/// </summary>
public sealed record FieldMomentInfo(string Title, string? Detail, FieldMomentWeight Weight, PlayCallTone Tone);

/// <summary>
/// The broadcast view of the field: where its camera stands, how high the ball flies, and which
/// plays are moments. Read off what the field already draws — a play's arc, its call, its words —
/// and never a new read: nothing here knows where a player stood.
/// </summary>
public static partial class GamecastTelemetry
{
    /// <summary>How close the camera stands on a play: the near sideline shows seventy-five of the field's 120 units, the far one more.</summary>
    public const double CameraClose = 1.6;

    /// <summary>How far ahead of the ball the camera is centred, toward the goal attacked: the play has room to go.</summary>
    public const double CameraLead = 9;

    /// <summary>A play this long across the field, in yards, is followed by pulling back and coming in again.</summary>
    public const double CameraLongPlay = 18;

    /// <summary>A gain this long, in yards, with no call of its own is a moment: "Big play".</summary>
    public const int BigPlayYards = 20;

    /// <summary>
    /// The camera for what the field shows. With the ball spotted (<paramref name="spot"/>, a live
    /// drive between plays) it stands close, a little ahead of the ball the way the offence is
    /// going. With no ball but a latest play (a drive held, or stepped through) it stands close on
    /// where that play ended. A finished drive shown whole, and a field with nothing on it, are the
    /// wide shot: the whole field. The focus is kept in from the ends, so the camera never shows
    /// past an end zone (<see cref="CameraFocus"/>). A play in flight that covers
    /// <see cref="CameraLongPlay"/> or more pulls back as it goes.
    /// </summary>
    public static FieldCamera Camera(double? spot, bool leftward, DriveArc? latest, bool whole, DriveArc? flying)
    {
        var pulls = flying is not null && Math.Abs(flying.To - flying.From) >= CameraLongPlay;

        if (spot is { } ball)
            return new FieldCamera(CameraFocus(ball + (leftward ? -CameraLead : CameraLead), CameraClose), CameraClose, pulls);

        if (latest is not null && !whole)
            return new FieldCamera(CameraFocus(latest.To, CameraClose), CameraClose, pulls);

        return new FieldCamera(FieldGeometry.Width / 2, 1, pulls);
    }

    /// <summary>The camera on the whole field, still: centred, not brought close, and never pulling back for a long play.</summary>
    public static readonly FieldCamera WholeField = new(FieldGeometry.Width / 2, 1, false);

    /// <summary>A focus kept far enough in from both ends that the view at <paramref name="zoom"/> stays on the field.</summary>
    public static double CameraFocus(double x, double zoom)
    {
        if (zoom <= 1)
            return FieldGeometry.Width / 2;

        var half = FieldGeometry.Width / (2 * zoom);
        return Math.Clamp(x, half, FieldGeometry.Width - half);
    }

    /// <summary>
    /// The way a ball in the air points, in degrees clockwise from the image's right: from the snap
    /// to where its first leg comes down, so a pass is thrown point first.
    /// </summary>
    public static double HeadingOf(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);

        var (endX, endY) = arc.ThrowX is { } tx && arc.ThrowY is { } ty ? (tx, ty) : (arc.CatchX ?? arc.To, arc.ToY);
        return Math.Round(Math.Atan2(endY - arc.FromY, endX - arc.From) * 180 / Math.PI);
    }

    /// <summary>
    /// How high the ball rises on its first leg, in the viewBox's units: a kick the highest, a
    /// pass by its length (a screen barely leaves the hand, a deep ball hangs), and a carry, a
    /// loss or a flag marked off not at all — the ball is in somebody's arms. The run after a
    /// catch never rises.
    /// </summary>
    public static double LiftOf(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);

        if (arc.Path is null)
            return 0;

        var (endX, endY) = arc.ThrowX is { } tx && arc.ThrowY is { } ty ? (tx, ty) : (arc.CatchX ?? arc.To, arc.ToY);
        var length = Distance(arc.From, arc.FromY, endX, endY);

        return arc.Kind switch
        {
            DriveArcKind.Kick => 7,
            DriveArcKind.Pass or DriveArcKind.Incomplete => Math.Round(Math.Clamp(1 + 0.11 * length, 1.5, 5), 1),
            _ => 0,
        };
    }

    /// <summary>
    /// The moment a play is, in the broadcast view, or null for a play that is not one. A play the
    /// field calls (<see cref="PlayCalls.For"/>) is its call: a score or the ball given away a
    /// banner — a score with the score it left under it, a turnover with who has the ball now —
    /// and any other call a chip, with the play's headline when that says more than the call. A
    /// gain of <see cref="BigPlayYards"/> or more that the field does not call (or calls only a
    /// first down) is a banner of its own, "Big play", under its headline.
    /// </summary>
    public static FieldMomentInfo? MomentOf(GamecastPlay play, PlayCall? call, bool homeOffence, string homeAbbrev, string awayAbbrev)
    {
        ArgumentNullException.ThrowIfNull(play);

        var headline = Blank(PlayHeadline.For(play));

        if (call is { Tone: PlayCallTone.Score })
            return new FieldMomentInfo(call.Text, ScoreLine(play, homeAbbrev, awayAbbrev) ?? headline, FieldMomentWeight.Banner, PlayCallTone.Score);

        if (call is { Tone: PlayCallTone.Turnover })
        {
            // Two points given up, or a turnover run back for a score, leaves a score, not a possession.
            var detail = play.IsScoring || call.Kind == PlayCallKind.Safety
                ? ScoreLine(play, homeAbbrev, awayAbbrev)
                : call.Kind == PlayCallKind.Punt ? headline
                : $"{(homeOffence ? awayAbbrev : homeAbbrev)} ball";

            return new FieldMomentInfo(call.Text, detail, FieldMomentWeight.Banner, PlayCallTone.Turnover);
        }

        var big = play.Yardage is { } yards && yards >= BigPlayYards && !play.IsPenalty
                  && (call is null || call.Kind == PlayCallKind.FirstDown);
        if (big)
            return new FieldMomentInfo("Big play", headline ?? $"{play.Yardage} yards", FieldMomentWeight.Banner, PlayCallTone.Plain);

        if (call is null)
            return null;

        // A headline that holds the call ("7-yard sack") says both: it is the chip, alone.
        if (headline is not null && headline.Contains(call.Text, StringComparison.OrdinalIgnoreCase))
            return new FieldMomentInfo(char.ToUpperInvariant(headline[0]) + headline[1..], null, FieldMomentWeight.Chip, PlayCallTone.Plain);

        return new FieldMomentInfo(call.Text, headline, FieldMomentWeight.Chip, PlayCallTone.Plain);
    }

    /// <summary>Whether a play ends in a hit worth a flash at its spot: a sack, a stop on fourth down, the ball knocked loose.</summary>
    public static bool HitsHard(PlayCall? call)
        => call is { Kind: PlayCallKind.Sack or PlayCallKind.TurnoverOnDowns or PlayCallKind.Fumble };

    /// <summary>The score a play left, away first as the title has it: "PHI 14–3 WSH"; null when the play carries none.</summary>
    private static string? ScoreLine(GamecastPlay play, string homeAbbrev, string awayAbbrev)
        => play is { AwayScore: { } away, HomeScore: { } home }
            ? string.Create(CultureInfo.InvariantCulture, $"{awayAbbrev} {away}–{home} {homeAbbrev}")
            : null;
}
