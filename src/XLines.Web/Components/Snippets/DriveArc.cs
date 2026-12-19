namespace XLines.Web.Components.Snippets;

/// <summary>A yard number on the field, at its line's x.</summary>
public sealed record YardNumber(double X, int Number);

/// <summary>The stretch the drive has covered so far: its left edge and width on the field's x.</summary>
public sealed record DriveBand(double Left, double Width);

/// <summary>The shape one play of the drive is drawn in (<see cref="GamecastTelemetry.DriveArcs"/>).</summary>
public enum DriveArcKind
{
    /// <summary>Thrown and gained: a curve, bowed outward, to its lane.</summary>
    Pass,

    /// <summary>Carried, or anything else that gained: across to its gap, then straight down the field.</summary>
    Run,

    /// <summary>Lost ground (a sack, a run stopped behind the line): drawn going back, a bar where it stopped.</summary>
    Loss,

    /// <summary>A flag: a dashed straight line along its row.</summary>
    Penalty,

    /// <summary>A snap for nothing (a spike, a run for none): a dot at the spot, or a short line across to the lane it was run at.</summary>
    NoGain,

    /// <summary>A punt or a field goal: a long, faint dotted curve.</summary>
    Kick,

    /// <summary>A pass that fell incomplete: dashed and faint as far as it was thrown, ending in a small cross.</summary>
    Incomplete,
}

/// <summary>
/// One play of the drive on the field. <see cref="From"/> and <see cref="To"/> are where the ball
/// was snapped and where it ended, on the field's x (so a home gain has <c>To &lt; From</c>; an
/// incompletion's ball ends where it was snapped); <see cref="FromY"/> and <see cref="ToY"/> the
/// same across the field — the snap's row and the lane the play ended in. <see cref="Path"/> is
/// the SVG path that draws it, null for a <see cref="DriveArcKind.NoGain"/> that went nowhere,
/// which is a dot at its spot; <see cref="Mark"/> a solid mark drawn over it — an incompletion's
/// cross, a loss's bar. <see cref="Score"/> and <see cref="Turnover"/> mark the play that scored
/// for the offence and the one that gave the ball away; <see cref="Latest"/> the drive's last
/// drawn play; <see cref="FirstDownOn"/> the down on which it earned a first down, null when it
/// earned none. A completed pass whose yards after the catch are known is drawn in two parts:
/// <see cref="Path"/> is the throw, from the snap to the catch at <see cref="CatchX"/> (on
/// <see cref="ToY"/>, its lane), and <see cref="AfterCatch"/> the run after it, a straight line
/// along the lane to <see cref="To"/>; both are null on every other play. An incompletion's
/// <see cref="ThrowX"/> and <see cref="ThrowY"/> are where its throw is drawn to, at its cross
/// (its <see cref="To"/> is the snap, where the ball stays), so what is set by the play — its swing's
/// label — is set by the cross; null on every other play.
/// </summary>
public sealed record DriveArc(
    long Sequence,
    double From,
    double To,
    double FromY,
    double ToY,
    DriveArcKind Kind,
    bool Score,
    bool Turnover,
    bool Latest,
    string? Path,
    string? Mark = null,
    int? FirstDownOn = null,
    string? AfterCatch = null,
    double? CatchX = null,
    double? ThrowX = null,
    double? ThrowY = null);
