using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// What a game held for review can do and how it is said: the Vue desk's <c>lib/replays.js</c>, so
/// the two desks say the same of the same game.
/// </summary>
public static class ReplayText
{
    /// <summary>The two sides as they are read: away over home, and a fight's red corner (home) first.</summary>
    public static IReadOnlyList<ReplaySide> SidesOf(Game game)
    {
        // A score only where there is one to show: ESPN writes zeros for a game that has not started.
        var scored = Scoreline.Has(game);
        var away = new ReplaySide(game.AwayTeam, "Away", scored ? game.AwayScore : null);
        var home = new ReplaySide(game.HomeTeam, "Home", scored ? game.HomeScore : null);

        return FightSports.IsFight(game.Sport?.Key) ? [home, away] : [away, home];
    }

    /// <summary>What stands between them: "at", or "vs" for a fight.</summary>
    public static string JoinOf(Game game) => FightSports.IsFight(game.Sport?.Key) ? "vs" : "at";

    /// <summary>"PHI at WSH".</summary>
    public static string MatchupOf(Game game) => string.Join($" {JoinOf(game)} ", SidesOf(game).Select(s => s.Named));

    /// <summary>Whether there is anything for the Gamecast to show: a graphic it can draw, and plays to put on it.</summary>
    public static bool IsPlayable(ReplayGame replay) => GamecastSports.Covers(replay.Game.Sport?.Key) && replay.Plays > 0;

    /// <summary>Why a game cannot be replayed; null for one that can.</summary>
    public static string? UnplayableReason(ReplayGame replay)
    {
        if (IsPlayable(replay))
            return null;

        if (!GamecastSports.Covers(replay.Game.Sport?.Key))
            return $"No replay: the Gamecast does not draw {replay.Game.Sport?.Name ?? "these"} games";

        return replay.Game.Status == GameStatus.Scheduled
            ? "No replay yet: the game has not started"
            : "No replay: no plays are held for this game";
    }

    /// <summary>"until Wed, Dec 30", for a game a wager holds; null where no day is set.</summary>
    public static string? UntilText(ReplayGame replay)
        => replay.HeldUntil is { } until ? $"until {DisplayTime.Format(until, "ddd, MMM d")}" : null;

    /// <summary>Why it is held, in words: "Saved", "Wager · until Wed, Dec 30"; null for one that is not.</summary>
    public static string? KeptText(ReplayGame replay)
        => replay.Saved ? "Saved" : UntilText(replay) is { } until ? $"Wager · {until}" : null;

    /// <summary>What was done, once a saved game has been let go: a wager may hold it still.</summary>
    public static string UnsavedText(ReplayGame replay)
    {
        var said = $"{MatchupOf(replay.Game)} is no longer saved.";
        return UntilText(replay) is { } until ? $"{said} Your wager keeps it {until}." : said;
    }

    /// <summary>"1 game", "1,204 plays".</summary>
    public static string Counted(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? string.Empty : "s")}";
}

/// <summary>One side of a game on the Replays list, and its score where there is one to show.</summary>
public sealed record ReplaySide(Team? Team, string Fallback, int? Score)
{
    /// <summary>"PHI", or the name of a side with no abbreviation.</summary>
    public string Named => Team is null ? Fallback : string.IsNullOrEmpty(Team.Abbrev) ? Team.Name : Team.Abbrev;

    /// <summary>"Eagles".</summary>
    public string Short => TeamNames.Short(Team, Fallback);
}
