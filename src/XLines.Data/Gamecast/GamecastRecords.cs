using XLines.Core.Entities;

namespace XLines.Data.Gamecast;

/// <summary>
/// One side of the game, as the window labels it. <see cref="Color"/> and <see cref="AlternateColor"/>
/// are the club's (<see cref="Team.Color"/>): six hex digits, or null where none is held or the
/// reader may not see what ESPN supplied (ADR 0024).
/// </summary>
public sealed record GamecastTeam(int Id, string Name, string Abbrev, string? Color = null, string? AlternateColor = null);

/// <summary>
/// A player ESPN's scoreboard names on the last play (<see cref="Game.LastPlayAthletes"/>), with
/// what the desk holds of them: <see cref="TeamId"/> is our team for ESPN's team id when it is one
/// of this game's two, and <see cref="PlayerId"/> our <see cref="Player"/> for ESPN's athlete id,
/// both null when they resolve to nothing held.
/// </summary>
public sealed record GamecastAthlete(
    string SourceAthleteId,
    string? ShortName,
    string? FullName,
    string? Jersey,
    string? Position,
    int? TeamId,
    int? PlayerId);

/// <summary>
/// The pre-game market: the home side's handicap and the total. <see cref="IsClosing"/> is false
/// only for a game not yet started, whose number is still the live scan.
/// </summary>
public sealed record GamecastClose(decimal? HomeSpread, decimal? Total, bool IsClosing);

/// <summary>Baseball's situation (<see cref="Game.Situation"/>): the count, the runners and the matchup.</summary>
public sealed record GamecastDiamond(
    int? Balls, int? Strikes, int? Outs, bool OnFirst, bool OnSecond, bool OnThird, string? Batter, string? Pitcher);

/// <summary>
/// The game and its state of play, for the title and the field strip. <see cref="YardLine"/> is
/// yards from the <b>home</b> goal line (see <see cref="Game.YardLine"/>). The linescores are
/// empty before a period has been played. <see cref="LastPlayAthletes"/> are the players on the
/// last play while the game is in play, in ESPN's order; empty otherwise.
/// </summary>
public sealed record GamecastHeader(
    int GameId,
    string SportKey,
    string SportName,
    GamecastTeam Home,
    GamecastTeam Away,
    DateTimeOffset StartsAt,
    GameStatus Status,
    int? HomeScore,
    int? AwayScore,
    int? Period,
    string? DisplayClock,
    int? ClockSeconds,
    string? StatusDetail,
    int? PossessionTeamId,
    int? Down,
    int? Distance,
    int? YardLine,
    string? DownDistanceText,
    string? PossessionText,
    bool? IsRedZone,
    int? HomeTimeouts,
    int? AwayTimeouts,
    string? LastPlay,
    IReadOnlyList<int> HomeLinescore,
    IReadOnlyList<int> AwayLinescore,
    GamecastDiamond? Diamond,
    DateTimeOffset? LiveUpdatedAt,
    GamecastClose? Close,
    IReadOnlyList<GamecastAthlete>? LastPlayAthletes = null);

/// <summary>
/// Down, distance and field position either side of a snap. <see cref="YardLine"/> is on the
/// home-goal frame; <see cref="TeamId"/> is our <see cref="Team.Id"/> for the side with the ball.
/// </summary>
public sealed record GamecastSituation(
    int? Down,
    int? Distance,
    int? YardLine,
    int? YardsToEndzone,
    string? DownDistanceText,
    string? PossessionText,
    int? TeamId);

/// <summary>
/// One play, as a drive-log row draws it. Probabilities are fractions of one.
/// <see cref="YardsAfterCatch"/> is ESPN's on a completed pass (<see cref="GamePlay.YardsAfterCatch"/>), else null.
/// The rest of the trailing fields are basketball's and none or false on a football play:
/// <see cref="CoordX"/>/<see cref="CoordY"/> the shot's place in feet in the acting side's own half
/// (<see cref="GamePlay.CoordX"/>), <see cref="ScoreValue"/> the points it scored,
/// <see cref="PointsAttempted"/> what it was worth (1–3, 0 when not a shot), <see cref="IsShot"/> a
/// field goal or free throw, and <see cref="SourceAthleteId"/>/<see cref="AssistAthleteId"/> ESPN's
/// ids for the shooter and the assist, resolved to players by <see cref="GamecastService.PlayersAsync"/>.
/// A basketball play has no <see cref="DriveSeq"/>.
/// </summary>
public sealed record GamecastPlay(
    long Id,
    long Sequence,
    int? DriveSeq,
    int? Period,
    string? Clock,
    int? ClockSeconds,
    string? Type,
    string? Text,
    int? HomeScore,
    int? AwayScore,
    bool IsScoring,
    bool IsTurnover,
    bool IsPenalty,
    int? Yardage,
    int? TeamId,
    GamecastSituation? Start,
    GamecastSituation? End,
    double? HomeWinPct,
    double? SpreadCoverPctHome,
    double? TotalOverPct,
    DateTimeOffset? Wallclock,
    DateTimeOffset? Modified,
    int? YardsAfterCatch = null,
    int? CoordX = null,
    int? CoordY = null,
    int? ScoreValue = null,
    int? PointsAttempted = null,
    bool IsShot = false,
    string? SourceAthleteId = null,
    string? AssistAthleteId = null);

/// <summary>
/// A player the desk holds for a provider's athlete id named on a play
/// (<see cref="GamecastPlay.SourceAthleteId"/>): our <see cref="Player"/>, the name to print and the
/// side (<see cref="TeamId"/>, always one of the game's two: only their players are looked among).
/// </summary>
public sealed record GamecastPlayer(string SourceAthleteId, int PlayerId, string FullName, string? Position, int TeamId);

/// <summary>
/// One drive. <see cref="PlayCount"/> and the sequence range are the plays we hold under it
/// (<see cref="GamePlay.DriveSeq"/> = <see cref="Sequence"/>); both are empty for a drive with none yet.
/// <see cref="Id"/> is the stored row's, what a correction is matched by when the provider
/// renumbers the drive; zero for a drive built by hand.
/// </summary>
public sealed record GamecastDrive(
    int Sequence,
    int? TeamId,
    string? TeamAbbrev,
    string? Description,
    string? Result,
    int? Yards,
    int? OffensivePlays,
    string? TimeElapsed,
    bool IsScore,
    bool IsCurrent,
    int? StartPeriod,
    string? StartClock,
    int? StartYardLine,
    int? EndPeriod,
    string? EndClock,
    int? EndYardLine,
    int PlayCount,
    long? FirstSequence,
    long? LastSequence,
    long Id = 0);

/// <summary>
/// What the window reads in one go: plays in order (ties by id), drives in order, and the newest
/// <see cref="GamePlay.UpdatedAt"/>/<see cref="GameDrive.UpdatedAt"/> among the rows read — the
/// database's own clock, never the reader's — as the watermark for the next read. Null when no row
/// has been read. Immutable: one snapshot may be handed to every window open on the game.
/// </summary>
public sealed record GamecastRows(
    IReadOnlyList<GamecastPlay> Plays,
    IReadOnlyList<GamecastDrive> Drives,
    DateTimeOffset? Watermark)
{
    public static readonly GamecastRows Empty = new([], [], null);
}

/// <summary>Drive arithmetic done in memory, over the plays a reader already holds.</summary>
public static class GamecastDrives
{
    /// <summary>
    /// The drives with <see cref="GamecastDrive.PlayCount"/> and the sequence range set from the
    /// plays filed under each (<see cref="GamecastPlay.DriveSeq"/> = <see cref="GamecastDrive.Sequence"/>):
    /// what a GROUP BY over the game's plays returned, without asking the database on every notice.
    /// A drive with no play held has none; a play under no drive, or under one not listed, counts
    /// for nothing. The order and every other field are the drives' own.
    /// </summary>
    public static IReadOnlyList<GamecastDrive> WithSpans(IReadOnlyList<GamecastDrive> drives, IEnumerable<GamecastPlay> plays)
        => WithSpans(drives, plays.Select(p => (p.Sequence, p.DriveSeq)));

    /// <inheritdoc cref="WithSpans(IReadOnlyList{GamecastDrive}, IEnumerable{GamecastPlay})"/>
    public static IReadOnlyList<GamecastDrive> WithSpans(IReadOnlyList<GamecastDrive> drives, IEnumerable<(long Sequence, int? DriveSeq)> plays)
    {
        if (drives.Count == 0)
            return [];

        var spans = new Dictionary<int, (int Count, long First, long Last)>();

        foreach (var (sequence, driveSeq) in plays)
        {
            if (driveSeq is not { } drive)
                continue;

            spans[drive] = spans.TryGetValue(drive, out var span)
                ? (span.Count + 1, Math.Min(span.First, sequence), Math.Max(span.Last, sequence))
                : (1, sequence, sequence);
        }

        var result = new GamecastDrive[drives.Count];
        for (var i = 0; i < drives.Count; i++)
        {
            var d = drives[i];
            result[i] = spans.TryGetValue(d.Sequence, out var span)
                ? d with { PlayCount = span.Count, FirstSequence = span.First, LastSequence = span.Last }
                : d with { PlayCount = 0, FirstSequence = null, LastSequence = null };
        }

        return result;
    }
}

/// <summary>
/// A finished game the backport asked ESPN for and came away without plays: how many times, when
/// last, when it is due again, and why the last ask came away empty ("no plays", or the error).
/// </summary>
public sealed record GamecastMiss(int Attempts, DateTimeOffset LastTriedAt, DateTimeOffset RetryAt, string? Reason);

/// <summary>One point on the probability line, at a play. Fractions of one; null where the provider gave none.</summary>
public sealed record GamecastProbability(
    long Sequence,
    int? Period,
    string? Clock,
    double? HomeWin,
    double? SpreadCoverHome,
    double? TotalOver);
