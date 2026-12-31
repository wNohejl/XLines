using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Ingestion.Services;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace XLines.Tests.Reliability;

/// <summary>
/// The watched game's speed (spec 2026-12-10): what a beat of the fast lane asks and nothing more,
/// the breaks that may slow it, the watched games' reads going out together, and the core API's
/// lead — the newest play read from the fastest document ESPN keeps and written ahead of the
/// summary, which then has the last word on every field of it.
/// </summary>
public partial class GamecastFeedTests
{
    // ---- What a beat asks --------------------------------------------------------------------------

    [Fact]
    public async Task A_watched_beat_reads_the_summary_alone_and_leaves_the_box_and_probabilities_to_the_poll()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.Watch(games[0].Id, Now);

        // Both cadences due on every beat: before the fix, the beat asked for both beside the summary.
        var feed = Feed(s, source, lanes: lanes, configure: o =>
        {
            o.ProbabilityPoll = TimeSpan.FromSeconds(5);
            o.BoxPoll = TimeSpan.FromSeconds(5);
        });

        await feed.PollAsync(Now, CancellationToken.None);
        var probabilities = source.ProbabilityCalls["e-1"];
        var boxes = source.LiveBoxReads["e-1"];

        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-1"]);
        Assert.Equal(probabilities, source.ProbabilityCalls["e-1"]);
        Assert.Equal(boxes, source.LiveBoxReads["e-1"]);

        // The poll keeps both.
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.True(source.ProbabilityCalls["e-1"] > probabilities);
        Assert.True(source.LiveBoxReads["e-1"] > boxes);
    }

    // ---- Breaks ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_watched_game_at_the_end_of_a_quarter_keeps_the_beat()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-q", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-q"] = () => AtBreak("e-q", "End of 1st Quarter");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        // Before: dropped to the poll at the first "End of", and read once in these ten seconds.
        Assert.Equal(3, source.GamecastCalls["e-q"]);
        Assert.True(lanes.Snapshot!.RidesWatchedFast(game.Id));
    }

    [Fact]
    public async Task A_watched_game_at_halftime_rides_again_on_the_scoreboards_first_play_after_it()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-h", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-h"] = () => AtBreak("e-h");

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.Equal(1, source.GamecastCalls["e-h"]);

        // The second half's kickoff on the scoreboard, while the summary still says halftime: the
        // next beat reads the game, and the one after it, without waiting for the summary to catch up.
        lanes.AskRead(game.Id, Now.AddSeconds(7), played: true);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(15), CancellationToken.None);

        Assert.Equal(3, source.GamecastCalls["e-h"]);
        Assert.True(lanes.Snapshot!.RidesWatchedFast(game.Id));
    }

    [Fact]
    public async Task A_scoreboard_play_before_halftime_began_does_not_bring_the_game_back()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-hb", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-hb"] = () => AtBreak("e-hb");

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);

        // The play that ended the half, heard before the summary said halftime.
        lanes.AskRead(game.Id, Now.AddSeconds(-2), played: true);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Equal(1, source.GamecastCalls["e-hb"]);
    }

    // ---- Watched reads together --------------------------------------------------------------------

    [Fact]
    public async Task The_watched_games_summaries_go_out_together_not_one_after_another()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);

        var lanes = new GamecastLanes();
        foreach (var g in games)
            lanes.Watch(g.Id, Now);

        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();

        // Every summary held until both have been asked: one after another, the second is never asked.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Hold = release.Task;

        var beat = feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await Eventually(() => { lock (source.Reads) return source.Reads.Count == 2; });
        release.SetResult();
        await beat;

        Assert.Equal([("e-1", (bool?)true), ("e-2", true)], source.Reads.OrderBy(r => r.Id));
    }

    // ---- The core API's lead -----------------------------------------------------------------------

    [Fact]
    public async Task A_new_play_the_situation_names_is_fetched_once_written_with_its_drive_and_timed()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-c", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-c"] = () => Live("e-c");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // The core API has the third play twenty seconds after it happened; the summary has two.
        source.Situations["e-c"] = "e-c-3";
        source.CorePlays["e-c-3"] = Play("e-c", 3, 1) with { Text = "Core words", Wallclock = Now.AddSeconds(-20) };

        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Equal(1, source.PlayCalls["e-c"]);
        Assert.All(source.CoreReads, r => Assert.True(r.Watched));

        await using var db = fixture.CreateContext();
        var row = await db.GamePlays.SingleAsync(p => p.GameId == game.Id && p.SourcePlayId == "e-c-3");
        Assert.Equal("Core words", row.Text);
        Assert.Equal(1, row.DriveSeq);

        var latency = lanes.Snapshot!.LatencyOf(game.Id);
        Assert.NotNull(latency);
        Assert.Equal(GamecastPlaySource.Core, latency.Source);
        Assert.Equal(TimeSpan.FromSeconds(20), latency.Last);
    }

    [Fact]
    public async Task A_play_the_summary_already_listed_is_not_fetched_from_the_core_API()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-k", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-k"] = () => Live("e-k");
        source.Situations["e-k"] = "e-k-2";

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        Assert.True(source.SituationCalls["e-k"] >= 1);
        Assert.False(source.PlayCalls.ContainsKey("e-k"));
    }

    [Fact]
    public async Task A_play_the_situation_named_last_time_is_not_fetched_again()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-n", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-n"] = () => Live("e-n");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // Named, but the core API has no document for it yet.
        source.Situations["e-n"] = "e-n-9";
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Equal(1, source.PlayCalls["e-n"]);
    }

    [Fact]
    public async Task The_summarys_play_stands_over_the_core_one_and_files_it_under_its_drive()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-s", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-s"] = () => Live("e-s");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);

        // The core API's copy opens a new drive the store does not hold: written under none.
        source.Situations["e-s"] = "e-s-3";
        source.CorePlays["e-s-3"] = Play("e-s", 3, 2) with { Text = "Core words" };
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);

        await using (var db = fixture.CreateContext())
        {
            var early = await db.GamePlays.SingleAsync(p => p.GameId == game.Id && p.SourcePlayId == "e-s-3");
            Assert.Null(early.DriveSeq);
        }

        // The summary brings the drive and its own words for the play.
        source.Games["e-s"] = () => new CanonicalGamecast("e-s", "live",
            [Drive("e-s", 1, current: false), Drive("e-s", 2, current: true)],
            [Play("e-s", 1, 1), Play("e-s", 2, 1), Play("e-s", 3, 2) with { Text = "Summary words" }]);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        await using var after = fixture.CreateContext();
        var row = await after.GamePlays.SingleAsync(p => p.GameId == game.Id && p.SourcePlayId == "e-s-3");
        Assert.Equal("Summary words", row.Text);
        Assert.Equal(2, row.DriveSeq);
        Assert.Equal(1, source.PlayCalls["e-s"]);
    }

    [Fact]
    public async Task A_stale_core_copy_after_the_summary_writes_nothing_over_it()
    {
        var s = await SeedAsync();
        var game = await GameAsync(s, "e-t", Now.AddHours(-1), GameStatus.Live);

        await using var db = fixture.CreateContext();
        var writer = new GamecastWriter(db, new PinnedClock(Now));

        await writer.WriteAsync(game.Id, s.SourceKey, new CanonicalGamecast("e-t", "live",
            [Drive("e-t", 1, current: true)], [Play("e-t", 1, 1) with { Text = "Summary words", Yardage = 12 }]), CancellationToken.None);

        var stale = await writer.WriteNewPlaysAsync(game.Id, s.SourceKey,
            [Play("e-t", 1, 1) with { Text = "Old words", Yardage = 3 }], CancellationToken.None);

        Assert.Equal(0, stale.PlaysInserted);
        Assert.False(stale.Changed);

        await using var read = fixture.CreateContext();
        var row = await read.GamePlays.SingleAsync(p => p.GameId == game.Id && p.SourcePlayId == "e-t-1");
        Assert.Equal("Summary words", row.Text);
        Assert.Equal(12, row.Yardage);
    }

    [Fact]
    public async Task A_failing_core_API_leaves_the_summary_to_carry_the_game_and_is_asked_again_later()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-f", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-f"] = () => Live("e-f");

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);
        var situations = source.SituationCalls.GetValueOrDefault("e-f");

        source.FailingCore.Add("e-f");
        source.Games["e-f"] = () => Live("e-f", plays: 3);

        // Fails at 5 and waits two beats: not asked at 10, asked again at 15.
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);
        Assert.Equal(situations + 1, source.SituationCalls["e-f"]);

        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.Equal(situations + 2, source.SituationCalls["e-f"]);

        // The summary went on writing, and the game still rides.
        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.GamePlays.CountAsync(p => p.GameId == game.Id));
        Assert.True(lanes.Snapshot!.RidesWatchedFast(game.Id));
        Assert.False(source.PlayCalls.ContainsKey("e-f"));
    }

    [Fact]
    public async Task With_the_core_lead_switched_off_the_core_API_is_asked_nothing()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var game = await GameAsync(s, "e-off", Now.AddHours(-1), GameStatus.Live);
        source.Games["e-off"] = () => Live("e-off");
        source.Situations["e-off"] = "e-off-7";

        var lanes = new GamecastLanes();
        lanes.Watch(game.Id, Now);
        var feed = Feed(s, source, lanes: lanes, configure: o => o.CoreLead = false);

        await feed.PollAsync(Now, CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);

        Assert.Empty(source.CoreReads);
    }

    [Fact]
    public async Task A_game_nobody_watches_is_never_asked_of_the_core_API()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);
        source.Situations["e-1"] = "e-1-7";
        source.Situations["e-2"] = "e-2-7";

        var lanes = new GamecastLanes();
        lanes.Watch(games[1].Id, Now);
        var feed = Feed(s, source, lanes: lanes);

        for (var p = 0; p <= 2; p++)
        {
            await feed.PollAsync(Now.AddSeconds(15 * p), CancellationToken.None);
            await feed.WatchedPollAsync(Now.AddSeconds(15 * p + 5), CancellationToken.None);
        }

        Assert.False(source.SituationCalls.ContainsKey("e-1"));
        Assert.True(source.SituationCalls.ContainsKey("e-2"));
    }

    /// <summary>Waits, on the real clock but for the feed's own work only, until <paramref name="done"/>.</summary>
    private static async Task Eventually(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);

        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the feed did not get there");
            await Task.Delay(10);
        }
    }
}
