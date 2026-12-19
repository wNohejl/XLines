using System.Text.RegularExpressions;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The ball given away, as the field marks it once the drive it ended is off the field: the play,
/// the side that gave it, and the words — "Interception", "INT · Demmings" on the turf.
/// <see cref="HomeGave"/> is true when the home side had the ball. <see cref="By"/> is the surname
/// of the player who took it, read from ESPN's sentence; null where the sentence names none.
/// </summary>
public sealed record FieldTakeaway(GamecastPlay Play, bool HomeGave, PlayCallKind Kind, string Call, string Mark, string? By)
{
    /// <summary>What the turf says by the spot: "INT · Demmings", or "INT" alone.</summary>
    public string Label => By is null ? Mark : $"{Mark} · {By}";

    /// <summary>The same in a sentence's words: "Interception by Demmings", "Fumble, recovered by Metellus", "Turnover on downs".</summary>
    public string Words => By is null ? Call
        : Kind == PlayCallKind.Fumble ? $"{Call}, recovered by {By}"
        : $"{Call} by {By}";
}

/// <summary>The ball changing hands, read off the plays held: nothing here is a new read.</summary>
public static partial class GamecastTelemetry
{
    /// <summary>The ring at the spot the ball was taken, on the new drive's empty field and at the end of the drive held.</summary>
    public const double TakeawayRadius = 1.9;

    /// <summary>
    /// The takeaway the game stands on: its newest play that moved the ball, when that play gave
    /// the ball to the other side — an interception, a fumble lost, a fourth down that came up
    /// short — and nothing has been snapped since. Timeouts, the two-minute warning and the end of
    /// a period after it are looked past, as the field looks past them
    /// (<see cref="DriveArcs"/>); any other play after it, the new side's first snap or a kickoff,
    /// and it is history: null.
    ///
    /// <para>
    /// Null too for what is not one side handing the other the ball where it lies: a turnover that
    /// scored (a pick-six is a score, and the kickoff follows, not the taker's drive), a kick (a
    /// muffed punt is the receiving side's loss, not the side that snapped it), and a play whose
    /// side is neither of the game's two.
    /// </para>
    /// </summary>
    public static FieldTakeaway? TakeawayOf(IReadOnlyList<GamecastPlay>? plays, int homeTeamId, int awayTeamId)
    {
        if (plays is null)
            return null;

        for (var i = plays.Count - 1; i >= 0; i--)
        {
            var play = plays[i];
            var type = play.Type ?? string.Empty;

            if (IsPause(type))
                continue;

            if (Has(type, "Kickoff") || IsKick(type) || play.IsScoring)
                return null;

            bool homeGave;
            if ((play.Start?.TeamId ?? play.TeamId) is not { } side)
                return null;
            if (side == homeTeamId)
                homeGave = true;
            else if (side == awayTeamId)
                homeGave = false;
            else
                return null;

            var call = PlayCalls.For(play, homeGave);
            if (!play.IsTurnover && call?.Kind != PlayCallKind.TurnoverOnDowns)
                return null;

            return call?.Kind switch
            {
                PlayCallKind.Interception => new FieldTakeaway(play, homeGave, PlayCallKind.Interception, "Interception", "INT", Taker(InterceptedBy(), play.Text)),
                PlayCallKind.Fumble => new FieldTakeaway(play, homeGave, PlayCallKind.Fumble, "Fumble", "Fumble", Taker(RecoveredBy(), play.Text)),
                PlayCallKind.TurnoverOnDowns => new FieldTakeaway(play, homeGave, PlayCallKind.TurnoverOnDowns, "Turnover on downs", "Downs", null),
                _ => new FieldTakeaway(play, homeGave, PlayCallKind.Turnover, "Turnover", "Turnover", null),
            };
        }

        return null;
    }

    /// <summary>A row that is the game stopping, not the ball moving: a timeout, the two-minute warning, the end of a period.</summary>
    private static bool IsPause(string type)
        => Has(type, "Timeout") || Has(type, "Two-minute warning") || type.StartsWith("End ", StringComparison.OrdinalIgnoreCase);

    /// <summary>The last player the sentence says took the ball, by surname; null when it names none.</summary>
    private static string? Taker(Regex by, string? sentence)
    {
        if (string.IsNullOrWhiteSpace(sentence))
            return null;

        var matches = by.Matches(sentence);
        return matches.Count == 0 ? null : matches[^1].Groups["name"].Value;
    }

    // ESPN's NFL sentences: "INTERCEPTED by C.Demmings at MIN 23", "RECOVERED by MIN-J.Metellus at
    // MIN 40". The side's prefix and the initial are stepped over; "St. Brown" is kept whole.
    [GeneratedRegex(@"\bINTERCEPTED\s+by\s+(?:[A-Z]{2,3}-)?(?:[A-Z][A-Za-z]{0,2}\.\s?)?(?<name>(?:St\.\s?)?[A-Z][A-Za-z'’\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex InterceptedBy();

    [GeneratedRegex(@"\bRECOVERED\s+by\s+(?:[A-Z]{2,3}-)?(?:[A-Z][A-Za-z]{0,2}\.\s?)?(?<name>(?:St\.\s?)?[A-Z][A-Za-z'’\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex RecoveredBy();
}
