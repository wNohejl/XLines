using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// A shot's flight on the court (CourtGraphic): the ball from where it was taken to its side's
/// basket, then through the net or off the rim. Everything the drawing needs, worked out here so it
/// is tested without a browser; the sheet only moves the ball by these figures.
///
/// <para>
/// The court is seen from above, so a ball in the air does not curve on it: it crosses the floor in
/// a straight line, and its height is said the way a broadcast's overhead camera says it — the ball
/// grows toward the top of its arc and rises a little off its shadow, which runs along the floor
/// beneath it. Every offset is from the hoop, where the ball comes to rest, in the court's feet (the
/// viewBox's units). A free throw, which ESPN places nowhere, is shot from its side's free-throw
/// line. A miss kicks off the rim back toward the court, to one side or the other by the play's
/// sequence so two misses in a row do not leave the same way; a blocked shot is stopped short of
/// the basket and knocked aside.
/// </para>
///
/// <para>
/// The hang time is a real shot's, stretched a little to be watched: a jumper is in the air about a
/// second, a three a touch longer, a dunk hardly at all. Here it is 700 ms and 30 ms a foot, kept
/// between 800 ms and 1.6 s, never under 1.3 s for a three; a free throw takes 900 ms.
/// </para>
///
/// <para>
/// It is a drawing, not data. ESPN gives a field goal's place and whether it went in; it gives no
/// ball tracking. Everything else here is worked out to be watched — the hang, the arc, a free
/// throw's spot (always the middle of the line), the way a miss kicks off the rim, where a block
/// meets the ball and where it knocks it — so nothing drawn from it is read back as a fact. The
/// court's key line says as much under a court that plays shots out.
/// </para>
///
/// <para>
/// Watching shots back waits on each one for its flight and <see cref="Settle"/> (<see cref="Pace"/>).
/// </para>
/// </summary>
public sealed record CourtFlight(
    long Sequence,
    bool Home,
    bool Made,
    bool Blocked,
    bool FreeThrow,
    int Points,
    double HoopX,
    double HoopY,
    double FromX,
    double FromY,
    int HangMs,
    double Lift,
    double Grow,
    double BlockX,
    double BlockY,
    double KickX,
    double KickY)
{
    /// <summary>The share of a blocked shot's way to the basket it travels before the block.</summary>
    public const double BlockedAt = 0.55;

    /// <summary>How far a miss or a block knocks the ball, in feet.</summary>
    public const double Kick = 5;

    /// <summary>The pause between one shot watched back and the next once it has landed, in milliseconds: time to read the line under the court.</summary>
    public const int Settle = 1100;

    /// <summary>How long a shot watched back is waited on: its flight, then <see cref="Settle"/>.</summary>
    public static TimeSpan Pace(int hangMs) => TimeSpan.FromMilliseconds(Math.Max(0, hangMs) + Settle);

    /// <summary>The flight of <paramref name="play"/>, or null when it is not a shot by one of the two sides, or a field goal ESPN did not place.</summary>
    public static CourtFlight? For(GamecastPlay play, int homeTeamId, int awayTeamId)
    {
        ArgumentNullException.ThrowIfNull(play);

        bool home;
        if (play.TeamId == homeTeamId)
            home = true;
        else if (play.TeamId == awayTeamId)
            home = false;
        else
            return null;

        var end = home ? CourtGeometry.Right : CourtGeometry.Left;
        var made = CourtHeadline.Made(play);

        if (CourtHeadline.IsFreeThrow(play))
        {
            var (fx, fy) = FreeThrowSpot(home);
            return Build(play.Sequence, home, made, blocked: false, freeThrow: true, points: 1, end.HoopX, end.HoopY, fx, fy, three: false);
        }

        if (!CourtHeadline.IsFieldGoal(play) || !CourtGeometry.Located(play.CoordX, play.CoordY))
            return null;

        var (x, y) = CourtGeometry.Place(play.CoordX!.Value, play.CoordY!.Value, home);
        var three = CourtHeadline.IsThree(play);
        var blocked = CourtHeadline.IsBlocked(play);
        return Build(play.Sequence, home, made, blocked, freeThrow: false, points: three ? 3 : 2, end.HoopX, end.HoopY, x, y, three);
    }

    /// <summary>Where a side shoots its free throws from: the middle of the free-throw line at the basket it attacks.</summary>
    public static (double X, double Y) FreeThrowSpot(bool home)
        => (home ? CourtGeometry.X(CourtGeometry.Length - CourtGeometry.FreeThrowLine) : CourtGeometry.X(CourtGeometry.FreeThrowLine),
            CourtGeometry.Y(CourtGeometry.Middle));

    /// <summary>A shot's time in the air, in milliseconds, by its distance from the hoop in feet (see the type's remarks).</summary>
    public static int Hang(double feet, bool three, bool freeThrow)
    {
        if (freeThrow)
            return 900;

        var hang = Math.Clamp(700 + 30 * feet, 800, 1600);
        return (int)Math.Round(three ? Math.Max(hang, 1300) : hang);
    }

    /// <summary>The distance the ball travels to the hoop, in feet.</summary>
    public double Distance => Math.Sqrt(Dx * Dx + Dy * Dy);

    /// <summary>The shot's place, from the hoop.</summary>
    public double Dx => FromX - HoopX;

    /// <inheritdoc cref="Dx"/>
    public double Dy => FromY - HoopY;

    /// <summary>When the ball reaches the rim, or the block: the shot's mark settles then, and the "+2" rises.</summary>
    public int LandMs => Blocked ? (int)Math.Round(HangMs * BlockedAt) : HangMs;

    /// <summary>The figures the sheet animates by, as custom properties on the flight's element; lengths in the viewBox's units, which an SVG element reads as px.</summary>
    public string Style()
        => string.Join("; ",
            $"--dx: {N(Dx)}px", $"--dy: {N(Dy)}px",
            $"--bx: {N(BlockX)}px", $"--by: {N(BlockY)}px",
            $"--kx: {N(KickX)}px", $"--ky: {N(KickY)}px",
            $"--lift: {N(-Lift)}px", $"--grow: {N(Grow)}",
            $"--hang: {HangMs.ToString(CultureInfo.InvariantCulture)}ms",
            $"--land: {LandMs.ToString(CultureInfo.InvariantCulture)}ms");

    private static CourtFlight Build(long sequence, bool home, bool made, bool blocked, bool freeThrow, int points,
        double hoopX, double hoopY, double fromX, double fromY, bool three)
    {
        var dx = fromX - hoopX;
        var dy = fromY - hoopY;
        var feet = Math.Sqrt(dx * dx + dy * dy);

        // Up off the shadow and larger toward the arc's top: a layup barely leaves it, a three does.
        var lift = Math.Min(6, 0.8 + 0.15 * feet);
        var grow = 1 + 0.8 * Math.Min(feet, 30) / 30;

        // Off the rim back toward the court (the home basket is on the right, so back is leftward),
        // and to one side or the other by the sequence's parity.
        var back = home ? -1 : 1;
        var aside = sequence % 2 == 0 ? 1 : -1;
        double bx = 0, by = 0, kx = 0, ky = 0;

        if (blocked)
        {
            bx = dx * (1 - BlockedAt);
            by = dy * (1 - BlockedAt);

            // Knocked square to the shot's line: the perpendicular, a kick long.
            var length = Math.Max(feet, 0.001);
            kx = bx + -dy / length * Kick * aside;
            ky = by + dx / length * Kick * aside;
        }
        else if (!made)
        {
            kx = back * Kick * 0.8;
            ky = aside * Kick * 0.6;
        }

        return new CourtFlight(sequence, home, made, blocked, freeThrow, points, hoopX, hoopY, fromX, fromY,
            Hang(feet, three, freeThrow), Round(lift), Round(grow), Round(bx), Round(by), Round(kx), Round(ky));
    }

    private static double Round(double value) => Math.Round(value, 2);

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
