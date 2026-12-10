using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.Gamecast;
using Microsoft.EntityFrameworkCore;

namespace XLines.Tests.Reliability;

/// <summary>
/// What the Gamecast window reads. Every open window asks for the plays after the last one it
/// holds on each <c>plays:{id}</c> notice, so that read must return exactly the new plays, in
/// order; and the window draws from records, never from jsonb, so every json column arrives
/// parsed — or as nothing, when it cannot be read.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class GamecastServiceTests(PostgresFixture fixture)
{
    /// <summary>A context per operation, the way the web host's factory hands them out.</summary>
    private sealed class Factory(PostgresFixture fixture) : IDbContextFactory<XLinesDbContext>
    {
        public XLinesDbContext CreateDbContext() => fixture.CreateContext();
    }

    private GamecastService Service() => new(new Factory(fixture));

    private sealed record Seeded(int GameId, int HomeTeamId, int AwayTeamId, int StatsSourceId, int OddsSourceId, string HomeName);

    /// <summary>LAR at home to LAC, live in the second quarter, with a stats and an odds source.</summary>
    private async Task<Seeded> SeedAsync(Action<Game>? live = null)
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var stats = new Source { Key = $"gs-espn-{suffix}", Name = "Test ESPN", Kind = SourceKind.Stats, BaseUrl = "local://test" };
        var odds = new Source { Key = $"gs-odds-{suffix}", Name = "Test odds", Kind = SourceKind.Odds, BaseUrl = "local://test" };
        db.Sources.AddRange(stats, odds);

        var sport = new Sport { Key = $"gs-{suffix}", Name = "TEST" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();

        var home = new Team { SportId = sport.Id, Name = $"Rams {suffix}", Abbrev = "LAR" };
        var away = new Team { SportId = sport.Id, Name = $"Chargers {suffix}", Abbrev = "LAC" };
        db.Teams.AddRange(home, away);
        await db.SaveChangesAsync();

        var game = new Game
        {
            SportId = sport.Id,
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
            StartsAt = DateTimeOffset.UtcNow.AddHours(-1),
            Status = GameStatus.Live,
            HomeScore = 10,
            AwayScore = 3
        };
        live?.Invoke(game);
        db.Games.Add(game);
        await db.SaveChangesAsync();

        return new Seeded(game.Id, home.Id, away.Id, stats.Id, odds.Id, home.Name);
    }

    private static GamePlay Play(Seeded s, long sequence, int? drive, int? team = null) => new()
    {
        GameId = s.GameId,
        SourceId = s.StatsSourceId,
        SourcePlayId = $"p{sequence}",
        Sequence = sequence,
        DriveSeq = drive,
        Period = 2,
        Clock = "4:12",
        ClockSeconds = 252,
        Type = "Rush",
        Text = $"Play {sequence}",
        HomeScore = 10,
        AwayScore = 3,
        Yardage = 4,
        TeamId = team ?? s.AwayTeamId,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static GameDrive Drive(Seeded s, int sequence, int team, bool current = false) => new()
    {
        GameId = s.GameId,
        SourceId = s.StatsSourceId,
        SourceDriveId = $"d{sequence}",
        Sequence = sequence,
        TeamId = team,
        Result = current ? null : "TD",
        Yards = 62,
        OffensivePlays = 7,
        TimeElapsed = "3:48",
        IsScore = !current,
        IsCurrent = current,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private async Task AddAsync(params object[] rows)
    {
        await using var db = fixture.CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private static ClosingLine Close(Seeded s, string book, string market, string outcome, decimal line) => new()
    {
        GameId = s.GameId,
        SourceId = s.OddsSourceId,
        Book = book,
        Market = market,
        Outcome = outcome,
        Line = line,
        PriceAmerican = -110,
        CapturedAt = DateTimeOffset.UtcNow.AddHours(-1)
    };

    [Fact]
    public async Task TheHeaderCarriesTheStateOfPlayWithTheLinescoreParsed()
    {
        var s = await SeedAsync(g =>
        {
            g.Period = 2;
            g.DisplayClock = "4:12";
            g.ClockSeconds = 252;
            g.StatusDetail = "Q2 4:12";
            g.Down = 2;
            g.Distance = 6;
            g.YardLine = 80;
            g.DownDistanceText = "2nd & 6 at LAC 20";
            g.PossessionText = "LAC 20";
            g.IsRedZone = false;
            g.HomeTimeouts = 3;
            g.AwayTimeouts = 2;
            g.LastPlay = "J.Herbert pass short right";
            g.Linescore = """{"home":[7,3],"away":[3,0]}""";
        });

        await using (var db = fixture.CreateContext())
        {
            var game = await db.Games.SingleAsync(g => g.Id == s.GameId);
            game.PossessionTeamId = s.AwayTeamId;
            await db.SaveChangesAsync();
        }

        var header = await Service().HeaderAsync(s.GameId);

        Assert.NotNull(header);
        Assert.Equal(s.GameId, header.GameId);
        Assert.Equal("LAR", header.Home.Abbrev);
        Assert.Equal(s.AwayTeamId, header.Away.Id);
        Assert.Equal(GameStatus.Live, header.Status);
        Assert.Equal((10, 3), (header.HomeScore, header.AwayScore));
        Assert.Equal("Q2 4:12", header.StatusDetail);
        Assert.Equal(252, header.ClockSeconds);
        Assert.Equal(s.AwayTeamId, header.PossessionTeamId);
        Assert.Equal((2, 6, 80), (header.Down, header.Distance, header.YardLine));
        Assert.Equal((3, 2), (header.HomeTimeouts, header.AwayTimeouts));
        Assert.Equal([7, 3], header.HomeLinescore);
        Assert.Equal([3, 0], header.AwayLinescore);
        Assert.Null(header.Diamond);
        Assert.Null(header.Close);
    }

    [Fact]
    public async Task TheHeaderCarriesThePreGameCloseFromTheMarket()
    {
        var s = await SeedAsync();
        await AddAsync(
            Close(s, "draftkings", Markets.Spread, s.HomeName, -3.5m),
            Close(s, "draftkings", Markets.Total, "over", 44.5m),
            Close(s, "draftkings", Markets.Total, "under", 44.5m));

        var header = await Service().HeaderAsync(s.GameId);

        Assert.Equal(new GamecastClose(HomeSpread: -3.5m, Total: 44.5m, IsClosing: true), header!.Close);
    }

    [Fact]
    public async Task AnUnreadableLinescoreIsEmptyAndABaseballSituationIsParsed()
    {
        var s = await SeedAsync(g =>
        {
            // Valid json, the wrong shape: the column cannot hold anything worse.
            g.Linescore = """{"home":[7,"x"],"away":3}""";
            g.Situation = """{"balls":2,"strikes":1,"outs":2,"onFirst":true,"onSecond":false,"onThird":true,"batter":"A.Judge","pitcher":"G.Cole"}""";
        });

        var header = await Service().HeaderAsync(s.GameId);

        Assert.Empty(header!.HomeLinescore);
        Assert.Empty(header.AwayLinescore);
        Assert.Equal(new GamecastDiamond(2, 1, 2, true, false, true, "A.Judge", "G.Cole"), header.Diamond);
    }

    /// <summary>
    /// The clubs' colours ride on the header's teams; a team with none, or a value that is not six
    /// hex digits (written round the resolver), arrives as none.
    /// </summary>
    [Fact]
    public async Task TheHeadersTeamsCarryTheirColours_AndAnUnreadableOneIsNone()
    {
        var s = await SeedAsync();

        await using (var db = fixture.CreateContext())
        {
            var home = await db.Teams.SingleAsync(t => t.Id == s.HomeTeamId);
            var away = await db.Teams.SingleAsync(t => t.Id == s.AwayTeamId);
            (home.Color, home.AlternateColor) = ("003594", "ffd100");
            away.Color = "zz80c6";
            await db.SaveChangesAsync();
        }

        var header = await Service().HeaderAsync(s.GameId);

        Assert.NotNull(header);
        Assert.Equal(("003594", "ffd100"), (header.Home.Color, header.Home.AlternateColor));
        Assert.Equal(((string?)null, (string?)null), (header.Away.Color, header.Away.AlternateColor));
    }

    /// <summary>
    /// The players on the last play arrive with their side, by ESPN's team id, and the player the
    /// desk holds for ESPN's athlete id; one the desk does not hold arrives with no player, and an
    /// unknown team id with no side. Only the named ids are looked up: a teammate not on the play,
    /// and one held under no ESPN id, are left alone.
    /// </summary>
    [Fact]
    public async Task TheLastPlaysAthletesResolveToTheirSideAndThePlayersHeld()
    {
        var s = await SeedAsync(g => g.LastPlayAthletes =
            """[{"id":"4429201","shortName":"O.Hampton","fullName":"Omarion Hampton","jersey":"28","position":"RB","teamId":"24"},"""
            + """{"id":"9999999","shortName":"X.Nobody","jersey":"53","position":"LB","teamId":"77"}]""");

        int hampton;
        await using (var db = fixture.CreateContext())
        {
            var home = await db.Teams.SingleAsync(t => t.Id == s.HomeTeamId);
            var away = await db.Teams.SingleAsync(t => t.Id == s.AwayTeamId);
            home.ExternalIds = new() { ["espn"] = "14" };
            away.ExternalIds = new() { ["espn"] = "24" };

            var player = new Player { SportId = away.SportId, TeamId = away.Id, FullName = "Omarion Hampton", Position = "RB", ExternalIds = new() { ["espn"] = "4429201" } };
            db.Players.Add(player);
            db.Players.Add(new Player { SportId = away.SportId, TeamId = away.Id, FullName = "Not On The Play", Position = "WR", ExternalIds = new() { ["espn"] = "1111111" } });
            db.Players.Add(new Player { SportId = home.SportId, TeamId = home.Id, FullName = "No ESPN Id", Position = "LB", ExternalIds = new() { ["bdl"] = "9999999" } });
            await db.SaveChangesAsync();
            hampton = player.Id;
        }

        var header = await Service().HeaderAsync(s.GameId);

        Assert.NotNull(header);
        Assert.Equal(
            [
                new GamecastAthlete("4429201", "O.Hampton", "Omarion Hampton", "28", "RB", s.AwayTeamId, hampton),
                new GamecastAthlete("9999999", "X.Nobody", null, "53", "LB", null, null),
            ],
            header.LastPlayAthletes);
    }

    /// <summary>A final names nobody on a last play, whatever the column was left holding.</summary>
    [Fact]
    public async Task AFinalsHeaderHasNoLastPlayAthletes()
    {
        var s = await SeedAsync(g =>
        {
            g.Status = GameStatus.Final;
            g.LastPlayAthletes = """[{"id":"4429201","shortName":"O.Hampton"}]""";
        });

        var header = await Service().HeaderAsync(s.GameId);

        Assert.NotNull(header);
        Assert.Empty(header.LastPlayAthletes!);
    }

    /// <summary>A reception's yards after the catch reach the window's record; any other play's are none.</summary>
    [Fact]
    public async Task APlaysYardsAfterTheCatchAreProjected()
    {
        var s = await SeedAsync();
        var catchPlay = Play(s, 1, null);
        catchPlay.Type = "Pass Reception";
        catchPlay.Yardage = 16;
        catchPlay.YardsAfterCatch = 7;
        await AddAsync(catchPlay, Play(s, 2, null));

        var plays = (await Service().SnapshotAsync(s.GameId)).Plays;

        Assert.Equal([7, null], plays.Select(p => p.YardsAfterCatch));
    }

    /// <summary>
    /// A basketball shot reaches the window's record under no drive with its place, worth, points
    /// and players; a football play's are none and false.
    /// </summary>
    [Fact]
    public async Task ABasketballShotsPlaceWorthAndPlayersAreProjected()
    {
        var s = await SeedAsync();
        var shot = Play(s, 1, null);
        shot.Type = "Jump Shot";
        shot.Yardage = null;
        (shot.CoordX, shot.CoordY, shot.ScoreValue, shot.PointsAttempted, shot.IsShot) = (3, 4, 3, 3, true);
        (shot.SourceAthleteId, shot.AssistAthleteId) = ("9100011", "9100012");
        await AddAsync(shot, Play(s, 2, null));

        var plays = (await Service().SnapshotAsync(s.GameId)).Plays;

        var made = plays[0];
        Assert.Null(made.DriveSeq);
        Assert.Equal((3, 4, 3, 3, true), (made.CoordX, made.CoordY, made.ScoreValue, made.PointsAttempted, made.IsShot));
        Assert.Equal(("9100011", "9100012"), (made.SourceAthleteId, made.AssistAthleteId));

        var other = plays[1];
        Assert.Equal(((int?)null, (int?)null, (int?)null, (int?)null, false), (other.CoordX, other.CoordY, other.ScoreValue, other.PointsAttempted, other.IsShot));
        Assert.Null(other.SourceAthleteId);
    }

    /// <summary>
    /// A game with plays and no drives — basketball's — snapshots whole with no drives, and its
    /// scoring plays and probability line read from the plays alone.
    /// </summary>
    [Fact]
    public async Task AGameWithPlaysAndNoDrivesSnapshotsWholeAndReadsItsScoresAndProbabilities()
    {
        var s = await SeedAsync();
        var made = Play(s, 1, null);
        (made.IsScoring, made.IsShot, made.ScoreValue, made.HomeWinPct) = (true, true, 2, 0.4631m);
        var missed = Play(s, 2, null);
        (missed.IsShot, missed.ScoreValue, missed.HomeWinPct) = (true, 0, 0.4502m);
        await AddAsync(made, missed);

        var snapshot = await Service().SnapshotAsync(s.GameId);
        Assert.Equal([1L, 2L], snapshot.Plays.Select(p => p.Sequence));
        Assert.Empty(snapshot.Drives);
        Assert.NotNull(snapshot.Watermark);
        Assert.Equal([0.4631, 0.4502], snapshot.Plays.Select(p => p.HomeWinPct!.Value));
    }

    /// <summary>
    /// The players held for the athlete ids a window names, keyed by that id, with their side: only
    /// the ids asked for, only among the game's two sides, and an id the desk does not hold is absent.
    /// </summary>
    [Fact]
    public async Task PlayersAreLookedUpByTheirEspnIdsAmongTheGamesTwoSides()
    {
        var s = await SeedAsync();
        int reyes, voss;

        await using (var db = fixture.CreateContext())
        {
            var home = await db.Teams.SingleAsync(t => t.Id == s.HomeTeamId);
            var stranger = new Team { SportId = home.SportId, Name = $"Elsewhere {Guid.NewGuid():N}", Abbrev = "ELS" };
            db.Teams.Add(stranger);
            await db.SaveChangesAsync();

            var a = new Player { SportId = home.SportId, TeamId = s.HomeTeamId, FullName = "Tobin Reyes", Position = "G", ExternalIds = new() { ["espn"] = "9100011" } };
            var b = new Player { SportId = home.SportId, TeamId = s.AwayTeamId, FullName = "Lena Voss", Position = "F", ExternalIds = new() { ["espn"] = "9100022" } };
            db.Players.AddRange(a, b,
                new Player { SportId = home.SportId, TeamId = s.HomeTeamId, FullName = "Not Asked For", ExternalIds = new() { ["espn"] = "9100099" } },
                new Player { SportId = home.SportId, TeamId = stranger.Id, FullName = "Other Game", ExternalIds = new() { ["espn"] = "9100033" } });
            await db.SaveChangesAsync();
            (reyes, voss) = (a.Id, b.Id);
        }

        var players = await Service().PlayersAsync(s.GameId, ["9100011", "9100022", "9100033", "9100404", "", "9100011"]);

        Assert.Equal(["9100011", "9100022"], players.Keys.Order());
        Assert.Equal(new GamecastPlayer("9100011", reyes, "Tobin Reyes", "G", s.HomeTeamId), players["9100011"]);
        Assert.Equal(new GamecastPlayer("9100022", voss, "Lena Voss", "F", s.AwayTeamId), players["9100022"]);

        Assert.Empty(await Service().PlayersAsync(s.GameId, []));
        Assert.Empty(await Service().PlayersAsync(int.MaxValue, ["9100011"]));
        Assert.Empty(await new GamecastService(new Factory(fixture), new NoPersonalUse()).PlayersAsync(s.GameId, ["9100011"]));
    }

    /// <summary>A visitor to a shared desk (ADR 0024): no personal-use source is visible.</summary>
    private sealed class NoPersonalUse : XLines.Core.Contracts.IDataTier
    {
        public bool CanSeePersonalUseSources => false;
    }

    [Fact]
    public async Task AGameThatDoesNotExistHasNoHeader()
        => Assert.Null(await Service().HeaderAsync(int.MaxValue));

    [Fact]
    public async Task TheSnapshotsPlaysAreInSequenceOrderWithTheirJsonParsed()
    {
        var s = await SeedAsync();
        var later = Play(s, 1003, 1);
        later.StartSituation = """{"down":1,"distance":10,"yardLine":75,"yardsToEndzone":75,"downDistanceText":"1st & 10 at LAC 25","possessionText":"LAC 25","teamId":""" + s.AwayTeamId + "}";
        later.EndSituation = """["not", "a", "situation"]""";
        later.HomeWinPct = 0.5235m;
        later.IsPenalty = true;
        await AddAsync(Play(s, 1002, 1), later, Play(s, 1001, 1), Play(s, 1004, 2));

        var plays = (await Service().SnapshotAsync(s.GameId)).Plays;

        Assert.Equal([1001L, 1002L, 1003L, 1004L], plays.Select(p => p.Sequence));
        var first = plays[2];
        Assert.Equal("Play 1003", first.Text);
        Assert.Equal(1, first.DriveSeq);
        Assert.True(first.IsPenalty);
        Assert.Equal(0.5235, first.HomeWinPct!.Value, 4);
        Assert.Equal(new GamecastSituation(1, 10, 75, 75, "1st & 10 at LAC 25", "LAC 25", s.AwayTeamId), first.Start);
        Assert.Null(first.End);
    }

    /// <summary>
    /// The adapter stores a play ESPN sent no sequenceNumber for at sequence 0, so "every play"
    /// is its own read rather than "after 0" — which would leave those out — and plays that share
    /// a sequence come back in the order they were stored.
    /// </summary>
    [Fact]
    public async Task EveryPlayIncludesThoseStoredAtSequenceZeroWithTiesInIdOrder()
    {
        var s = await SeedAsync();
        var first = Play(s, 0, null);
        var second = Play(s, 0, null);
        second.SourcePlayId = "p0b";
        await AddAsync(first);
        await AddAsync(second);
        await AddAsync(Play(s, 5, 1));

        var plays = (await Service().SnapshotAsync(s.GameId)).Plays;

        Assert.Equal([0L, 0L, 5L], plays.Select(p => p.Sequence));
        Assert.True(plays[0].Id < plays[1].Id);
        Assert.Equal(first.Id, plays[0].Id);
    }

    [Fact]
    public async Task DrivesCarryTheirPlayCountsAndSequenceRangeInOrder()
    {
        var s = await SeedAsync();
        await AddAsync(
            Drive(s, 2, s.HomeTeamId, current: true),
            Drive(s, 1, s.AwayTeamId),
            Play(s, 1001, 1), Play(s, 1002, 1), Play(s, 1005, 1),
            Play(s, 1006, 2, s.HomeTeamId));

        var drives = (await Service().SnapshotAsync(s.GameId)).Drives;

        Assert.Equal([1, 2], drives.Select(d => d.Sequence));
        var done = drives[0];
        Assert.Equal(s.AwayTeamId, done.TeamId);
        Assert.Equal("LAC", done.TeamAbbrev);
        Assert.Equal((7, 62, "3:48", "TD"), (done.OffensivePlays, done.Yards, done.TimeElapsed, done.Result));
        Assert.True(done.IsScore);
        Assert.False(done.IsCurrent);
        Assert.Equal((3, 1001L, 1005L), (done.PlayCount, done.FirstSequence, done.LastSequence));

        var current = drives[1];
        Assert.True(current.IsCurrent);
        Assert.Equal((1, 1006L, 1006L), (current.PlayCount, current.FirstSequence, current.LastSequence));
    }

    [Fact]
    public async Task ADriveWithNoPlaysYetHasNoRange()
    {
        var s = await SeedAsync();
        await AddAsync(Drive(s, 1, s.AwayTeamId, current: true));

        var drive = Assert.Single((await Service().SnapshotAsync(s.GameId)).Drives);

        Assert.Equal(0, drive.PlayCount);
        Assert.Null(drive.FirstSequence);
        Assert.Null(drive.LastSequence);
    }

    // ---- The window's reads: the snapshot, and what changed since a watermark -----------------

    /// <summary>A stored stamp, read back as Postgres holds it (to the microsecond, in UTC).</summary>
    private async Task<DateTimeOffset> StampOfPlayAsync(long id)
    {
        await using var db = fixture.CreateContext();
        return await db.GamePlays.Where(p => p.Id == id).Select(p => p.UpdatedAt).SingleAsync();
    }

    [Fact]
    public async Task TheSnapshotHoldsEveryPlayAndDriveWithSpansAndTheNewestStampAsItsWatermark()
    {
        var s = await SeedAsync();
        var old = DateTimeOffset.UtcNow.AddMinutes(-20);
        var drive = Drive(s, 1, s.AwayTeamId);
        drive.UpdatedAt = old;
        var a = Play(s, 1001, 1);
        a.UpdatedAt = old;
        var b = Play(s, 1002, 1);
        b.UpdatedAt = old.AddMinutes(5);
        await AddAsync(drive, a, b);

        var rows = await Service().SnapshotAsync(s.GameId);

        Assert.Equal([1001L, 1002L], rows.Plays.Select(p => p.Sequence));
        Assert.Equal((2, 1001L, 1002L), (rows.Drives[0].PlayCount, rows.Drives[0].FirstSequence, rows.Drives[0].LastSequence));
        Assert.Equal(await StampOfPlayAsync(b.Id), rows.Watermark);
    }

    /// <summary>
    /// A play ESPN rewrites in a drive long finished — a review, a stat correction — is read on the
    /// next notice by its stamp, not by its sequence, so an open window sees it; nothing else that
    /// did not move comes back with it.
    /// </summary>
    [Fact]
    public async Task ChangesSinceReturnsACorrectedPlayInAnOlderDriveAndNothingThatDidNotMove()
    {
        var s = await SeedAsync();
        var old = DateTimeOffset.UtcNow.AddMinutes(-20);
        var first = Drive(s, 1, s.AwayTeamId);
        var second = Drive(s, 2, s.HomeTeamId, current: true);
        var reviewed = Play(s, 1001, 1);
        var rows = new object[] { first, second, reviewed, Play(s, 1002, 1), Play(s, 1003, 2, s.HomeTeamId) };
        // The plays well before the drives: the newest row read (here a drive) is always read
        // again, by the overlap; the plays are history.
        foreach (var row in rows)
        {
            if (row is GamePlay p) p.UpdatedAt = old.AddMinutes(-10);
            if (row is GameDrive d) d.UpdatedAt = old;
        }
        await AddAsync(rows);

        var watermark = (await Service().SnapshotAsync(s.GameId)).Watermark;

        // The writer's own way: a tracked save that stamps the row it changed.
        await using (var db = fixture.CreateContext())
        {
            var play = await db.GamePlays.SingleAsync(p => p.Id == reviewed.Id);
            play.Text = "Play 1001 (reversed on review)";
            play.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        var changes = await Service().ChangesSinceAsync(s.GameId, watermark);

        var corrected = Assert.Single(changes.Plays);
        Assert.Equal(reviewed.Id, corrected.Id);
        Assert.Equal("Play 1001 (reversed on review)", corrected.Text);
        Assert.Equal(await StampOfPlayAsync(reviewed.Id), changes.Watermark);

        // From the new watermark, only what is within the overlap of it comes back: the correction.
        var next = await Service().ChangesSinceAsync(s.GameId, changes.Watermark);
        Assert.Equal([reviewed.Id], next.Plays.Select(p => p.Id));
        Assert.Empty(next.Drives);
    }

    /// <summary>
    /// The watermark is the rows' own stamp, and the next read takes everything at or after it less
    /// <see cref="GamecastService.ChangeOverlap"/>: a row a second writer stamped with the very same
    /// instant, or a little earlier on a clock that runs behind, but saved after the read, is not
    /// missed. The window matches by id, so what comes back twice is drawn once.
    /// </summary>
    [Fact]
    public async Task ARowStampedAtTheWatermarkOrJustBeforeItIsNotMissed()
    {
        var s = await SeedAsync();
        var at = DateTimeOffset.UtcNow.AddMinutes(-5);
        var a = Play(s, 1001, 1);
        a.UpdatedAt = at;
        await AddAsync(a);

        var watermark = (await Service().ChangesSinceAsync(s.GameId, null)).Watermark;
        Assert.Equal(await StampOfPlayAsync(a.Id), watermark);

        var same = Play(s, 1002, 1);
        same.UpdatedAt = watermark!.Value;
        var behind = Play(s, 1003, 1);
        behind.UpdatedAt = watermark.Value.AddSeconds(-5);
        await AddAsync(same, behind);

        var changes = await Service().ChangesSinceAsync(s.GameId, watermark);

        Assert.Contains(changes.Plays, p => p.Id == same.Id);
        Assert.Contains(changes.Plays, p => p.Id == behind.Id);
        Assert.Equal(watermark, changes.Watermark);

        // Well behind the overlap is history, not a change.
        Assert.DoesNotContain(
            (await Service().ChangesSinceAsync(s.GameId, watermark.Value.Add(GamecastService.ChangeOverlap).AddMinutes(1))).Plays,
            p => p.Id == behind.Id);
    }

    [Fact]
    public async Task ChangesSinceReturnsADriveThatMovedWithoutSpans()
    {
        var s = await SeedAsync();
        var old = DateTimeOffset.UtcNow.AddMinutes(-20);
        var drive = Drive(s, 1, s.AwayTeamId, current: true);
        drive.UpdatedAt = old;
        var play = Play(s, 1001, 1);
        play.UpdatedAt = old.AddMinutes(-10);
        await AddAsync(drive, play);
        var watermark = (await Service().SnapshotAsync(s.GameId)).Watermark;

        await using (var db = fixture.CreateContext())
        {
            var row = await db.GameDrives.SingleAsync(d => d.Id == drive.Id);
            row.IsCurrent = false;
            row.Result = "Punt";
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        var changes = await Service().ChangesSinceAsync(s.GameId, watermark);

        Assert.Empty(changes.Plays);
        var moved = Assert.Single(changes.Drives);
        Assert.Equal((drive.Id, 1, "Punt", false), (moved.Id, moved.Sequence, moved.Result, moved.IsCurrent));
        Assert.True(changes.Watermark > watermark);
    }

    /// <summary>
    /// The drive spans are derived in memory from the plays held — the window holds them all — and
    /// equal what the per-append GROUP BY used to return, on a fixture with a drive with no plays, a
    /// play under no drive, a play naming a drive not held and plays that share a sequence.
    /// </summary>
    [Fact]
    public async Task DriveSpansDerivedInMemoryEqualTheGroupByTheyReplace()
    {
        var s = await SeedAsync();
        var tie = Play(s, 1004, 2, s.HomeTeamId);
        tie.SourcePlayId = "p1004b";
        await AddAsync(
            Drive(s, 1, s.AwayTeamId), Drive(s, 2, s.HomeTeamId), Drive(s, 3, s.AwayTeamId, current: true),
            Play(s, 1001, 1), Play(s, 1003, 1), Play(s, 1002, 1),
            Play(s, 1004, 2, s.HomeTeamId), tie, Play(s, 1009, 2, s.HomeTeamId),
            Play(s, 1005, null), Play(s, 1010, 7));

        Dictionary<int, (int Count, long First, long Last)> oracle;
        await using (var db = fixture.CreateContext())
        {
            oracle = await db.GamePlays.AsNoTracking()
                .Where(p => p.GameId == s.GameId && p.DriveSeq != null)
                .GroupBy(p => p.DriveSeq!.Value)
                .Select(g => new { Drive = g.Key, Count = g.Count(), First = g.Min(p => p.Sequence), Last = g.Max(p => p.Sequence) })
                .ToDictionaryAsync(x => x.Drive, x => (x.Count, x.First, x.Last));
        }

        var snapshot = await Service().SnapshotAsync(s.GameId);
        var derived = GamecastDrives.WithSpans(snapshot.Drives, snapshot.Plays);

        Assert.Equal([1, 2, 3], derived.Select(d => d.Sequence));
        foreach (var drive in derived)
        {
            var expected = oracle.TryGetValue(drive.Sequence, out var span) ? span : default;
            Assert.Equal(
                (expected.Count, oracle.ContainsKey(drive.Sequence) ? expected.First : (long?)null, oracle.ContainsKey(drive.Sequence) ? expected.Last : (long?)null),
                (drive.PlayCount, drive.FirstSequence, drive.LastSequence));
        }

        // The snapshot's own drives carry the same spans.
        Assert.Equal(derived, snapshot.Drives);
    }

    /// <summary>
    /// A <c>games:{id}</c> notice reads the state of play alone (review 2026-12-09 §3.1): the same
    /// header the window opened on, its score and clock moved, with no close — the window keeps the
    /// one it read, and an <c>odds:{id}</c> notice reads that alone, the board's own number.
    /// </summary>
    [Fact]
    public async Task TheStateAndTheCloseReadApartMakeTheWholeHeader()
    {
        var s = await SeedAsync(g =>
        {
            g.Period = 2;
            g.DisplayClock = "4:12";
            g.Linescore = """{"home":[7,3],"away":[3,0]}""";
        });
        await AddAsync(
            Close(s, "draftkings", Markets.Spread, s.HomeName, -3.5m),
            Close(s, "draftkings", Markets.Total, "over", 44.5m),
            Close(s, "draftkings", Markets.Total, "under", 44.5m));

        var whole = await Service().HeaderAsync(s.GameId);
        var state = await Service().StateAsync(s.GameId);
        var close = await Service().CloseAsync(s.GameId);

        Assert.NotNull(whole);
        Assert.NotNull(state);
        Assert.Null(state.Close);
        Assert.Equal(whole.Close, close);
        Assert.Equal(whole with { Close = null, HomeLinescore = [], AwayLinescore = [], LastPlayAthletes = null },
            state with { HomeLinescore = [], AwayLinescore = [], LastPlayAthletes = null });
        Assert.Equal(whole.HomeLinescore, state.HomeLinescore);

        Assert.Null(await Service().StateAsync(int.MaxValue));
        Assert.Null(await Service().CloseAsync(int.MaxValue));
    }

    /// <summary>The state read blanks what a visitor may not see, as the board's game is (ADR 0024).</summary>
    [Fact]
    public async Task AVisitorsStateReadCarriesNoClubColours()
    {
        var s = await SeedAsync();
        await using (var db = fixture.CreateContext())
        {
            var home = await db.Teams.SingleAsync(t => t.Id == s.HomeTeamId);
            home.Color = "003594";
            await db.SaveChangesAsync();
        }

        Assert.Equal("003594", (await Service().StateAsync(s.GameId))!.Home.Color);
        Assert.Null((await new GamecastService(new Factory(fixture), new NoPersonalUse()).StateAsync(s.GameId))!.Home.Color);
    }
}
