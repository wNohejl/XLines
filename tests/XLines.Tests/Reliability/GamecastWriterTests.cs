using System.Text.Json.Nodes;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.Changes;
using XLines.Ingestion.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace XLines.Tests.Reliability;

/// <summary>
/// The play store, upserted a poll at a time. The feed writes the whole gamecast every fifteen
/// seconds while a game is on and a saved row is what raises <c>plays:{id}</c>, so a poll that
/// saw nothing new must write nothing, and a play ESPN rewrote after the fact must change in
/// place rather than arrive twice.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class GamecastWriterTests(PostgresFixture fixture)
{
    /// <summary>Counts the rows each <c>SaveChanges</c> wrote, and how many saves there were.</summary>
    private sealed class RowCounter : SaveChangesInterceptor
    {
        public int Rows { get; private set; }
        public int Saves { get; private set; }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Rows += result;
            Saves++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed record Seeded(int GameId, int HomeTeamId, int AwayTeamId, string SourceKey);

    /// <summary>A clock the test moves, so a row's stamp can be told from the one before it.</summary>
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A fresh context, the way each poll gets one.</summary>
    private XLinesDbContext Context(params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<XLinesDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .AddInterceptors(interceptors)
            .Options);

    /// <summary>A source, a sport, LAR (ESPN 14) at home to LAC (ESPN 24), and their game.</summary>
    private async Task<Seeded> SeedAsync()
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sourceKey = $"gc-{suffix}";

        db.Sources.Add(new Source { Key = sourceKey, Name = "Test ESPN", Kind = SourceKind.Stats, BaseUrl = "local://test" });

        var sport = new Sport { Key = $"gc-{suffix}", Name = "TEST" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();

        var home = new Team { SportId = sport.Id, Name = $"Rams {suffix}", Abbrev = "LAR", ExternalIds = new() { [sourceKey] = "14" } };
        var away = new Team { SportId = sport.Id, Name = $"Chargers {suffix}", Abbrev = "LAC", ExternalIds = new() { [sourceKey] = "24" } };
        db.Teams.AddRange(home, away);
        await db.SaveChangesAsync();

        var game = new Game
        {
            SportId = sport.Id,
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
            StartsAt = DateTimeOffset.UtcNow.AddHours(-1),
            Status = GameStatus.Live
        };
        db.Games.Add(game);
        await db.SaveChangesAsync();

        return new Seeded(game.Id, home.Id, away.Id, sourceKey);
    }

    private static readonly DateTimeOffset Kickoff = new(2026, 11, 1, 20, 25, 0, TimeSpan.Zero);

    private static CanonicalDrive Drive(string id, int sequence, string team, bool current = false, string? result = "Punt")
        => new(id, sequence, team, $"{sequence} plays", current ? null : result, 12, 4, "2:10",
            IsScore: false, IsCurrent: current, StartPeriod: 1, StartClock: "15:00", StartYardLine: 25,
            EndPeriod: 1, EndClock: "12:50", EndYardLine: current ? null : 37);

    private static CanonicalPlay Play(
        string id, long sequence, string? drive, string team, string text = "Pass short right", DateTimeOffset? modified = null)
        => new(id, sequence, drive, Period: 1, Clock: "14:20", ClockSeconds: 860, TypeId: "24", Type: "Pass Reception",
            Text: text, HomeScore: 0, AwayScore: 0, IsScoring: false, IsTurnover: false, IsPenalty: false, Yardage: 7,
            SourceTeamId: team,
            Start: new CanonicalPlaySituation(1, 10, 25, 75, "1st & 10 at LAC 25", "LAC 25", team),
            End: new CanonicalPlaySituation(2, 3, 32, 68, "2nd & 3 at LAC 32", "LAC 32", team),
            // More places than the column keeps, and an offset: both must read back as unchanged.
            HomeWinPct: 0.523456m, SpreadCoverPctHome: 0.4812m, TotalOverPct: null,
            Wallclock: new DateTimeOffset(2026, 11, 1, 13, 26, 5, TimeSpan.FromHours(-7)),
            Modified: modified ?? Kickoff.AddMinutes(2));

    /// <summary>Two drives — LAC's done, LAR's in progress — and three plays across them.</summary>
    private static CanonicalGamecast Gamecast(params CanonicalPlay[] extra)
        => new("401873032", "in",
            [Drive("40187303201", 1, "24"), Drive("40187303202", 2, "14", current: true)],
            [
                Play("4018730321001", 1001, "40187303201", "24"),
                Play("4018730321002", 1002, "40187303201", "24", "Run left for 5"),
                Play("4018730321003", 1003, "40187303202", "14", "Kickoff returned"),
                .. extra
            ]);

    [Fact]
    public async Task TheFirstWriteInsertsEveryPlayAndDrive()
    {
        var seeded = await SeedAsync();

        GamecastWriteResult result;
        await using (var db = Context())
            result = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(PlaysInserted: 3, PlaysUpdated: 0, DrivesInserted: 2, DrivesUpdated: 0), result with { NewestInserted = null });

        await using var read = fixture.CreateContext();
        var plays = await read.GamePlays.Where(p => p.GameId == seeded.GameId).OrderBy(p => p.Sequence).ToListAsync();
        var drives = await read.GameDrives.Where(d => d.GameId == seeded.GameId).OrderBy(d => d.Sequence).ToListAsync();

        Assert.Equal(["4018730321001", "4018730321002", "4018730321003"], plays.Select(p => p.SourcePlayId));
        Assert.Equal([1, 2], drives.Select(d => d.Sequence));

        var first = plays[0];
        Assert.Equal("Pass short right", first.Text);
        Assert.Equal(seeded.AwayTeamId, first.TeamId);
        Assert.Equal(0.5235m, first.HomeWinPct);
        Assert.Equal(0.4812m, first.SpreadCoverPctHome);
        Assert.Null(first.TotalOverPct);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 20, 26, 5, TimeSpan.Zero), first.Wallclock);
        Assert.Equal(1, JsonNode.Parse(first.StartSituation!)!["down"]!.GetValue<int>());
        Assert.Equal("2nd & 3 at LAC 32", JsonNode.Parse(first.EndSituation!)!["downDistanceText"]!.GetValue<string>());

        Assert.Equal(seeded.AwayTeamId, drives[0].TeamId);
        Assert.Equal(seeded.HomeTeamId, drives[1].TeamId);
        Assert.False(drives[0].IsCurrent);
        Assert.True(drives[1].IsCurrent);
        Assert.Equal("Punt", drives[0].Result);
    }

    [Fact]
    public async Task TheSameGamecastAgainWritesNothing()
    {
        var seeded = await SeedAsync();

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        var counter = new RowCounter();
        GamecastWriteResult again;
        await using (var db = Context(counter))
            again = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(0, 0, 0, 0), again with { NewestInserted = null });
        Assert.False(again.Changed);
        Assert.Equal(0, counter.Saves);
    }

    /// <summary>
    /// A pass's yards after the catch are stored, compared like every other column — the same value
    /// again writes nothing — and a changed value (a correction, or a play first written before the
    /// column existed and read again) updates the row in place and stamps it.
    /// </summary>
    [Fact]
    public async Task YardsAfterTheCatchAreStoredAndAChangedValueUpdatesThePlay()
    {
        var seeded = await SeedAsync();
        var gamecast = Gamecast() with
        {
            Plays = [Play("4018730321001", 1001, "40187303201", "24") with { YardsAfterCatch = 4 }]
        };
        var first = new DateTimeOffset(2026, 11, 1, 21, 0, 0, TimeSpan.Zero);
        var clock = new ManualClock(first);

        await using (var db = Context())
            await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        await using (var read = fixture.CreateContext())
        {
            var stored = await read.GamePlays.SingleAsync(p => p.GameId == seeded.GameId);
            Assert.Equal(4, stored.YardsAfterCatch);
            Assert.Equal(first, stored.UpdatedAt);
        }

        // The same value again, a poll later: nothing written, so the stamp stays the first.
        clock.Now = first.AddSeconds(15);
        await using (var db = Context())
            Assert.False((await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None)).Changed);

        await using (var read = fixture.CreateContext())
            Assert.Equal(first, (await read.GamePlays.SingleAsync(p => p.GameId == seeded.GameId)).UpdatedAt);

        var corrected = gamecast with { Plays = [gamecast.Plays[0] with { YardsAfterCatch = 6 }] };
        var second = first.AddMinutes(1);
        clock.Now = second;
        GamecastWriteResult result;
        await using (var db = Context())
            result = await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, corrected, CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(0, 1, 0, 0), result with { NewestInserted = null });

        await using var after = fixture.CreateContext();
        var play = await after.GamePlays.SingleAsync(p => p.GameId == seeded.GameId);
        Assert.Equal(6, play.YardsAfterCatch);
        Assert.Equal(second, play.UpdatedAt);
    }

    /// <summary>A basketball shot: under no drive, from a place on the court, naming a shooter and an assist.</summary>
    private static CanonicalPlay Shot(string id, long sequence, string team, int? x, int? y, int scored, int worth)
        => new(id, sequence, SourceDriveId: null, Period: 1, Clock: "45.2", ClockSeconds: 45, TypeId: "131", Type: "Jump Shot",
            Text: "makes 14-foot jumper", HomeScore: 0, AwayScore: scored, IsScoring: scored > 0, IsTurnover: false, IsPenalty: false,
            Yardage: null, SourceTeamId: team, Start: null, End: null, HomeWinPct: 0.4631m, SpreadCoverPctHome: null, TotalOverPct: null,
            Wallclock: Kickoff, Modified: null,
            CoordX: x, CoordY: y, ScoreValue: scored, PointsAttempted: worth, IsShot: true,
            SourceAthleteId: "9100021", AssistAthleteId: scored > 0 ? "9100022" : null);

    /// <summary>
    /// A gamecast with no drives — basketball's — writes its plays under no drive, with the shot's
    /// place, worth, points and players; the same again writes nothing, and a corrected shot (ESPN
    /// moving a three to a two after a review) updates in place.
    /// </summary>
    [Fact]
    public async Task ABasketballShotIsStoredUnderNoDriveWithItsPlaceAndPlayers_AndACorrectionUpdatesIt()
    {
        var seeded = await SeedAsync();
        var gamecast = new CanonicalGamecast("900000001", "live", [],
            [Shot("900000001102", 102, "24", 11, 14, scored: 3, worth: 3), Shot("900000001103", 103, "14", null, null, scored: 0, worth: 1)]);

        GamecastWriteResult first;
        await using (var db = Context())
            first = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(2, 0, 0, 0), first with { NewestInserted = null });

        await using (var read = fixture.CreateContext())
        {
            var plays = await read.GamePlays.Where(p => p.GameId == seeded.GameId).OrderBy(p => p.Sequence).ToListAsync();

            Assert.All(plays, p => Assert.Null(p.DriveSeq));
            Assert.All(plays, p => Assert.True(p.IsShot));
            Assert.Equal((11, 14, 3, 3), (plays[0].CoordX, plays[0].CoordY, plays[0].ScoreValue, plays[0].PointsAttempted));
            Assert.Equal(("9100021", "9100022"), (plays[0].SourceAthleteId, plays[0].AssistAthleteId));
            Assert.Equal(seeded.AwayTeamId, plays[0].TeamId);
            Assert.Equal(((int?)null, (int?)null, 0, 1), (plays[1].CoordX, plays[1].CoordY, plays[1].ScoreValue, plays[1].PointsAttempted));
            Assert.Null(plays[1].AssistAthleteId);
            Assert.Equal(45, plays[1].ClockSeconds);
        }

        await using (var db = Context())
            Assert.False((await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None)).Changed);

        var reviewed = gamecast with { Plays = [gamecast.Plays[0] with { ScoreValue = 2, PointsAttempted = 2, CoordY = 13 }, gamecast.Plays[1]] };
        GamecastWriteResult corrected;
        await using (var db = Context())
            corrected = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, reviewed, CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(0, 1, 0, 0), corrected with { NewestInserted = null });

        await using var after = fixture.CreateContext();
        var shot = await after.GamePlays.SingleAsync(p => p.GameId == seeded.GameId && p.SourcePlayId == "900000001102");
        Assert.Equal((13, 2, 2), (shot.CoordY, shot.ScoreValue, shot.PointsAttempted));
    }

    /// <summary>An athlete id over its column is cut to fit, and the cut is what the next poll compares against.</summary>
    [Fact]
    public async Task AnAthleteIdLongerThanItsColumnIsCutToFit()
    {
        var seeded = await SeedAsync();
        var gamecast = new CanonicalGamecast("900000001", "live", [],
            [Shot("900000001102", 102, "24", 11, 14, 2, 2) with { SourceAthleteId = new string('7', 80) }]);

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        await using (var read = fixture.CreateContext())
            Assert.Equal(new string('7', GamePlay.AthleteIdLength), (await read.GamePlays.SingleAsync(p => p.GameId == seeded.GameId)).SourceAthleteId);

        await using (var db = Context())
            Assert.False((await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None)).Changed);
    }

    [Fact]
    public async Task AStringLongerThanItsColumnIsCutToFitRatherThanFailingTheSave()
    {
        var seeded = await SeedAsync();

        // Every short string over its column: one of them would fail the save for the whole game.
        var drive = Drive("40187303201", 1, "24", result: new string('R', 100)) with
        {
            TimeElapsed = new string('1', 30),
            StartClock = new string('2', 30),
            EndClock = new string('3', 30)
        };
        var play = Play("4018730321001", 1001, "40187303201", "24") with
        {
            Type = new string('T', 100),
            Clock = new string('9', 30)
        };
        var gamecast = new CanonicalGamecast("401873032", "in", [drive], [play]);

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        await using (var read = fixture.CreateContext())
        {
            var stored = await read.GamePlays.SingleAsync(p => p.GameId == seeded.GameId);
            Assert.Equal(new string('T', 64), stored.Type);
            Assert.Equal(new string('9', 16), stored.Clock);

            var storedDrive = await read.GameDrives.SingleAsync(d => d.GameId == seeded.GameId);
            Assert.Equal(new string('R', 64), storedDrive.Result);
            Assert.Equal(16, storedDrive.TimeElapsed!.Length);
            Assert.Equal(16, storedDrive.StartClock!.Length);
            Assert.Equal(16, storedDrive.EndClock!.Length);
        }

        // And the cut value is what the next poll compares against, so it reads as unchanged.
        await using (var db = Context())
        {
            var again = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);
            Assert.False(again.Changed);
        }
    }

    [Fact]
    public async Task APlayEspnRewroteIsUpdatedInPlace()
    {
        var seeded = await SeedAsync();

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        long id;
        await using (var read = fixture.CreateContext())
            id = (await read.GamePlays.SingleAsync(p => p.GameId == seeded.GameId && p.SourcePlayId == "4018730321002")).Id;

        // A review: the run is now a fumble, and ESPN stamps the play modified.
        var reviewed = Gamecast() with
        {
            Plays =
            [
                Play("4018730321001", 1001, "40187303201", "24"),
                Play("4018730321002", 1002, "40187303201", "24", "Run left for 5, FUMBLES (reversed on review)", Kickoff.AddMinutes(6)),
                Play("4018730321003", 1003, "40187303202", "14", "Kickoff returned")
            ]
        };

        var counter = new RowCounter();
        GamecastWriteResult result;
        await using (var db = Context(counter))
            result = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, reviewed, CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(0, 1, 0, 0), result with { NewestInserted = null });
        Assert.Equal(1, counter.Saves);

        await using var after = fixture.CreateContext();
        var plays = await after.GamePlays.Where(p => p.GameId == seeded.GameId).ToListAsync();
        Assert.Equal(3, plays.Count);

        var play = plays.Single(p => p.SourcePlayId == "4018730321002");
        Assert.Equal(id, play.Id);
        Assert.Equal("Run left for 5, FUMBLES (reversed on review)", play.Text);
        Assert.Equal(Kickoff.AddMinutes(6), play.Modified);
    }

    /// <summary>
    /// The stored plays are read untracked, so a poll that saw nothing new leaves the context
    /// holding nothing at all — no play or drive snapshotted for a save that never comes.
    /// </summary>
    [Fact]
    public async Task ANoOpPollTracksNothingAndSavesNothing()
    {
        var seeded = await SeedAsync();

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        var counter = new RowCounter();
        await using var again = Context(counter);
        var result = await new GamecastWriter(again, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        Assert.False(result.Changed);
        Assert.Equal(0, counter.Saves);
        Assert.Empty(again.ChangeTracker.Entries<GamePlay>());
        Assert.Empty(again.ChangeTracker.Entries<GameDrive>());
    }

    /// <summary>
    /// A correction to an early play, arriving with later plays and a probability laid on another
    /// stored one, updates exactly those rows in one save: the untouched rows keep their stamp,
    /// and only the rows that moved are tracked.
    /// </summary>
    [Fact]
    public async Task ACorrectedEarlierPlayUpdatesOnlyTheRowsThatMoved()
    {
        var seeded = await SeedAsync();
        var first = new DateTimeOffset(2026, 11, 1, 21, 0, 0, TimeSpan.Zero);
        var clock = new ManualClock(first);

        await using (var db = Context())
            await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        // Three polls on: the first play reviewed, the third given a new win probability, a fourth play.
        var second = first.AddMinutes(1);
        clock.Now = second;
        var next = Gamecast(Play("4018730321004", 1004, "40187303202", "14", "Pass deep left")) is var g
            ? g with
            {
                Plays =
                [
                    Play("4018730321001", 1001, "40187303201", "24", "Pass short right, INTERCEPTED (overturned)", Kickoff.AddMinutes(9)),
                    g.Plays[1],
                    g.Plays[2] with { HomeWinPct = 0.61m },
                    g.Plays[3]
                ]
            }
            : null!;

        var counter = new RowCounter();
        await using (var db = Context(counter))
        {
            var result = await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, next, CancellationToken.None);

            Assert.Equal(new GamecastWriteResult(PlaysInserted: 1, PlaysUpdated: 2, DrivesInserted: 0, DrivesUpdated: 0), result with { NewestInserted = null });
            // Let go of once saved, so a second write on this context can attach the rows afresh.
            Assert.Empty(db.ChangeTracker.Entries<GamePlay>());
        }

        Assert.Equal(1, counter.Saves);
        Assert.Equal(3, counter.Rows);

        await using var read = fixture.CreateContext();
        var plays = await read.GamePlays.Where(p => p.GameId == seeded.GameId).ToDictionaryAsync(p => p.SourcePlayId);

        Assert.Equal(4, plays.Count);
        Assert.Equal("Pass short right, INTERCEPTED (overturned)", plays["4018730321001"].Text);
        Assert.Equal(Kickoff.AddMinutes(9), plays["4018730321001"].Modified);
        Assert.Equal(second, plays["4018730321001"].UpdatedAt);
        Assert.Equal(0.61m, plays["4018730321003"].HomeWinPct);
        Assert.Equal("Kickoff returned", plays["4018730321003"].Text);
        Assert.Equal(second, plays["4018730321003"].UpdatedAt);
        Assert.Equal(first, plays["4018730321002"].UpdatedAt);
        Assert.Equal(0.5235m, plays["4018730321001"].HomeWinPct);

        // And what was written reads back equal: the same payload again writes nothing.
        await using (var db = Context())
            Assert.False((await new GamecastWriter(db, clock).WriteAsync(seeded.GameId, seeded.SourceKey, next, CancellationToken.None)).Changed);
    }

    [Fact]
    public async Task ANewPlayIsAddedAndNothingIsDeleted()
    {
        var seeded = await SeedAsync();

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        // The next poll: one more play, and a payload that has dropped an earlier one.
        var next = Gamecast(Play("4018730321004", 1004, "40187303202", "14", "Pass deep left")) is var g
            ? g with { Plays = g.Plays.Where(p => p.SourcePlayId != "4018730321001").ToList() }
            : null!;

        GamecastWriteResult result;
        await using (var db = Context())
            result = await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, next, CancellationToken.None);

        Assert.Equal(new GamecastWriteResult(1, 0, 0, 0), result with { NewestInserted = null });

        await using var read = fixture.CreateContext();
        Assert.Equal(4, await read.GamePlays.CountAsync(p => p.GameId == seeded.GameId));
    }

    [Fact]
    public async Task DriveSeqLinksEachPlayToItsDrive()
    {
        var seeded = await SeedAsync();
        var gamecast = Gamecast(Play("4018730321009", 1009, "no-such-drive", "14"));

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        await using var read = fixture.CreateContext();
        var drives = await read.GameDrives.Where(d => d.GameId == seeded.GameId).ToDictionaryAsync(d => d.Sequence);
        var plays = await read.GamePlays.Where(p => p.GameId == seeded.GameId).ToDictionaryAsync(p => p.SourcePlayId);

        Assert.Equal(1, plays["4018730321001"].DriveSeq);
        Assert.Equal(1, plays["4018730321002"].DriveSeq);
        Assert.Equal(2, plays["4018730321003"].DriveSeq);
        Assert.Null(plays["4018730321009"].DriveSeq);

        // The drive a play names is the drive of the team that has the ball in it.
        Assert.Equal(drives[2].TeamId, plays["4018730321003"].TeamId);
    }

    [Fact]
    public async Task ATeamNamingNeitherSideReadsAsNoOneAndIsNeverCreated()
    {
        var seeded = await SeedAsync();
        var gamecast = Gamecast(Play("4018730321005", 1005, "40187303202", "999"));

        int teamsBefore;
        await using (var read = fixture.CreateContext())
            teamsBefore = await read.Teams.CountAsync();

        await using (var db = Context())
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, gamecast, CancellationToken.None);

        await using var after = fixture.CreateContext();
        Assert.Null((await after.GamePlays.SingleAsync(p => p.GameId == seeded.GameId && p.SourcePlayId == "4018730321005")).TeamId);
        Assert.Equal(teamsBefore, await after.Teams.CountAsync());
    }

    [Fact]
    public async Task AWriteIsAnnouncedAsPlaysForItsGame()
    {
        var seeded = await SeedAsync();

        var heard = new List<string>();
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        connection.Notification += (_, e) => { lock (heard) heard.Add(e.Payload); };

        await using (var listen = new NpgsqlCommand($"LISTEN {DataTopics.Channel}", connection))
            await listen.ExecuteNonQueryAsync();

        await using (var db = Context(new ChangeNotifier(NullLogger<ChangeNotifier>.Instance)))
            await new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, seeded.SourceKey, Gamecast(), CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            while (true)
                await connection.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
        }

        lock (heard)
            Assert.Equal($"plays:{seeded.GameId}", Assert.Single(heard));
    }

    [Fact]
    public async Task AnUnregisteredSourceIsRefused()
    {
        var seeded = await SeedAsync();

        await using var db = Context();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new GamecastWriter(db, TimeProvider.System).WriteAsync(seeded.GameId, "no-such-source", Gamecast(), CancellationToken.None));
    }
}
