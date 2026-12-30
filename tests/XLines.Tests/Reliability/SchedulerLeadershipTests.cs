using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace XLines.Tests.Reliability;

/// <summary>
/// One scheduler, enforced by the database (spec 2026-12-09 §3.4), and a window's interest carried
/// to a feed in another process (§2.1): the advisory locks two hosts race for, and the lease rows a
/// host writes for the games its windows hold. On real Postgres, as the locks and the upsert are.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class SchedulerLeadershipTests(PostgresFixture fixture)
{
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset Start
        = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private IServiceScopeFactory Scopes()
    {
        var services = new ServiceCollection();
        services.AddDbContext<XLinesDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    /// <summary>One host's leadership, as the host registers it.</summary>
    private SchedulerLeadership Host(TimeProvider clock)
        => new(Scopes(), clock, NullLogger<SchedulerLeadership>.Instance);

    /// <summary>
    /// Waits until nobody holds any role. Postgres lets a lock go when it has ended the session, a
    /// moment after the client has closed it, so asking at once can still find the lock held.
    /// </summary>
    private async Task NobodyLeadsAsync()
    {
        long[] keys = [.. Enum.GetValues<LeaderRole>().Select(SchedulerLeadership.KeyOf)];
        await using var db = fixture.CreateContext();

        for (var i = 0; i < 200; i++)
        {
            var held = await db.Database.SqlQuery<long>(
                $"""
                SELECT (classid::bigint << 32) | objid::bigint AS "Value" FROM pg_locks
                WHERE locktype = 'advisory' AND granted AND ((classid::bigint << 32) | objid::bigint) = ANY ({keys})
                """).ToListAsync();

            if (held.Count == 0)
                return;

            await Task.Delay(25);
        }

        Assert.Fail("A leadership lock was still held after five seconds.");
    }

    [Fact]
    public async Task The_first_host_to_ask_leads_and_a_second_stands_by_until_it_stops()
    {
        await NobodyLeadsAsync();
        var clock = new ManualClock(Start);
        await using var first = Host(clock);
        await using var second = Host(clock);

        Assert.True(await first.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
        Assert.False(await second.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));

        // The leader keeps it, checking its session once a Recheck.
        clock.Now += SchedulerLeadership.Recheck;
        Assert.True(await first.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
        Assert.False(await second.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));

        // The leader stops: its session closes and the lock goes with it.
        await first.DisposeAsync();
        await NobodyLeadsAsync();

        // Standing by asks no more often than a Recheck, then takes over.
        clock.Now += SchedulerLeadership.Recheck / 2;
        Assert.False(await second.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
        clock.Now += SchedulerLeadership.Recheck / 2;
        Assert.True(await second.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
    }

    [Fact]
    public async Task Each_role_is_its_own_lock()
    {
        await NobodyLeadsAsync();
        var clock = new ManualClock(Start);
        await using var desk = Host(clock);
        await using var worker = Host(clock);

        Assert.True(await desk.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
        Assert.True(await worker.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));

        Assert.False(await desk.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));
        Assert.False(await worker.LeadsAsync(LeaderRole.Scheduler, CancellationToken.None));
    }

    [Fact]
    public async Task A_leader_whose_session_is_killed_loses_the_lead_and_takes_it_again_on_a_new_one()
    {
        await NobodyLeadsAsync();
        var clock = new ManualClock(Start);
        await using var host = Host(clock);
        Assert.True(await host.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));

        // The database drops the session, as a restart does.
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = 'xlines-leadership'");
        }

        await NobodyLeadsAsync();

        clock.Now += SchedulerLeadership.Recheck;
        Assert.True(await host.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));

        // On the new session: a second host still cannot take it.
        await using var other = Host(clock);
        Assert.False(await other.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));
    }

    private async Task<int> GameAsync()
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var sport = new Sport { Key = $"gil-{suffix}", Name = "TEST" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();

        var home = new Team { SportId = sport.Id, Name = $"Home {suffix}", Abbrev = "HOM" };
        var away = new Team { SportId = sport.Id, Name = $"Away {suffix}", Abbrev = "AWY" };
        db.Teams.AddRange(home, away);
        await db.SaveChangesAsync();

        var game = new Game
        {
            SportId = sport.Id,
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
            StartsAt = Start.AddHours(-1),
            Status = GameStatus.Live,
            SeasonYear = Start.Year
        };

        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game.Id;
    }

    private async Task<DateTimeOffset?> LeaseAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return (await db.GamecastInterests.SingleOrDefaultAsync(i => i.GameId == gameId && i.Holder == GamecastLeases.Holder))?.Until;
    }

    [Fact]
    public async Task A_watch_on_a_host_without_the_feed_is_a_lease_row_renewed_at_the_lease_cadence_and_taken_back()
    {
        var gameId = await GameAsync();
        var clock = new ManualClock(Start);
        var lanes = new GamecastLanes();
        var leases = new GamecastLeases(lanes, Scopes(), clock, NullLogger<GamecastLeases>.Instance);

        lanes.Watch(gameId, clock.Now);
        await leases.PublishAsync(gameId, CancellationToken.None);
        Assert.Equal(Start + GamecastLanes.Lease, await LeaseAsync(gameId));

        // A renewal five seconds on moves the lease in memory and writes nothing.
        clock.Now += TimeSpan.FromSeconds(5);
        lanes.Renew(gameId, clock.Now);
        await leases.PublishAsync(gameId, CancellationToken.None);
        Assert.Equal(Start + GamecastLanes.Lease, await LeaseAsync(gameId));

        // A renewal a third of the lease on is written.
        clock.Now = Start + GamecastLeases.Rewrite;
        lanes.Renew(gameId, clock.Now);
        await leases.PublishAsync(gameId, CancellationToken.None);
        Assert.Equal(clock.Now + GamecastLanes.Lease, await LeaseAsync(gameId));

        // The last window lets go: the row goes.
        lanes.Unwatch(gameId);
        await leases.PublishAsync(gameId, CancellationToken.None);
        Assert.Null(await LeaseAsync(gameId));
    }

    [Fact]
    public async Task A_watch_on_the_host_whose_feed_leads_writes_no_row()
    {
        var gameId = await GameAsync();
        var clock = new ManualClock(Start);
        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var leases = new GamecastLeases(lanes, Scopes(), clock, NullLogger<GamecastLeases>.Instance);

        lanes.Watch(gameId, clock.Now);
        await leases.PublishAsync(gameId, CancellationToken.None);

        Assert.Null(await LeaseAsync(gameId));
        Assert.Contains(gameId, lanes.Watched(clock.Now));
    }

    [Fact]
    public async Task The_leases_host_writes_from_the_lanes_change_without_being_driven()
    {
        var gameId = await GameAsync();
        var lanes = new GamecastLanes();
        var leases = new GamecastLeases(lanes, Scopes(), TimeProvider.System, NullLogger<GamecastLeases>.Instance);
        await leases.StartAsync(CancellationToken.None);

        try
        {
            lanes.Watch(gameId, DateTimeOffset.UtcNow);

            var deadline = DateTime.UtcNow.AddSeconds(10);

            while (await LeaseAsync(gameId) is null && DateTime.UtcNow < deadline)
                await Task.Delay(25);

            Assert.NotNull(await LeaseAsync(gameId));
        }
        finally
        {
            await leases.StopAsync(CancellationToken.None);
        }

        // Stopping takes this host's rows back.
        Assert.Null(await LeaseAsync(gameId));
    }
}
