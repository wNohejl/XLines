using System.Threading.Channels;
using XLines.Data;
using XLines.Data.Gamecast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace XLines.Ingestion.Services;

/// <summary>
/// Carries this host's watch interest to the gamecast feed in another process (spec 2026-12-09
/// §2.1), as one <see cref="GamecastInterest"/> row per game a window here has open.
///
/// <para>
/// It hears every change to <see cref="GamecastLanes"/> and writes, off the window's thread, what
/// the lanes hold for that game at the moment it writes: a lease running out at the lanes' own
/// time, or no row once the last window here let go. The window's <c>Watch</c> and <c>Renew</c>
/// stay the in-memory calls they were, so they cost a circuit nothing.
/// </para>
///
/// <para>
/// Quiet by design. While the feed runs in this process and leads (<see cref="GamecastLanes.FeedHere"/>)
/// it writes nothing — the feed reads the lanes — save to take back a row it wrote before. A lease
/// is written again only when it has moved a third of <see cref="GamecastLanes.Lease"/> since the
/// last write, so however often a window renews, a row moves at the lease's cadence and never on
/// a five-second beat. The writes are raw SQL, so the change notice never hears them and no
/// window wakes for them. When the host stops it takes back its rows; a host that dies leaves
/// leases that run out on their own, and the feed sweeps them (<see cref="SweepAsync"/>).
/// </para>
///
/// <para>
/// A failed write is logged at Debug and left: the window's next renewal writes again, and the
/// worst a missed write costs is a watched game read at the unwatched pace for a renewal's gap.
/// </para>
/// </summary>
public sealed class GamecastLeases : BackgroundService
{
    private readonly GamecastLanes _lanes;
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<GamecastLeases> _logger;

    private readonly Channel<int> _changed = Channel.CreateUnbounded<int>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>The lease each game's row was last written with, by this host. Read and written by the loop alone.</summary>
    private readonly Dictionary<int, DateTimeOffset> _written = [];

    public GamecastLeases(GamecastLanes lanes, IServiceScopeFactory scopes, TimeProvider clock, ILogger<GamecastLeases> logger)
    {
        _lanes = lanes;
        _scopes = scopes;
        _clock = clock;
        _logger = logger;

        lanes.InterestChanged += gameId => _changed.Writer.TryWrite(gameId);
    }

    /// <summary>
    /// This host, as its rows name it: the machine, the process and a token drawn at start, so a
    /// restarted process on the same machine never mistakes the last one's rows for its own.
    /// </summary>
    public static string Holder { get; } = Fit($"{Environment.MachineName}/{Environment.ProcessId}/{Guid.NewGuid():N}"[..^24]);

    /// <summary>How far a lease must have moved since its last write to be written again.</summary>
    internal static TimeSpan Rewrite => GamecastLanes.Lease / 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var gameId in _changed.Reader.ReadAllAsync(stoppingToken))
                await PublishAsync(gameId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        if (_written.Count == 0)
            return;

        // Taken back on the way out, so the feed stops reading these games fast at once rather
        // than when the leases run out.
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
            await db.GamecastInterests.Where(i => i.Holder == Holder).ExecuteDeleteAsync(cancellationToken);
            _written.Clear();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Gamecast leases of {Holder} not taken back; they run out on their own", Holder);
        }
    }

    /// <summary>
    /// Writes the game's lease as the lanes hold it now: upserted when held and due a write,
    /// deleted when let go. Public so a test can drive it without the host.
    /// </summary>
    public async Task PublishAsync(int gameId, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var until = _lanes.UntilOf(gameId, now);
        var written = _written.TryGetValue(gameId, out var last) ? last : (DateTimeOffset?)null;

        try
        {
            if (until is not { } lease)
            {
                if (written is null)
                    return;

                await using var scope = _scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
                await db.GamecastInterests.Where(i => i.GameId == gameId && i.Holder == Holder).ExecuteDeleteAsync(ct);
                _written.Remove(gameId);
                return;
            }

            // The feed here reads the lanes; a row is written only to keep one already out there true.
            if (written is null && _lanes.FeedHere)
                return;

            if (written is { } previous && lease - previous < Rewrite)
                return;

            await using (var scope = _scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                     INSERT INTO "GamecastInterests" ("GameId", "Holder", "Until") VALUES ({gameId}, {Holder}, {lease})
                     ON CONFLICT ("GameId", "Holder") DO UPDATE SET "Until" = EXCLUDED."Until"
                     """, ct);
            }

            _written[gameId] = lease;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A game deleted under the window, the database restarting: the next renewal writes again.
            _logger.LogDebug(ex, "Gamecast lease for game {GameId} not written; the next renewal tries again", gameId);
        }
    }

    /// <summary>
    /// The games another host holds a live lease on, as the feed reads them: a query, to be folded
    /// into the feed's own in-play query rather than run apart.
    /// </summary>
    public static IQueryable<int> Leased(XLinesDbContext db, DateTimeOffset now)
        => db.GamecastInterests.Where(i => i.Until > now).Select(i => i.GameId);

    /// <summary>Deletes every lease that has run out: the rows of a host that died without taking them back.</summary>
    public static Task<int> SweepAsync(XLinesDbContext db, DateTimeOffset now, CancellationToken ct)
        => db.GamecastInterests.Where(i => i.Until <= now).ExecuteDeleteAsync(ct);

    private static string Fit(string holder)
        => holder.Length <= GamecastInterest.HolderLength ? holder : holder[^GamecastInterest.HolderLength..];
}
