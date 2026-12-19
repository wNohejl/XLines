using XLines.Core.Entities;
using XLines.Ingestion.Services;

namespace XLines.Tests.Reliability;

/// <summary>
/// The reads asked for between polls (<see cref="GamecastLanes.AskRead"/>): a window's new watch,
/// honoured on the next beat however the last poll dealt the game, and the scoreboard's word that a
/// play happened, read once and within the room the poll left.
/// </summary>
public partial class GamecastFeedTests
{
    /// <summary>
    /// The observed fault (MIN at NE, 11 December): a window opened on a game the last poll had dealt
    /// to the slow lane, and not read since the restart. The beats between polls ride only games
    /// already followed with a good last read, so the beat read nothing, the window said "Read in
    /// turn", and the game waited for the next poll. The watch's ask reads it at once.
    /// </summary>
    [Fact]
    public async Task A_watch_taken_mid_slow_lane_is_read_on_the_next_beat_and_rides_the_watched_lane()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 7);
        var watched = games[6];

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var feed = Feed(s, source, maxFollowed: 4, lanes: lanes, adaptive: true);

        // Four in the fast lane, e-5 the slow lane's turn; e-7 not read at all.
        await feed.PollAsync(Now, CancellationToken.None);
        Assert.Equal(GamecastLane.Slow, lanes.LaneOf(watched.Id));
        Assert.False(source.GamecastCalls.ContainsKey("e-7"));

        lanes.Watch(watched.Id, Now.AddSeconds(2));
        source.Reads.Clear();

        // The beat alone, as it was: nothing it can ride.
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.Empty(source.Reads);

        // The ask, which the loop runs after every beat and when woken: read now, as a watched game's.
        await feed.ReadAskedAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.Equal([("e-7", (bool?)true)], source.Reads);

        // A seat on the watched fast lane, and the window told so before the next poll.
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(watched.Id));
        Assert.True(lanes.Snapshot!.RidesWatchedFast(watched.Id));

        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);
        Assert.Equal(2, source.GamecastCalls["e-7"]);
    }

    [Fact]
    public async Task A_watch_taken_before_the_first_poll_waits_for_it_and_is_read_once_by_it()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var feed = Feed(s, source, lanes: lanes);

        // A window restored as the host comes back: nothing is known yet, and the ask waits.
        lanes.Watch(games[1].Id, Now);
        await feed.ReadAskedAsync(Now, CancellationToken.None);
        Assert.Empty(source.Reads);

        // The first poll reads it first, as watched, and that read answers the ask.
        await feed.PollAsync(Now.AddSeconds(1), CancellationToken.None);
        await feed.ReadAskedAsync(Now.AddSeconds(1), CancellationToken.None);

        Assert.Equal(("e-2", (bool?)true), source.Reads[0]);
        Assert.Equal(1, source.GamecastCalls["e-2"]);
        Assert.Equal(GamecastLane.Fast, lanes.LaneOf(games[1].Id));
    }

    [Fact]
    public async Task A_scoreboard_ask_is_one_read_and_never_a_second_on_the_same_beat()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 2);

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        lanes.Watch(games[0].Id, Now.AddSeconds(-1));
        var feed = Feed(s, source, lanes: lanes, adaptive: true);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.ReadAskedAsync(Now, CancellationToken.None);
        source.Reads.Clear();

        // Two scoreboard passes saw the play before the beat at 5: one ask.
        lanes.AskRead(games[0].Id, Now.AddSeconds(3));
        lanes.AskRead(games[0].Id, Now.AddSeconds(4));

        // The beat reads the riding game, and that read answers the ask.
        await feed.WatchedPollAsync(Now.AddSeconds(5), CancellationToken.None);
        await feed.ReadAskedAsync(Now.AddSeconds(5), CancellationToken.None);
        Assert.Equal([("e-1", (bool?)true)], source.Reads);

        // Asked again just after the beat's read: kept for the next beat, not read twice on this one.
        lanes.AskRead(games[0].Id, Now.AddSeconds(6));
        await feed.ReadAskedAsync(Now.AddSeconds(6), CancellationToken.None);
        Assert.Single(source.Reads);

        await feed.WatchedPollAsync(Now.AddSeconds(10), CancellationToken.None);
        await feed.ReadAskedAsync(Now.AddSeconds(10), CancellationToken.None);
        Assert.Equal(2, source.Reads.Count);
    }

    [Fact]
    public async Task The_poll_after_a_read_on_an_ask_does_not_read_the_game_again_on_that_beat()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 1);

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        lanes.Watch(games[0].Id, Now.AddSeconds(-1));
        var feed = Feed(s, source, lanes: lanes);
        await feed.PollAsync(Now, CancellationToken.None);
        await feed.ReadAskedAsync(Now, CancellationToken.None);

        // The scoreboard saw a play at 13, between the watched lane's beats.
        lanes.AskRead(games[0].Id, Now.AddSeconds(13));
        await feed.ReadAskedAsync(Now.AddSeconds(13), CancellationToken.None);
        Assert.Equal(2, source.GamecastCalls["e-1"]);

        // The poll at 15, two seconds on: held, not read again.
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.Equal(2, source.GamecastCalls["e-1"]);

        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        Assert.Equal(3, source.GamecastCalls["e-1"]);
    }

    [Fact]
    public async Task An_unwatched_games_ask_is_read_only_in_the_room_its_poll_left()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 4);

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var feed = Feed(s, source, maxFollowed: 2, lanes: lanes, adaptive: true);

        // Two fast and one slow: the poll spent its ceiling of three. The slow e-4's ask waits its turn.
        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();
        lanes.AskRead(games[3].Id, Now.AddSeconds(2));
        await feed.ReadAskedAsync(Now.AddSeconds(2), CancellationToken.None);
        Assert.Empty(source.Reads);

        // The next poll's fast games are not due (thirty seconds unwatched): it reads only the slow
        // turn and leaves two reads of room, which two asks may use and a third may not.
        await feed.PollAsync(Now.AddSeconds(15), CancellationToken.None);
        Assert.Equal(["e-4"], source.Reads.Select(r => r.Id));
        source.Reads.Clear();

        foreach (var g in games.Take(3))
            lanes.AskRead(g.Id, Now.AddSeconds(17));

        await feed.ReadAskedAsync(Now.AddSeconds(17), CancellationToken.None);
        Assert.Equal(["e-1", "e-2"], source.Reads.Select(r => r.Id));
        Assert.All(source.Reads, r => Assert.False(r.Watched));

        // The read on an ask moves no cadence: the poll at 30 still reads e-1, thirty seconds after
        // its last poll read, as if no ask had come.
        source.Reads.Clear();
        await feed.PollAsync(Now.AddSeconds(30), CancellationToken.None);
        Assert.Contains(source.Reads, r => r.Id == "e-1");
    }

    /// <summary>
    /// The review's fault (2026-12-11): three games nobody watches, each with a play on the
    /// scoreboard every five seconds. Every ask read the play alone and pushed the game's next read
    /// thirty seconds on, so no poll ever found it due: no box score, no probabilities, after the
    /// first poll, and a summary on every ask. Five minutes on the stated clock: the full reads keep
    /// their cadence, and the asks stay inside half the unwatched gap and the poll's room.
    /// </summary>
    [Fact]
    public async Task Unwatched_games_asked_about_every_five_seconds_still_get_their_box_and_probabilities_on_schedule()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 3);

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var feed = Feed(s, source, maxFollowed: 4, lanes: lanes, adaptive: true);

        const int seconds = 300;
        for (var t = 0; t <= seconds; t += 5)
        {
            var at = Now.AddSeconds(t);

            // The loop's order: the poll on its beat, then the asks; the scoreboard saw a play in every game.
            if (t % 15 == 0)
                await feed.PollAsync(at, CancellationToken.None);

            foreach (var g in games)
                lanes.AskRead(g.Id, at);

            await feed.ReadAskedAsync(at, CancellationToken.None);
        }

        foreach (var id in new[] { "e-1", "e-2", "e-3" })
        {
            // A box and a probability ask a minute (BoxPoll, ProbabilityPoll), the first at the first poll.
            Assert.True(source.LiveBoxReads.GetValueOrDefault(id) >= 5, $"{id}: {source.LiveBoxReads.GetValueOrDefault(id)} box reads");
            Assert.True(source.ProbabilityCalls.GetValueOrDefault(id) >= 5, $"{id}: {source.ProbabilityCalls.GetValueOrDefault(id)} probability asks");

            // At most one summary every fifteen seconds (half the unwatched thirty), whoever asked.
            Assert.True(source.GamecastCalls[id] <= seconds / 15 + 1, $"{id}: {source.GamecastCalls[id]} summaries");
        }

        // Altogether no more than twice what the polls alone would read, a game every thirty seconds.
        Assert.True(source.GamecastCalls.Values.Sum() <= 2 * 3 * (seconds / 30 + 1), $"{source.GamecastCalls.Values.Sum()} summaries");
    }

    [Fact]
    public async Task Nothing_is_read_for_a_league_the_gamecast_does_not_cover_or_a_game_not_in_play()
    {
        var s = await SeedAsync();
        var other = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        await SlateAsync(s, source, 1);

        // A live game of a league the feed does not read, and one of its own not yet started.
        var elsewhere = await GameAsync(other, "e-other", Now.AddHours(-1), GameStatus.Live);
        var later = await GameAsync(s, "e-later", Now.AddHours(3), GameStatus.Scheduled);
        source.Games["e-other"] = () => Live("e-other");
        source.Games["e-later"] = () => Live("e-later");

        var lanes = new GamecastLanes();
        lanes.FeedLeads(true);
        var feed = Feed(s, source, lanes: lanes, adaptive: true);
        await feed.PollAsync(Now, CancellationToken.None);
        source.Reads.Clear();

        lanes.AskRead(elsewhere.Id, Now.AddSeconds(16));
        lanes.AskRead(later.Id, Now.AddSeconds(16));
        lanes.Watch(later.Id, Now.AddSeconds(16));
        await feed.ReadAskedAsync(Now.AddSeconds(16), CancellationToken.None);

        Assert.Empty(source.Reads);

        // Let go, not kept: the next pass asks nothing for them either.
        await feed.ReadAskedAsync(Now.AddSeconds(21), CancellationToken.None);
        Assert.Empty(source.Reads);
    }

    /// <summary>
    /// The loop, woken: a watch taken between ticks is read without the clock moving at all, so the
    /// feed does not wait for its timer. On a clock the test holds still and ticks by hand.
    /// </summary>
    [Fact]
    public async Task The_loop_wakes_for_a_watch_without_waiting_for_its_timer()
    {
        var s = await SeedAsync();
        var source = new FakeGamecasts(s.SourceKey);
        var games = await SlateAsync(s, source, 6);
        var watched = games[5];

        var clock = new ManualClock(Now);
        var lanes = new GamecastLanes();
        var feed = Feed(s, source, maxFollowed: 4, lanes: lanes, time: clock);

        await feed.StartAsync(CancellationToken.None);

        try
        {
            await Until(() => lanes.Snapshot is not null);
            Assert.Equal(GamecastLane.Slow, lanes.LaneOf(watched.Id));
            var before = source.GamecastCalls.GetValueOrDefault("e-6");

            lanes.Watch(watched.Id, clock.GetUtcNow());

            await Until(() => source.GamecastCalls.GetValueOrDefault("e-6") > before);
            await Until(() => lanes.LaneOf(watched.Id) == GamecastLane.Fast);

            // The clock never moved: no tick read it.
            Assert.Equal(Now, clock.GetUtcNow());
            Assert.Equal(before + 1, source.GamecastCalls["e-6"]);

            // And the beat still falls on its timer: a tick reads the game riding the lane.
            clock.Advance(TimeSpan.FromSeconds(5));
            await Until(() => source.GamecastCalls["e-6"] == before + 2);
        }
        finally
        {
            await feed.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Waits for something the feed does on its own thread; the feed's clock is the test's.</summary>
    private static async Task Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);

        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the feed did not get there");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// A clock that stands still until told to move, whose timers fire only when it does: the loop's
    /// <see cref="PeriodicTimer"/> ticks on <see cref="Advance"/> and never on its own.
    /// </summary>
    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
                return _now;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);

            lock (_gate)
                _timers.Add(timer);

            return timer;
        }

        public void Advance(TimeSpan by)
        {
            List<ManualTimer> due;

            lock (_gate)
            {
                _now += by;
                due = _timers.Where(t => t.Next is { } next && next <= _now).ToList();

                foreach (var timer in due)
                    timer.Next = timer.Period > TimeSpan.Zero && timer.Period != Timeout.InfiniteTimeSpan ? timer.Next + timer.Period : null;
            }

            foreach (var timer in due)
                timer.Fire();
        }

        private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? Next { get; set; }
            public TimeSpan Period { get; private set; }

            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._gate)
                {
                    Next = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                    Period = period;
                }

                return true;
            }

            public void Dispose()
            {
                lock (clock._gate)
                    clock._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
