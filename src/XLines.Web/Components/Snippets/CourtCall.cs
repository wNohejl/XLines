using System.Text.RegularExpressions;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>What a play that is not a shot is called on the court.</summary>
public enum CourtCallKind
{
    Turnover,
    Steal,
    Block,
    Foul,
    OffensiveRebound,
    DefensiveRebound,
    Timeout,
    JumpBall,
    EndOfPeriod,
}

/// <summary>Which part of the floor a call-out is set over: a half, by the basket at its end, or the centre.</summary>
public enum CourtHalf { Centre, Left, Right }

/// <summary>
/// A play called on the court (CourtGraphic): a short chip — "BOS steal", "LAL offensive rebound",
/// "Timeout", "End of 1st quarter" — set over the half of the floor where it happened, in the ink of
/// the side that did it, which appears, settles and fades as the play lands.
///
/// <para>
/// Read as <see cref="CourtHeadline"/> reads a play — its type first, its sentence for what the type
/// does not say — so the chip and the log's headline never disagree. The half is where the play
/// happened, not whose it is: the away side attacks the left basket and the home side the right
/// (<see cref="CourtGeometry"/>), so a side's turnover and offensive rebound are in the half it
/// attacks, and its steal, block and defensive rebound in the half the other side attacks; a foul,
/// which ESPN charges to the side that committed it, is a defender's unless it says offensive. A
/// timeout, a jump ball and the end of a period are the whole game's and sit at centre court. A
/// shot is not called — it flies (<see cref="CourtFlight"/>) — except one that was blocked, which is
/// the blocker's play as much as the shooter's. Null for anything else: a substitution, a free
/// throw, a violation, a type this does not know.
/// </para>
/// </summary>
public sealed partial record CourtCall(long Sequence, CourtCallKind Kind, string Text, bool? Home, CourtHalf Half)
{
    /// <summary>The call-out for <paramref name="play"/>, or null when it is not one the court calls.</summary>
    public static CourtCall? For(GamecastPlay play, int homeTeamId, int awayTeamId, string? homeAbbrev, string? awayAbbrev)
    {
        ArgumentNullException.ThrowIfNull(play);

        bool? side = play.TeamId == homeTeamId ? true : play.TeamId == awayTeamId ? false : null;
        var type = (play.Type ?? string.Empty).Trim().ToLowerInvariant();
        var text = play.Text ?? string.Empty;

        string Named(bool? home, string what)
            => home is { } h && (h ? homeAbbrev : awayAbbrev) is { Length: > 0 } abbrev ? $"{abbrev} {what}" : Capital(what);

        CourtCall Call(CourtCallKind kind, bool? actor, string what, CourtHalf half)
            => new(play.Sequence, kind, Named(actor, what), actor, half);

        if (CourtHeadline.IsFreeThrow(play))
            return null;

        if (CourtHeadline.IsFieldGoal(play))
        {
            // The blocker is the side that did not shoot, at the basket the shooter attacked.
            return CourtHeadline.IsBlocked(play) && side is { } shooter
                ? Call(CourtCallKind.Block, !shooter, "block", Attacked(shooter))
                : null;
        }

        if (type.Length == 0)
            return null;

        if (type.Contains("rebound", StringComparison.Ordinal))
        {
            // A team rebound ESPN gives no side to has no half either.
            if (type.Contains("offensive", StringComparison.Ordinal))
                return Call(CourtCallKind.OffensiveRebound, side, "offensive rebound", side is { } o ? Attacked(o) : CourtHalf.Centre);
            return Call(CourtCallKind.DefensiveRebound, side, type.Contains("defensive", StringComparison.Ordinal) ? "defensive rebound" : "rebound",
                side is { } d ? Attacked(!d) : CourtHalf.Centre);
        }

        if (type.Contains("turnover", StringComparison.Ordinal) || play.IsTurnover)
        {
            // ESPN charges the turnover to the side that lost the ball; the steal is the other side's.
            if (Steals().IsMatch(text) && side is { } lost)
                return Call(CourtCallKind.Steal, !lost, "steal", Attacked(lost));
            return Call(CourtCallKind.Turnover, side, "turnover", side is { } t ? Attacked(t) : CourtHalf.Centre);
        }

        if (type.Contains("foul", StringComparison.Ordinal))
        {
            var offensive = type.Contains("offensive", StringComparison.Ordinal);
            var what = type.Contains("technical", StringComparison.Ordinal) ? "technical foul"
                : type.Contains("flagrant", StringComparison.Ordinal) ? "flagrant foul"
                : offensive ? "offensive foul"
                : type.Contains("shooting", StringComparison.Ordinal) ? "shooting foul"
                : "foul";
            var half = side is not { } f ? CourtHalf.Centre
                : type.Contains("technical", StringComparison.Ordinal) ? CourtHalf.Centre
                : offensive ? Attacked(f) : Attacked(!f);
            return Call(CourtCallKind.Foul, side, what, half);
        }

        if (type.Contains("timeout", StringComparison.Ordinal))
            return Call(CourtCallKind.Timeout, side, "timeout", CourtHalf.Centre);

        if (type.Contains("jumpball", StringComparison.Ordinal) || type.Contains("jump ball", StringComparison.Ordinal))
            return new CourtCall(play.Sequence, CourtCallKind.JumpBall, "Jump ball", null, CourtHalf.Centre);

        if (type.StartsWith("end period", StringComparison.Ordinal) || type.StartsWith("end game", StringComparison.Ordinal))
            return new CourtCall(play.Sequence, CourtCallKind.EndOfPeriod, CourtHeadline.For(play) ?? "End of period", null, CourtHalf.Centre);

        return null;
    }

    /// <summary>The half a side attacks: the away side's basket is on the left, the home side's on the right.</summary>
    public static CourtHalf Attacked(bool home) => home ? CourtHalf.Right : CourtHalf.Left;

    /// <summary>Where a call-out sits, in the court's viewBox units: over its half, toward the top sideline so the paint stays clear; centre court for the game's own.</summary>
    public (double X, double Y) Spot => Half switch
    {
        CourtHalf.Left => (CourtGeometry.X(CourtGeometry.HalfCourt / 2), CourtGeometry.Y(9)),
        CourtHalf.Right => (CourtGeometry.X(CourtGeometry.HalfCourt * 1.5), CourtGeometry.Y(9)),
        _ => (CourtGeometry.X(CourtGeometry.HalfCourt), CourtGeometry.Y(9)),
    };

    private static string Capital(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];

    [GeneratedRegex(@"\bsteals?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Steals();
}
