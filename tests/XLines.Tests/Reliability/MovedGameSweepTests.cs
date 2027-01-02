using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using XLines.Ingestion.Services.Jobs;
using XLines.Reliability;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace XLines.Tests.Reliability;

/// <summary>
/// An NFL game the league moved to another day while no host was up is found on the day it was
/// played: Bengals at Colts, held for Sunday 27 December 2026 from a book alone and played on the
/// Saturday, which the sweep never asked ESPN about.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class MovedGameSweepTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Listed = new(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Played = new(2026, 12, 26, 21, 30, 0, TimeSpan.Zero);

    /// <summary>A scoreboard that names the game on the Saturday and nothing on any other day.</summary>
    private sealed class SaturdayBoard(string key) : IStatsSource
    {
        public List<DateOnly> Schedules { get; } = [];
        public string Key => key;

        public Task<StatsFetchResult> FetchScheduleAsync(string s, DateOnly d, CancellationToken ct)
        {
            Schedules.Add(d);
            return Task.FromResult(On(d));
        }

        public Task<StatsFetchResult> FetchRosterAsync(string s, CancellationToken ct) => Task.FromResult(On(default));
        public Task<StatsFetchResult> FetchBoxScoresAsync(string s, DateOnly d, CancellationToken ct) => Task.FromResult(On(d));

        private static StatsFetchResult On(DateOnly day) => new(
            day == new DateOnly(2026, 12, 26)
                ? [new CanonicalGame("401873145", "nfl", "Moved Colts", "Moved Bengals", Played, "final", 23, 41)]
                : [],
            [], [], new FetchCost(1));
    }

    [Fact]
    public async Task A_game_moved_to_the_day_before_is_found_there_and_not_stored_twice()
    {
        // A database of its own: the sweep walks every owed day in it.
        var connection = await TestDatabases.FreshAsync(fixture.ConnectionString, "moved");
        await using var db = new XLinesDbContext(new DbContextOptionsBuilder<XLinesDbContext>().UseNpgsql(connection).Options);

        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == "nfl");
        if (sport is null)
            db.Sports.Add(sport = new Sport { Key = "nfl", Name = "NFL" });

        db.Sources.Add(new Source { Key = "moved-espn", Name = "Stub ESPN", Kind = SourceKind.Stats, BaseUrl = "local://" });
        await db.SaveChangesAsync();

        var home = new Team { SportId = sport.Id, Name = "Moved Colts", Abbrev = "MCO" };
        var away = new Team { SportId = sport.Id, Name = "Moved Bengals", Abbrev = "MBE" };
        db.Teams.AddRange(home, away);
        await db.SaveChangesAsync();

        db.Games.Add(new Game
        {
            SportId = sport.Id,
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
            StartsAt = Listed,
            Status = GameStatus.Scheduled,
            SeasonYear = 2026,
            ExternalIds = new Dictionary<string, string> { ["moved-book"] = "book-1" }
        });
        await db.SaveChangesAsync();

        var board = new SaturdayBoard("moved-espn");
        var services = new ServiceCollection();
        services.AddDbContext<XLinesDbContext>(o => o.UseNpgsql(connection));
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new PinnedClock(new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero)));
        services.AddSingleton(Options.Create(new IngestionOptions { Sports = ["nfl"] }));
        services.AddScoped(sp => new BudgetCalculator(sp.GetRequiredService<XLinesDbContext>()));
        services.AddScoped<EntityResolver>();
        services.AddScoped<CreditBudgetGuard>();
        services.AddScoped<StatsIngestionService>();
        services.AddScoped(_ => new SourceRegistry([], [board]));
        services.AddIngestionJobs();
        await using var host = services.BuildServiceProvider();

        var outcome = await host.GetRequiredService<EspnResultsJob>().RunAsync(new JobRun(IngestionJobs.EspnResults), CancellationToken.None);
        Assert.True(outcome.Succeeded);

        var game = await db.Games.AsNoTracking().SingleAsync(g => g.HomeTeamId == home.Id);
        Assert.Equal((Played, GameStatus.Final, 23, 41), (game.StartsAt, game.Status, game.HomeScore, game.AwayScore));
        Assert.Equal("401873145", game.ExternalIds["moved-espn"]);
        Assert.Equal("book-1", game.ExternalIds["moved-book"]);

        // Three days either side of the Sunday, itself and the days not yet come left out.
        Assert.Equal(
            [new(2026, 12, 24), new(2026, 12, 25), new(2026, 12, 26), new(2026, 12, 28), new(2026, 12, 29)],
            board.Schedules);
    }
}
