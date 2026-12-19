using System.Globalization;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The basketball court the shot chart draws (CourtGraphic), in feet, and where on it a shot ESPN
/// placed lands.
///
/// <para>
/// The court is drawn whole and lengthwise, seen from above in true proportion: 94 feet between
/// the baselines and 50 between the sidelines, the NBA's markings — the lanes 16 feet wide to the
/// free-throw line 19 feet out, its circle of six, the restricted arc four feet round the hoop,
/// the three-point line 23 ft 9 in round the hoop and straight down each corner 22 feet from it,
/// the backboard four feet in and the hoop's centre 5 ft 3 in. Behind each baseline is a strip
/// (<see cref="EndMargin"/>) where the side shooting at that end is named, as the field names a
/// side in its end zone. The away side shoots at the left basket and the home side at the right,
/// the field's own convention, so the two pictures read alike.
/// </para>
///
/// <para>
/// ESPN places a shot in the shooting side's own attacking half: <c>x</c> 0–50 feet across the
/// court and <c>y</c> feet out from the hoop toward half court (the hoop at about (25, 0), the
/// baseline at −5.25, half court at 41.75). A side's frame is turned onto its basket by a half turn
/// rather than a reflection, so the two halves are the same half seen from either end: a shot from
/// one corner of ESPN's frame lands in the corner on the shooter's same hand for either side.
/// A place outside the half — a heave from the back court — is brought in to the half-court line,
/// and one past a sideline or the baseline is brought just inside it, so every mark is drawn on
/// the court. ESPN's no-place sentinel (a free throw, a timeout) is not a place (<see cref="Located"/>).
/// </para>
/// </summary>
public static class CourtGeometry
{
    /// <summary>Baseline to baseline.</summary>
    public const double Length = 94;

    /// <summary>Sideline to sideline.</summary>
    public const double Breadth = 50;

    /// <summary>The strip behind each baseline where the side shooting at that end is named.</summary>
    public const double EndMargin = 5;

    /// <summary>A little room outside each sideline, so the line's own stroke is not cut off.</summary>
    public const double SideMargin = 1;

    /// <summary>The drawing's width, in the viewBox's units: the court and both end strips.</summary>
    public const double Width = Length + 2 * EndMargin;

    /// <summary>The drawing's height.</summary>
    public const double Height = Breadth + 2 * SideMargin;

    public const double HoopFromBaseline = 5.25;
    public const double HoopRadius = 0.75;
    public const double BackboardFromBaseline = 4;
    public const double BackboardHalf = 3;
    public const double LaneWidth = 16;
    public const double FreeThrowLine = 19;
    public const double CircleRadius = 6;
    public const double RestrictedRadius = 4;
    public const double ThreeRadius = 23.75;
    public const double CornerThree = 22;
    public const double CentreRadius = 6;

    /// <summary>The middle of the court across: the line the hoops sit on.</summary>
    public const double Middle = Breadth / 2;

    /// <summary>Half court, from either baseline.</summary>
    public const double HalfCourt = Length / 2;

    /// <summary>ESPN's own frame: half court, in feet out from the hoop.</summary>
    public const double EspnHalfCourt = HalfCourt - HoopFromBaseline;

    /// <summary>ESPN's own frame: the baseline, in feet out from the hoop.</summary>
    public const double EspnBaseline = -HoopFromBaseline;

    /// <summary>A mark is kept this far inside the lines, so a shot from the corner is not drawn on the sideline's ink.</summary>
    public const double Inset = 0.6;

    /// <summary>Feet along the court, from the left baseline, as the viewBox's x.</summary>
    public static double X(double feetAlong) => EndMargin + feetAlong;

    /// <summary>Feet across the court, from the top sideline, as the viewBox's y.</summary>
    public static double Y(double feetAcross) => SideMargin + feetAcross;

    /// <summary>
    /// Whether ESPN's place is one: both figures present and on or about the court (a heave from
    /// beyond half court still is). Its no-place sentinel, about minus two hundred million, is not.
    /// </summary>
    public static bool Located(int? x, int? y)
        => x is >= -10 and <= 60 && y is >= -15 and <= 100;

    /// <summary>
    /// Where a shot ESPN placed at (<paramref name="espnX"/>, <paramref name="espnY"/>) in its
    /// shooting side's half is drawn: the home side's at the right basket, the away side's at the
    /// left, turned by a half turn, kept inside the lines and on the shooting side's half.
    /// </summary>
    public static (double X, double Y) Place(double espnX, double espnY, bool home)
    {
        var across = Math.Clamp(espnX, Inset, Breadth - Inset);
        var outward = Math.Clamp(espnY, EspnBaseline + Inset, EspnHalfCourt);

        return home
            ? (X(Length - HoopFromBaseline - outward), Y(across))
            : (X(HoopFromBaseline + outward), Y(Breadth - across));
    }

    /// <summary>One end's markings, as paths in the viewBox's units.</summary>
    public sealed record CourtEnd(
        double LaneX, double LaneY, double LaneWidth, double LaneHeight,
        string CircleNear, string CircleFar, string Restricted, string Three, string Backboard,
        double HoopX, double HoopY);

    /// <summary>The left end's markings: the basket the away side shoots at.</summary>
    public static CourtEnd Left { get; } = End(right: false);

    /// <summary>The right end's markings: the basket the home side shoots at.</summary>
    public static CourtEnd Right { get; } = End(right: true);

    /// <summary>The half-court line.</summary>
    public static string HalfCourtLine { get; } = $"M {N(X(HalfCourt))} {N(Y(0))} L {N(X(HalfCourt))} {N(Y(Breadth))}";

    /// <summary>The centre circle.</summary>
    public static (double X, double Y, double R) CentreCircle { get; } = (X(HalfCourt), Y(Middle), CentreRadius);

    /// <summary>Where the side shooting at the left basket is named, in the strip behind its baseline.</summary>
    public static double LeftMarkX => EndMargin / 2;

    /// <summary>Where the side shooting at the right basket is named.</summary>
    public static double RightMarkX => Width - EndMargin / 2;

    private static CourtEnd End(bool right)
    {
        // Feet from this end's baseline, out along the court, as the viewBox's x.
        double Along(double feet) => right ? X(Length - feet) : X(feet);

        // The sweep of an arc drawn top to bottom bulging toward the court: clockwise on the
        // screen at the left end, the other way at the right, which is the left end mirrored.
        var sweep = right ? 0 : 1;
        var back = 1 - sweep;

        var laneTop = Y(Middle - LaneWidth / 2);
        var laneX = right ? Along(FreeThrowLine) : Along(0);

        var ftX = Along(FreeThrowLine);
        var circleTop = Y(Middle - CircleRadius);
        var circleBottom = Y(Middle + CircleRadius);

        var hoopX = Along(HoopFromBaseline);
        var boardX = Along(BackboardFromBaseline);

        // The three-point line meets its corners where the arc is 22 feet off the hoop's line.
        var cornerReach = HoopFromBaseline + Math.Sqrt(ThreeRadius * ThreeRadius - CornerThree * CornerThree);
        var cornerTop = Y(Middle - CornerThree);
        var cornerBottom = Y(Middle + CornerThree);

        return new CourtEnd(
            LaneX: laneX,
            LaneY: laneTop,
            LaneWidth: FreeThrowLine,
            LaneHeight: LaneWidth,
            CircleNear: $"M {N(ftX)} {N(circleTop)} A {N(CircleRadius)} {N(CircleRadius)} 0 0 {sweep} {N(ftX)} {N(circleBottom)}",
            CircleFar: $"M {N(ftX)} {N(circleTop)} A {N(CircleRadius)} {N(CircleRadius)} 0 0 {back} {N(ftX)} {N(circleBottom)}",
            Restricted: $"M {N(boardX)} {N(Y(Middle - RestrictedRadius))} L {N(hoopX)} {N(Y(Middle - RestrictedRadius))} "
                        + $"A {N(RestrictedRadius)} {N(RestrictedRadius)} 0 0 {sweep} {N(hoopX)} {N(Y(Middle + RestrictedRadius))} "
                        + $"L {N(boardX)} {N(Y(Middle + RestrictedRadius))}",
            Three: $"M {N(Along(0))} {N(cornerTop)} L {N(Along(cornerReach))} {N(cornerTop)} "
                   + $"A {N(ThreeRadius)} {N(ThreeRadius)} 0 0 {sweep} {N(Along(cornerReach))} {N(cornerBottom)} "
                   + $"L {N(Along(0))} {N(cornerBottom)}",
            Backboard: $"M {N(boardX)} {N(Y(Middle - BackboardHalf))} L {N(boardX)} {N(Y(Middle + BackboardHalf))}",
            HoopX: hoopX,
            HoopY: Y(Middle));
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
