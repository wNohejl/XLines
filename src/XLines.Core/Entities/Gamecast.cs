namespace XLines.Core.Entities;

/// <summary>
/// One play of one game, as the provider last stated it (spec §6.2).
///
/// <para>
/// Plays are the unit of the gamecast and they are append-mostly: each carries a stable provider
/// id, so a poll upserts by <c>(GameId, SourceId, SourcePlayId)</c> rather than reloading the
/// game. Mostly, not only: ESPN rewrites a play after a review or a stat correction and stamps it
/// <see cref="Modified"/>, which is why the writer compares and updates — <see cref="PlayerGameStat"/>'s
/// pattern — and never deletes. A play the provider stops listing is still a play that happened.
/// </para>
///
/// <para>
/// The win probability lives on the play that produced it rather than in a table of its own:
/// the provider pairs them by play id, and the window reads them together.
/// </para>
///
/// <para>
/// <b>Written only through tracked saves</b> — <c>Add</c>, or a loaded row changed, then
/// <c>SaveChanges</c> — with <see cref="UpdatedAt"/> stamped on every insert and every change, and
/// never deleted; the same holds for <see cref="GameDrive"/>. An open Gamecast learns its game moved
/// from the <c>plays:{id}</c> notice the save raises (<c>ChangeNotifier</c>), and reads what moved
/// by <see cref="UpdatedAt"/> (<c>GamecastService.ChangesSinceAsync</c>); a shared per-game snapshot
/// is evicted by the same notice. <c>ExecuteUpdate</c>, <c>ExecuteDelete</c> and raw SQL raise no
/// notice and stamp nothing, so a window would never see what they did:
/// <c>GamecastTrackedWritesTests</c> fails the build's tests if one appears in <c>src</c>.
/// </para>
/// </summary>
public class GamePlay : Contracts.IFromSource
{
    public long Id { get; set; }

    public int GameId { get; set; }
    public Game? Game { get; set; }

    public int SourceId { get; set; }
    public Source? Source { get; set; }

    public string SourcePlayId { get; set; } = string.Empty;

    /// <summary>The provider's order of play; the window asks for plays after the last one it holds.</summary>
    public long Sequence { get; set; }

    /// <summary>The <see cref="GameDrive.Sequence"/> of the drive this play was part of, or null when it names none we hold.</summary>
    public int? DriveSeq { get; set; }

    public int? Period { get; set; }
    public string? Clock { get; set; }
    public int? ClockSeconds { get; set; }
    public string? TypeId { get; set; }
    public string? Type { get; set; }
    public string? Text { get; set; }
    public int? HomeScore { get; set; }
    public int? AwayScore { get; set; }
    public bool IsScoring { get; set; }
    public bool IsTurnover { get; set; }
    public bool IsPenalty { get; set; }
    public int? Yardage { get; set; }

    /// <summary>
    /// ESPN's <c>yardsAfterCatch</c> on a completed pass: of <see cref="Yardage"/>, the yards run
    /// after the ball was caught, so the yards in the air are the difference (at or under nought for
    /// a screen). Null on every other play, and on a pass read before the column existed.
    /// </summary>
    public int? YardsAfterCatch { get; set; }

    /// <summary>The length of a provider's athlete id in <see cref="SourceAthleteId"/> and <see cref="AssistAthleteId"/>.</summary>
    public const int AthleteIdLength = 32;

    /// <summary>
    /// Where on the court the play happened, by ESPN's basketball <c>coordinate</c>: feet across the
    /// court (0–50, the hoop at about 25), always in the acting side's own attacking half. Null
    /// where ESPN states no place — a free throw, a timeout, any football play — which it marks
    /// with a sentinel in the hundreds of millions that the parse reads as none.
    /// </summary>
    public int? CoordX { get; set; }

    /// <summary>
    /// The other half of <see cref="CoordX"/>: feet out from the hoop's baseline towards half
    /// court (the hoop at about 0; a heave can be past 47). Null on the same plays.
    /// </summary>
    public int? CoordY { get; set; }

    /// <summary>
    /// The points the play scored, as ESPN's basketball <c>scoreValue</c> states them: 0 on a miss
    /// and on anything that is not a shot, 1–3 on a make. Null where the provider states none, as
    /// football's plays do (their points are in the scores either side of the play).
    /// </summary>
    public int? ScoreValue { get; set; }

    /// <summary>
    /// What the shot was worth had it gone in (<c>pointsAttempted</c>): 1 for a free throw, 2 or 3
    /// for a field goal, 0 on a play that was not a shot. What tells a missed three from a missed
    /// two, which <see cref="ScoreValue"/> cannot. Null where the provider states none.
    /// </summary>
    public int? PointsAttempted { get; set; }

    /// <summary>
    /// A shot at the basket — a field goal or a free throw, made or missed (ESPN's
    /// <c>shootingPlay</c>). False on everything else, football included.
    /// </summary>
    public bool IsShot { get; set; }

    /// <summary>
    /// The provider's id for the player who made the play — the shooter, the rebounder, the one
    /// who lost the ball — ESPN's first participant. An id, not a <see cref="Player"/>: a play can
    /// name an athlete the desk does not hold, and the window resolves the ids it draws
    /// (<c>GamecastService.PlayersAsync</c>). Null where the play names nobody.
    /// </summary>
    public string? SourceAthleteId { get; set; }

    /// <summary>The provider's id for the second player named on the play — on a made basket, the assist. Null where there is none.</summary>
    public string? AssistAthleteId { get; set; }

    /// <summary>The side with the ball — one of this game's two teams, or null when the provider named neither.</summary>
    public int? TeamId { get; set; }
    public Team? Team { get; set; }

    /// <summary>jsonb: down, distance and field position before the snap.</summary>
    public string? StartSituation { get; set; }

    /// <summary>jsonb: the same, after it.</summary>
    public string? EndSituation { get; set; }

    /// <summary>The home side's chance of winning after this play, 0–1.</summary>
    public decimal? HomeWinPct { get; set; }

    /// <summary>The home side's chance of covering the spread after this play, 0–1.</summary>
    public decimal? SpreadCoverPctHome { get; set; }

    /// <summary>The chance the game goes over the total after this play, 0–1.</summary>
    public decimal? TotalOverPct { get; set; }

    /// <summary>When the play happened, by the wall clock.</summary>
    public DateTimeOffset? Wallclock { get; set; }

    /// <summary>When the provider last changed the play; a later stamp is a review or a correction.</summary>
    public DateTimeOffset? Modified { get; set; }

    /// <summary>
    /// When we last wrote the row, by the writer's clock: stamped on every insert and every change.
    /// The window's watermark is the newest of these it has read, never the web host's clock.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One drive of one game: the drive log the gamecast groups its plays under, and the
/// <see cref="IsCurrent"/> one the field strip is drawn from. Upserted by
/// <c>(GameId, SourceId, SourceDriveId)</c> exactly as <see cref="GamePlay"/> is, and never
/// deleted. The MLB equivalent is the half-inning. Written only through tracked saves that stamp
/// <see cref="UpdatedAt"/>, as <see cref="GamePlay"/> is, and for the same reason.
/// </summary>
public class GameDrive : Contracts.IFromSource
{
    public long Id { get; set; }

    public int GameId { get; set; }
    public Game? Game { get; set; }

    public int SourceId { get; set; }
    public Source? Source { get; set; }

    public string SourceDriveId { get; set; } = string.Empty;

    /// <summary>The drive's place in the game, from 1; what <see cref="GamePlay.DriveSeq"/> names.</summary>
    public int Sequence { get; set; }

    /// <summary>The side with the ball — one of this game's two teams, or null when the provider named neither.</summary>
    public int? TeamId { get; set; }
    public Team? Team { get; set; }

    public string? Description { get; set; }
    public string? Result { get; set; }
    public int? Yards { get; set; }
    public int? OffensivePlays { get; set; }
    public string? TimeElapsed { get; set; }
    public bool IsScore { get; set; }

    /// <summary>The drive in progress. At most one per game while it is on; none once it is over.</summary>
    public bool IsCurrent { get; set; }

    public int? StartPeriod { get; set; }
    public string? StartClock { get; set; }
    public int? StartYardLine { get; set; }
    public int? EndPeriod { get; set; }
    public string? EndClock { get; set; }
    public int? EndYardLine { get; set; }

    /// <summary>When we last wrote the row.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A finished game the gamecast backport asked for and could not fill: its summary failed, or it
/// held no plays — early history often has none. One row per game, so the backport skips it on
/// later runs rather than asking ESPN for the same empty document every ten minutes, and asks
/// again at <see cref="RetryAt"/>. Bookkeeping only: deleting a row, or all of them, is how a
/// retry is asked for by hand.
/// </summary>
public class GamecastBackportMiss
{
    public int GameId { get; set; }
    public Game? Game { get; set; }

    public int SourceId { get; set; }
    public Source? Source { get; set; }

    /// <summary>How many runs have asked for this game and come away without plays.</summary>
    public int Attempts { get; set; }

    public DateTimeOffset LastTriedAt { get; set; }

    /// <summary>
    /// When the game is worth asking for again. Set when the miss is written: a summary with no
    /// plays waits the configured retry, a request that failed a day, doubling with each failure
    /// up to the same ceiling — an outage should not set a whole batch aside for a month.
    /// </summary>
    public DateTimeOffset RetryAt { get; set; }

    /// <summary>Why the last ask came away empty: "no plays", or the error.</summary>
    public string? Reason { get; set; }
}
