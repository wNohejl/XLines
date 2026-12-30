using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast window's live chrome: the latest play at its head, the score change the title
/// marks, how fresh the plays are, and the log's arrivals — and that none of it speaks twice or
/// lingers on a game that is over.
/// </summary>
public sealed partial class GamecastPanelLiveTests : DeskTestContext
{
    /// <summary>The window with no settle to wait out: a notice is heard at once.</summary>
    public sealed class Bench : GamecastPanel
    {
        protected override TimeSpan RefreshSettle => TimeSpan.Zero;
    }

    private readonly FakeGamecastData _data = new();

    public GamecastPanelLiveTests()
    {
        Services.AddSingleton<TimeProvider>(TimeProvider.System);
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());

        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        _clock = JSInterop.SetupModule("./js/gameclock.js");
        _clock.Mode = JSRuntimeMode.Loose;
    }

    private readonly BunitJSModuleInterop _clock;

    private static string Id => BoardRows.GameId.ToString();

    private IRenderedComponent<Bench> Render()
    {
        var cut = RenderComponent<Bench>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ptitle")));
        return cut;
    }

    private void Publish(params string[] tokens)
        => Services.GetRequiredService<DeskSignals>().Publish(tokens.ToHashSet());

    private void ThreePlays()
    {
        for (var s = 1; s <= 3; s++)
            _data.Plays.Add(FakeGamecastData.Play(s, null, $"Play {s}"));
    }

    private static string Title(IRenderedFragment cut) => cut.Find(".ptitle__name").TextContent;

    // ---- The latest play -------------------------------------------------------------------

    [Fact]
    public void A_live_game_leads_with_its_newest_play()
    {
        ThreePlays();
        var cut = Render();

        var hero = cut.Find(".gc__ticker-lead");
        Assert.Equal("1003", hero.GetAttribute("data-play"));
        Assert.Contains("Play 3", hero.TextContent);
        Assert.Equal("Plays, newest first", cut.Find(".gc__head .gc__ticker").GetAttribute("aria-label"));
    }

    [Fact]
    public void A_play_appended_takes_the_head_and_the_old_one_goes()
    {
        ThreePlays();
        var cut = Render();

        _data.Plays.Add(FakeGamecastData.Play(4, null, "J.Hurts pass to D.Smith for a touchdown", scoring: true));
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Equal("1004", cut.Find(".gc__ticker-lead").GetAttribute("data-play")), TimeSpan.FromSeconds(5));
        Assert.Single(cut.FindAll(".gc__ticker-lead"));
        Assert.Contains("gc__ticker-lead--score", cut.Find(".gc__ticker-lead").ClassList);
        Assert.Contains("Score", cut.Find(".gc__ticker-meta").TextContent);
    }

    [Fact]
    public void A_game_not_started_draws_no_ticker()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Scheduled);
        ThreePlays();
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__ticker"));
        Assert.Empty(cut.FindAll(".gc__fresh"));
        Assert.Empty(cut.FindAll(".gc__delta"));
    }

    [Fact]
    public void A_final_s_ticker_leads_with_its_last_play_and_says_nothing_about_freshness()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        ThreePlays();
        var cut = Render();

        Assert.Equal("1003", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
        Assert.Empty(cut.FindAll(".gc__fresh"));
        Assert.Empty(cut.FindAll(".gc__delta"));
    }

    [Fact]
    public void The_window_still_has_one_live_region_and_the_head_is_not_one()
    {
        ThreePlays();
        var cut = Render();

        Assert.Single(cut.FindAll("[aria-live]"));
        Assert.Null(cut.Find(".gc__ticker-lead").GetAttribute("aria-live"));
    }

    // ---- The score change ------------------------------------------------------------------

    [Fact]
    public void A_score_that_rises_is_marked_once_with_its_points_and_its_side()
    {
        ThreePlays();
        var cut = Render();
        Assert.Empty(cut.FindAll(".gc__delta"));

        _data.Header = FakeGamecastData.Live() with { AwayScore = 14, LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(1) };
        Publish($"games:{Id}");

        cut.WaitForAssertion(() => Assert.Equal("+7 PHI", cut.Find(".gc__delta").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Equal("true", cut.Find(".gc__delta").GetAttribute("aria-hidden"));
        // An update: it lands in the ticker, before the newest play.
        Assert.NotNull(cut.Find(".gc__ticker .gc__ticker-head .gc__delta"));
        Assert.Single(cut.FindAll(".gc__scoreline--moved"));
    }

    [Fact]
    public void The_title_takes_a_higher_score_from_a_play_newer_than_the_scoreboard()
    {
        _data.Header = FakeGamecastData.Live() with { LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        ThreePlays();
        var cut = Render();
        Assert.Contains("7", Title(cut));

        // The touchdown is in the plays a scoreboard pass before it is in the header.
        _data.Plays.Add(FakeGamecastData.Play(4, null, "Touchdown", scoring: true) with { AwayScore = 14 });
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Contains("14", Title(cut)), TimeSpan.FromSeconds(5));
        Assert.Equal("+7 PHI", cut.Find(".gc__delta").TextContent.Trim());
    }

    [Fact]
    public void LeadScore_takes_the_header_unless_the_newest_play_is_ahead()
    {
        var header = FakeGamecastData.Live() with { HomeScore = 3, AwayScore = 7 };
        var play = FakeGamecastData.Play(9, null, "TD") with { HomeScore = 3, AwayScore = 14 };

        var (score, lead) = GamecastText.LeadScore(header, play, null);
        Assert.Equal((3, 14), score);
        Assert.True(lead!.Leading);

        // Behind the header (a score taken back), a game no longer on, or no play: the header.
        Assert.Equal((3, 14), GamecastText.LeadScore(header with { AwayScore = 14 }, play with { AwayScore = 7 }, null).Score);
        Assert.Equal((3, 7), GamecastText.LeadScore(header with { Status = GameStatus.Final }, play, null).Score);
        Assert.Equal((3, 7), GamecastText.LeadScore(header, null, null).Score);
    }

    [Fact]
    public void LeadScore_keeps_the_plays_lead_until_the_headers_own_score_moves()
    {
        var header = FakeGamecastData.Live() with { HomeScore = 3, AwayScore = 7 };
        var play = FakeGamecastData.Play(9, null, "TD") with { HomeScore = 3, AwayScore = 14 };

        var (_, lead) = GamecastText.LeadScore(header, play, null);

        // A cached scoreboard pass: the clock and our stamp moved, the score did not. The play leads on.
        var cached = header with { DisplayClock = "3:58", LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(5) };
        (var score, lead) = GamecastText.LeadScore(cached, play, lead);
        Assert.Equal((3, 14), score);

        // The header catches up: it leads again, at the same score.
        (score, lead) = GamecastText.LeadScore(header with { AwayScore = 14 }, play, lead);
        Assert.Equal((3, 14), score);

        // Taken back on review: the header says 7 and the play, modified again, still says 14. The
        // header's correction stands.
        (score, lead) = GamecastText.LeadScore(header, play with { Modified = DateTimeOffset.UtcNow.AddMinutes(9) }, lead);
        Assert.Equal((3, 7), score);

        // A new score in the plays leads again.
        (score, _) = GamecastText.LeadScore(header, play with { Sequence = 10, HomeScore = 6 }, lead);
        Assert.Equal((6, 14), score);
    }

    /// <summary>The title's state as the header and the newest play leave it: its text and the delta's number, if one is drawn.</summary>
    private static (string Title, string? Delta) TitleState(IRenderedFragment cut)
        => (Title(cut), cut.FindAll(".gc__delta").SingleOrDefault()?.GetAttribute("data-delta"));

    [Fact]
    public void A_cached_scoreboard_pass_neither_steps_the_title_back_nor_marks_the_score_twice()
    {
        _data.Header = FakeGamecastData.Live();
        ThreePlays();
        var cut = Render();

        _data.Plays.Add(FakeGamecastData.Play(4, null, "Touchdown", scoring: true) with { AwayScore = 14 });
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Contains("14", Title(cut)), TimeSpan.FromSeconds(5));
        var (_, marked) = TitleState(cut);
        Assert.NotNull(marked);

        // The scoreboard pass served from cache: the clock moved, the score did not. Waited for on the
        // clock the window draws, not on a read counter (review finding e).
        _data.Header = _data.Header with { DisplayClock = "3:58", StatusDetail = "3:58 - 2nd", ClockSeconds = 238, LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(2) };
        Publish($"games:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("3:58", cut.Find(".gc__clock").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(marked, TitleState(cut).Delta);
        Assert.Contains("14", Title(cut));

        // The header catches up: the same score, no second mark.
        _data.Header = _data.Header with { AwayScore = 14, DisplayClock = "3:40", StatusDetail = "3:40 - 2nd", ClockSeconds = 220, LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(3) };
        Publish($"games:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("3:40", cut.Find(".gc__clock").TextContent), TimeSpan.FromSeconds(5));
        Assert.Contains("14", Title(cut));
        Assert.Equal(marked, TitleState(cut).Delta);
    }

    [Fact]
    public void A_score_taken_back_in_the_header_is_not_overruled_by_a_play_modified_again()
    {
        _data.Header = FakeGamecastData.Live();
        ThreePlays();
        var cut = Render();

        var touchdown = FakeGamecastData.Play(4, null, "Touchdown", scoring: true) with { AwayScore = 14 };
        _data.Plays.Add(touchdown);
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Contains("14", Title(cut)), TimeSpan.FromSeconds(5));

        _data.Header = _data.Header with { AwayScore = 14, DisplayClock = "3:58", StatusDetail = "3:58 - 2nd", ClockSeconds = 238 };
        Publish($"games:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("3:58", cut.Find(".gc__clock").TextContent), TimeSpan.FromSeconds(5));

        // Overturned: the header goes back to 7, and ESPN touches the play again, still at 14.
        _data.Header = _data.Header with { AwayScore = 7, LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5) };
        _data.Plays[^1] = touchdown with { Modified = DateTimeOffset.UtcNow.AddMinutes(5) };
        Publish($"games:{Id}", $"plays:{Id}");

        cut.WaitForAssertion(() => Assert.DoesNotContain("14", Title(cut)), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_window_moved_to_another_game_does_not_lead_its_title_with_the_old_games_play()
    {
        _data.Header = FakeGamecastData.Live();
        ThreePlays();
        _data.Plays.Add(FakeGamecastData.Play(4, null, "Touchdown", scoring: true) with { AwayScore = 14 });
        var cut = Render();
        Assert.Contains("14", Title(cut));

        // The new game's header is read first; its plays are held back, so the old game's are
        // still the ones in hand when its title is set.
        var other = BoardRows.GameId + 1;
        _data.Header = FakeGamecastData.Live() with
        {
            GameId = other,
            HomeScore = 0,
            AwayScore = 0,
            LiveUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-10)
        };
        _data.Gate = new TaskCompletionSource();

        try
        {
            cut.SetParametersAndRender(p => p.Add(g => g.GameId, other));
            cut.WaitForAssertion(() => Assert.Equal(1, _data.Waiting), TimeSpan.FromSeconds(5));

            cut.WaitForAssertion(() => Assert.DoesNotContain("14", Title(cut)), TimeSpan.FromSeconds(5));
            Assert.Empty(cut.FindAll(".gc__delta"));
        }
        finally
        {
            _data.Gate.TrySetResult();
        }
    }

    [Fact]
    public async Task A_window_moved_to_another_game_plays_none_of_its_plays_out_and_keeps_none_of_the_old_courts_filters()
    {
        _data.Header = FakeGamecastData.Live("nba");
        _data.Plays.AddRange([
            Hoops.Shot(1, Hoops.Away, true, 11, 14, away: 2),
            Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, home: 3, away: 2),
            Hoops.Shot(3, Hoops.Away, false, 30, 8, home: 3, away: 2),
        ]);
        var cut = Render();
        await cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == "Made").ClickAsync(new MouseEventArgs());
        Assert.Empty(cut.FindAll(".court__shot[data-sequence='3']"));

        // Another live game, its sequences past the old game's: a miss and the rebound off it are
        // its latest plays, already played when the window reaches it.
        var other = BoardRows.GameId + 1;
        _data.Header = FakeGamecastData.Live("nba") with { GameId = other };
        _data.Plays.Clear();
        _data.Plays.AddRange([
            Hoops.Shot(101, Hoops.Home, true, 25, 2, home: 2),
            Hoops.Shot(102, Hoops.Away, false, 25, 10, home: 2),
            Hoops.Play(103, "Defensive Rebound", "Ivo Marsh defensive rebound", Hoops.Home, home: 2),
        ]);

        cut.SetParametersAndRender(p => p.Add(g => g.GameId, other));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".court__shot[data-sequence='101']")), TimeSpan.FromSeconds(5));

        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.Empty(cut.FindAll(".court__call"));
        Assert.Empty(cut.FindAll(".court__shot--landing"));

        // The old court's "Made" stayed behind with it: the new game's miss is drawn.
        Assert.Single(cut.FindAll(".court__shot[data-sequence='102']"));
    }

    [Fact]
    public void Scored_names_the_side_that_rose_and_nothing_else()
    {
        Assert.Equal((false, 7), GamecastText.Scored((3, 7), (3, 14)));
        Assert.Equal((true, 3), GamecastText.Scored((3, 7), (6, 7)));
        Assert.Null(GamecastText.Scored(null, (3, 7)));
        Assert.Null(GamecastText.Scored((3, 7), (3, 7)));
        Assert.Null(GamecastText.Scored((3, 14), (3, 7)));
    }

    // ---- How fresh -------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "updated just now")]
    [InlineData(1.9, "updated just now")]
    [InlineData(4, "updated 4s ago")]
    [InlineData(59, "updated 59s ago")]
    [InlineData(61, "updated 1m ago")]
    [InlineData(7200, "updated 2h ago")]
    [InlineData(-3, "updated just now")]
    public void UpdatedAgo_says_the_age_as_the_browser_counts_it(double seconds, string words)
        => Assert.Equal(words, GamecastText.UpdatedAgo(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void A_live_game_read_at_full_pace_says_live_once_and_how_fresh()
    {
        ThreePlays();
        var cut = Render();

        // One Live tag, the period's, in the Board's live colour (review §3.6); the freshness says
        // only how fresh.
        var live = Assert.Single(cut.FindAll(".ptitle .tag--live"));
        Assert.Contains("tag--warn", live.ClassList);
        Assert.DoesNotContain("Live", cut.Find(".gc__fresh").TextContent);
        Assert.StartsWith("updated", cut.Find(".gc__fresh-words").TextContent.Trim());
    }

    [Fact]
    public void A_final_is_tagged_neutral_and_nothing_on_it_is_live()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        ThreePlays();
        var cut = Render();

        Assert.Empty(cut.FindAll(".tag--live"));
        var tag = cut.FindAll(".ptitle .tag").Single(t => t.TextContent.Contains("Final", StringComparison.Ordinal));
        Assert.DoesNotContain("tag--good", tag.ClassList);
        Assert.DoesNotContain("tag--warn", tag.ClassList);
        Assert.DoesNotContain("tag--info", tag.ClassList);
    }

    [Fact]
    public void The_browser_is_handed_the_freshness_to_count_on_the_clocks_module()
    {
        ThreePlays();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "startFresh"), TimeSpan.FromSeconds(5));

        // On the clock's module: the count imports nothing of its own.
        Assert.Single(JSInterop.Invocations, i => i.Identifier == "import" && i.Arguments.FirstOrDefault() as string == "./js/gameclock.js");
    }

    [Fact]
    public void The_freshness_count_starts_though_no_game_clock_is_drawn()
    {
        // No clock in the header: no clock tag, so the clock imports nothing; the count asks itself.
        _data.Header = FakeGamecastData.Live() with { DisplayClock = null, ClockSeconds = null };
        ThreePlays();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "startFresh"), TimeSpan.FromSeconds(5));
        Assert.Single(JSInterop.Invocations, i => i.Identifier == "import" && i.Arguments.FirstOrDefault() as string == "./js/gameclock.js");
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "startClock");
    }

    private sealed class FailingImport() : JSRuntimeInvocationHandlerBase<Microsoft.JSInterop.IJSObjectReference>(
        i => i.Identifier == "import" && i.Arguments.FirstOrDefault() as string == "./js/gameclock.js", false)
    {
        public void SetException(Exception exception) => SetExceptionBase(exception);
    }

    private const string ClockTime = @"^updated \d{2}:\d{2}:\d{2} ET$";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_module_the_live_tag_says_the_time_rather_than_a_frozen_age(bool clockShown)
    {
        var import = new FailingImport();
        import.SetException(new Microsoft.JSInterop.JSException("Failed to fetch dynamically imported module"));
        JSInterop.AddInvocationHandler(import);

        if (!clockShown)
            _data.Header = FakeGamecastData.Live() with { DisplayClock = null, ClockSeconds = null };

        ThreePlays();
        var cut = Render();
        cut.WaitForAssertion(() => Assert.NotEmpty(import.Invocations), TimeSpan.FromSeconds(5));

        for (var n = 0; n < 3; n++)
            cut.Render();

        Assert.Matches(ClockTime, cut.Find(".gc__fresh-words").TextContent);

        // One import a render at most, and the window's two in all, shared by the clock and the count.
        cut.WaitForAssertion(() => Assert.Equal(2, import.Invocations.Count), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_count_the_browser_refuses_to_start_leaves_the_time_on_the_tag()
    {
        _clock.SetupVoid("startFresh", _ => true).SetException(new Microsoft.JSInterop.JSException("startFresh is not a function"));
        ThreePlays();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.Matches(ClockTime, cut.Find(".gc__fresh-words").TextContent), TimeSpan.FromSeconds(5));
        cut.Render();
        Assert.Matches(ClockTime, cut.Find(".gc__fresh-words").TextContent);
    }

    [Fact]
    public void Once_the_browser_counts_the_tag_says_the_age()
    {
        ThreePlays();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "startFresh"), TimeSpan.FromSeconds(5));
        cut.Render();
        Assert.Matches(@"^updated (just now|\d+s ago)$", cut.Find(".gc__fresh-words").TextContent);
    }

    [Theory]
    [InlineData(true, "7 games are on. This one is read about every 45 seconds; with this window open it moves to every 5 seconds.")]
    [InlineData(false, "7 games are on. This one is read about every 45 seconds; with this window open it moves to every 15 seconds.")]
    public void The_slow_line_says_the_pace_the_game_will_really_be_read_at(bool rides, string line)
    {
        var reading = new GamecastFeedReading(true, GamecastLane.Slow, 7, 4, 3, TimeSpan.FromSeconds(15), 1, Promoted: true,
            WatchedPoll: TimeSpan.FromSeconds(5), WatchedFast: rides);

        Assert.Equal(line, GamecastPanel.SlowLine(reading));
    }

    private static GamecastData DataOver(GamecastLanes lanes, bool personalUse, Action<XLines.Ingestion.Configuration.GamecastOptions>? configure = null)
    {
        var gamecast = new XLines.Ingestion.Configuration.GamecastOptions();
        configure?.Invoke(gamecast);

        return new GamecastData(
            new XLines.Data.Gamecast.GamecastService(null!), new GamecastSnapshots(new DeskSignals()), null!, lanes,
            Microsoft.Extensions.Options.Options.Create(new XLines.Ingestion.Configuration.IngestionOptions { Gamecast = gamecast }),
            TimeProvider.System, new Tier(personalUse));
    }

    private sealed class Tier(bool personalUse) : XLines.Core.Contracts.IDataTier
    {
        public bool CanSeePersonalUseSources => personalUse;
    }

    [Fact]
    public void The_reading_says_whether_the_game_rides_the_watched_fast_lane()
    {
        const int game = 41;
        var lanes = new GamecastLanes();
        var data = DataOver(lanes, personalUse: true);
        data.Watch(game);

        // A seat free on the lane: the watched game will ride it at the next poll.
        lanes.Report(new GamecastFeedSnapshot(DateTimeOffset.UtcNow, 7, 4, new Dictionary<int, GamecastLane> { [game] = GamecastLane.Slow },
            new Dictionary<int, DateTimeOffset>(), new HashSet<int>(), TimeSpan.FromSeconds(5)));
        Assert.Equal((TimeSpan?)TimeSpan.FromSeconds(5), data.Feed(game).WatchedPoll);
        Assert.True(data.Feed(game).WatchedFast);
        Assert.Equal(TimeSpan.FromSeconds(5), data.Feed(game).WatchedEvery);

        // Both seats taken by other games: it is read every poll.
        lanes.Report(lanes.Snapshot! with { WatchedFast = new HashSet<int> { 1, 2 } });
        Assert.False(data.Feed(game).WatchedFast);
        Assert.Equal(TimeSpan.FromSeconds(15), data.Feed(game).WatchedEvery);

        // The lane off.
        lanes.Report(lanes.Snapshot! with { WatchedFast = null, WatchedPoll = null });
        Assert.False(data.Feed(game).WatchedFast);
    }

    [Fact]
    public void A_visitors_window_takes_no_watched_slot_and_cannot_give_back_the_operators()
    {
        const int game = 42;
        var lanes = new GamecastLanes();
        var visitor = DataOver(lanes, personalUse: false);
        var operatorData = DataOver(lanes, personalUse: true);

        visitor.Watch(game);
        visitor.Renew(game);
        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));

        operatorData.Watch(game);
        visitor.Unwatch(game);
        Assert.Contains(game, lanes.Watched(DateTimeOffset.UtcNow));

        operatorData.Unwatch(game);
        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void A_game_read_in_turn_says_so_instead_of_a_count()
    {
        _data.Reading = new GamecastFeedReading(true, GamecastLane.Slow, 7, 4, 3, TimeSpan.FromSeconds(15), 1, false);
        ThreePlays();
        var cut = Render();

        Assert.Equal("Read in turn", cut.Find(".gc__fresh").TextContent.Trim());
        Assert.Empty(cut.FindAll(".gc__fresh-words"));
    }

    // ---- The log's arrivals ------------------------------------------------------------------

    [Fact]
    public void Every_play_one_read_brings_enters_marked_and_a_load_marks_none()
    {
        ThreePlays();
        var cut = Render();
        Assert.Empty(cut.FindAll(".gc__play--arrived"));

        _data.Plays.Add(FakeGamecastData.Play(4, null, "Play 4"));
        _data.Plays.Add(FakeGamecastData.Play(5, null, "Play 5"));
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".gc__play--arrived").Count), TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "5", "4" }, cut.FindAll(".gc__play--arrived").Select(r => r.GetAttribute("data-seq")));

        // The next read moves the mark on to what it brought.
        _data.Plays.Add(FakeGamecastData.Play(6, null, "Play 6"));
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("6", cut.Find(".gc__play--arrived").GetAttribute("data-seq")), TimeSpan.FromSeconds(5));
        Assert.Single(cut.FindAll(".gc__play--arrived"));
    }

    /// <summary>The window's own settle, read without a bench's override in the way.</summary>
    private sealed class SettleProbe : GamecastPanel
    {
        public TimeSpan Settle => RefreshSettle;
    }

    /// <summary>
    /// A notice reaches the window well inside the Desk's second: its settle is LiveSettle, and that
    /// is under a second. Said of the values, not timed on a stopwatch, which a loaded test machine
    /// can make lie either way (review finding d).
    /// </summary>
    [Fact]
    public void A_notice_reaches_the_window_well_inside_the_desks_second()
    {
        Assert.True(GamecastPanel.LiveSettle < TimeSpan.FromSeconds(1));
        Assert.Equal(GamecastPanel.LiveSettle, new SettleProbe().Settle);
    }
}
