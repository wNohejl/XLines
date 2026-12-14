using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace XLines.Ingestion.Services;

/// <summary>What one write did: the rows it added and the rows it changed, plays and drives apart.</summary>
public sealed record GamecastWriteResult(int PlaysInserted, int PlaysUpdated, int DrivesInserted, int DrivesUpdated)
{
    /// <summary>Whether the write saved anything — and so raised a <c>plays:{id}</c> notice.</summary>
    public bool Changed => PlaysInserted + PlaysUpdated + DrivesInserted + DrivesUpdated > 0;

    /// <summary>
    /// The provider's own stamp of the newest play this write added (its <c>wallclock</c>), when one
    /// was added and stamped: what the feed measures a play's delay from.
    /// </summary>
    public DateTimeOffset? NewestInserted { get; init; }
}

/// <summary>
/// Upserts one game's play-by-play into the play store (spec §6.2), a poll at a time.
///
/// <para>
/// The feed hands over the whole gamecast every fifteen seconds while a game is on, and almost
/// all of it is what the last poll already wrote. So the writer compares before it assigns —
/// a property moves only when its value differs, <see cref="PlayerGameStat"/>'s pattern and
/// <see cref="EntityResolver"/>'s live state's — and a poll that saw nothing new leaves every row
/// unmodified and saves nothing. The stored rows are read untracked and only a row that moved is
/// handed back to the context, with just its moved columns marked: a game's few hundred plays are
/// compared every poll, never snapshotted and scanned again at the save. That matters beyond the write: a save is what raises
/// <c>plays:{GameId}</c>, and the Gamecast window reloads on it. One save per call, so one
/// notice per poll however many plays it carried.
/// </para>
///
/// <para>
/// ESPN rewrites plays after the fact — a review, a stat correction — and stamps them
/// <c>modified</c>; those update in place, by the provider's id. Nothing is ever deleted: a play
/// the payload stops listing still happened, and the store keeps the season (spec §6.2).
/// </para>
///
/// <para>
/// What is read back must compare equal to what is written, or every poll would call every row
/// changed: probabilities are rounded to the four places the column keeps, times are taken to UTC
/// and to the microsecond Postgres holds, and the two situation columns are compared as json —
/// Postgres hands jsonb back re-spaced and with its keys reordered.
/// </para>
///
/// <para>
/// The short strings — a play's type and clock, a drive's result and clocks, the provider's ids —
/// are cut to their columns before they are compared, at the lengths the context maps them with,
/// read from the model so the two cannot drift. One over-long value from ESPN would otherwise fail
/// every save for the game, and an uncut value would never compare equal to its stored cut.
/// </para>
/// </summary>
public class GamecastWriter(XLinesDbContext db, TimeProvider clock)
{
    /// <summary>The places <c>numeric(6,4)</c> keeps.</summary>
    private const int ProbabilityPlaces = 4;

    private static readonly JsonSerializerOptions SituationJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Writes <paramref name="gamecast"/> for the known game <paramref name="gameId"/> under the
    /// registered source <paramref name="sourceKey"/>, and says what moved.
    /// </summary>
    /// <exception cref="InvalidOperationException">The source is not registered, or the game does not exist.</exception>
    /// <remarks>Virtual so a test can count the feed's writes and fail one, and see which it skipped.</remarks>
    public virtual async Task<GamecastWriteResult> WriteAsync(
        int gameId, string sourceKey, CanonicalGamecast gamecast, CancellationToken ct)
    {
        var source = await RunRecord.SourceRowAsync(db, sourceKey, ct);

        var game = await db.Games.AsNoTracking()
            .Where(g => g.Id == gameId)
            .Select(g => new { g.HomeTeamId, g.AwayTeamId })
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Game {gameId} does not exist.");

        var sides = await SidesAsync(game.HomeTeamId, game.AwayTeamId, sourceKey, ct);
        int? Side(string? sourceTeamId) => sourceTeamId is not null && sides.TryGetValue(sourceTeamId, out var id) ? id : null;

        var now = clock.GetUtcNow();
        var columns = Columns.Of(db.Model);
        var (drivesInserted, drivesUpdated) = await WriteDrivesAsync(gameId, source.Id, gamecast.Drives, Side, columns, now, ct);

        // A play names its drive by the provider's id; the store links it by the drive's sequence.
        var driveSeq = gamecast.Drives
            .GroupBy(d => ColumnText.Fit(d.SourceDriveId, columns.DriveId)!)
            .ToDictionary(g => g.Key, g => g.Last().Sequence);

        var (playsInserted, playsUpdated, newest) = await WritePlaysAsync(gameId, source.Id, gamecast.Plays, driveSeq, Side, columns, now, ct);

        var result = new GamecastWriteResult(playsInserted, playsUpdated, drivesInserted, drivesUpdated) { NewestInserted = newest };

        if (result.Changed)
        {
            await db.SaveChangesAsync(ct);

            // Let go of what this write tracked: the next write on this context reads the rows
            // untracked again, and attaching a second instance of a row still held here would throw.
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is GamePlay or GameDrive).ToList())
                entry.State = EntityState.Detached;
        }

        return result;
    }

    /// <summary>
    /// Our team for each ESPN team id — this game's home and away, by the id the provider gave
    /// each when they were resolved. Never a lookup across the league and never a new team: a
    /// play naming neither side reads as no one (as <see cref="EntityResolver"/>'s possession does).
    /// </summary>
    private async Task<Dictionary<string, int>> SidesAsync(int homeTeamId, int awayTeamId, string sourceKey, CancellationToken ct)
    {
        var teams = await db.Teams.AsNoTracking()
            .Where(t => t.Id == homeTeamId || t.Id == awayTeamId)
            .ToListAsync(ct);

        var sides = new Dictionary<string, int>();

        foreach (var team in teams)
        {
            if (team.ExternalIds.TryGetValue(sourceKey, out var id))
                sides.TryAdd(id, team.Id);
        }

        return sides;
    }

    private async Task<(int Inserted, int Updated)> WriteDrivesAsync(
        int gameId, int sourceId, IReadOnlyList<CanonicalDrive> drives, Func<string?, int?> side,
        Columns columns, DateTimeOffset now, CancellationToken ct)
    {
        var stored = await db.GameDrives.AsNoTracking()
            .Where(d => d.GameId == gameId && d.SourceId == sourceId)
            .ToDictionaryAsync(d => d.SourceDriveId, ct);

        var inserted = 0;
        var updated = 0;

        // The last word on a drive the payload lists twice is its later listing. The drive that
        // was current last poll is listed again as a previous one, and its flag moves with it.
        foreach (var listed in drives.GroupBy(d => ColumnText.Fit(d.SourceDriveId, columns.DriveId)!))
        {
            var (id, drive) = (listed.Key, listed.Last());

            if (!stored.TryGetValue(id, out var row))
            {
                row = new GameDrive { GameId = gameId, SourceId = sourceId, SourceDriveId = id };
                Apply(row, drive, side, columns);
                row.UpdatedAt = now;
                db.GameDrives.Add(row);
                inserted++;
            }
            else if (Apply(row, drive, side, columns) is { Count: > 0 } moved)
            {
                row.UpdatedAt = now;
                Track(row, moved);
                updated++;
            }
        }

        return (inserted, updated);
    }

    private async Task<(int Inserted, int Updated, DateTimeOffset? Newest)> WritePlaysAsync(
        int gameId, int sourceId, IReadOnlyList<CanonicalPlay> plays, IReadOnlyDictionary<string, int> driveSeq,
        Func<string?, int?> side, Columns columns, DateTimeOffset now, CancellationToken ct)
    {
        var stored = await db.GamePlays.AsNoTracking()
            .Where(p => p.GameId == gameId && p.SourceId == sourceId)
            .ToDictionaryAsync(p => p.SourcePlayId, ct);

        var inserted = 0;
        var updated = 0;
        DateTimeOffset? newest = null;

        foreach (var listed in plays.GroupBy(p => ColumnText.Fit(p.SourcePlayId, columns.PlayId)!))
        {
            var (id, play) = (listed.Key, listed.Last());
            int? drive = ColumnText.Fit(play.SourceDriveId, columns.DriveId) is { } driveId && driveSeq.TryGetValue(driveId, out var seq)
                ? seq
                : null;

            if (!stored.TryGetValue(id, out var row))
            {
                row = new GamePlay { GameId = gameId, SourceId = sourceId, SourcePlayId = id };
                Apply(row, play, drive, side, columns);
                row.UpdatedAt = now;
                db.GamePlays.Add(row);
                inserted++;

                if (play.Wallclock is { } at && (newest is null || at > newest))
                    newest = at;
            }
            else if (Apply(row, play, drive, side, columns) is { Count: > 0 } moved)
            {
                row.UpdatedAt = now;
                Track(row, moved);
                updated++;
            }
        }

        return (inserted, updated, newest);
    }

    /// <summary>
    /// Adds the plays the store does not hold yet, and touches none it does: the core API's play,
    /// read ahead of the summary (<c>GamecastFeed</c>'s core lead).
    ///
    /// <para>
    /// The precedence is the summary's. A play's row is the summary's to write in full, every field
    /// and every later correction, by <see cref="WriteAsync"/>; a play from here only ever opens a
    /// row, so it can never write over what the summary said, however stale the core document it
    /// came from. Once the summary lists the play its upsert sets the drive, the win probability, the
    /// modified stamp and any word ESPN changed, and the row is the summary's like any other.
    /// </para>
    ///
    /// <para>
    /// A football play names its drive by the provider's id; it is filed under that drive when the
    /// store holds it — the drive in progress, almost always — and under none when the drive is new,
    /// until the summary brings it. One save, so one <c>plays:{id}</c> notice, and none at all when
    /// every play was already held.
    /// </para>
    /// </summary>
    public virtual async Task<GamecastWriteResult> WriteNewPlaysAsync(
        int gameId, string sourceKey, IReadOnlyList<CanonicalPlay> plays, CancellationToken ct)
    {
        if (plays.Count == 0)
            return new GamecastWriteResult(0, 0, 0, 0);

        var source = await RunRecord.SourceRowAsync(db, sourceKey, ct);
        var columns = Columns.Of(db.Model);

        var ids = plays.Select(p => ColumnText.Fit(p.SourcePlayId, columns.PlayId)!).Distinct().ToList();
        var held = await db.GamePlays.AsNoTracking()
            .Where(p => p.GameId == gameId && p.SourceId == source.Id && ids.Contains(p.SourcePlayId))
            .Select(p => p.SourcePlayId)
            .ToListAsync(ct);

        var fresh = plays
            .GroupBy(p => ColumnText.Fit(p.SourcePlayId, columns.PlayId)!)
            .Where(g => !held.Contains(g.Key))
            .Select(g => (Id: g.Key, Play: g.Last()))
            .ToList();

        if (fresh.Count == 0)
            return new GamecastWriteResult(0, 0, 0, 0);

        var game = await db.Games.AsNoTracking()
            .Where(g => g.Id == gameId)
            .Select(g => new { g.HomeTeamId, g.AwayTeamId })
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Game {gameId} does not exist.");

        var sides = await SidesAsync(game.HomeTeamId, game.AwayTeamId, sourceKey, ct);
        int? Side(string? sourceTeamId) => sourceTeamId is not null && sides.TryGetValue(sourceTeamId, out var id) ? id : null;

        var driveIds = fresh.Select(f => ColumnText.Fit(f.Play.SourceDriveId, columns.DriveId)).OfType<string>().Distinct().ToList();
        var drives = driveIds.Count == 0
            ? new Dictionary<string, int>()
            : await db.GameDrives.AsNoTracking()
                .Where(d => d.GameId == gameId && d.SourceId == source.Id && driveIds.Contains(d.SourceDriveId))
                .ToDictionaryAsync(d => d.SourceDriveId, d => d.Sequence, ct);

        var now = clock.GetUtcNow();
        DateTimeOffset? newest = null;

        foreach (var (id, play) in fresh)
        {
            int? drive = ColumnText.Fit(play.SourceDriveId, columns.DriveId) is { } driveId && drives.TryGetValue(driveId, out var seq)
                ? seq
                : null;

            var row = new GamePlay { GameId = gameId, SourceId = source.Id, SourcePlayId = id };
            Apply(row, play, drive, Side, columns);
            row.UpdatedAt = now;
            db.GamePlays.Add(row);

            if (play.Wallclock is { } at && (newest is null || at > newest))
                newest = at;
        }

        await db.SaveChangesAsync(ct);

        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is GamePlay).ToList())
            entry.State = EntityState.Detached;

        return new GamecastWriteResult(fresh.Count, 0, 0, 0) { NewestInserted = newest };
    }

    /// <summary>
    /// Hands a stored row that moved back to the context with just the columns that moved, and its
    /// stamp, marked modified — the update a tracked read's change detection would have issued,
    /// without tracking, snapshotting and scanning every play the game holds to find it.
    /// </summary>
    private void Track<TRow>(TRow row, IReadOnlyList<string> moved) where TRow : class
    {
        var entry = db.Attach(row);

        foreach (var property in moved)
            entry.Property(property).IsModified = true;

        entry.Property(nameof(GamePlay.UpdatedAt)).IsModified = true;
    }

    /// <summary>Copies the drive onto the row, change-only, and names the properties that moved.</summary>
    private static IReadOnlyList<string> Apply(GameDrive row, CanonicalDrive drive, Func<string?, int?> side, Columns columns)
    {
        var moved = new Changes();

        moved.Set(row.Sequence, drive.Sequence, v => row.Sequence = v);
        moved.Set(row.TeamId, side(drive.SourceTeamId), v => row.TeamId = v);
        moved.Set(row.Description, drive.Description, v => row.Description = v);
        moved.Set(row.Result, ColumnText.Fit(drive.Result, columns.DriveResult), v => row.Result = v);
        moved.Set(row.Yards, drive.Yards, v => row.Yards = v);
        moved.Set(row.OffensivePlays, drive.OffensivePlays, v => row.OffensivePlays = v);
        moved.Set(row.TimeElapsed, ColumnText.Fit(drive.TimeElapsed, columns.TimeElapsed), v => row.TimeElapsed = v);
        moved.Set(row.IsScore, drive.IsScore, v => row.IsScore = v);
        moved.Set(row.IsCurrent, drive.IsCurrent, v => row.IsCurrent = v);
        moved.Set(row.StartPeriod, drive.StartPeriod, v => row.StartPeriod = v);
        moved.Set(row.StartClock, ColumnText.Fit(drive.StartClock, columns.StartClock), v => row.StartClock = v);
        moved.Set(row.StartYardLine, drive.StartYardLine, v => row.StartYardLine = v);
        moved.Set(row.EndPeriod, drive.EndPeriod, v => row.EndPeriod = v);
        moved.Set(row.EndClock, ColumnText.Fit(drive.EndClock, columns.EndClock), v => row.EndClock = v);
        moved.Set(row.EndYardLine, drive.EndYardLine, v => row.EndYardLine = v);

        return moved.Names;
    }

    /// <summary>Copies the play onto the row, change-only, and names the properties that moved.</summary>
    private static IReadOnlyList<string> Apply(GamePlay row, CanonicalPlay play, int? driveSeq, Func<string?, int?> side, Columns columns)
    {
        var moved = new Changes();

        moved.Set(row.Sequence, play.Sequence, v => row.Sequence = v);
        moved.Set(row.DriveSeq, driveSeq, v => row.DriveSeq = v);
        moved.Set(row.Period, play.Period, v => row.Period = v);
        moved.Set(row.Clock, ColumnText.Fit(play.Clock, columns.Clock), v => row.Clock = v);
        moved.Set(row.ClockSeconds, play.ClockSeconds, v => row.ClockSeconds = v);
        moved.Set(row.TypeId, ColumnText.Fit(play.TypeId, columns.TypeId), v => row.TypeId = v);
        moved.Set(row.Type, ColumnText.Fit(play.Type, columns.Type), v => row.Type = v);
        moved.Set(row.Text, play.Text, v => row.Text = v);
        moved.Set(row.HomeScore, play.HomeScore, v => row.HomeScore = v);
        moved.Set(row.AwayScore, play.AwayScore, v => row.AwayScore = v);
        moved.Set(row.IsScoring, play.IsScoring, v => row.IsScoring = v);
        moved.Set(row.IsTurnover, play.IsTurnover, v => row.IsTurnover = v);
        moved.Set(row.IsPenalty, play.IsPenalty, v => row.IsPenalty = v);
        moved.Set(row.Yardage, play.Yardage, v => row.Yardage = v);
        moved.Set(row.YardsAfterCatch, play.YardsAfterCatch, v => row.YardsAfterCatch = v);
        moved.Set(row.CoordX, play.CoordX, v => row.CoordX = v);
        moved.Set(row.CoordY, play.CoordY, v => row.CoordY = v);
        moved.Set(row.ScoreValue, play.ScoreValue, v => row.ScoreValue = v);
        moved.Set(row.PointsAttempted, play.PointsAttempted, v => row.PointsAttempted = v);
        moved.Set(row.IsShot, play.IsShot, v => row.IsShot = v);
        moved.Set(row.SourceAthleteId, ColumnText.Fit(play.SourceAthleteId, columns.AthleteId), v => row.SourceAthleteId = v);
        moved.Set(row.AssistAthleteId, ColumnText.Fit(play.AssistAthleteId, columns.AthleteId), v => row.AssistAthleteId = v);
        moved.Set(row.TeamId, side(play.SourceTeamId), v => row.TeamId = v);
        moved.SetJson(row.StartSituation, Situation(play.Start, side), v => row.StartSituation = v);
        moved.SetJson(row.EndSituation, Situation(play.End, side), v => row.EndSituation = v);
        moved.Set(row.HomeWinPct, Probability(play.HomeWinPct), v => row.HomeWinPct = v);
        moved.Set(row.SpreadCoverPctHome, Probability(play.SpreadCoverPctHome), v => row.SpreadCoverPctHome = v);
        moved.Set(row.TotalOverPct, Probability(play.TotalOverPct), v => row.TotalOverPct = v);
        moved.Set(row.Wallclock, Instant(play.Wallclock), v => row.Wallclock = v);
        moved.Set(row.Modified, Instant(play.Modified), v => row.Modified = v);

        return moved.Names;
    }

    /// <summary>
    /// The situation column's json, or null when the provider sent none. The side with the ball is
    /// written as our team id — the provider's means nothing to a reader of this table.
    /// </summary>
    private static string? Situation(CanonicalPlaySituation? situation, Func<string?, int?> side)
        => situation is null
            ? null
            : JsonSerializer.Serialize(new
            {
                situation.Down,
                situation.Distance,
                situation.YardLine,
                situation.YardsToEndzone,
                situation.DownDistanceText,
                situation.PossessionText,
                TeamId = side(situation.SourceTeamId)
            }, SituationJson);

    /// <summary>
    /// The lengths the context maps the short strings with, read from its model: the one place
    /// they are stated is the context's configuration, and the writer cuts to whatever it says.
    /// </summary>
    private sealed record Columns(
        int PlayId, int Clock, int TypeId, int Type, int AthleteId,
        int DriveId, int DriveResult, int TimeElapsed, int StartClock, int EndClock)
    {
        private static readonly ConditionalWeakTable<IModel, Columns> Known = new();

        public static Columns Of(IModel model) => Known.GetValue(model, Read);

        private static Columns Read(IModel model)
        {
            var play = model.FindEntityType(typeof(GamePlay))!;
            var drive = model.FindEntityType(typeof(GameDrive))!;

            return new Columns(
                Length(play, nameof(GamePlay.SourcePlayId)),
                Length(play, nameof(GamePlay.Clock)),
                Length(play, nameof(GamePlay.TypeId)),
                Length(play, nameof(GamePlay.Type)),
                Length(play, nameof(GamePlay.SourceAthleteId)),
                Length(drive, nameof(GameDrive.SourceDriveId)),
                Length(drive, nameof(GameDrive.Result)),
                Length(drive, nameof(GameDrive.TimeElapsed)),
                Length(drive, nameof(GameDrive.StartClock)),
                Length(drive, nameof(GameDrive.EndClock)));
        }

        private static int Length(IEntityType entity, string property)
            => entity.FindProperty(property)?.GetMaxLength() ?? int.MaxValue;
    }

    /// <summary>A probability as the column will hold it, so the next poll's compares equal.</summary>
    private static decimal? Probability(decimal? value)
        => value is { } v ? Math.Round(v, ProbabilityPlaces, MidpointRounding.AwayFromZero) : null;

    /// <summary>An instant as Postgres will hand it back: UTC (Npgsql writes no other offset), to the microsecond.</summary>
    private static DateTimeOffset? Instant(DateTimeOffset? value)
    {
        if (value is not { } v)
            return null;

        var utc = v.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
    }

    /// <summary>
    /// Assigns a value only when it differs, and remembers which properties did — named from the
    /// expression the caller compared (<c>row.Text</c> is <c>Text</c>), so the list cannot drift
    /// from the assignments.
    /// </summary>
    private sealed class Changes
    {
        private readonly List<string> names = [];

        public IReadOnlyList<string> Names => names;

        public void Set<T>(T current, T value, Action<T> assign, [CallerArgumentExpression(nameof(current))] string property = "")
        {
            if (EqualityComparer<T>.Default.Equals(current, value))
                return;

            assign(value);
            names.Add(Name(property));
        }

        public void SetJson(string? current, string? value, Action<string?> assign, [CallerArgumentExpression(nameof(current))] string property = "")
        {
            if (SameJson(current, value))
                return;

            assign(value);
            names.Add(Name(property));
        }

        /// <summary>The property an expression like <c>row.Text</c> names.</summary>
        private static string Name(string expression) => expression[(expression.LastIndexOf('.') + 1)..];

        /// <summary>Whether two jsonb values say the same thing, whatever their spacing and key order.</summary>
        private static bool SameJson(string? a, string? b)
        {
            if (a is null || b is null)
                return a == b;

            if (a == b)
                return true;

            try
            {
                return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
