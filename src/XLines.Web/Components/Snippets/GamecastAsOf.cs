using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The game as it stood at a play: what the scoreboard, the win probability and the game flow show
/// while an earlier play is under the cursor. The Vue desk's <c>lib/gamecast/asOf.js</c>.
///
/// <para>
/// No price is worked out here. The desk keeps a game's price moves only until it starts, and one
/// closing line after (ADR 0010), so the line at every play is the close the scoreboard names.
/// </para>
/// </summary>
public sealed record GamecastAsOf(long Sequence, int? Home, int? Away, int? Period, string? Clock, string Words)
{
    /// <summary>"As of Q2 13:28", or "As of this play" with no time to say.</summary>
    public static string WordsFor(string? when) => string.IsNullOrWhiteSpace(when) ? "As of this play" : $"As of {when}";

    /// <summary>
    /// The score and the time as of the play at <paramref name="sequence"/>, its own points counted. A
    /// play that came with no score or no period has those of the play before it. Null for no play.
    /// </summary>
    public static GamecastAsOf? Of(IReadOnlyList<GamecastPlay> plays, long? sequence, string? sport)
    {
        if (sequence is not { } wanted)
            return null;

        var at = plays.Count - 1;
        while (at >= 0 && plays[at].Sequence > wanted)
            at--;
        if (at < 0)
            return null;

        (int Home, int Away)? score = null;
        int? period = null;
        for (var i = at; i >= 0 && (score is null || period is null); i--)
        {
            if (score is null && plays[i] is { HomeScore: { } home, AwayScore: { } away })
                score = (home, away);
            period ??= plays[i].Period;
        }

        var play = plays[at];
        return new GamecastAsOf(play.Sequence, score?.Home, score?.Away, period, play.Clock,
            WordsFor(PlayLog.When(sport, play with { Period = period })));
    }
}
