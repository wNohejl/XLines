using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using XLines.Reliability;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace XLines.Tests.Reliability;

/// <summary>
/// A book that calls a club by another name than ESPN prices the game already held. On
/// 31 December 2026 The Odds API's "Los Angeles Clippers" became a second club beside "LA Clippers",
/// and a second Clippers at Cavaliers stayed scheduled after the first was final.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class BookClubNameTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_club_the_book_names_differently_is_priced_on_the_game_espn_holds()
    {
        var connection = await TestDatabases.FreshAsync(fixture.ConnectionString, "clubname");
        await using var db = new XLinesDbContext(new DbContextOptionsBuilder<XLinesDbContext>().UseNpgsql(connection).Options);

        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == "nba");
        if (sport is null)
            db.Sports.Add(sport = new Sport { Key = "nba", Name = "NBA" });
        if (!await db.Sources.AnyAsync(s => s.Key == TheOddsApiAdapter.SourceKey))
            db.Sources.Add(new Source { Key = TheOddsApiAdapter.SourceKey, Name = "The Odds API", Kind = SourceKind.Odds, BaseUrl = "local://" });
        await db.SaveChangesAsync();

        var startsAt = new DateTimeOffset(DateTimeOffset.UtcNow.AddHours(5).Date.AddDays(1).AddHours(20), TimeSpan.Zero);
        var resolver = new EntityResolver(db, TimeProvider.System);
        var held = await resolver.ResolveGameAsync(sport, "espn", new CanonicalGame(
            "401910228", "nba", "Cleveland Cavaliers", "LA Clippers", startsAt,
            Home: new CanonicalTeamRef("Cleveland Cavaliers", "5", "CLE"),
            Away: new CanonicalTeamRef("LA Clippers", "12", "LAC")), CancellationToken.None);

        var at = startsAt.AddMinutes(10).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var body = $$"""
            [{ "id": "book-1", "home_team": "Cleveland Cavaliers", "away_team": "Los Angeles Clippers", "commence_time": "{{at}}",
               "bookmakers": [{ "key": "pinnacle", "last_update": "{{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ssZ}}", "markets": [{ "key": "h2h", "outcomes": [
                 { "name": "Cleveland Cavaliers", "price": -514 }, { "name": "Los Angeles Clippers", "price": 395 }] }] }] }]
            """;

        var options = new IngestionOptions();
        options.TheOddsApi.ApiKey = "test-key";
        var adapter = new TheOddsApiAdapter(
            new StubHttp(body) { RequestsLast = 2, RequestsRemaining = 400 }.Client("https://api.the-odds-api.com/v4/"),
            Options.Create(options), NullLogger<TheOddsApiAdapter>.Instance, TimeProvider.System);

        var budget = new CreditBudgetGuard(new BudgetCalculator(db), NullLogger<CreditBudgetGuard>.Instance);
        var outcome = await new OddsIngestionService(db, resolver, budget, NullLogger<OddsIngestionService>.Instance, TimeProvider.System)
            .IngestAsync(adapter, "nba", "test", CancellationToken.None);

        Assert.Equal((RunStatus.Success, 2), (outcome.Status, outcome.RowsIngested));

        var game = await db.Games.AsNoTracking().SingleAsync(g => g.SportId == sport.Id);
        Assert.Equal((held.Id, "book-1"), (game.Id, game.ExternalIds[TheOddsApiAdapter.SourceKey]));
        Assert.Equal(2, await db.Teams.CountAsync(t => t.SportId == sport.Id));

        // Under the desk's spelling, which is how the board pairs a price with its side.
        Assert.Equal(395, (await db.OddsSnapshots.SingleAsync(s => s.Outcome == "LA Clippers")).PriceAmerican);
    }
}
