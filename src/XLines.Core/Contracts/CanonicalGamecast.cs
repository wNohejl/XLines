namespace XLines.Core.Contracts;

/// <summary>
/// One game's play-by-play as the provider states it at one moment: the drives, every play in
/// them, the scoring plays and the per-play probabilities. Plays carry stable provider ids and
/// sequence numbers, which is what lets the store upsert instead of reload (spec §6.2). Football
/// groups its plays into drives; basketball has none, so its plays stand alone, each with a null
/// <see cref="CanonicalPlay.SourceDriveId"/>, and <see cref="Drives"/> is empty.
/// </summary>
/// <param name="HomeLinescore">
/// Points by period from the summary's header, first period first, overtime included. Null when
/// the header carries none. Read by the backport, which fills a finished game's linescore the
/// scoreboard never gave it; the live feed leaves the game's columns to the scoreboard pass.
/// </param>
/// <param name="AwayLinescore">The same, for the away side.</param>
/// <param name="StatusDetail">ESPN's <c>status.type.shortDetail</c> on the header: "Final", "Final/OT".</param>
public record CanonicalGamecast(
    string SourceGameId,
    string? State,
    IReadOnlyList<CanonicalDrive> Drives,
    IReadOnlyList<CanonicalPlay> Plays,
    IReadOnlyList<int>? HomeLinescore = null,
    IReadOnlyList<int>? AwayLinescore = null,
    string? StatusDetail = null);

public record CanonicalDrive(
    string SourceDriveId,
    int Sequence,
    string? SourceTeamId,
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
    int? EndYardLine);

public record CanonicalPlaySituation(
    int? Down,
    int? Distance,
    int? YardLine,
    int? YardsToEndzone,
    string? DownDistanceText,
    string? PossessionText,
    string? SourceTeamId);

/// <param name="YardsAfterCatch">ESPN's <c>yardsAfterCatch</c> on a completed pass; null on every other play.</param>
/// <param name="CoordX">
/// Basketball's shot location, feet across the court (ESPN's <c>coordinate.x</c>, 0–50) in the acting
/// side's attacking half; null where ESPN states no place (its sentinel) and on every football play.
/// </param>
/// <param name="CoordY">The same, feet out from the hoop's baseline (<c>coordinate.y</c>).</param>
/// <param name="ScoreValue">Basketball's <c>scoreValue</c>: the points the play scored, 0 on a miss.</param>
/// <param name="PointsAttempted">Basketball's <c>pointsAttempted</c>: 1–3 on a shot, 0 on any other play.</param>
/// <param name="IsShot">ESPN's <c>shootingPlay</c>: a field goal or a free throw, made or missed.</param>
/// <param name="SourceAthleteId">The provider's id for the first player the play names — the shooter, on a shot.</param>
/// <param name="AssistAthleteId">The provider's id for the second — the assist, on a made basket.</param>
public record CanonicalPlay(
    string SourcePlayId,
    long Sequence,
    string? SourceDriveId,
    int? Period,
    string? Clock,
    int? ClockSeconds,
    string? TypeId,
    string? Type,
    string? Text,
    int? HomeScore,
    int? AwayScore,
    bool IsScoring,
    bool IsTurnover,
    bool IsPenalty,
    int? Yardage,
    string? SourceTeamId,
    CanonicalPlaySituation? Start,
    CanonicalPlaySituation? End,
    decimal? HomeWinPct,
    decimal? SpreadCoverPctHome,
    decimal? TotalOverPct,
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
