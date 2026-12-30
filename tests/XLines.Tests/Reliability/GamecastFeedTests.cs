using System.Collections.Concurrent;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using XLines.Reliability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace XLines.Tests.Reliability;

/// <summary>
/// The feed that follows games in play (spec 2026-10-24 §6.3): every poll it reads the summary
/// of each game on, writes it through <see cref="GamecastWriter"/>, and when a game goes final it
/// writes the box score once and lets the game go. A fake port states each game, so a test can
/// say exactly what ESPN would.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public partial class GamecastFeedTests(PostgresFixture fixture)
{
    /// <summary>States each game by its event id, and counts what was asked of it.</summary>
    private sealed class FakeGamecasts(string key) : IGamecastSource
    {
        public string Key => key;

        public Dictionary<string, Func<CanonicalGamecast>> Games { get; } = [];
        public Dictionary<string, Func<StatsFetchResult>> BoxScores { get; } = [];
        public HashSet<string> Failing { get; } = [];

        // Concurrent: the loop tests count on the feed's thread and read on the test's.
        public ConcurrentDictionary<string, int> GamecastCalls { get; } = [];
        public ConcurrentDictionary<string, int> ProbabilityCalls { get; } = [];
        public ConcurrentDictionary<string, int> BoxScoreCalls { get; } = [];

        /// <summary>Games whose probability asks throw, as the core API down would.</summary>
        public HashSet<string> FailingProbabilities { get; } = [];

        /// <summary>Games whose probability asks succeed with no rows, as the core API between updates can.</summary>
        public HashSet<string> EmptyProbabilities { get; } = [];

        /// <summary>The box score each live summary carries; none stated is an empty box.</summary>
        public Dictionary<string, Func<StatsFetchResult>> LiveBoxes { get; } = [];

        /// <summary>Summaries read with their box score parsed too — the same one request.</summary>
        public ConcurrentDictionary<string, int> LiveBoxReads { get; } = [];

        /// <summary>Every summary asked, in order, and whether it was asked as a watched game's.</summary>
        public List<(string Id, bool? Watched)> Reads { get; } = [];

        /// <summary>When each summary was asked, on the real clock: how the steady-cadence test reads the loop.</summary>
        public List<TimeSpan> ReadTimes { get; } = [];

        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>When set, every summary waits for it before it comes back: how a test sees which reads were asked together.</summary>
        public Task? Hold { get; set; }

        /// <summary>How long a summary takes to come back.</summary>
        public TimeSpan ReadDelay { get; set; }

        /// <summary>The spread-cover number every probability ask states for a game's first play.</summary>
        public decimal Spread { get; set; } = 0.48m;

        /// <summary>When set, each probability ask is noted here, beside the writes (<see cref="Writes.Log"/>).</summary>
        public List<string>? Log { get; set; }

        public async Task<CanonicalGamecast?> FetchGamecastAsync(string sportKey, string sourceGameId, CancellationToken ct)
        {
            Count(GamecastCalls, sourceGameId);

            lock (Reads)
            {
                Reads.Add((sourceGameId, GamecastRequest.Current?.Watched));
                ReadTimes.Add(_clock.Elapsed);
            }

            if (ReadDelay > TimeSpan.Zero)
                await Task.Delay(ReadDelay, ct);

            if (Hold is { } hold)
                await hold.WaitAsync(ct);

            if (Failing.Contains(sourceGameId))
                throw new HttpRequestException("ESPN said no.");

            return Games.TryGetValue(sourceGameId, out var game) ? game() : null;
        }

        public async Task<GamecastRead?> FetchGamecastWithBoxAsync(string sportKey, string sourceGameId, CancellationToken ct)
        {
            Count(LiveBoxReads, sourceGameId);

            if (await FetchGamecastAsync(sportKey, sourceGameId, ct) is not { } gamecast)
                return null;

            return new GamecastRead(gamecast,
                LiveBoxes.TryGetValue(sourceGameId, out var box) ? box() : new StatsFetchResult([], [], [], new FetchCost(0)));
        }

        public Task<IReadOnlyDictionary<string, CanonicalPlayProbability>> FetchProbabilitiesAsync(
            string sportKey, string sourceGameId, CancellationToken ct)
        {
            Count(ProbabilityCalls, sourceGameId);
            Log?.Add("probabilities");

            if (FailingProbabilities.Contains(sourceGameId))
                throw new HttpRequestException("The core API said no.");

            if (EmptyProbabilities.Contains(sourceGameId))
                return Task.FromResult<IReadOnlyDictionary<string, CanonicalPlayProbability>>(new Dictionary<string, CanonicalPlayProbability>());

            IReadOnlyDictionary<string, CanonicalPlayProbability> rows = new Dictionary<string, CanonicalPlayProbability>
            {
                [$"{sourceGameId}-1"] = new($"{sourceGameId}-1", 0.55m, Spread, 0.51m)
            };

            return Task.FromResult(rows);
        }

        public Task<StatsFetchResult> FetchBoxScoreAsync(
            string sportKey, DateOnly date, string sourceGameId, CancellationToken ct)
        {
            Count(BoxScoreCalls, sourceGameId);
            return Task.FromResult(BoxScores[sourceGameId]());
        }

        /// <summary>The core API's situation for each game: the play id its <c>lastPlay</c> names. A game not listed has none.</summary>
        public ConcurrentDictionary<string, string?> Situations { get; } = [];

        /// <summary>The core API's plays, by play id.</summary>
        public ConcurrentDictionary<string, CanonicalPlay> CorePlays { get; } = [];

        /// <summary>Games whose core requests throw, as the core API down would.</summary>
        public HashSet<string> FailingCore { get; } = [];

        public ConcurrentDictionary<string, int> SituationCalls { get; } = [];
        public ConcurrentDictionary<string, int> PlayCalls { get; } = [];

        /// <summary>Every core request, in order, and whether it was asked as a watched game's.</summary>
        public ConcurrentQueue<(string Request, bool? Watched)> CoreReads { get; } = [];

        public Task<CoreSituation?> FetchSituationAsync(string sportKey, string sourceGameId, CancellationToken ct)
        {
            Count(SituationCalls, sourceGameId);
            CoreReads.Enqueue(($"situation {sourceGameId}", GamecastRequest.Current?.Watched));

            if (FailingCore.Contains(sourceGameId))
                throw new HttpRequestException("The core API said no.");

            return Task.FromResult(Situations.TryGetValue(sourceGameId, out var last) ? new CoreSituation(last) : null);
        }

        public Task<CanonicalPlay?> FetchPlayAsync(string sportKey, string sourceGameId, string playId, CancellationToken ct)
        {
            Count(PlayCalls, sourceGameId);
            CoreReads.Enqueue(($"play {playId}", GamecastRequest.Current?.Watched));

            if (FailingCore.Contains(sourceGameId))
                throw new HttpRequestException("The core API said no.");

            return Task.FromResult(CorePlays.TryGetValue(playId, out var play) ? play : null);
        }

        private static void Count(ConcurrentDictionary<string, int> calls, string id)
            => calls.AddOrUpdate(id, 1, (_, n) => n + 1);
    }

    /// <summary>
    /// The feed's clock, held at <see cref="Now"/>: a test states each poll's time, and no real
    /// time a slow query takes folds into it (the feed's <c>ReadBeganAt</c>). The loop's tests
    /// run on the real clock instead, since a timer must tick.
    /// </summary>
    private sealed class PinnedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Scaffold(Sport Sport, string SourceKey, Team Home, Team Away);

    private static readonly DateTimeOffset Now
        = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private async Task<Scaffold> SeedAsync()
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var sport = new Sport { Key = $"gcf-{suffix}", Name = "TEST" };
        db.Sports.Add(sport);

        var sourceKey = $"gcf-{suffix}";
        db.Sources.Add(new Source { Key = sourceKey, Name = "Fake ESPN", Kind = SourceKind.Stats, BaseUrl = "local://fake" });
        await db.SaveChangesAsync();

        var home = new Team { SportId = sport.Id, Name = $"Home {suffix}", Abbrev = "HOM", ExternalIds = new() { [sourceKey] = "1" } };
        var away = new Team { SportId = sport.Id, Name = $"Away {suffix}", Abbrev = "AWY", ExternalIds = new() { [sourceKey] = "2" } };
        db.Teams.AddRange(home, away);
        await db.SaveChangesAsync();

        return new Scaffold(sport, sourceKey, home, away);
    }

    private async Task<Game> GameAsync(Scaffold s, string eventId, DateTimeOffset startsAt, GameStatus status)
    {
        await using var db = fixture.CreateContext();

        var game = new Game
        {
            SportId = s.Sport.Id,
            HomeTeamId = s.Home.Id,
            AwayTeamId = s.Away.Id,
            StartsAt = startsAt,
            Status = status,
            SeasonYear = startsAt.Year,
            ExternalIds = new Dictionary<string, string> { [s.SourceKey] = eventId }
        };

        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game;
    }

    private static CanonicalDrive Drive(string eventId, int sequence, bool current)
        => new($"{eventId}-d{sequence}", sequence, "1", "4 plays", current ? null : "Punt", 12, 4, "2:10",
            IsScore: false, IsCurrent: current, StartPeriod: 1, StartClock: "15:00", StartYardLine: 25,
            EndPeriod: 1, EndClock: "12:50", EndYardLine: null);

    private static CanonicalPlay Play(string eventId, int n, int drive, int home = 0, int away = 0)
        => new($"{eventId}-{n}", n, $"{eventId}-d{drive}", Period: 1, Clock: "14:20", ClockSeconds: 860,
            TypeId: "24", Type: "Pass Reception", Text: $"Play {n}", HomeScore: home, AwayScore: away,
            IsScoring: false, IsTurnover: false, IsPenalty: false, Yardage: 7, SourceTeamId: "1",
            Start: null, End: null, HomeWinPct: null, SpreadCoverPctHome: null, TotalOverPct: null,
            Wallclock: null, Modified: null);

    /// <summary>A game on: one drive in progress, <paramref name="plays"/> plays into it.</summary>
    private static CanonicalGamecast Live(string eventId, int plays = 2)
        => new(eventId, "live", [Drive(eventId, 1, current: true)],
            Enumerable.Range(1, plays).Select(n => Play(eventId, n, 1)).ToList());

    /// <summary>
    /// One instance of the port per scope, as the host registers ESPN's: each wraps the shared
    /// fake and stamps what it was asked with its own number, so a test can see which instance —
    /// and so whose request pacing — every request went through.
    /// </summary>
    private sealed class PerScope(FakeGamecasts inner, int instance, List<(int Instance, string Request)> log) : IGamecastSource
    {
        public string Key => inner.Key;

        public Task<CanonicalGamecast?> FetchGamecastAsync(string sportKey, string sourceGameId, CancellationToken ct)
        {
            lock (log) log.Add((instance, $"summary {sourceGameId}"));
            return inner.FetchGamecastAsync(sportKey, sourceGameId, ct);
        }

        public Task<GamecastRead?> FetchGamecastWithBoxAsync(string sportKey, string sourceGameId, CancellationToken ct)
        {
            lock (log) log.Add((instance, $"summary {sourceGameId}"));
            return inner.FetchGamecastWithBoxAsync(sportKey, sourceGameId, ct);
        }

        public Task<IReadOnlyDictionary<string, CanonicalPlayProbability>> FetchProbabilitiesAsync(
            string sportKey, string sourceGameId, CancellationToken ct)
        {
            lock (log) log.Add((instance, $"probabilities {sourceGameId}"));
            return inner.FetchProbabilitiesAsync(sportKey, sourceGameId, ct);
        }

        public Task<StatsFetchResult> FetchBoxScoreAsync(
            string sportKey, DateOnly date, string sourceGameId, CancellationToken ct)
        {
            lock (log) log.Add((instance, $"box {sourceGameId}"));
            return inner.FetchBoxScoreAsync(sportKey, date, sourceGameId, ct);
        }
    }

    /// <summary>Counts the writer's calls, and fails the next one when asked to.</summary>
    private sealed class Writes
    {
        public int Calls;
        public bool FailNext;

        /// <summary>When set, each write is noted here, beside the probability asks.</summary>
        public List<string>? Log;
    }

    /// <summary>The writer as the host registers it, counted: how a test sees a write the feed skipped.</summary>
    private sealed class CountingWriter(XLinesDbContext db, Writes writes) : GamecastWriter(db, TimeProvider.System)
    {
        public override Task<GamecastWriteResult> WriteAsync(int gameId, string sourceKey, CanonicalGamecast gamecast, CancellationToken ct)
        {
            Interlocked.Increment(ref writes.Calls);
            writes.Log?.Add("write");

            if (writes.FailNext)
            {
                writes.FailNext = false;
                throw new InvalidOperationException("The database went away.");
            }

            return base.WriteAsync(gameId, sourceKey, gamecast, ct);
        }
    }

    private ServiceProvider Services(
        FakeGamecasts source, List<(int Instance, string Request)>? perScope = null, Writes? writes = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<XLinesDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddLogging();
        services.AddScoped<EntityResolver>();
        services.AddScoped(sp => new BudgetCalculator(sp.GetRequiredService<XLinesDbContext>()));
        services.AddScoped<CreditBudgetGuard>();
        services.AddScoped<StatsIngestionService>();
        if (writes is null)
            services.AddScoped<GamecastWriter>();
        else
            services.AddScoped<GamecastWriter>(sp => new CountingWriter(sp.GetRequiredService<XLinesDbContext>(), writes));

        if (perScope is null)
        {
            services.AddSingleton<IGamecastSource>(source);
        }
        else
        {
            var instances = 0;
            services.AddScoped<IGamecastSource>(_ => new PerScope(source, Interlocked.Increment(ref instances), perScope));
        }

        return services.BuildServiceProvider();
    }

    private GamecastFeed Feed(
        Scaffold s, FakeGamecasts source, int maxFollowed = 4,
        Action<GamecastOptions>? configure = null, List<(int Instance, string Request)>? perScope = null,
        GamecastLanes? lanes = null, bool adaptive = false, Writes? writes = null, TimeProvider? time = null,
        SchedulerLeadership? leadership = null)
    {
        var gamecast = new GamecastOptions { Sports = [s.Sport.Key], MaxFollowedGames = maxFollowed };
        configure?.Invoke(gamecast);

        // Most tests here are about what one read does, and read an unwatched game every poll as
        // the feed did before its cadence adapted; the adaptive cadence has tests of its own.
        if (!adaptive)
        {
            gamecast.UnwatchedPoll = gamecast.Poll;
            gamecast.BreakPoll = gamecast.Poll;
        }

        return new(Services(source, perScope, writes).GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new IngestionOptions { Gamecast = gamecast }),
            lanes ?? new GamecastLanes(),
            NullLogger<GamecastFeed>.Instance, time ?? new PinnedClock(Now), leadership);
    }

    /// <summary>One host's claim on the feed, against the test database.</summary>
    private SchedulerLeadership Leadership()
    {
        var services = new ServiceCollection();
        services.AddDbContext<XLinesDbContext>(o => o.UseNpgsql(fixture.ConnectionString));

        return new SchedulerLeadership(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, NullLogger<SchedulerLeadership>.Instance);
    }

    /// <summary>The fast lane alone, as the feed read before it had a slow one.</summary>
    private static void NoSlowLane(GamecastOptions o) => o.SlowLanePerPoll = 0;

    private async Task MarkAsync(Game game, GameStatus status)
    {
        await using var db = fixture.CreateContext();
        var row = await db.Games.SingleAsync(g => g.Id == game.Id);
        row.Status = status;
        await db.SaveChangesAsync();
    }

    private async Task<bool> AnyCurrentDriveAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return await db.GameDrives.AnyAsync(d => d.GameId == gameId && d.IsCurrent);
    }

    private static StatsFetchResult NoBoxScore => new([], [], [], new FetchCost(1));

    private async Task<int> PlaysAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return await db.GamePlays.CountAsync(p => p.GameId == gameId);
    }

    [Fact]
    public async Task It_follows_only_the_games_in_play()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        // Started an hour ago and not yet marked live here: in play all the same.
        var live = await GameAsync(s, "e-live", Now.AddHours(-1), GameStatus.Scheduled);
        var later = await GameAsync(s, "e-later", Now.AddHours(2), GameStatus.Scheduled);
        var done = await GameAsync(s, "e-done", Now.AddHours(-6), GameStatus.Final);

        foreach (var id in new[] { "e-live", "e-later", "e-done" })
            source.Games[id] = () => Live(id);

        await Feed(s, source).PollAsync(Now, CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls.GetValueOrDefault("e-live"));
        Assert.False(source.GamecastCalls.ContainsKey("e-later"));
        Assert.False(source.GamecastCalls.ContainsKey("e-done"));

        Assert.Equal(2, await PlaysAsync(live.Id));
        Assert.Equal(0, await PlaysAsync(later.Id));
        Assert.Equal(0, await PlaysAsync(done.Id));
    }

    [Fact]
    public async Task It_follows_no_more_than_the_ceiling_earliest_first()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        await GameAsync(s, "e-1", Now.AddHours(-3), GameStatus.Live);
        await GameAsync(s, "e-3", Now.AddHours(-1), GameStatus.Live);
        await GameAsync(s, "e-2", Now.AddHours(-2), GameStatus.Live);

        foreach (var id in new[] { "e-1", "e-2", "e-3" })
            source.Games[id] = () => Live(id);

        // The fast lane alone: the slow lane would read e-3 in its turn (tested below).
        var feed = Feed(s, source, maxFollowed: 2, configure: NoSlowLane);
        await feed.PollAsync(Now, CancellationToken.None);

        Assert.Equal(["e-1", "e-2"], source.GamecastCalls.Keys.Order());
    }

    [Fact]
    public async Task Probabilities_are_asked_at_their_own_slower_cadence_and_merged_on_every_write()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-p", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-p"] = () => Live("e-p");

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-p"]);
        Assert.Equal(1, source.ProbabilityCalls["e-p"]);

        await feed.PollAsync(Now.AddSeconds(60), CancellationToken.None);
        Assert.Equal(2, source.ProbabilityCalls["e-p"]);

        await using var db = fixture.CreateContext();
        var first = await db.GamePlays.SingleAsync(p => p.GameId == game.Id && p.Sequence == 1);
        Assert.Equal(0.48m, first.SpreadCoverPctHome);
        Assert.Equal(0.51m, first.TotalOverPct);
    }

    [Fact]
    public async Task A_restarted_feed_whose_first_probability_ask_fails_keeps_the_stored_numbers_and_asks_again_a_poll_on()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-r", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-r"] = () => Live("e-r");

        // The feed before the restart: the numbers are stored with the plays.
        await Feed(s, source).PollAsync(Now, CancellationToken.None);
        Assert.Equal(0.48m, await SpreadAsync(game.Id));

        // After it, the core API is down. A third play arrives, so the write is not skipped.
        source.FailingProbabilities.Add("e-r");
        source.Games["e-r"] = () => Live("e-r", plays: 3);

        var restarted = Feed(s, source);
        await restarted.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(3, await PlaysAsync(game.Id));
        Assert.Equal(0.48m, await SpreadAsync(game.Id));

        await using (var db = fixture.CreateContext())
        {
            var first = await db.GamePlays.SingleAsync(p => p.GameId == game.Id && p.Sequence == 1);
            Assert.Equal(0.51m, first.TotalOverPct);
        }

        // Asked again a poll on, not a ProbabilityPoll on; when it answers, its numbers land.
        Assert.Equal(2, source.ProbabilityCalls["e-r"]);
        source.FailingProbabilities.Clear();
        source.Spread = 0.61m;

        await restarted.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        Assert.Equal(3, source.ProbabilityCalls["e-r"]);
        Assert.Equal(0.61m, await SpreadAsync(game.Id));

        // Held now: back to the probability cadence.
        await restarted.PollAsync(Now.AddSeconds(45), CancellationToken.None);
        Assert.Equal(3, source.ProbabilityCalls["e-r"]);
    }

    [Fact]
    public async Task A_lease_written_by_another_host_puts_the_game_in_the_watched_fast_lane()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);

        // The window is on a web host that does not run the feed: its lease is a row, not the
        // lanes of this process. The later game, so the lease is what moves it first.
        await using (var db = fixture.CreateContext())
        {
            db.GamecastInterests.Add(new XLines.Data.Gamecast.GamecastInterest
            {
                GameId = games[1].Id,
                Holder = "desk-elsewhere",
                Until = Now + GamecastLanes.Lease
            });
            await db.SaveChangesAsync();
        }

        var lanes = new GamecastLanes();
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // Read first, and asked as a watched read; then riding the fast beat between polls.
        Assert.Equal((games[1].ExternalIds[s.SourceKey], (bool?)true), source.Reads[0]);
        Assert.True(lanes.Snapshot!.RidesWatchedFast(games[1].Id));

        source.Reads.Clear();
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.Equal([games[1].ExternalIds[s.SourceKey]], source.Reads.Select(r => r.Id));

        // Run out: the next poll reads it as nobody's, and the sweep takes the row away.
        await feed.PollAsync(Now + GamecastLanes.Lease + TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert.False(lanes.Snapshot!.RidesWatchedFast(games[1].Id));

        await using (var db = fixture.CreateContext())
            Assert.False(await db.GamecastInterests.AnyAsync(i => i.GameId == games[1].Id));
    }

    private async Task<decimal?> SpreadAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return (await db.GamePlays.SingleAsync(p => p.GameId == gameId && p.Sequence == 1)).SpreadCoverPctHome;
    }

    [Fact]
    public async Task A_game_gone_final_gets_its_box_score_once_and_is_let_go()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-f", Now.AddHours(-3), GameStatus.Live);

        var final = false;
        // Final: a third play, and the drive ESPN dropped from "current" still claiming it in the
        // payload's last state — the store must not keep a current drive on a finished game.
        source.Games["e-f"] = () => final
            ? new CanonicalGamecast("e-f", "final", [Drive("e-f", 1, current: true)],
                [Play("e-f", 1, 1), Play("e-f", 2, 1), Play("e-f", 3, 1, home: 17, away: 10)])
            : Live("e-f");

        source.BoxScores["e-f"] = () => new StatsFetchResult(
            Games: [new CanonicalGame("e-f", s.Sport.Key, s.Home.Name, s.Away.Name, game.StartsAt, "final", 17, 10)],
            Players: [new CanonicalPlayer("p-1", s.Sport.Key, "Pat Passer", "QB", "1", s.Home.Name)],
            PlayerStats: [new CanonicalPlayerStat("p-1", "e-f", """{"passingYards":250}""", "1", s.Home.Name)],
            Cost: new FetchCost(2));

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);

        final = true;
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(45), CancellationToken.None);

        Assert.Equal(2, source.GamecastCalls["e-f"]);
        Assert.Equal(1, source.BoxScoreCalls["e-f"]);
        Assert.Equal(3, await PlaysAsync(game.Id));

        await using var db = fixture.CreateContext();
        Assert.False(await db.GameDrives.AnyAsync(d => d.GameId == game.Id && d.IsCurrent));
        Assert.True(await db.PlayerGameStats.AnyAsync(st => st.GameId == game.Id));

        var stored = await db.Games.SingleAsync(g => g.Id == game.Id);
        Assert.Equal(GameStatus.Final, stored.Status);
        Assert.Equal((17, 10), (stored.HomeScore, stored.AwayScore));
    }

    [Fact]
    public async Task A_game_the_live_pass_marked_final_first_still_gets_its_last_write_and_box_score()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-r", Now.AddHours(-3), GameStatus.Live);

        var final = false;
        source.Games["e-r"] = () => final
            ? new CanonicalGamecast("e-r", "final", [Drive("e-r", 1, current: false)],
                [Play("e-r", 1, 1), Play("e-r", 2, 1), Play("e-r", 3, 1)])
            : Live("e-r");

        source.BoxScores["e-r"] = () => new StatsFetchResult(
            Games: [new CanonicalGame("e-r", s.Sport.Key, s.Home.Name, s.Away.Name, game.StartsAt, "final", 3, 0)],
            Players: [], PlayerStats: [], Cost: new FetchCost(2));

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);

        // The scoreboard pass landed the final between two polls, so the game is no longer in play.
        await using (var db = fixture.CreateContext())
        {
            var row = await db.Games.SingleAsync(g => g.Id == game.Id);
            row.Status = GameStatus.Final;
            await db.SaveChangesAsync();
        }

        final = true;
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);

        Assert.Equal(2, source.GamecastCalls["e-r"]);
        Assert.Equal(1, source.BoxScoreCalls["e-r"]);
        Assert.Equal(3, await PlaysAsync(game.Id));
    }

    [Fact]
    public async Task One_game_failing_does_not_cost_the_others_or_the_loop()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        await GameAsync(s, "e-bad", Now.AddHours(-2), GameStatus.Live);
        var good = await GameAsync(s, "e-good", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-good"] = () => Live("e-good");
        source.Failing.Add("e-bad");

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(2, source.GamecastCalls["e-bad"]);
        Assert.Equal(2, source.GamecastCalls["e-good"]);
        Assert.Equal(2, await PlaysAsync(good.Id));
    }

    [Fact]
    public async Task Every_request_in_a_poll_goes_through_one_port_so_its_pacing_spans_the_games()
    {
        // The adapter spaces its requests by RequestDelay, measured from its own last request; a
        // port per game starts each one's clock afresh and the summaries go out back to back. The
        // pacing itself is the adapter's; what the feed owes it is one instance for the whole poll.
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var log = new List<(int Instance, string Request)>();

        foreach (var (id, hours) in new[] { ("e-a", -3), ("e-b", -2), ("e-c", -1) })
        {
            await GameAsync(s, id, Now.AddHours(hours), GameStatus.Live);
            source.Games[id] = () => Live(id);
        }

        var feed = Feed(s, source, perScope: log);
        await feed.PollAsync(Now, CancellationToken.None);

        Assert.Equal(6, log.Count);
        Assert.Single(log.Select(r => r.Instance).Distinct());

        log.Clear();
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(3, log.Count);
        Assert.Single(log.Select(r => r.Instance).Distinct());
    }

    [Fact]
    public async Task A_game_marked_final_while_its_summary_still_says_live_is_followed_until_the_summary_agrees()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-lag", Now.AddHours(-3), GameStatus.Live);

        var reads = 0;
        source.Games["e-lag"] = () => ++reads switch
        {
            1 => Live("e-lag"),
            // The scoreboard has the final; the summary, cached apart, has not caught up.
            2 or 3 => Live("e-lag", plays: 3),
            // And the final payload still calls its last drive current.
            _ => new CanonicalGamecast("e-lag", "final", [Drive("e-lag", 1, current: true)],
                [Play("e-lag", 1, 1), Play("e-lag", 2, 1), Play("e-lag", 3, 1), Play("e-lag", 4, 1, home: 20, away: 17)])
        };
        source.BoxScores["e-lag"] = () => NoBoxScore;

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        await MarkAsync(game, GameStatus.Final);

        for (var i = 1; i <= 5; i++)
            await feed.PollAsync(Now.AddSeconds(15 * i), CancellationToken.None);

        Assert.Equal(4, source.GamecastCalls["e-lag"]);
        Assert.Equal(1, source.BoxScoreCalls["e-lag"]);
        Assert.Equal(4, await PlaysAsync(game.Id));
        Assert.False(await AnyCurrentDriveAsync(game.Id));
        Assert.Empty(feed.Following);
    }

    [Fact]
    public async Task A_leaving_game_whose_summary_never_says_final_is_finished_after_a_bounded_number_of_reads()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-stuck", Now.AddHours(-3), GameStatus.Live);
        source.Games["e-stuck"] = () => Live("e-stuck");
        source.BoxScores["e-stuck"] = () => NoBoxScore;

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        Assert.True(await AnyCurrentDriveAsync(game.Id));

        await MarkAsync(game, GameStatus.Final);

        for (var i = 1; i <= 12; i++)
            await feed.PollAsync(Now.AddSeconds(15 * i), CancellationToken.None);

        Assert.Equal(1 + GamecastFeed.LeavingReads, source.GamecastCalls["e-stuck"]);
        Assert.Equal(1, source.BoxScoreCalls["e-stuck"]);
        Assert.False(await AnyCurrentDriveAsync(game.Id));
        Assert.Empty(feed.Following);
    }

    [Fact]
    public async Task A_game_that_keeps_failing_is_backed_off_and_gives_its_slot_to_a_healthy_one()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        await GameAsync(s, "e-404", Now.AddHours(-2), GameStatus.Live);
        var good = await GameAsync(s, "e-ok", Now.AddHours(-1), GameStatus.Live);
        source.Failing.Add("e-404");
        source.Games["e-ok"] = () => Live("e-ok");

        // The one fast-lane slot is the point here; the slow lane would read e-ok every poll regardless.
        var feed = Feed(s, source, maxFollowed: 1, configure: NoSlowLane);
        var t = 0;

        for (; t < GamecastFeed.FailuresBeforeBackOff; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        Assert.Equal(GamecastFeed.FailuresBeforeBackOff, source.GamecastCalls["e-404"]);
        Assert.False(source.GamecastCalls.ContainsKey("e-ok"));

        // Long past any back-off: still the healthy game holds the one slot.
        for (var i = 0; i < 4; i++, t++)
            await feed.PollAsync(Now.AddSeconds(15 * t).AddMinutes(30 * i), CancellationToken.None);

        Assert.Equal(GamecastFeed.FailuresBeforeBackOff, source.GamecastCalls["e-404"]);
        Assert.Equal(4, source.GamecastCalls["e-ok"]);
        Assert.Equal(2, await PlaysAsync(good.Id));
        Assert.False(source.ProbabilityCalls.ContainsKey("e-404"));
    }

    [Fact]
    public async Task A_backed_off_game_is_asked_again_once_its_back_off_has_passed()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-flaky", Now.AddHours(-1), GameStatus.Live);
        source.Failing.Add("e-flaky");

        var feed = Feed(s, source);

        for (var t = 0; t < GamecastFeed.FailuresBeforeBackOff; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        var last = Now.AddSeconds(15 * (GamecastFeed.FailuresBeforeBackOff - 1));
        await feed.PollAsync(last.AddSeconds(30), CancellationToken.None);
        Assert.Equal(GamecastFeed.FailuresBeforeBackOff, source.GamecastCalls["e-flaky"]);

        // It recovers: the next ask after the back-off finds it and follows it again.
        source.Failing.Remove("e-flaky");
        source.Games["e-flaky"] = () => Live("e-flaky");
        await feed.PollAsync(last.AddMinutes(5), CancellationToken.None);
        await feed.PollAsync(last.AddMinutes(5).AddSeconds(15), CancellationToken.None);

        Assert.Equal(GamecastFeed.FailuresBeforeBackOff + 2, source.GamecastCalls["e-flaky"]);
    }

    [Fact]
    public async Task A_game_whose_summary_stays_pre_asks_no_probabilities_and_is_backed_off()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        await GameAsync(s, "e-delay", Now.AddHours(-2), GameStatus.Scheduled);
        await GameAsync(s, "e-on", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-delay"] = () => new CanonicalGamecast("e-delay", "scheduled", [], []);
        source.Games["e-on"] = () => Live("e-on");

        var feed = Feed(s, source, maxFollowed: 1, configure: NoSlowLane);

        for (var t = 0; t < GamecastFeed.FailuresBeforeBackOff + 2; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        Assert.Equal(GamecastFeed.FailuresBeforeBackOff, source.GamecastCalls["e-delay"]);
        Assert.False(source.ProbabilityCalls.ContainsKey("e-delay"));
        Assert.Equal(2, source.GamecastCalls["e-on"]);
    }

    [Fact]
    public async Task A_postponed_game_is_let_go_and_not_taken_up_again()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        // ESPN has it postponed; our row has not caught up and still says live.
        await GameAsync(s, "e-pp", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-pp"] = () => new CanonicalGamecast("e-pp", "postponed", [], []);

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-pp"]);
        Assert.Empty(feed.Following);
    }

    [Fact]
    public async Task A_probability_cadence_of_zero_or_less_reads_as_the_default()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-z", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-z"] = () => Live("e-z");

        var feed = Feed(s, source, configure: o => o.ProbabilityPoll = TimeSpan.FromSeconds(-5));

        for (var t = 0; t < 3; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        Assert.Equal(1, source.ProbabilityCalls["e-z"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_poll_of_zero_or_less_reads_as_the_default_rather_than_spinning_or_stopping_the_host(int seconds)
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-poll", DateTimeOffset.UtcNow.AddHours(-1), GameStatus.Live);
        source.Games["e-poll"] = () => Live("e-poll");

        var feed = Feed(s, source, configure: o => o.Poll = TimeSpan.FromSeconds(seconds), time: TimeProvider.System);
        await feed.StartAsync(CancellationToken.None);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);

            while (!source.GamecastCalls.ContainsKey("e-poll") && DateTime.UtcNow < deadline)
                await Task.Delay(50);

            await Task.Delay(500);

            Assert.Equal(1, source.GamecastCalls.GetValueOrDefault("e-poll"));
            Assert.False(feed.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>A live summary's box score: one line a side, the quarterback's yards as given.</summary>
    private static StatsFetchResult LiveBox(Scaffold s, string eventId, int passingYards = 76)
        => new(
            Games: [],
            Players:
            [
                new CanonicalPlayer($"{eventId}-qb", s.Sport.Key, $"Quinn Passer {eventId}", "QB", "1", s.Home.Name),
                new CanonicalPlayer($"{eventId}-rb", s.Sport.Key, $"Rory Runner {eventId}", "RB", "2", s.Away.Name)
            ],
            PlayerStats:
            [
                new CanonicalPlayerStat($"{eventId}-qb", eventId, $$"""{"YDS":"{{passingYards}}"}""", "1", s.Home.Name),
                new CanonicalPlayerStat($"{eventId}-rb", eventId, """{"CAR":"5","YDS":"15"}""", "2", s.Away.Name)
            ],
            Cost: new FetchCost(0));

    private async Task<int> StatLinesAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return await db.PlayerGameStats.CountAsync(st => st.GameId == gameId);
    }

    private async Task<int> GamecastRunsAsync(Scaffold s)
    {
        await using var db = fixture.CreateContext();
        return await db.IngestionRuns.CountAsync(r => r.Source!.Key == s.SourceKey && r.JobKey == IngestionJobs.EspnGamecastLive);
    }

    [Fact]
    public async Task A_live_game_gets_its_box_score_from_the_summary_it_already_read()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-box", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-box"] = () => Live("e-box");
        source.LiveBoxes["e-box"] = () => LiveBox(s, "e-box");

        await Feed(s, source).PollAsync(Now, CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-box"]);
        Assert.Equal(1, source.LiveBoxReads["e-box"]);
        Assert.False(source.BoxScoreCalls.ContainsKey("e-box"));
        Assert.Equal(2, await StatLinesAsync(game.Id));

        // Written under the live box's own run, apart from the final box's: a line from it is not
        // a final's stats, and the results sweep still owes the game until one lands.
        await using var db = fixture.CreateContext();
        var run = await db.IngestionRuns.SingleAsync(r => r.Source!.Key == s.SourceKey && r.JobKey == IngestionJobs.EspnGamecastLive);
        Assert.Equal(RunStatus.Success, run.Status);
        Assert.All(await db.PlayerGameStats.Where(st => st.GameId == game.Id).ToListAsync(),
            st => Assert.Equal(run.Id, st.IngestionRunId));
    }

    [Fact]
    public async Task A_poll_inside_the_box_cadence_parses_no_box_and_writes_none()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-cad", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-cad"] = () => Live("e-cad");

        var yards = 76;
        source.LiveBoxes["e-cad"] = () => LiveBox(s, "e-cad", yards);

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);

        yards = 90;
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(45), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-cad"]);
        Assert.Equal(1, source.LiveBoxReads["e-cad"]);
        Assert.Equal(1, await GamecastRunsAsync(s));

        await using var db = fixture.CreateContext();
        Assert.All(await db.PlayerGameStats.Where(st => st.GameId == game.Id).Select(st => st.StatLine).ToListAsync(),
            line => Assert.DoesNotContain("90", line));
    }

    [Fact]
    public async Task A_box_poll_that_finds_nothing_changed_writes_no_run()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-same", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-same"] = () => Live("e-same");

        var yards = 76;
        source.LiveBoxes["e-same"] = () => LiveBox(s, "e-same", yards);

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(60), CancellationToken.None);

        Assert.Equal(2, source.LiveBoxReads["e-same"]);
        Assert.Equal(1, await GamecastRunsAsync(s));

        // And a line that moved is written, under a run of its own.
        yards = 104;
        await feed.PollAsync(Now.AddSeconds(120), CancellationToken.None);

        Assert.Equal(2, await GamecastRunsAsync(s));
        Assert.Equal(2, await StatLinesAsync(game.Id));

        await using var db = fixture.CreateContext();
        Assert.Contains(await db.PlayerGameStats.Where(st => st.GameId == game.Id).Select(st => st.StatLine).ToListAsync(),
            line => line.Contains("104"));
    }

    [Fact]
    public async Task A_live_box_write_leaves_the_games_status_and_score_alone()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-keep", Now.AddHours(-1), GameStatus.Live);

        await using (var db = fixture.CreateContext())
        {
            var row = await db.Games.SingleAsync(g => g.Id == game.Id);
            row.HomeScore = 14;
            row.AwayScore = 10;
            await db.SaveChangesAsync();
        }

        source.Games["e-keep"] = () => Live("e-keep");

        // A box that also states the game, as a final box does — final and scoreless. Live, that
        // row is not the box's to write: the scoreboard pass owns the status and the score.
        source.LiveBoxes["e-keep"] = () => LiveBox(s, "e-keep") with
        {
            Games = [new CanonicalGame("e-keep", s.Sport.Key, s.Home.Name, s.Away.Name, game.StartsAt, "final", 0, 0)]
        };

        await Feed(s, source).PollAsync(Now, CancellationToken.None);

        Assert.Equal(2, await StatLinesAsync(game.Id));

        await using var check = fixture.CreateContext();
        var stored = await check.Games.SingleAsync(g => g.Id == game.Id);
        Assert.Equal(GameStatus.Live, stored.Status);
        Assert.Equal((14, 10), (stored.HomeScore, stored.AwayScore));
    }

    [Fact]
    public async Task A_box_cadence_of_zero_or_less_reads_as_the_default()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-bz", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-bz"] = () => Live("e-bz");

        var feed = Feed(s, source, configure: o => o.BoxPoll = TimeSpan.Zero);

        for (var t = 0; t < 4; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        Assert.Equal(1, source.LiveBoxReads["e-bz"]);
        Assert.Equal(4, source.GamecastCalls["e-bz"]);
    }

    /// <summary>Whether the results sweep and the data rule both owe this final its stats.</summary>
    private async Task<(bool Sweep, int Rule)> OwedAsync(Scaffold s, int gameId)
    {
        await using var db = fixture.CreateContext();
        var sweep = await IngestionJobs.StatsOwed(db, [s.Sport.Key]).AnyAsync(g => g.Id == gameId);
        var rule = (await new DataQuality(db).FinalsWithoutStatsAsync(TimeSpan.Zero, TimeSpan.FromDays(2)))
            .SingleOrDefault(c => c.SportKey == s.Sport.Key)?.Games ?? 0;
        return (sweep, rule);
    }

    [Fact]
    public async Task A_final_whose_box_never_came_is_owed_though_it_holds_the_live_lines()
    {
        // The summary never said final, so the final box came back empty: the game keeps its last
        // mid-game box, and nothing but the owed rule will ever re-walk it.
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-stale", Now.AddHours(-3), GameStatus.Live);
        source.Games["e-stale"] = () => Live("e-stale");
        source.LiveBoxes["e-stale"] = () => LiveBox(s, "e-stale");
        source.BoxScores["e-stale"] = () => NoBoxScore;

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);

        await MarkAsync(game, GameStatus.Final);

        for (var t = 1; t <= GamecastFeed.LeavingReads + 1; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        Assert.Equal(1, source.BoxScoreCalls["e-stale"]);
        Assert.Equal(2, await StatLinesAsync(game.Id));
        Assert.Equal((true, 1), await OwedAsync(s, game.Id));
    }

    [Theory]
    [InlineData(76)]    // the final box says what the last live one did: no line moves
    [InlineData(212)]   // the final box moved every line it carries
    public async Task A_final_box_settles_what_is_owed_whether_or_not_its_lines_moved(int finalYards)
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-set", Now.AddHours(-3), GameStatus.Live);

        var final = false;
        source.Games["e-set"] = () => final
            ? new CanonicalGamecast("e-set", "final", [Drive("e-set", 1, current: false)], [Play("e-set", 1, 1)])
            : Live("e-set");
        source.LiveBoxes["e-set"] = () => LiveBox(s, "e-set", passingYards: 76);
        source.BoxScores["e-set"] = () => LiveBox(s, "e-set", finalYards) with
        {
            Games = [new CanonicalGame("e-set", s.Sport.Key, s.Home.Name, s.Away.Name, game.StartsAt, "final", 17, 10)]
        };

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);

        final = true;
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(1, source.BoxScoreCalls["e-set"]);
        Assert.Equal((false, 0), await OwedAsync(s, game.Id));

        // Every line carries the final box's run now, the unchanged ones too: a line left on the
        // live run would leave the game owed again on every sweep.
        await using var db = fixture.CreateContext();
        var jobs = await db.PlayerGameStats.Where(st => st.GameId == game.Id)
            .Select(st => db.IngestionRuns.Single(r => r.Id == st.IngestionRunId).JobKey)
            .ToListAsync();
        Assert.Equal(2, jobs.Count);
        Assert.All(jobs, job => Assert.Equal(GamecastFeed.JobKey, job));
    }

    /// <summary>
    /// <paramref name="count"/> games in play, live on ESPN, named e-1 … e-n and started an hour
    /// apart, e-1 earliest — so start order and id order agree.
    /// </summary>
    private async Task<List<Game>> SlateAsync(Scaffold s, FakeGamecasts source, int count)
    {
        var games = new List<Game>();

        for (var n = 1; n <= count; n++)
        {
            var id = $"e-{n}";
            games.Add(await GameAsync(s, id, Now.AddHours(n - count - 1), GameStatus.Live));
            source.Games[id] = () => Live(id);
        }

        return games;
    }

    [Fact]
    public async Task A_watched_game_past_the_ceiling_takes_a_fast_lane_slot_from_one_nobody_is_watching()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        var lanes = new GamecastLanes();
        lanes.Watch(games[2].Id, Now);

        var feed = Feed(s, source, maxFollowed: 2, configure: NoSlowLane, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(["e-1", "e-3"], source.GamecastCalls.Keys.Order());
        Assert.Equal(2, source.GamecastCalls["e-3"]);
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(games[2].Id));
        Assert.Null(lanes.LaneOf(games[1].Id));
    }

    [Fact]
    public async Task A_watch_whose_lease_ran_out_no_longer_puts_its_game_first()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        var lanes = new GamecastLanes();
        lanes.Watch(games[2].Id, Now);

        var feed = Feed(s, source, maxFollowed: 2, configure: NoSlowLane, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // The window went away without saying so; the lease is the backstop.
        await feed.PollAsync(Now + GamecastLanes.Lease, CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-3"]);
        Assert.Equal(1, source.GamecastCalls["e-2"]);
        Assert.Equal(2, source.GamecastCalls["e-1"]);
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(games[1].Id));
    }

    [Fact]
    public async Task On_a_seven_game_window_every_slow_game_is_read_once_every_three_polls()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await SlateAsync(s, source, 7);

        var feed = Feed(s, source, maxFollowed: 4);
        var slow = new[] { "e-5", "e-6", "e-7" };

        for (var round = 1; round <= 3; round++)
        {
            for (var p = 0; p < 3; p++)
            {
                var before = slow.ToDictionary(id => id, id => source.GamecastCalls.GetValueOrDefault(id));
                await feed.PollAsync(Now.AddSeconds(15 * ((round - 1) * 3 + p)), CancellationToken.None);

                // One slow game a poll, never two.
                Assert.Single(slow, id => source.GamecastCalls.GetValueOrDefault(id) != before[id]);
            }

            // Every slow game read exactly once in each three polls; the fast lane every poll.
            Assert.All(slow, id => Assert.Equal(round, source.GamecastCalls.GetValueOrDefault(id)));
            Assert.All(new[] { "e-1", "e-2", "e-3", "e-4" }, id => Assert.Equal(round * 3, source.GamecastCalls[id]));
        }

        // Held between turns: all seven, not just the four read every poll.
        Assert.Equal(7, feed.Following.Count);
    }

    [Fact]
    public async Task A_slow_lane_turn_asks_probabilities_only_when_their_cadence_is_due()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await SlateAsync(s, source, 7);

        var feed = Feed(s, source, maxFollowed: 4);

        // Nine polls, two minutes: e-5's turns fall at 0, 45 and 90 seconds.
        for (var p = 0; p < 9; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-5"]);
        Assert.Equal(2, source.ProbabilityCalls["e-5"]);
    }

    [Fact]
    public async Task With_the_slow_lane_off_only_the_fast_lane_is_read()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await SlateAsync(s, source, 7);

        var feed = Feed(s, source, maxFollowed: 4, configure: NoSlowLane);

        for (var p = 0; p < 4; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        Assert.Equal(["e-1", "e-2", "e-3", "e-4"], source.GamecastCalls.Keys.Order());
        Assert.All(source.GamecastCalls.Values, calls => Assert.Equal(4, calls));
        Assert.Equal(4, feed.Following.Count);
    }

    [Fact]
    public async Task A_slow_lane_game_that_goes_final_gets_its_final_box_once()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        // e-2 is marked final by the scoreboard pass between its turns; e-3's own summary says
        // final on its turn. Both are in the slow lane behind e-1.
        var final = false;

        foreach (var id in new[] { "e-2", "e-3" })
        {
            source.Games[id] = () => final
                ? new CanonicalGamecast(id, "final", [Drive(id, 1, current: true)],
                    [Play(id, 1, 1), Play(id, 2, 1), Play(id, 3, 1)])
                : Live(id);
            source.BoxScores[id] = () => NoBoxScore;
        }

        var feed = Feed(s, source, maxFollowed: 1);
        await feed.PollAsync(Now, CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-2"]);
        Assert.False(source.GamecastCalls.ContainsKey("e-3"));

        await MarkAsync(games[1], GameStatus.Final);
        final = true;

        for (var p = 1; p <= 4; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        // e-2 read once more, as leaving, though its slow turn had passed; e-3 on its turn.
        Assert.Equal(2, source.GamecastCalls["e-2"]);
        Assert.Equal(1, source.GamecastCalls["e-3"]);
        Assert.Equal(1, source.BoxScoreCalls["e-2"]);
        Assert.Equal(1, source.BoxScoreCalls["e-3"]);
        Assert.Equal(3, await PlaysAsync(games[1].Id));
        Assert.Equal(3, await PlaysAsync(games[2].Id));
        Assert.False(await AnyCurrentDriveAsync(games[1].Id));
        Assert.False(await AnyCurrentDriveAsync(games[2].Id));
        Assert.Equal([games[0].Id], feed.Following);
    }

    [Fact]
    public async Task The_snapshot_reports_each_games_lane_the_counts_and_when_each_was_last_read()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);

        var bad = await GameAsync(s, "e-404", Now.AddHours(-5), GameStatus.Live);
        source.Failing.Add("e-404");
        var games = await SlateAsync(s, source, 3);

        var lanes = new GamecastLanes();
        var feed = Feed(s, source, maxFollowed: 2, lanes: lanes);
        Assert.Null(lanes.Snapshot);

        // Four failed reads back e-404 off; the fifth poll is inside its back-off.
        var t = 0;
        for (; t <= GamecastFeed.FailuresBeforeBackOff; t++)
            await feed.PollAsync(Now.AddSeconds(15 * t), CancellationToken.None);

        var at = Now.AddSeconds(15 * (t - 1));
        var snapshot = Assert.IsType<GamecastFeedSnapshot>(lanes.Snapshot);

        Assert.Equal(at, snapshot.At);
        Assert.Equal(4, snapshot.InPlay);
        Assert.Equal(2, snapshot.FastLaneSize);
        Assert.Equal(new Dictionary<int, GamecastLane>
        {
            [bad.Id] = GamecastLane.BackedOff,
            [games[0].Id] = GamecastLane.Fast,
            [games[1].Id] = GamecastLane.Fast,
            [games[2].Id] = GamecastLane.Slow
        }, snapshot.Games);

        Assert.False(snapshot.LastReadAt.ContainsKey(bad.Id));
        Assert.Equal(at, snapshot.LastReadAt[games[0].Id]);
        Assert.Equal(at, snapshot.LastReadAt[games[1].Id]);
        Assert.True(snapshot.LastReadAt[games[2].Id] <= at);
        Assert.Equal(GamecastLane.Slow, lanes.LaneOf(games[2].Id));
    }

    /// <summary>A live game at a break: ESPN's header says "Halftime" or "End of 1st" there.</summary>
    private static CanonicalGamecast AtBreak(string eventId, string detail = "Halftime")
        => Live(eventId) with { StatusDetail = detail };

    [Fact]
    public async Task A_watched_game_is_read_first_in_the_poll_and_asked_as_watched()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        // The latest start, so start order alone would read it last.
        var lanes = new GamecastLanes();
        lanes.Watch(games[2].Id, Now);

        await Feed(s, source, lanes: lanes).PollAsync(Now, CancellationToken.None);

        Assert.Equal([("e-3", (bool?)true), ("e-1", false), ("e-2", false)], source.Reads);
    }

    [Fact]
    public async Task A_watched_game_leaving_play_is_still_read_before_the_unwatched()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);
        source.BoxScores["e-3"] = () => NoBoxScore;

        var lanes = new GamecastLanes();
        lanes.Watch(games[2].Id, Now);
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // The scoreboard pass marked it final; its summary, cached apart, still says live.
        await MarkAsync(games[2], GameStatus.Final);
        source.Reads.Clear();
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(("e-3", (bool?)true), source.Reads[0]);
    }

    [Fact]
    public async Task Every_watched_game_is_read_every_poll_however_many_the_ceiling_allows()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 4);

        var lanes = new GamecastLanes();
        foreach (var g in games.Skip(1))
            lanes.Watch(g.Id, Now);

        var feed = Feed(s, source, maxFollowed: 2, configure: NoSlowLane, lanes: lanes);

        for (var p = 0; p < 3; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        Assert.All(new[] { "e-2", "e-3", "e-4" }, id => Assert.Equal(3, source.GamecastCalls[id]));
        Assert.All(games.Skip(1), g => Assert.Equal(GamecastLane.Fast, lanes.LaneOf(g.Id)));
    }

    [Fact]
    public async Task A_watched_game_whose_reads_keep_failing_is_never_backed_off()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-404", Now.AddHours(-1), GameStatus.Live);
        source.Failing.Add("e-404");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        var polls = GamecastFeed.FailuresBeforeBackOff + 3;

        for (var p = 0; p < polls; p++)
        {
            // The window renews its lease as it does while open.
            lanes.Renew(game.Id, Now.AddSeconds(15 * p));
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);
        }

        // Someone has it open: every poll is its retry.
        Assert.Equal(polls, source.GamecastCalls["e-404"]);
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(game.Id));
    }

    [Fact]
    public async Task A_watched_game_at_a_break_is_read_every_poll()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-half", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-half"] = () => AtBreak("e-half");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        for (var p = 0; p < 5; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        Assert.Equal(5, source.GamecastCalls["e-half"]);
    }

    [Theory]
    [InlineData("Halftime")]
    [InlineData("End of 3rd")]
    public async Task An_unwatched_game_at_a_break_is_read_once_a_minute(string detail)
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-break", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-break"] = () => AtBreak("e-break", detail);

        var feed = Feed(s, source, adaptive: true);

        // Polls at 0, 15 … 60 seconds: read at 0 and at 60.
        for (var p = 0; p <= 4; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        Assert.Equal(2, source.GamecastCalls["e-break"]);
    }

    [Fact]
    public async Task An_unwatched_live_game_is_read_every_thirty_seconds_and_held_between()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-open", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-open"] = () => Live("e-open");

        var lanes = new GamecastLanes();
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        for (var p = 0; p <= 4; p++)
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);

        // Read at 0, 30 and 60; between, still followed and still in its lane.
        Assert.Equal(3, source.GamecastCalls["e-open"]);
        Assert.Contains(game.Id, feed.Following);
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(game.Id));
        Assert.Equal(Now.AddSeconds(60), lanes.Snapshot!.LastReadAt[game.Id]);
    }

    [Fact]
    public async Task A_game_a_window_opens_is_read_on_the_next_poll_whatever_its_cadence()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-open", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-open"] = () => AtBreak("e-open");

        var lanes = new GamecastLanes();
        var feed = Feed(s, source, lanes: lanes, adaptive: true);
        await feed.PollAsync(Now, CancellationToken.None);

        lanes.Watch(game.Id, Now.AddSeconds(10));
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(2, source.GamecastCalls["e-open"]);
    }

    [Fact]
    public async Task A_summary_unchanged_since_the_last_write_is_not_written_again()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-same", Now.AddHours(-1), GameStatus.Live);

        var plays = 2;
        source.Games["e-same"] = () => Live("e-same", plays);

        var writes = new Writes();
        var feed = Feed(s, source, writes: writes);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(45), CancellationToken.None);

        // The first read is written with its probabilities, asked first for a game just followed.
        // Then nothing has moved.
        Assert.Equal(4, source.GamecastCalls["e-same"]);
        Assert.Equal(1, writes.Calls);

        // A play in, and the write goes ahead; the probabilities asked after it moved nothing.
        plays = 3;
        await feed.PollAsync(Now.AddSeconds(60), CancellationToken.None);

        Assert.Equal(2, writes.Calls);
        Assert.Equal(3, await PlaysAsync(game.Id));
    }

    [Fact]
    public async Task A_write_that_failed_is_written_again_though_the_summary_has_not_changed()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-retry", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-retry"] = () => Live("e-retry");

        var writes = new Writes { FailNext = true };
        var feed = Feed(s, source, writes: writes);

        await feed.PollAsync(Now, CancellationToken.None);
        Assert.Equal(0, await PlaysAsync(game.Id));

        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        await feed.PollAsync(Now.AddSeconds(45), CancellationToken.None);

        // Written again at 15 though the summary had not changed; at 30 and 45 nothing moved.
        Assert.Equal(2, writes.Calls);
        Assert.Equal(2, await PlaysAsync(game.Id));
    }

    [Fact]
    public async Task A_new_feed_writes_the_first_summary_it_reads_whatever_an_earlier_one_held()
    {
        // The fingerprint is memory only: a restart writes once and compares in the store.
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-restart", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-restart"] = () => Live("e-restart");

        var writes = new Writes();
        await Feed(s, source, writes: writes).PollAsync(Now, CancellationToken.None);
        await Feed(s, source, writes: writes).PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(2, writes.Calls);
    }

    // ---- The watched fast lane -----------------------------------------------------------------

    private async Task<decimal?> SpreadOfFirstPlayAsync(int gameId)
    {
        await using var db = fixture.CreateContext();
        return (await db.GamePlays.SingleAsync(p => p.GameId == gameId && p.Sequence == 1)).SpreadCoverPctHome;
    }

    [Fact]
    public async Task The_first_read_after_a_restart_does_not_empty_the_stored_probabilities()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-again", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-again"] = () => Live("e-again");

        var log = new List<string>();
        source.Log = log;
        var writes = new Writes { Log = log };

        await Feed(s, source, writes: writes).PollAsync(Now, CancellationToken.None);
        Assert.Equal(0.48m, await SpreadOfFirstPlayAsync(game.Id));

        // A new feed — a restart, or the game taken up again — holds no probabilities: it asks for
        // them before its first write, which would otherwise lay empty numbers over the stored ones.
        log.Clear();
        await Feed(s, source, writes: writes).PollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(["probabilities", "write"], log);
        Assert.Equal(0.48m, await SpreadOfFirstPlayAsync(game.Id));
    }

    [Fact]
    public async Task A_probability_ask_answered_with_no_rows_keeps_the_held_and_the_stored_numbers()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-empty", Now.AddHours(-1), GameStatus.Live);

        var plays = 2;
        source.Games["e-empty"] = () => Live("e-empty", plays);

        var feed = Feed(s, source);
        await feed.PollAsync(Now, CancellationToken.None);
        Assert.Equal(0.48m, await SpreadOfFirstPlayAsync(game.Id));

        // The ask falls due and answers with nothing: the rows held stay, and the writes after it
        // lay them on still.
        source.EmptyProbabilities.Add("e-empty");
        plays = 3;
        await feed.PollAsync(Now.AddSeconds(60), CancellationToken.None);
        plays = 4;
        await feed.PollAsync(Now.AddSeconds(75), CancellationToken.None);

        Assert.Equal(2, source.ProbabilityCalls["e-empty"]);
        Assert.Equal(4, await PlaysAsync(game.Id));
        Assert.Equal(0.48m, await SpreadOfFirstPlayAsync(game.Id));

        // A restarted feed whose first ask answers with nothing holds nothing: the stored numbers
        // are read in before its write, and it asks again a poll on rather than a ProbabilityPoll on.
        plays = 5;
        var restarted = Feed(s, source);
        await restarted.PollAsync(Now.AddSeconds(90), CancellationToken.None);

        Assert.Equal(5, await PlaysAsync(game.Id));
        Assert.Equal(0.48m, await SpreadOfFirstPlayAsync(game.Id));

        await using (var db = fixture.CreateContext())
            Assert.Equal(0.51m, (await db.GamePlays.SingleAsync(p => p.GameId == game.Id && p.Sequence == 1)).TotalOverPct);

        await restarted.PollAsync(Now.AddSeconds(105), CancellationToken.None);
        Assert.Equal(4, source.ProbabilityCalls["e-empty"]);
    }

    [Fact]
    public async Task A_later_probability_ask_goes_after_the_write_and_what_it_brings_is_written_in_the_same_read()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-later", Now.AddHours(-1), GameStatus.Live);

        var plays = 2;
        source.Games["e-later"] = () => Live("e-later", plays);

        var log = new List<string>();
        source.Log = log;
        var feed = Feed(s, source, writes: new Writes { Log = log });

        await feed.PollAsync(Now, CancellationToken.None);
        Assert.Equal(["probabilities", "write"], log);

        // A play in as the probabilities fall due: the play is written first, not held for a
        // second request; the fresh numbers then moved a play, so they are written in this read
        // too rather than waiting for one that may never come (a game's last read before it ends).
        log.Clear();
        plays = 3;
        source.Spread = 0.61m;
        await feed.PollAsync(Now.AddSeconds(60), CancellationToken.None);

        Assert.Equal(["write", "probabilities", "write"], log);
        Assert.Equal(3, await PlaysAsync(game.Id));
        Assert.Equal(0.61m, await SpreadOfFirstPlayAsync(game.Id));

        // Numbers that moved nothing cost no second write.
        log.Clear();
        plays = 4;
        await feed.PollAsync(Now.AddSeconds(120), CancellationToken.None);

        Assert.Equal(["write", "probabilities"], log);
    }

    [Fact]
    public async Task A_watched_game_being_played_is_read_on_the_beats_between_polls_and_nothing_else_is()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        var lanes = new GamecastLanes();
        lanes.Watch(games[1].Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();

        // The beats at 5 and 10 seconds: the watched game alone, asked as watched.
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Equal([("e-2", (bool?)true), ("e-2", true)], source.Reads);
        Assert.True(lanes.Snapshot!.RidesWatchedFast(games[1].Id));
        Assert.Equal(TimeSpan.FromSeconds(5), lanes.Snapshot.WatchedPoll);
        Assert.Equal(Now.AddSeconds(10), lanes.Snapshot.LastReadAt[games[1].Id]);
    }

    [Fact]
    public async Task The_beat_after_the_last_riding_game_is_let_go_says_so_and_an_idle_beat_reports_nothing()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.True(lanes.Snapshot!.RidesWatchedFast(games[0].Id));

        // The window closes between beats: the next beat reads nothing and says nothing rides,
        // without waiting for the poll.
        lanes.Unwatch(games[0].Id);
        source.Reads.Clear();
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Empty(source.Reads);
        var cleared = lanes.Snapshot!;
        Assert.False(cleared.RidesWatchedFast(games[0].Id));
        Assert.Empty(cleared.WatchedFast!);
        Assert.Equal(TimeSpan.FromSeconds(5), cleared.WatchedPoll);

        // Already cleared: an idle beat leaves the snapshot as it was.
        await feed.WatchedPollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.Same(cleared, lanes.Snapshot);
    }

    [Fact]
    public async Task A_beat_straight_after_an_overrunning_poll_does_not_read_the_watched_game_again()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        // The poll at 15 ran long, and the beat at 20 fires straight after it, at 16: the game
        // was read a moment ago and waits for the beat after.
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        source.Reads.Clear();

        await feed.WatchedPollAsync(Now.AddSeconds(16), CancellationToken.None);
        Assert.Empty(source.Reads);

        await feed.WatchedPollAsync(Now.AddSeconds(20), CancellationToken.None);
        Assert.Equal([("e-1", (bool?)true)], source.Reads);
    }

    [Fact]
    public async Task No_more_than_MaxWatchedFast_watched_games_ride_the_fast_lane_earliest_first()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 4);

        var lanes = new GamecastLanes();
        foreach (var g in games)
            lanes.Watch(g.Id, Now);

        var feed = Feed(s, source, lanes: lanes, configure: o => o.MaxWatchedFast = 2);
        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();

        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        Assert.Equal(["e-1", "e-2"], source.Reads.Select(r => r.Id));
        Assert.Equal([games[0].Id, games[1].Id], lanes.Snapshot!.WatchedFast!.Order());

        // The two left over are still read every poll, first in it.
        source.Reads.Clear();
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.Equal(["e-1", "e-2", "e-3", "e-4"], source.Reads.Select(r => r.Id));
    }

    [Fact]
    public async Task A_watched_game_at_a_break_drops_back_to_the_poll()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-half", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-half"] = () => AtBreak("e-half");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-half"]);
        Assert.False(lanes.Snapshot!.RidesWatchedFast(game.Id));

        // Play resumes: the next poll reads it live, and the beats after it take it up again.
        source.Games["e-half"] = () => Live("e-half");
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(20), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-half"]);
    }

    [Fact]
    public async Task A_watched_game_whose_read_failed_is_asked_at_the_polls_pace_not_the_beats()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-flaky", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-flaky"] = () => Live("e-flaky");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        await feed.PollAsync(Now, CancellationToken.None);
        source.Failing.Add("e-flaky");
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        // Failed once on a beat: the beat after asks nothing; the poll is its retry.
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);
        Assert.Equal(2, source.GamecastCalls["e-flaky"]);

        source.Failing.Clear();
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(20), CancellationToken.None);
        Assert.Equal(4, source.GamecastCalls["e-flaky"]);
    }

    [Fact]
    public async Task An_unwatched_game_and_a_lane_switched_off_read_nothing_on_the_beats()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);
        var feed = Feed(s, source, lanes: lanes, configure: o => o.MaxWatchedFast = 0);

        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        Assert.Empty(source.Reads);
        Assert.Null(lanes.Snapshot!.WatchedPoll);
        Assert.False(lanes.Snapshot.RidesWatchedFast(games[0].Id));
    }

    [Fact]
    public async Task A_watched_poll_no_faster_than_the_poll_switches_the_lane_off()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);
        var feed = Feed(s, source, lanes: lanes, configure: o => o.WatchedPoll = o.Poll);

        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        Assert.Empty(source.Reads);
        Assert.Null(lanes.Snapshot!.WatchedPoll);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(0, 5)]
    [InlineData(-4, 5)]
    public async Task A_watched_poll_that_slips_past_the_validator_reads_as_three_under_three_and_as_the_default_at_zero_or_less(int configured, int expected)
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);
        var feed = Feed(s, source, lanes: lanes, configure: o => o.WatchedPoll = TimeSpan.FromSeconds(configured));
        await feed.PollAsync(Now, CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(expected), lanes.Snapshot!.WatchedPoll);
    }

    [Theory]
    [InlineData(15, 15, 30)]     // on time: the next poll a poll on
    [InlineData(14.9, 15, 30)]   // half a beat early counts as on time
    [InlineData(31, 15, 45)]     // an overrun past a poll skips it rather than making it up
    [InlineData(45, 15, 60)]
    public void The_next_poll_keeps_the_beat_and_skips_what_an_overrun_passed(double nowSeconds, double dueSeconds, double expected)
    {
        var next = GamecastFeed.NextPollAfter(Now.AddSeconds(dueSeconds), Now.AddSeconds(nowSeconds), TimeSpan.FromSeconds(15));

        Assert.Equal(Now.AddSeconds(expected), next);
    }

    [Fact]
    public async Task The_loop_reads_a_watched_game_on_the_fast_beat_and_the_rest_on_the_poll()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var watched = await GameAsync(s, "e-fast", DateTimeOffset.UtcNow.AddHours(-1), GameStatus.Live);
        await GameAsync(s, "e-slow", DateTimeOffset.UtcNow.AddHours(-1).AddMinutes(1), GameStatus.Live);
        source.Games["e-fast"] = () => Live("e-fast");
        source.Games["e-slow"] = () => Live("e-slow");

        var lanes = new GamecastLanes();
        lanes.Watch(watched.Id, DateTimeOffset.UtcNow.AddMinutes(10));

        // Real seconds are slow for a test: the feed's floor of three is lowered, so the beat is
        // 300 ms and the poll three of them.
        var feed = Feed(s, source, lanes: lanes, configure: o =>
        {
            o.Poll = TimeSpan.FromMilliseconds(900);
            o.WatchedPoll = TimeSpan.FromMilliseconds(300);
        }, time: TimeProvider.System);

        feed.WatchedFloor = TimeSpan.FromMilliseconds(300);

        // One poll first, so the model is warm and the loop's first poll does not overrun its beats.
        await feed.PollAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        lock (source.Reads) source.GamecastCalls.Clear();

        await feed.StartAsync(CancellationToken.None);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);

            while (source.GamecastCalls.GetValueOrDefault("e-fast") < 6 && DateTime.UtcNow < deadline)
                await Task.Delay(20);
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }

        // Polls at 0 and 900 ms read both; the beats at 300, 600, 1200 and 1500 the watched one
        // alone. Every beat a poll would read the unwatched game as often as the watched one.
        Assert.True(source.GamecastCalls["e-fast"] >= 6, $"watched read {source.GamecastCalls["e-fast"]} times");
        Assert.True(source.GamecastCalls["e-slow"] <= 3, $"unwatched read {source.GamecastCalls["e-slow"]} times");
    }

    [Fact]
    public async Task The_poll_keeps_its_cadence_however_long_the_reads_take()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey) { ReadDelay = TimeSpan.FromMilliseconds(250) };
        await GameAsync(s, "e-steady", DateTimeOffset.UtcNow.AddHours(-1), GameStatus.Live);
        source.Games["e-steady"] = () => Live("e-steady");

        var poll = TimeSpan.FromMilliseconds(500);
        var feed = Feed(s, source, configure: o => o.Poll = poll, time: TimeProvider.System);
        await feed.StartAsync(CancellationToken.None);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);

            while (source.ReadTimes.Count < 5 && DateTime.UtcNow < deadline)
                await Task.Delay(25);

            Assert.True(source.ReadTimes.Count >= 5, $"only {source.ReadTimes.Count} reads");
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }

        // Past the first poll, which warms the model and may overrun: a read starts every Poll,
        // not every Poll plus the read. Poll plus the read would be 750 ms or more.
        var times = source.ReadTimes;
        var span = (times[4] - times[2]) / 2;

        Assert.InRange(span.TotalMilliseconds, 400, 650);
    }

    [Fact]
    public async Task A_feed_on_a_host_that_does_not_lead_reads_nothing_and_reports_no_lanes()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-standby", DateTimeOffset.UtcNow.AddHours(-1), GameStatus.Live);
        source.Games["e-standby"] = () => Live("e-standby");

        // Another host's feed leads.
        await using var leader = Leadership();
        Assert.True(await leader.LeadsAsync(LeaderRole.GamecastFeed, CancellationToken.None));

        await using var standing = Leadership();
        var lanes = new GamecastLanes();
        var feed = Feed(s, source, lanes: lanes, configure: o => o.Poll = TimeSpan.FromMilliseconds(200),
            time: TimeProvider.System, leadership: standing);

        await feed.StartAsync(CancellationToken.None);

        try
        {
            await Task.Delay(1000);
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }

        Assert.Empty(source.Reads);
        Assert.False(lanes.FeedHere);
        Assert.Null(lanes.Snapshot);
    }

    [Fact]
    public async Task A_feed_that_leads_reads_and_says_so_to_the_lanes()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await GameAsync(s, "e-leader", DateTimeOffset.UtcNow.AddHours(-1), GameStatus.Live);
        source.Games["e-leader"] = () => Live("e-leader");

        await using var leadership = Leadership();
        var lanes = new GamecastLanes();
        var feed = Feed(s, source, lanes: lanes, configure: o => o.Poll = TimeSpan.FromMilliseconds(200),
            time: TimeProvider.System, leadership: leadership);

        await feed.StartAsync(CancellationToken.None);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);

            while (!source.GamecastCalls.ContainsKey("e-leader") && DateTime.UtcNow < deadline)
                await Task.Delay(25);
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }

        Assert.True(source.GamecastCalls.ContainsKey("e-leader"));
        Assert.True(lanes.FeedHere);
    }
}
