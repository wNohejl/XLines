using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.CrossReference;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Services;
using XLines.Reliability;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace XLines.Tests.Reliability;

/// <summary>
/// A UFC card through the real pipeline against Postgres (ADR 0021): UFC 300 as ESPN's fight
/// center recorded it, stored as bouts between fighters; a book's fight attached to the bout in
/// either corner and never created; and the fight rules applied at settlement.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class FightIngestionTests(PostgresFixture fixture)
{
    private sealed class StubStats(StatsFetchResult result, string key) : IStatsSource
    {
        public string Key => key;
        public Task<StatsFetchResult> FetchScheduleAsync(string s, DateOnly d, CancellationToken ct) => Task.FromResult(result);
        public Task<StatsFetchResult> FetchRosterAsync(string s, CancellationToken ct) => Task.FromResult(result);
        public Task<StatsFetchResult> FetchBoxScoresAsync(string s, DateOnly d, CancellationToken ct) => Task.FromResult(result);
    }

    private sealed class StubOdds(OddsFetchResult result, string key) : IOddsSource
    {
        public string Key => key;
        public IReadOnlyList<string> SupportedMarkets => Markets.V1;
        public Task<OddsFetchResult> FetchSlateAsync(string s, IReadOnlyList<string> m, CancellationToken ct) => Task.FromResult(result);
    }

    /// <summary>UFC 300, with its ids made unique to this test so tests sharing the database do not meet.</summary>
    private static StatsFetchResult Ufc300(string tag)
    {
        var players = new List<CanonicalPlayer>();
        var stats = new List<CanonicalPlayerStat>();
        var rounds = EspnStatsAdapter.ReadScoreboardCards(Fixtures.Json("espn.ufc.scoreboard.json")).Single().Rounds;
        var games = EspnStatsAdapter.ParseFightCenter(Fixtures.Json("espn.ufc.fightcenter.json"), "ufc", rounds, players, stats).ToList();

        string Id(string id) => $"{id}-{tag}";
        string Name(string name) => Tagged(tag, name);

        return new StatsFetchResult(
            games.Select(g => g with
            {
                SourceGameId = Id(g.SourceGameId),
                HomeTeamName = Name(g.HomeTeamName),
                AwayTeamName = Name(g.AwayTeamName),
                Home = g.Home! with { Name = Name(g.Home!.Name), SourceTeamId = Id(g.Home.SourceTeamId!) },
                Away = g.Away! with { Name = Name(g.Away!.Name), SourceTeamId = Id(g.Away.SourceTeamId!) },
                Bout = g.Bout! with { EventId = Id(g.Bout!.EventId) }
            }).ToList(),
            players.Select(p => p with
            {
                SourcePlayerId = Id(p.SourcePlayerId),
                FullName = Name(p.FullName),
                SourceTeamId = Id(p.SourceTeamId!),
                TeamName = Name(p.TeamName!)
            }).ToList(),
            stats.Select(s => s with
            {
                SourcePlayerId = Id(s.SourcePlayerId),
                SourceGameId = Id(s.SourceGameId),
                SourceTeamId = Id(s.SourceTeamId!),
                TeamName = Name(s.TeamName!)
            }).ToList(),
            new FetchCost(2));
    }

    private static async Task<(Sport Sport, string Stats, string Odds)> SeedAsync(XLinesDbContext db, string tag)
    {
        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == "ufc");
        if (sport is null)
        {
            sport = new Sport { Key = "ufc", Name = "UFC" };
            db.Sports.Add(sport);
        }

        db.Sources.Add(new Source { Key = $"espn-{tag}", Name = "Stub ESPN", Kind = SourceKind.Stats, BaseUrl = "local://" });
        db.Sources.Add(new Source { Key = $"book-{tag}", Name = "Stub book", Kind = SourceKind.Odds, BaseUrl = "local://" });
        await db.SaveChangesAsync();

        return (sport, $"espn-{tag}", $"book-{tag}");
    }

    private static CreditBudgetGuard Budget(XLinesDbContext db)
        => new(new BudgetCalculator(db), NullLogger<CreditBudgetGuard>.Instance);

    private static Task IngestCard(XLinesDbContext db, string source, StatsFetchResult card)
        => new StatsIngestionService(db, new EntityResolver(db, TimeProvider.System), Budget(db), NullLogger<StatsIngestionService>.Instance, TimeProvider.System)
            .IngestAsync(new StubStats(card, source), "ufc", "test", new DateOnly(2024, 4, 13), CancellationToken.None);

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// A fighter's name made this test's own, the tag on the surname: "Alex 1a2b3c4dPereira". On the
    /// first name it was the initial, and <see cref="FighterNames.Same"/> reads a shared surname and
    /// initial as one fighter — so one test's book attached to another test's bout whenever two tags
    /// began with the same hex digit.
    /// </summary>
    private static string Tagged(string tag, string name)
    {
        var space = name.LastIndexOf(' ');
        return space < 0 ? $"{tag}{name}" : $"{name[..(space + 1)]}{tag}{name[(space + 1)..]}";
    }

    [Fact]
    public async Task ACardIsStoredAsBoutsBetweenFightersAndReWalksIdempotently()
    {
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (sport, source, _) = await SeedAsync(db, tag);
        var card = Ufc300(tag);

        await IngestCard(db, source, card);
        await IngestCard(db, source, card);

        var bouts = await db.Bouts.Include(b => b.Game!).ThenInclude(g => g.HomeTeam)
            .Include(b => b.Game!).ThenInclude(g => g.AwayTeam)
            .Where(b => b.EventId == $"600041053-{tag}").ToListAsync();

        Assert.Equal(13, bouts.Count);

        var main = bouts.Single(b => b.MatchNumber == 1);
        Assert.Equal($"Alex {tag}Pereira", main.Game!.HomeTeam!.Name);
        Assert.Equal((1, 0), (main.Game.HomeScore, main.Game.AwayScore));
        Assert.Equal(GameStatus.Final, main.Game.Status);
        Assert.Equal((BoutOutcome.Win, "KO/TKO", 1, 194), (main.Outcome!.Value, main.Method, main.EndRound!.Value, main.EndSeconds!.Value));
        Assert.True(main.TitleFight);

        var gameIds = bouts.Select(b => b.GameId).ToList();

        // Each fighter is a side and a player on it, with one fight stat line per bout.
        var lines = await db.PlayerGameStats.Include(s => s.Player).Where(s => gameIds.Contains(s.GameId)).ToListAsync();
        Assert.Equal(26, lines.Count);
        Assert.All(lines, l => Assert.Equal(l.Player!.TeamId, l.TeamId));

        Assert.Equal(26, await db.Teams.CountAsync(t => t.SportId == sport.Id && t.Name.Contains(tag)));
        Assert.Equal(13, await db.Games.CountAsync(g => gameIds.Contains(g.Id)));
    }

    [Fact]
    public async Task ABoutItsFinishedCardNoLongerListsIsCalledOffAndNotBeforeTheCardIsOver()
    {
        // Adesanya against Magomedov, 5 December 2026: Magomedov was replaced under a new bout id,
        // and the bout first billed stayed scheduled after the card was over.
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (_, source, _) = await SeedAsync(db, tag);
        var card = Ufc300(tag);
        var main = card.Games.Single(g => g.Bout!.MatchNumber == 1);

        var billed = main with
        {
            SourceGameId = $"billed-{tag}",
            AwayTeamName = $"Shara {tag}Magomedov",
            Away = main.Away! with { Name = $"Shara {tag}Magomedov", SourceTeamId = $"billed-fighter-{tag}" },
            Status = "scheduled",
            HomeScore = null,
            AwayScore = null,
            Bout = main.Bout! with { Outcome = null, Method = null, MethodDetail = null, EndRound = null, EndSeconds = null }
        };

        Task<GameStatus> BilledAsync() => db.Games.AsNoTracking()
            .Where(g => g.AwayTeam!.Name == $"Shara {tag}Magomedov").Select(g => g.Status).SingleAsync();

        await IngestCard(db, source, card with { Games = [billed], Players = [], PlayerStats = [] });
        Assert.Equal(GameStatus.Scheduled, await BilledAsync());

        // The replacement is on the card and one bout is still to be fought: nothing is called off yet.
        var fighting = card.Games.Select(g => g == main ? g with { Status = "scheduled", HomeScore = null, AwayScore = null } : g).ToList();
        await IngestCard(db, source, card with { Games = fighting, Players = [], PlayerStats = [] });
        Assert.Equal(GameStatus.Scheduled, await BilledAsync());

        await IngestCard(db, source, card);
        Assert.Equal(GameStatus.Postponed, await BilledAsync());
        Assert.Equal(13, await db.Bouts.CountAsync(b => b.EventId == main.Bout!.EventId && b.Game!.Status == GameStatus.Final));
    }

    [Fact]
    public async Task ABooksFightAttachesToTheBoutInEitherCornerAndNeverCreatesOne()
    {
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (sport, stats, odds) = await SeedAsync(db, tag);
        await IngestCard(db, stats, Ufc300(tag));

        var at = new DateTimeOffset(2024, 4, 13, 22, 0, 0, TimeSpan.Zero);
        var now = DateTimeOffset.UtcNow;

        // The book has Hill at home, writes Procházka without accents, and lists a fight from
        // another promotion that the desk does not hold.
        var slate = new OddsFetchResult(
            [
                new CanonicalGame($"bk-1-{tag}", "ufc", $"Jamahal {tag}Hill", $"Alex {tag}Pereira", at),
                new CanonicalGame($"bk-2-{tag}", "ufc", $"Jiri {tag}Prochazka", $"Aleksandar {tag}Rakic", at),
                new CanonicalGame($"bk-3-{tag}", "ufc", $"Patricio {tag}Freire", $"Somebody {tag}Else", at)
            ],
            [
                new CanonicalOdds($"bk-1-{tag}", "draftkings", Markets.Moneyline, $"Jamahal {tag}Hill", null, 110, now),
                new CanonicalOdds($"bk-1-{tag}", "draftkings", Markets.Moneyline, $"Alex {tag}Pereira", null, -138, now),
                new CanonicalOdds($"bk-1-{tag}", "draftkings", Markets.Total, "over", 1.5m, -175, now),
                new CanonicalOdds($"bk-2-{tag}", "draftkings", Markets.Moneyline, $"Jiri {tag}Prochazka", null, -250, now),
                new CanonicalOdds($"bk-3-{tag}", "draftkings", Markets.Moneyline, $"Patricio {tag}Freire", null, -300, now)
            ],
            new FetchCost(1));

        var games = await db.Games.CountAsync(g => g.SportId == sport.Id);

        await new OddsIngestionService(db, new EntityResolver(db, TimeProvider.System), Budget(db), NullLogger<OddsIngestionService>.Instance, TimeProvider.System)
            .IngestAsync(new StubOdds(slate, odds), "ufc", "test", CancellationToken.None);

        Assert.Equal(games, await db.Games.CountAsync(g => g.SportId == sport.Id));

        var main = await db.Games.Include(g => g.HomeTeam).SingleAsync(g => g.HomeTeam!.Name == $"Alex {tag}Pereira");
        Assert.Equal($"bk-1-{tag}", main.ExternalIds[odds]);

        var prices = await db.OddsSnapshots.Where(s => s.GameId == main.Id).ToListAsync();
        Assert.Equal(-138, prices.Single(p => p.Outcome == $"Alex {tag}Pereira").PriceAmerican);
        Assert.Equal(110, prices.Single(p => p.Outcome == $"Jamahal {tag}Hill").PriceAmerican);
        Assert.Equal(1.5m, prices.Single(p => p.Outcome == "over").Line);

        // The accent-free name lands under the bout's own spelling.
        Assert.True(await db.OddsSnapshots.AnyAsync(s => s.Outcome == $"Jiří {tag}Procházka" && s.PriceAmerican == -250));
        Assert.False(await db.OddsSnapshots.AnyAsync(s => s.Outcome.StartsWith("Patricio Freire")));
    }

    /// <summary>Describes every fighter as Alex Pereira's recorded pages — enough to fill a tape.</summary>
    private sealed class StubFighters(string key) : IFighterSource
    {
        public string Key => key;
        public int Asked { get; private set; }

        public Task<FighterFetchResult> FetchFighterAsync(string sportKey, string id, CancellationToken ct)
        {
            Asked++;
            var fighter = EspnStatsAdapter.ParseFighter(Fixtures.Json("espn.ufc.athlete.json"),
                EspnStatsAdapter.ParseFightSheets(Fixtures.Json("espn.ufc.athlete-stats.json")),
                EspnStatsAdapter.ParseCareerRates(Fixtures.Json("espn.ufc.athlete-statistics.json")),
                Fixtures.Json("espn.ufc.athlete-records.json"));

            return Task.FromResult(new FighterFetchResult(fighter! with { SourceFighterId = id }, new FetchCost(4)));
        }
    }

    [Fact]
    public async Task FightersAreDescribedOnceAndTheTapeReadsThem()
    {
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (_, source, _) = await SeedAsync(db, tag);
        await IngestCard(db, source, Ufc300(tag));

        var main = await db.Games.Include(g => g.HomeTeam).SingleAsync(g => g.HomeTeam!.Name == $"Alex {tag}Pereira");
        var fighterIds = new[] { main.HomeTeamId, main.AwayTeamId };

        var stub = new StubFighters(source);
        var profiles = new FighterProfileService(db, [stub], NullLogger<FighterProfileService>.Instance, TimeProvider.System);

        // Owed: every fighter on the card has no profile. Taken once; a second pass owes nothing
        // for these two, since neither has fought since.
        Assert.Contains((await profiles.OwedAsync("ufc", source, CancellationToken.None)), o => o.TeamId == main.HomeTeamId);
        await profiles.RefreshAsync("ufc", "test", 500, CancellationToken.None);
        Assert.DoesNotContain(await profiles.OwedAsync("ufc", source, CancellationToken.None), o => fighterIds.Contains(o.TeamId));

        var held = await db.FighterProfiles.SingleAsync(p => p.TeamId == main.HomeTeamId);
        Assert.Equal((76m, 79m, "Orthodox"), (held.HeightInches!.Value, held.ReachInches!.Value, held.Stance));
        Assert.Equal(17, FighterPayload.ReadHistory(held.History).Count);

        var tape = (await new FightService(db).TapeAsync(main.Id))!;

        Assert.Equal("13-4-0", tape.Physical.Single(r => r.Label == "Record").Home);
        Assert.Equal("12-4-0", tape.Physical.Single(r => r.Label == "Record").Away);

        // The tape compares the fighters as they came into the bout: no fight after it is counted.
        Assert.All(tape.Home.History, f => Assert.True(f.Date < main.StartsAt));
        Assert.Contains(tape.Career, r => r.Label == "Sig Strk LPM" && r.Home == "5.01");
        Assert.Contains(tape.PerFight, r => r.Label == "Sig. strikes landed" && r.Home is not null);
        Assert.Contains(tape.PerFight, r => r.Label == "Last five" && r.Home is not null);
    }

    [Fact]
    public async Task TwoFightersOfOneNameStayTwoFighters()
    {
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (sport, source, _) = await SeedAsync(db, tag);
        var resolver = new EntityResolver(db, TimeProvider.System);

        var middleweight = await resolver.ResolveTeamAsync(sport, source,
            new CanonicalTeamRef($"Bruno {tag}Silva", "4333158", "Silva") { Qualifier = "Middleweight" }, CancellationToken.None);
        var flyweight = await resolver.ResolveTeamAsync(sport, source,
            new CanonicalTeamRef($"Bruno {tag}Silva", "4428001", "Silva") { Qualifier = "Flyweight" }, CancellationToken.None);
        var again = await resolver.ResolveTeamAsync(sport, source,
            new CanonicalTeamRef($"Bruno {tag}Silva", "4428001", "Silva") { Qualifier = "Flyweight" }, CancellationToken.None);

        Assert.NotEqual(middleweight.Id, flyweight.Id);
        Assert.Equal(flyweight.Id, again.Id);
        Assert.Equal($"Bruno {tag}Silva (Flyweight)", flyweight.Name);
    }

    [Fact]
    public async Task SettlementGradesAFightByHowItEnded()
    {
        await using var db = fixture.CreateContext();
        var tag = Tag();
        var (_, source, _) = await SeedAsync(db, tag);
        await IngestCard(db, source, Ufc300(tag));

        var main = await db.Games.Include(g => g.HomeTeam).SingleAsync(g => g.HomeTeam!.Name == $"Alex {tag}Pereira");
        var bmf = await db.Games.Include(g => g.AwayTeam).SingleAsync(g => g.AwayTeam!.Name == $"Max {tag}Holloway");

        JournalEntry Bet(Game game, string market, string outcome, decimal? line = null) => new()
        {
            GameId = game.Id,
            Market = market,
            Outcome = outcome,
            LineTaken = line,
            Book = "draftkings",
            PriceTaken = -110,
            Stake = 10m,
            PlacedAt = game.StartsAt.AddHours(-1)
        };

        var pereira = Bet(main, Markets.Moneyline, $"Alex {tag}Pereira");
        var under = Bet(main, Markets.Total, "under", 1.5m);
        var holloway = Bet(bmf, Markets.Moneyline, $"Max {tag}Holloway");
        var over = Bet(bmf, Markets.Total, "over", 4.5m);
        db.JournalEntries.AddRange(pereira, under, holloway, over);

        // A no contest: the ruling arrives, and every bet on it is void.
        var noContest = await db.Games.Include(g => g.HomeTeam)
            .SingleAsync(g => g.HomeTeam!.Name == $"Charles {tag}Oliveira");
        var oliveira = Bet(noContest, Markets.Moneyline, $"Charles {tag}Oliveira");
        db.JournalEntries.Add(oliveira);

        var ruling = await db.Bouts.SingleAsync(b => b.GameId == noContest.Id);
        ruling.Outcome = BoutOutcome.NoContest;
        noContest.HomeScore = null;
        noContest.AwayScore = null;
        await db.SaveChangesAsync();

        await new SettlementService(db, NullLogger<SettlementService>.Instance, TimeProvider.System).SettleAsync();

        Assert.Equal(EntryResult.Win, pereira.Result);
        Assert.Equal(EntryResult.Win, under.Result);
        Assert.Equal(EntryResult.Win, holloway.Result);
        Assert.Equal(EntryResult.Win, over.Result);
        Assert.Equal(EntryResult.Void, oliveira.Result);
    }
}
