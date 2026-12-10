using XLines.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace XLines.Ingestion.Services;

/// <summary>What a host may lead: each is one advisory lock, so one host can lead both or one apiece.</summary>
public enum LeaderRole
{
    /// <summary>The unattended schedule (<see cref="IngestionScheduler"/>): the passes that poll and spend.</summary>
    Scheduler,

    /// <summary>The play-by-play feed (<see cref="GamecastFeed"/>).</summary>
    GamecastFeed
}

/// <summary>
/// One scheduler, enforced by the database rather than by configuration alone (spec 2026-12-09
/// §3.4): a host polls and spends only while it holds the role's Postgres advisory lock.
///
/// <para>
/// <c>SchedulerPlacement</c> still decides whether a host may schedule at all; this decides which
/// of the hosts that may actually does. Two hosts that both came up with the schedule — a second
/// desk left with <c>Ingestion:HostScheduler</c> on, a Worker started beside a desk that schedules
/// for itself — would otherwise each poll ESPN and each buy the same lines. The first to ask takes
/// the lock (<c>pg_try_advisory_lock</c>) and leads; the other stands by, says so once in one line,
/// and asks again on its own ticks, so it takes over when the leader stops.
/// </para>
///
/// <para>
/// A session lock, held on a connection of its own, unpooled, for the host's life: closing it — the
/// host stopping, the process dying, the database restarting — lets the lock go, and Postgres never
/// leaves it held for a connection that is gone. A leader checks its connection every
/// <see cref="Recheck"/>; if it has gone, the lead is lost, said once, and asked for again on a new
/// connection. A host standing by asks no more often than that either.
/// </para>
/// </summary>
public sealed class SchedulerLeadership(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<SchedulerLeadership> logger) : IAsyncDisposable
{
    /// <summary>How often a leader checks its connection, and a host standing by asks again.</summary>
    public static readonly TimeSpan Recheck = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<LeaderRole> _held = [];
    private readonly HashSet<LeaderRole> _standingBy = [];
    private readonly Dictionary<LeaderRole, DateTimeOffset> _askedAt = [];
    private NpgsqlConnection? _connection;
    private DateTimeOffset _checkedAt;

    /// <summary>
    /// The advisory lock's key for a role: "XLINES" in its high bytes and the role below, so it
    /// cannot meet another application's key in a shared database by chance.
    /// </summary>
    public static long KeyOf(LeaderRole role) => 0x584C_494E_4553_0000L + (long)role + 1;

    /// <summary>Whether this host leads <paramref name="role"/> now, taking the lead if nobody holds it.</summary>
    public async Task<bool> LeadsAsync(LeaderRole role, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);

        try
        {
            var now = clock.GetUtcNow();

            if (_held.Contains(role))
            {
                if (now - _checkedAt < Recheck)
                    return true;

                if (await AliveAsync(ct))
                {
                    _checkedAt = now;
                    return true;
                }

                logger.LogWarning("Leadership of the {Roles} lost with its database session; asking for it again",
                    string.Join(" and ", _held));
                await DropAsync();
            }

            if (_askedAt.TryGetValue(role, out var asked) && now - asked < Recheck)
                return false;

            _askedAt[role] = now;
            var connection = await ConnectionAsync(ct);

            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", KeyOf(role));

            if (await command.ExecuteScalarAsync(ct) is true)
            {
                _held.Add(role);
                _checkedAt = now;

                if (_standingBy.Remove(role))
                    logger.LogInformation("{Role}: this host leads now (advisory lock {Key})", role, KeyOf(role));

                return true;
            }

            if (_standingBy.Add(role))
            {
                logger.LogInformation(
                    "{Role}: another host leads (advisory lock {Key} is held); this one stands by and takes over when it stops",
                    role, KeyOf(role));
            }

            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The database restarting, say: nobody leads from here until it answers again.
            if (_standingBy.Add(role))
                logger.LogWarning(ex, "{Role}: could not ask the database for the lead; standing by", role);

            await DropAsync();
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Whether the session holding the locks still answers.</summary>
    private async Task<bool> AliveAsync(CancellationToken ct)
    {
        if (_connection is not { State: System.Data.ConnectionState.Open } connection)
            return false;

        try
        {
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            return false;
        }
    }

    private async Task<NpgsqlConnection> ConnectionAsync(CancellationToken ct)
    {
        if (_connection is { State: System.Data.ConnectionState.Open } open)
            return open;

        await DropAsync();

        string configured;

        await using (var scope = scopes.CreateAsyncScope())
        {
            configured = scope.ServiceProvider.GetRequiredService<XLinesDbContext>().Database.GetConnectionString()
                         ?? throw new InvalidOperationException("The database context has no connection string.");
        }

        // Unpooled: a pooled connection returned to the pool would carry the session, and the lock, with it.
        var builder = new NpgsqlConnectionStringBuilder(configured)
        {
            Pooling = false,
            KeepAlive = 30,
            ApplicationName = "xlines-leadership"
        };

        var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        _connection = connection;
        return connection;
    }

    /// <summary>Closes the session, and with it every lock it held.</summary>
    private async Task DropAsync()
    {
        _held.Clear();

        if (_connection is { } connection)
        {
            _connection = null;

            try
            {
                await connection.DisposeAsync();
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
            {
                logger.LogDebug(ex, "Leadership connection did not close cleanly");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();

        try
        {
            await DropAsync();
        }
        finally
        {
            _gate.Release();
        }
    }
}
