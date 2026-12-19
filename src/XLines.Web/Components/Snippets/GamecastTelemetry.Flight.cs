using System.Globalization;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The ball flying the play: how long a play takes to play out on the field, how the time is
/// split between a throw and the run after its catch, how long a drive played back waits on each
/// play, and where the play's call-out is set.
/// </summary>
public static partial class GamecastTelemetry
{
    // ---- How long a play takes --------------------------------------------------------------
    // Timed to feel like the play rather than to its real length, which would be four to eight
    // seconds and too slow to watch a drive by: a carry under a second and a half, a pass a touch
    // longer, a kick the long hang, nothing under FlightMin or over FlightMax. The length is the
    // play's own on the field (down it and across it), so a deep ball takes longer than a screen.

    /// <summary>The shortest flight: a carry for a yard still reads as the ball moving.</summary>
    public const double FlightMin = 0.9;

    /// <summary>The longest flight: a punt's hang, long enough to follow, short enough to watch a drive by.</summary>
    public const double FlightMax = 1.8;

    /// <summary>How long the call-out stays on the turf once the ball has landed, and a play played back with one waits.</summary>
    public const double CallHold = 1.9;

    /// <summary>How long a play played back with nothing to call waits once the ball has landed.</summary>
    public const double QuietHold = 1.0;

    /// <summary>
    /// How long the play takes to play out (<see cref="PlayFlight.Seconds"/>), and how it is
    /// split: the first leg along <see cref="DriveArc.Path"/>, the second, when there is one, the
    /// run after a catch along <see cref="DriveArc.AfterCatch"/>. A play with no path (a snap for
    /// nothing at its spot) takes no time. Every figure is rounded to a twentieth of a second, so
    /// the markup's durations are short and stable.
    /// </summary>
    public static PlayFlight FlightOf(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);

        if (arc.Path is null)
            return new PlayFlight(0, 0, 0);

        var (endX, endY) = arc.ThrowX is { } tx && arc.ThrowY is { } ty ? (tx, ty) : (arc.CatchX ?? arc.To, arc.ToY);
        var first = Distance(arc.From, arc.FromY, endX, endY);

        if (arc.AfterCatch is not null && arc.CatchX is { } caught)
        {
            var after = Math.Abs(arc.To - caught);
            var whole = Twentieths(Math.Clamp(0.9 + 0.02 * (first + after), FlightMin, FlightMax));
            var share = first + after <= 0 ? 0.5 : Math.Clamp(first / (first + after), 0.35, 0.7);

            // The split in decimal, so a product that is a midpoint in fact rounds as one: 1.5 × 0.35
            // is 0.525, which a double holds as 0.52499… and would round down to 0.5.
            var throwing = Twentieths(whole * (decimal)share);

            return new PlayFlight((double)whole, (double)throwing, (double)(whole - throwing));
        }

        var seconds = arc.Kind switch
        {
            DriveArcKind.Kick => Math.Clamp(1.4 + 0.006 * first, 1.4, FlightMax),
            DriveArcKind.Pass or DriveArcKind.Incomplete => Math.Clamp(0.9 + 0.022 * first, FlightMin, 1.6),
            DriveArcKind.Run => Math.Clamp(0.9 + 0.018 * first, FlightMin, 1.5),
            DriveArcKind.Loss => Math.Clamp(0.9 + 0.02 * first, FlightMin, 1.2),
            _ => FlightMin,
        };

        seconds = Round(seconds);
        return new PlayFlight(seconds, seconds, 0);
    }

    /// <summary>
    /// How long a drive played back stays on a play before the next: the flight, then the call-out's
    /// hold when the play has one (<see cref="CallHold"/>), else a short beat (<see cref="QuietHold"/>).
    /// </summary>
    public static TimeSpan Pace(PlayFlight flight, bool called)
        => TimeSpan.FromSeconds(flight.Seconds + (called ? CallHold : QuietHold));

    // ---- Where the call-out sits --------------------------------------------------------------

    /// <summary>The call-out's size in the viewBox's units on a wide card; the sheet's <c>.fieldgraphic__call</c> says the same.</summary>
    public const double CallFontSize = 4;

    /// <summary>Its size on a narrow card, which the field's sheet sets larger; the call-out is kept in from the edges for this size.</summary>
    public const double CallNarrowFontSize = 6.4;

    /// <summary>How far over or under the play's end the call-out's centre is set.</summary>
    public const double CallGap = 6;

    /// <summary>
    /// Where a play's call-out is centred: over the play's end — the cross of an incompletion,
    /// where the ball was thrown to — or under it when over would reach the top sideline, and on
    /// the other side from a finished drive's result word when one is set by the same end
    /// (<paramref name="resultY"/>). Kept in from both ends of the field for its width at the
    /// narrow card's size, and clear of the covered ground's strip along the bottom sideline.
    /// </summary>
    public static (double X, double Y) CallSpot(DriveArc arc, string text, double? resultY = null)
    {
        ArgumentNullException.ThrowIfNull(arc);

        var (x, y) = arc.ThrowX is { } tx && arc.ThrowY is { } ty ? (tx, ty) : (arc.To, arc.ToY);

        var half = (text?.Length ?? 0) * LabelGlyphEm * CallNarrowFontSize / 2 + 1;
        var cx = half * 2 >= FieldGeometry.Width ? FieldGeometry.Width / 2 : Math.Clamp(x, half, FieldGeometry.Width - half);

        var top = CallNarrowFontSize / 2 + 0.5;
        var bottom = BandTop - CallNarrowFontSize / 2 - 0.5;
        var over = y - CallGap >= top;
        if (resultY is { } r)
            over = r > y;

        var cy = Math.Clamp(over ? y - CallGap : y + CallGap, top, bottom);
        return (cx, cy);
    }

    /// <summary>The end zone a touchdown is pulsed in: where the ball ended, the away side's zone on the left, the home side's on the right.</summary>
    public static bool ScoredInHomeZone(DriveArc arc)
    {
        ArgumentNullException.ThrowIfNull(arc);
        return arc.To > Midfield;
    }

    /// <summary>A duration as the markup writes it: "1.25s".</summary>
    public static string Seconds(double seconds) => seconds.ToString("0.##", CultureInfo.InvariantCulture) + "s";

    private static double Round(double seconds) => (double)Twentieths((decimal)seconds);

    /// <summary>
    /// Seconds to the nearest twentieth, a midpoint away from zero, in decimal: a double's 0.525 is
    /// 0.52499…, which would round down; its conversion to decimal keeps fifteen figures, 0.525.
    /// </summary>
    private static decimal Twentieths(double seconds) => Twentieths((decimal)seconds);

    private static decimal Twentieths(decimal seconds) => Math.Round(seconds * 20, MidpointRounding.AwayFromZero) / 20;
}

/// <summary>
/// How a play plays out on the field (<see cref="GamecastTelemetry.FlightOf"/>): the whole of it
/// in seconds, the first leg's (the throw, or the whole play) and the run after a catch's, which
/// is nought on every play that is not a completed pass whose yards after the catch are known.
/// </summary>
public sealed record PlayFlight(double Seconds, double Throw, double AfterCatch);
