using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.CrossReference;
using Microsoft.EntityFrameworkCore;

namespace XLines.Tests.Reliability;

/// <summary>
/// The league table and a club's overview, against a real database: only final regular-season
/// games of the season count, the division and conference ranks come from the alignment, and a
/// club's coming games and holding injuries are read for it. The season is one no other test
/// writes to, so a shared database's other leagues' games cannot move the figures.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class StandingsServiceTests(PostgresFixture fixture)
{
    private const int Season = 2999;

    /// <summary>Another season, so the overview test's games cannot reach the table test's whichever runs first.</summary>
    private const int OtherSeason = 2998;

    private static async Task<Sport> SportAsync(XLinesDbContext db)
    {
        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == "nfl");

        if (sport is null)
        {
            sport = new Sport { Key = "nfl", Name = "NFL" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
        }

        return sport;
    }

    private static async Task<Team> ClubAsync(XLinesDbContext db, Sport sport, string abbrev, string name)
    {
        var team = await db.Teams.FirstOrDefaultAsync(t => t.SportId == sport.Id && t.Abbrev == abbrev);

        if (team is null)
        {
            team = new Team { SportId = sport.Id, Abbrev = abbrev, Name = name };
            db.Teams.Add(team);
            await db.SaveChangesAsync();
        }

        return team;
    }

    private static Game Played(Sport sport, Team home, Team away, int homeScore, int awayScore,
        SeasonType type = SeasonType.Regular, GameStatus status = GameStatus.Final, int daysAgo = 3, int season = Season) => new()
        {
            SportId = sport.Id,
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-daysAgo),
            Status = status,
            HomeScore = homeScore,
            AwayScore = awayScore,
            SeasonYear = season,
            SeasonType = type
        };

    [Fact]
    public async Task The_table_counts_final_regular_season_games_alone_and_places_clubs_in_their_divisions()
    {
        await using var db = fixture.CreateContext();
        var nfl = await SportAsync(db);
        var kc = await ClubAsync(db, nfl, "KC", "Kansas City Chiefs");
        var den = await ClubAsync(db, nfl, "DEN", "Denver Broncos");
        var buf = await ClubAsync(db, nfl, "BUF", "Buffalo Bills");

        db.Games.AddRange(
            Played(nfl, kc, den, 27, 20),                                   // counts: KC 1-0
            Played(nfl, den, kc, 10, 10, daysAgo: 2),                       // counts: a tie
            Played(nfl, buf, kc, 30, 3, SeasonType.Postseason),             // a playoff game is not in the race
            Played(nfl, kc, buf, 21, 17, status: GameStatus.Live),          // not final
            Played(nfl, buf, den, 24, 13, daysAgo: 1));                     // BUF 1-0, DEN 0-1-1 in total
        await db.SaveChangesAsync();

        var table = await new StandingsService(db).TableAsync("nfl", Season);

        var chiefs = table.For(kc.Id)!;
        Assert.Equal("1-0-1", chiefs.Standing.Overall.ToString());
        Assert.Equal(37, chiefs.Standing.PointsFor);
        Assert.Equal(30, chiefs.Standing.PointsAgainst);
        Assert.Equal("AFC West", chiefs.Division);
        Assert.Equal("AFC", chiefs.Conference);

        // KC leads its division (a half win ahead of an unbeaten-less DEN); BUF leads the AFC.
        Assert.Equal(1, chiefs.DivisionRank);
        Assert.Equal(1, table.For(buf.Id)!.DivisionRank);
        Assert.Equal(1, table.For(buf.Id)!.ConferenceRank);
        Assert.Equal(2, chiefs.ConferenceRank);
        Assert.Equal("1st in AFC West · 2nd in AFC", table.PlacementOf(kc.Id));

        // The division carries the games back of the club behind.
        Assert.Equal(1.5, table.For(den.Id)!.GamesBack, 6);   // ((1-0) + (2-0)) / 2

        // Every club the database holds is in the table, played or not, and the shape is the league's.
        Assert.Equal(["AFC", "NFC"], table.Conferences.Select(c => c.Name));
    }

    [Fact]
    public async Task A_club_overview_has_its_coming_games_and_the_injuries_that_still_hold()
    {
        await using var db = fixture.CreateContext();
        var nfl = await SportAsync(db);
        var kc = await ClubAsync(db, nfl, "KC", "Kansas City Chiefs");
        var lv = await ClubAsync(db, nfl, "LV", "Las Vegas Raiders");

        var next = Played(nfl, kc, lv, 0, 0, status: GameStatus.Scheduled, daysAgo: -2, season: OtherSeason);
        var later = Played(nfl, lv, kc, 0, 0, status: GameStatus.Scheduled, daysAgo: -9, season: OtherSeason);
        db.Games.AddRange(next, later, Played(nfl, kc, lv, 20, 10, daysAgo: 5, season: OtherSeason));

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var now = DateTimeOffset.UtcNow;

        db.Players.AddRange(
            new Player { SportId = nfl.Id, TeamId = kc.Id, FullName = $"Out Man {suffix}", InjuryStatus = "Out", InjuryNote = "Knee", InjuryUpdatedAt = now.AddDays(-1) },
            new Player { SportId = nfl.Id, TeamId = kc.Id, FullName = $"Stale {suffix}", InjuryStatus = "Questionable", InjuryUpdatedAt = now.AddDays(-30) },
            new Player { SportId = nfl.Id, TeamId = kc.Id, FullName = $"Healthy {suffix}" },
            new Player { SportId = nfl.Id, TeamId = kc.Id, FullName = "Team", InjuryStatus = "Out", InjuryUpdatedAt = now });
        await db.SaveChangesAsync();

        var overview = await new StandingsService(db).OverviewAsync(kc.Id, OtherSeason);

        Assert.Equal([next.Id, later.Id], overview.Schedule.Select(g => g.GameId));
        Assert.True(overview.Schedule[0].Home);
        Assert.Equal("Las Vegas Raiders", overview.Schedule[0].Opponent);
        Assert.False(overview.Schedule[1].Home);

        var injured = Assert.Single(overview.Injuries);
        Assert.Equal($"Out Man {suffix}", injured.Name);
        Assert.Equal("Out", injured.Status);
        Assert.Equal("Knee", injured.Note);

        Assert.NotNull(overview.Standing);
        Assert.Equal(kc.Id, overview.Standing!.Team.Id);
    }

    [Fact]
    public async Task A_league_without_divisions_has_no_table_but_still_has_a_schedule()
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var sport = new Sport { Key = $"xx-{suffix}", Name = "Other" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();

        var a = new Team { SportId = sport.Id, Name = $"A {suffix}", Abbrev = "A" };
        var b = new Team { SportId = sport.Id, Name = $"B {suffix}", Abbrev = "B" };
        db.Teams.AddRange(a, b);
        await db.SaveChangesAsync();

        db.Games.Add(Played(sport, a, b, 0, 0, status: GameStatus.Scheduled, daysAgo: -1));
        await db.SaveChangesAsync();

        var overview = await new StandingsService(db).OverviewAsync(a.Id, Season);

        Assert.Null(overview.Table);
        Assert.Null(overview.Standing);
        Assert.Single(overview.Schedule);
    }
}
