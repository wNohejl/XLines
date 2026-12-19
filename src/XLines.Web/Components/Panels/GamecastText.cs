using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// What the Gamecast window says and reads off a game, as functions of the game alone: the title's
/// period and clock, the field's label and the side with the ball, a span in words, a side's
/// timeouts, and whether the clock names a break. Nothing here reads the panel.
/// </summary>
public static class GamecastText
{
    /// <summary>
    /// The period and the clock as two tags — "Q3", "4:12" — when PlayState's reading ends in
    /// the clock; one tag otherwise ("Halftime", "End of 3rd"), as the period, with no clock to run.
    /// </summary>
    public static (string? Period, string? Clock) ClockParts(Game game)
    {
        if (PlayState.Clock(game) is not { } reading)
            return (null, null);

        var clock = game.DisplayClock?.Trim();
        if (!string.IsNullOrEmpty(clock) && reading.EndsWith(" " + clock, StringComparison.Ordinal))
            return (reading[..^(clock.Length + 1)], clock);

        return (reading, null);
    }

    public static bool? HomeBall(GamecastHeader h)
        => h.PossessionTeamId is not { } id ? null
            : id == h.Home.Id ? true
            : id == h.Away.Id ? false
            : null;

    /// <summary>The field in words: "PHI ball, 2nd and 6 at WSH 34", or what the field shows when nobody has the ball.</summary>
    public static string FieldLabel(Game game, string? situation)
        => situation is not null
            ? $"Field: {situation.Replace("&", "and", StringComparison.Ordinal)}"
            : $"Field: {game.AwayTeam?.Abbrev} on the left, {game.HomeTeam?.Abbrev} on the right; no ball spotted";

    /// <summary>
    /// The title's situation, said as what it is. Football's — "PHI ball, 2nd &amp; 6 at WSH 34" — is
    /// the next snap, while the hero under it and the line under the field name the last play by
    /// the down it started on; unlabelled, "2nd &amp; 10" over "1st &amp; 10 · No gain" read as two
    /// stories. So it is "Next: PHI ball, 2nd &amp; 6 at WSH 34". Basketball's possession is now, not
    /// next, and is left as it is. Null for none.
    /// </summary>
    public static string? Next(string? situation, string? sport)
        => situation is null ? null
            : GamecastSports.ShapeOf(sport).SituationIsNext ? $"Next: {situation}"
            : situation;

    /// <summary>
    /// Under the field while the drive ESPN still calls current is not the side's with the ball:
    /// "MIN drive over, NE ball. The play that ended it is not in yet." A side not known is left out.
    /// </summary>
    public static string AwaitingLine(string? ended, string? holder)
    {
        var over = string.IsNullOrWhiteSpace(ended) ? "The drive is over" : $"{ended} drive over";
        var ball = string.IsNullOrWhiteSpace(holder) ? null : $", {holder} ball";
        return $"{over}{ball}. The play that ended it is not in yet.";
    }

    /// <summary>
    /// The title's word on a turnover that has just landed, beside the next snap: "Interception ·
    /// MIN ball"; the call alone when the side that took the ball is not known.
    /// </summary>
    public static string HandoverTag(string call, string? taker)
        => string.IsNullOrWhiteSpace(taker) ? call : $"{call} · {taker} ball";

    /// <summary>
    /// The line under the field while the game stands on a takeaway: "NE drive over: Interception
    /// by Demmings. MIN ball." A side not known is left out of its half.
    /// </summary>
    public static string TakeawayLine(string? gave, string words, string? taker)
    {
        var over = string.IsNullOrWhiteSpace(gave) ? words : $"{gave} drive over: {words}";
        return string.IsNullOrWhiteSpace(taker) ? $"{over}." : $"{over}. {taker} ball.";
    }

    /// <summary>"45 seconds", "2 minutes".</summary>
    public static string Span(TimeSpan span)
    {
        if (span < TimeSpan.FromSeconds(90))
        {
            var seconds = (int)Math.Round(span.TotalSeconds);
            return seconds == 1 ? "second" : $"{seconds} seconds";
        }

        return $"{(int)Math.Round(span.TotalMinutes)} minutes";
    }

    /// <summary>"WSH, 2 timeouts left", "WSH, 1 timeout left", "WSH, no timeouts left".</summary>
    public static string TimeoutsLabel(string abbrev, int left) => left switch
    {
        0 => $"{abbrev}, no timeouts left",
        1 => $"{abbrev}, 1 timeout left",
        _ => $"{abbrev}, {left} timeouts left"
    };

    /// <summary>A stoppage the detail line names — halftime, the end of a quarter — when nothing is meant to be happening.</summary>
    public static bool IsBreak(Game game)
        => game.StatusDetail is { } d
           && (d.Contains("Halftime", StringComparison.OrdinalIgnoreCase)
               || d.StartsWith("End", StringComparison.OrdinalIgnoreCase)
               || d.Contains("Delayed", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// How fresh the window's plays are, as the live tag says it: "updated just now", "updated 12s
    /// ago", "updated 3m ago", "updated 2h ago". gameclock.js counts the same words up in the
    /// browser between renders (<c>freshWords</c>), so the two must agree.
    /// </summary>
    public static string UpdatedAgo(TimeSpan age)
    {
        var seconds = Math.Max(0, (int)Math.Floor(age.TotalSeconds));

        return seconds switch
        {
            < 2 => "updated just now",
            < 60 => $"updated {seconds}s ago",
            < 3600 => $"updated {seconds / 60}m ago",
            _ => $"updated {seconds / 3600}h ago"
        };
    }

    /// <summary>
    /// How far behind the field the plays have been landing, as the live tag says it beside its age:
    /// "live · plays about 20 s behind", rounded to five seconds so the tag does not flicker with
    /// every play's own few seconds. The typical delay, not the last: one play ESPN held back does not
    /// speak for the rest. "live · plays within 5 s" under five. Null when nothing has been measured,
    /// or when the measure is more than five minutes old — a game at halftime has no delay to state.
    /// </summary>
    public static string? PlaysBehind(XLines.Ingestion.Services.GamecastLatency? latency, DateTimeOffset now)
    {
        if (latency is null || now - latency.At > TimeSpan.FromMinutes(5))
            return null;

        var seconds = (int)(Math.Round(latency.Typical.TotalSeconds / 5, MidpointRounding.AwayFromZero) * 5);

        return seconds switch
        {
            < 5 => "live · plays within 5 s",
            < 90 => $"live · plays about {seconds} s behind",
            _ => $"live · plays about {(int)Math.Round(latency.Typical.TotalMinutes, MidpointRounding.AwayFromZero)} min behind"
        };
    }

    /// <summary>
    /// Who leads the title's score, carried from one reading to the next (<see cref="LeadScore"/>):
    /// the header's score when the newest play's last took the lead, the play's score that led or was
    /// overruled, and whether it leads now.
    /// </summary>
    public sealed record ScoreLead((int? Home, int? Away) Header, (int Home, int Away) Play, bool Leading);

    /// <summary>
    /// How fresh the plays are when the browser cannot count the age up: the time they moved, in
    /// the desk's zone — "updated 19:42:05 ET" — which stays true however long it is shown.
    /// </summary>
    public static string UpdatedAt(DateTimeOffset at)
        => $"updated {DisplayTime.Format(at, "HH:mm:ss")} {DisplayTime.Label}";

    /// <summary>
    /// The score the title shows while the game is on, and the lead to carry to the next reading.
    ///
    /// <para>
    /// The header's — the scoreboard pass's, read every fifteen seconds — unless the newest play is
    /// ahead of it. The feed reads a watched game every five seconds, so a touchdown is in the plays
    /// up to a scoreboard pass before it is in the header, and the title should not show it a pass
    /// late beside a hero already saying it. Once a play leads it keeps the lead while the header's
    /// own score stays where it was when the lead was taken — a cached scoreboard pass that moves
    /// the clock but not the score does not take it back, so the title never steps down and up
    /// again — and while the header moves only toward it: a pass that has caught one score of two
    /// (the play at 2–3, the header from 0–0 to 2–0) is behind the play, not against it, so the play
    /// keeps the title and the header it is measured from moves on. Only a header that contradicts
    /// the play — the play no longer ahead of it — overrules it, which also lets a score taken back on
    /// review through: a play still carrying the overruled score does not retake the lead, however
    /// often ESPN modifies it; only a play with a new score does. No timestamps are compared: the
    /// play's are ESPN's and the header's are ours. Off the field, or with no play scored, the header's.
    /// </para>
    /// </summary>
    public static ((int? Home, int? Away) Score, ScoreLead? Lead) LeadScore(
        GamecastHeader header, GamecastPlay? newest, ScoreLead? lead)
    {
        var held = (header.HomeScore, header.AwayScore);

        if (header.Status != GameStatus.Live || newest is not { HomeScore: { } home, AwayScore: { } away })
            return (held, null);

        var play = (home, away);

        // The header moved since the play took the lead. Toward the play, still behind it: the play
        // leads on from the header's new score. Against it: the header overrules this play's score.
        if (lead is { Leading: true } && lead.Header != held)
            lead = Ahead(play, held) ? lead with { Header = held } : lead with { Play = play, Leading = false };

        if (!Ahead(play, held))
            return (held, lead is null ? null : lead with { Leading = false });

        if (lead is { Leading: true })
            return (play, lead with { Play = play, Header = held });

        // Overruled already: the same score again is not a new one.
        if (lead is { Leading: false } && lead.Play == play)
            return (held, lead);

        return (play, new ScoreLead(held, play, Leading: true));
    }

    /// <summary>A play's score ahead of the header's: more in all, and neither side lower.</summary>
    private static bool Ahead((int Home, int Away) play, (int? Home, int? Away) header)
        => play.Home + play.Away > (header.Home ?? 0) + (header.Away ?? 0)
           && play.Home >= (header.Home ?? 0) && play.Away >= (header.Away ?? 0);

    /// <summary>
    /// The side that just scored and by how much, between two scores the title showed: home's or
    /// away's gain, the larger when both moved (two reads' worth landing at once). Null when neither
    /// rose — a first reading, a score taken back, nothing changed.
    /// </summary>
    public static (bool Home, int Points)? Scored((int? Home, int? Away)? before, (int? Home, int? Away) after)
    {
        if (before is not { } b || b.Home is null || b.Away is null || after.Home is null || after.Away is null)
            return null;

        var home = after.Home.Value - b.Home.Value;
        var away = after.Away.Value - b.Away.Value;

        if (home <= 0 && away <= 0)
            return null;

        return home >= away ? (true, home) : (false, away);
    }
}
