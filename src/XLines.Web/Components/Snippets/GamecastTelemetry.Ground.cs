using System.Globalization;
using System.Text;

namespace XLines.Web.Components.Snippets;

/// <summary>The field's ground and the lanes across it: the yard lines, numbers and hashes, the covered ground, and where across the field a play runs.</summary>
public static partial class GamecastTelemetry
{
    // ---- The field ------------------------------------------------------------------------

    /// <summary>
    /// The yard numbers along the field, at each ten: 10 20 30 40 50 40 30 20 10, left to right,
    /// each at its line's x.
    /// </summary>
    public static IReadOnlyList<YardNumber> YardNumbers { get; } =
        Enumerable.Range(1, 9)
            .Select(i => new YardNumber(FieldGeometry.EndZone + i * 10, i <= 5 ? i * 10 : 100 - i * 10))
            .ToList();

    /// <summary>The x of every ten-yard line (the goal lines are the end zones' edges).</summary>
    public static IReadOnlyList<double> TenYardLines { get; } =
        Enumerable.Range(1, 9).Select(i => FieldGeometry.EndZone + i * 10d).ToList();

    /// <summary>The x of every five-yard line between the ten-yard lines, drawn fainter.</summary>
    public static IReadOnlyList<double> FiveYardLines { get; } =
        Enumerable.Range(0, 10).Select(i => FieldGeometry.EndZone + 5 + i * 10d).ToList();

    /// <summary>
    /// Every single yard's marks in one path: a short tick in each row of hashes and in from each
    /// sideline, at every yard the fives and tens do not already line — what makes a field seen
    /// from above read as one, drawn as one element rather than four hundred.
    /// </summary>
    public static string HashMarks { get; } = BuildHashMarks();

    private static string BuildHashMarks()
    {
        var d = new StringBuilder();
        for (var yard = 1; yard < 100; yard++)
        {
            if (yard % 5 == 0)
                continue;

            var x = N(FieldGeometry.EndZone + yard);
            d.Append(CultureInfo.InvariantCulture, $"M {x} {N(HashTop - HashTick)} V {N(HashTop + HashTick)} ");
            d.Append(CultureInfo.InvariantCulture, $"M {x} {N(HashBottom - HashTick)} V {N(HashBottom + HashTick)} ");
            d.Append(CultureInfo.InvariantCulture, $"M {x} 0 V {N(2 * HashTick)} ");
            d.Append(CultureInfo.InvariantCulture, $"M {x} {N(Height - 2 * HashTick)} V {N(Height)} ");
        }

        return d.ToString().TrimEnd();
    }

    /// <summary>
    /// The stretch the drive has covered, from where it started to where the ball is now, on the
    /// field's x; null when either end is unknown. Clamped to the field; never narrower than
    /// <see cref="MinSegment"/>.
    /// </summary>
    public static DriveBand? Band(int? driveStartYardLine, int? yardLine)
    {
        if (driveStartYardLine is not { } start || yardLine is not { } spot)
            return null;

        var a = FieldGeometry.X(Math.Clamp(start, 0, 100));
        var b = FieldGeometry.X(Math.Clamp(spot, 0, 100));

        return new DriveBand(Math.Min(a, b), Math.Max(Math.Abs(a - b), MinSegment));
    }

    // ---- Across the field ---------------------------------------------------------------------

    /// <summary>
    /// A lane (<see cref="PlayLane.Lateral"/>, −1 the offence's left to 1 its right) as a y across
    /// the field. Which sideline is the offence's left turns on the way it is going: the home side
    /// attacks leftward, so facing the left of the screen its left hand is the bottom sideline; the
    /// away side attacks rightward, its left the top one.
    /// </summary>
    public static double LaneY(double lateral, bool homeOffence)
        => Middle + (homeOffence ? -1 : 1) * Math.Clamp(lateral, -1, 1) * LaneHalf;

    /// <summary>
    /// Where across the field a snap is spotted: where the play before it ended, brought in to the
    /// nearer row of hashes when it ended outside them, as the officials spot it; the middle for a
    /// drive's first play.
    /// </summary>
    public static double SnapY(double? previousEndY)
        => previousEndY is { } y ? Math.Clamp(y, HashTop, HashBottom) : Middle;

    /// <summary>
    /// Where an incompletion is drawn to, from a snap at (<paramref name="fromX"/>,
    /// <paramref name="fromY"/>): <see cref="ShortThrow"/>, <see cref="DeepThrow"/> or
    /// <see cref="PlainThrow"/> yards toward the goal attacked, never past the end of the end zone,
    /// and across to its lane, or along the snap's row when the sentence names none.
    /// </summary>
    public static (double X, double Y) ThrowTarget(double fromX, double fromY, PlayLane? lane, bool homeOffence)
    {
        var length = lane?.Depth switch
        {
            PassDepth.Short => ShortThrow,
            PassDepth.Deep => DeepThrow,
            _ => PlainThrow,
        };

        var x = Math.Clamp(fromX + (homeOffence ? -length : length), 0, FieldGeometry.Width);
        var y = lane is { } l ? LaneY(l.Lateral, homeOffence) : fromY;

        return (x, y);
    }
}
