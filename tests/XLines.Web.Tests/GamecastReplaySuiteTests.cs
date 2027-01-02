using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The replay suite in the Gamecast window (ADR 0036): lists run through, the timeline and the readings
/// as of a play, the operator's moments, a final watched unspoiled, the card's keys, and a replay asked
/// for by the Replays window. The rules have tests of their own; these are of the window over them.
/// </summary>
public sealed class GamecastReplaySuiteTests : DeskTestContext
{
    /// <summary>The window with no settle to wait out, and its replay on waits the test lets go of.</summary>
    public sealed class Bench : GamecastPanel
    {
        protected override TimeSpan RefreshSettle => TimeSpan.Zero;

        [Parameter] public AutoplayWaits Waits { get; set; } = default!;

        protected override void OnInitialized()
        {
            base.OnInitialized();
            ReplayWait = Waits.Wait;
        }
    }

    private const int Home = FakeGamecastData.HomeId;
    private const int Away = FakeGamecastData.AwayId;

    /// <summary>The game's end, in no play but the last: none of it may be on a page watched unspoiled.</summary>
    private const string Ending = "ZZ.Hero 40 yard pass for the winning touchdown";

    private readonly FakeGamecastData _data = new();
    private readonly AutoplayWaits _waits = new();
    private readonly FakeReplays _replays = new();
    private readonly FakeJournalData _journal = new();

    public GamecastReplaySuiteTests()
    {
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());
        Services.AddSingleton<IReplays>(_replays);
        Services.AddSingleton<IJournalData>(_journal);
        Services.AddSingleton<IWagerData>(new FakeWagerData());
        Services.AddScoped<WagerSlip>();
        SetRendererInfo(new RendererInfo("Server", true));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private GamecastCue Cue => Services.GetRequiredService<GamecastCue>();

    // ---- The game ------------------------------------------------------------------------------

    private static GamecastPlay Snap(long sequence, int drive, int period, string clock, int away, int home, string text,
        int from, int to, int team, double win, bool scoring = false, bool turnover = false, string type = "Rush")
        => FakeGamecastData.Play(sequence, drive, text, scoring, win) with
        {
            Period = period,
            Clock = clock,
            Type = type,
            AwayScore = away,
            HomeScore = home,
            IsTurnover = turnover,
            TeamId = team,
            Yardage = Math.Abs(to - from),
            Start = new GamecastSituation(1, 10, from, null, null, null, team),
            End = new GamecastSituation(2, 5, to, null, null, null, team),
        };

    private static GamecastDrive Drive(int sequence, int team, long first, long last, string result, bool score)
        => FakeGamecastData.Drive(sequence, first, last, current: false, result: result, plays: (int)(last - first + 1), yards: 77, score: score) with
        {
            TeamId = team,
            TeamAbbrev = team == Home ? "WSH" : "PHI",
        };

    /// <summary>A final, PHI 7 WSH 13: a score each way, a turnover, and the winning touchdown on the last play.</summary>
    private void Football()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final) with
        {
            HomeScore = 13,
            AwayScore = 7,
            Period = 5,
            DisplayClock = "0:00",
            ClockSeconds = 0,
            StatusDetail = "Final/OT",
            HomeLinescore = [0, 0, 7, 0, 6],
            AwayLinescore = [7, 0, 0, 0, 0],
            LastPlay = Ending,
        };
        _data.Plays.AddRange(
        [
            Snap(10, 1, 1, "15:00", 0, 0, "First snap off tackle", 70, 60, Away, 0.5),
            Snap(20, 1, 1, "14:20", 7, 0, "Opening touchdown run", 60, 0, Away, 0.35, scoring: true),
            Snap(30, 2, 3, "8:00", 7, 0, "Middle snap up the gut", 30, 50, Home, 0.4),
            Snap(40, 2, 3, "7:10", 7, 7, "Tying touchdown run", 50, 100, Home, 0.55, scoring: true),
            Snap(50, 3, 4, "2:00", 7, 7, "Late fumble lost", 70, 60, Away, 0.6, turnover: true),
            Snap(60, 4, 5, "3:00", 7, 13, Ending, 60, 100, Home, 0.99, scoring: true),
        ]);
        _data.Drives.AddRange(
        [
            Drive(1, Away, 10, 20, "Touchdown", true), Drive(2, Home, 30, 40, "Touchdown", true),
            Drive(3, Away, 50, 50, "Fumble", false), Drive(4, Home, 60, 60, "Walk-off", true),
        ]);
    }

    private void Basketball()
    {
        _data.Header = FakeGamecastData.Live("nba", GameStatus.Final) with { HomeScore = 7, AwayScore = 2, Period = 4, StatusDetail = "Final" };
        _data.Plays.AddRange(
        [
            Hoops.Shot(1, Away, true, 11, 14, clock: "11:00", away: 2, win: 0.45),
            Hoops.Shot(2, Home, false, 25, 26, clock: "10:00", away: 2, win: 0.44),
            Hoops.Shot(3, Home, true, 25, 26, points: 3, period: 2, clock: "9:00", home: 3, away: 2, win: 0.6),
            Hoops.Shot(4, Home, true, 25, 3, period: 4, clock: "0:30", home: 5, away: 2, win: 0.9, text: "Zed Hero makes the late dunk"),
            Hoops.Shot(5, Home, true, 25, 3, period: 4, clock: "0:10", home: 7, away: 2, win: 0.99, text: "Zed Hero makes the last dunk"),
        ]);
    }

    /// <summary>A bet won on WSH, with the plays kept against it: the window's copy, and the journal's own.</summary>
    private void Bet(params long[] kept)
    {
        _data.Bets.Add(Entry());
        _journal.Entries.Add(Entry());

        JournalEntry Entry() => new()
        {
            Id = 1,
            GameId = BoardRows.GameId,
            Market = Markets.Moneyline,
            Outcome = "Home",
            Book = "draftkings",
            PriceTaken = -110,
            Stake = 10,
            Result = EntryResult.Win,
            KeptMoments = [.. kept.Select(s => new KeptMoment { Sequence = s, Words = "A play" })],
        };
    }

    private IRenderedComponent<Bench> Render(bool loaded = true)
    {
        var cut = RenderComponent<Bench>(p => p.Add(g => g.GameId, BoardRows.GameId).Add(g => g.Waits, _waits));
        if (loaded)
            cut.WaitForAssertion(() => cut.Find(".gametrack"));
        return cut;
    }

    // ---- What the window shows ----------------------------------------------------------------

    private static string? StoodOn(IRenderedFragment cut) => cut.Find(".gametrack__cursor").GetAttribute("data-sequence");

    private static string Status(IRenderedFragment cut) => cut.Find(".gc__status").TextContent.Trim();

    /// <summary>The play the band under the score leads with, by id.</summary>
    private static string? Lead(IRenderedFragment cut) => cut.Find(".gc__ticker-lead").GetAttribute("data-play");

    private static int[] Score(IRenderedFragment cut) => [.. cut.FindAll(".scoreboard__score").Select(s => int.Parse(s.TextContent))];

    private static void Watch(IRenderedFragment cut, string row)
    {
        cut.Find(".gamecastdeck__lists [data-popover-return]").Click();
        cut.FindAll(".gamecastdeck__lists [role^='menuitem']").Single(i => i.QuerySelector(".menu__label")!.TextContent.Trim() == row).Click();
    }

    private static string[] Rows(IRenderedFragment cut)
    {
        cut.Find(".gamecastdeck__lists [data-popover-return]").Click();
        var rows = cut.FindAll(".gamecastdeck__lists [role^='menuitem']")
            .Select(i => $"{i.QuerySelector(".menu__label")!.TextContent.Trim()}|{i.QuerySelector(".menu__detail")?.TextContent.Trim()}").ToArray();
        cut.Find(".gamecastdeck__lists [data-popover-return]").Click();
        return rows;
    }

    /// <summary>Chooses a reading in the side card's switch.</summary>
    private static void Choose(IRenderedFragment cut, string reading)
    {
        cut.Find(".gc__switch .popup__key").Click();
        cut.FindAll(".gc__switch [role='menuitemradio']").Single(i => i.QuerySelector(".menu__label")!.TextContent.Trim() == reading).Click();
    }

    private static void Unspoil(IRenderedFragment cut, bool on = true) => cut.Find(".gc__ownrow input[role='switch']").Change(on);

    private static Task Key(IRenderedComponent<Bench> cut, string key) => cut.InvokeAsync(() => cut.Instance.OnViewKey(key));

    /// <summary>Lets the wait under way go, and waits for the play after it.</summary>
    private async Task NextPlay()
    {
        var at = _waits.Count;
        _waits.Release(at - 1);
        await _waits.WaitFor(at + 1);
    }

    // ---- Lists ---------------------------------------------------------------------------------

    [Fact]
    public async Task The_scoring_plays_run_through_on_the_field_a_render_a_play()
    {
        Football();
        var cut = Render();
        Assert.Equal(
            ["This drive|1 play", "Scoring plays|3 scores", "Turnovers|1 turnover", "The whole game|6 plays"],
            Rows(cut).Take(4));

        Watch(cut, "Scoring plays");
        Assert.Equal("20", StoodOn(cut));
        Assert.Contains("Scoring play 1 of 3", cut.Find(".gamecastdeck__now").TextContent);

        var renders = cut.RenderCount;
        await NextPlay();
        cut.WaitForAssertion(() => Assert.Equal("40", StoodOn(cut)));
        Assert.Equal(1, cut.RenderCount - renders);
        await NextPlay();
        cut.WaitForAssertion(() => Assert.Equal("60", StoodOn(cut)));

        // It holds on the last, with nothing left waiting.
        _waits.Release(_waits.Count - 1);
        cut.WaitForAssertion(() => Assert.Contains("Go on with the replay", cut.Markup));
        Assert.Equal("60", StoodOn(cut));
        Assert.Equal(3, _waits.Count);
    }

    [Fact]
    public async Task A_step_by_hand_holds_a_replay_and_play_goes_on_from_there()
    {
        Football();
        var cut = Render();
        Watch(cut, "The whole game");
        Assert.Equal("10", StoodOn(cut));

        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(2));
        Assert.Equal("30", StoodOn(cut));
        Assert.True(_waits.Cancelled(0));

        await Key(cut, "play");
        Assert.Equal("40", StoodOn(cut));
        await Key(cut, "play");
        Assert.True(_waits.Cancelled(1));
    }

    [Fact]
    public async Task A_drive_put_up_by_hand_is_where_play_goes_on_from()
    {
        Football();
        var cut = Render();
        Watch(cut, "The whole game");
        await Key(cut, "drive-next");
        await Key(cut, "drive-next");
        var drive = cut.FindComponent<FieldGraphic>().Instance.Drive;
        var first = _data.Plays.First(p => p.DriveSeq == drive).Sequence;
        Assert.NotEqual(_data.Plays[0].Sequence, first);

        await Key(cut, "play");
        Assert.Equal(first.ToString(), StoodOn(cut));
    }

    [Fact]
    public async Task Folding_the_open_drive_of_a_live_game_ends_the_replay()
    {
        Football();
        _data.Header = _data.Header! with { Status = GameStatus.Live, Period = 4 };
        var cut = Render();
        Choose(cut, "Play by play");
        Watch(cut, "Scoring plays");
        Assert.False(_waits.Cancelled(0));

        await cut.Find(".gc__drives [aria-expanded='true']").ClickAsync(new());
        Assert.True(_waits.Cancelled(0));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__asof")));
    }

    [Fact]
    public void Closing_the_window_stops_the_replay_and_lets_the_cue_go()
    {
        Football();
        var cut = Render();
        Watch(cut, "The whole game");
        DisposeComponents();

        Assert.True(_waits.Cancelled(0));
        _waits.Release(0);
        Cue.Ask(BoardRows.GameId);
        Assert.NotNull(Cue.Waiting(BoardRows.GameId));
        Assert.Equal(1, _waits.Count);
    }

    [Fact]
    public async Task The_courts_made_shots_run_through()
    {
        Basketball();
        var cut = Render();
        Assert.Equal(["This quarter|2 shots", "Made shots|4 shots", "The whole game|5 shots"], Rows(cut).Take(3));

        Watch(cut, "Made shots");
        Assert.Equal("1", StoodOn(cut));
        await NextPlay();
        cut.WaitForAssertion(() => Assert.Equal("3", StoodOn(cut)));
        Assert.Contains("PHI 2–3 WSH · made shot 2 of 4", cut.Find(".gamecastdeck__now").TextContent);
        Assert.Contains("As of Q2 9:00", Status(cut));
        Assert.Equal([2, 3], Score(cut));
    }

    [Fact]
    public void A_live_courts_shots_can_be_watched_only_of_the_quarters_over()
    {
        Basketball();
        _data.Header = _data.Header! with { Status = GameStatus.Live };
        var cut = Render();
        Assert.All(Rows(cut).Take(3), r => Assert.EndsWith("|Only quarters that are over", r));
        Assert.Empty(cut.FindAll(".gc__ownrow"));
    }

    // ---- As of a play --------------------------------------------------------------------------

    [Fact]
    public async Task A_final_stood_on_a_play_shows_the_game_as_of_it_until_shown_the_final()
    {
        Football();
        var cut = Render();
        Assert.Equal([7, 13], Score(cut));
        Assert.Empty(cut.FindAll(".gc__asof"));

        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(1));
        Assert.Equal([7, 0], Score(cut));
        Assert.Contains("As of Q1 14:20", Status(cut));
        // The band under the score is of that moment too, and names nothing after it.
        Assert.Equal(_data.Plays[1].Id.ToString(), Lead(cut));
        Assert.DoesNotContain(cut.FindAll(".gc__tick"), t => long.Parse(t.GetAttribute("data-tick")!) > 20);
        Choose(cut, "Play by play");
        await cut.FindAll("[role='tab']").Single(t => t.TextContent.Trim() == "Win probability").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("PHI 65% to win, as of Q1 14:20", cut.Markup));
        // Nobody has lost yet.
        Assert.Empty(cut.FindAll(".scoreboard__row--loser"));

        await cut.Find(".gc__release").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal([7, 13], Score(cut)));
        Assert.Equal(_data.Plays[^1].Id.ToString(), Lead(cut));
        Assert.Empty(cut.FindAll(".gc__asof"));
        Assert.Single(cut.FindAll(".scoreboard__row--loser"));
    }

    [Fact]
    public async Task A_live_game_reviewed_says_so_and_goes_back_to_live()
    {
        Football();
        _data.Header = _data.Header! with { Status = GameStatus.Live, Period = 4 };
        var cut = Render();
        Assert.Empty(cut.FindAll(".gc__asof"));

        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(0));
        Assert.Contains("As of Q1 15:00", Status(cut));
        Assert.Equal([0, 0], Score(cut));
        Assert.Empty(cut.FindAll(".gc__release"));
        Assert.Empty(cut.FindAll(".gc__ownrow"));

        await Key(cut, "live");
        Assert.Empty(cut.FindAll(".gc__asof"));

        // The latest play of the strip is the game itself.
        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(0));
        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(5));
        Assert.Empty(cut.FindAll(".gc__asof"));
    }

    // ---- The operator's moments ----------------------------------------------------------------

    [Fact]
    public async Task A_bet_has_its_moments_and_the_play_stood_on_is_kept_against_it()
    {
        Football();
        Bet(kept: 50);
        var cut = Render();
        Assert.Contains("My moments|4 moments", Rows(cut));
        Assert.Equal(["moment", "moment", "kept", "moment"], cut.FindAll("[data-own]").Select(o => o.GetAttribute("data-own")));

        var key = cut.Find(".keepmoment__key");
        Assert.True(key.HasAttribute("disabled"));

        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(1));
        Assert.Contains("WSH falls behind", cut.Find(".gamecastdeck__moment").TextContent);
        cut.Find(".keepmoment__key").Click();
        cut.WaitForAssertion(() => Assert.Equal("Remove from journal", cut.Find(".keepmoment__key").TextContent.Trim()));
        Assert.Contains("Kept on WSH ML", cut.Find(".gamecastdeck__moment").TextContent);
        Assert.Equal(2, cut.FindAll("[data-own='kept']").Count);

        // The same key lets it go; the play kept elsewhere stays, and so does what this one did to the bet.
        cut.Find(".keepmoment__key").Click();
        cut.WaitForAssertion(() => Assert.Equal("Add to journal", cut.Find(".keepmoment__key").TextContent.Trim()));
        Assert.Equal(["keep 1 20", "drop 1 20"], _journal.Writes);
        Assert.Equal("Removed from WSH ML", cut.Find(".keepmoment__said").TextContent);
        Assert.DoesNotContain("Kept on", cut.Find(".gamecastdeck__moment").TextContent);
        Assert.Single(cut.FindAll("[data-own='kept']"));
    }

    [Fact]
    public async Task A_kept_play_that_could_not_be_removed_says_so_and_stays()
    {
        Football();
        Bet(kept: 50);
        var cut = Render();
        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(4));
        _journal.Throws = new InvalidOperationException("down");

        cut.Find(".keepmoment__key").Click();
        cut.WaitForAssertion(() => Assert.Equal("Not removed. Try again.", cut.Find(".keepmoment__said").TextContent));
        Assert.Equal("Remove from journal", cut.Find(".keepmoment__key").TextContent.Trim());
        Assert.Single(cut.FindAll("[data-own='kept']"));
    }

    /// <summary>The key on its own, stood on a play the bet's game does not hold: the journal refuses, and the key says why.</summary>
    [Fact]
    public async Task A_play_the_bets_game_does_not_hold_is_not_kept_and_the_key_says_why()
    {
        Bet();
        IReadOnlyList<OwnBet> bets = [new OwnBet(_journal.Entries[0], null)];
        var cut = RenderComponent<KeepMoment>(p => p.Add(k => k.Bets, bets).Add(k => k.Play, (long?)FakeJournalData.NoSuchPlay));

        await cut.Find(".keepmoment__key").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(
            "Not kept. That play is not among the plays held for this bet's game.", cut.Find(".keepmoment__said").TextContent));
        Assert.Equal("Add to journal", cut.Find(".keepmoment__key").TextContent.Trim());
        Assert.Empty(_journal.Writes);
    }

    [Fact]
    public async Task With_several_bets_the_menu_adds_the_play_to_one_and_removes_it_from_another()
    {
        Football();
        Bet(kept: 50);
        var other = new JournalEntry
        {
            Id = 2,
            GameId = BoardRows.GameId,
            Market = Markets.Total,
            Outcome = "Over",
            LineTaken = 44.5m,
            Book = "fanduel",
            PriceTaken = -110,
            Stake = 10
        };
        _data.Bets.Add(other);
        var cut = Render();
        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(4));

        Assert.Equal("In journal", cut.Find(".keepmoment [data-popover-return]").TextContent.Trim());
        await cut.Find(".keepmoment [data-popover-return]").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(["Remove from WSH ML", "Add to Over 44.5"], cut.FindAll(".keepmoment [role='menuitem'] .menu__label").Select(l => l.TextContent.Trim())));

        cut.FindAll(".keepmoment [role='menuitem']")[0].Click();
        cut.WaitForAssertion(() => Assert.Equal("Removed from WSH ML", cut.Find(".keepmoment__said").TextContent));
        Assert.Empty(cut.FindAll("[data-own='kept']"));
        Assert.Equal("Add to journal", cut.Find(".keepmoment [data-popover-return]").TextContent.Trim());
    }

    [Fact]
    public void With_no_bet_there_are_no_moments_and_nothing_to_keep()
    {
        Football();
        var cut = Render();
        Assert.DoesNotContain(Rows(cut), r => r.StartsWith("My moments", StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".keepmoment"));
        Assert.Empty(cut.FindAll("[data-own]"));
    }

    // ---- Unspoiled -----------------------------------------------------------------------------

    /// <summary>Every word on the page, tooltips and accessible names with them, is of the plays up to the one stood on.</summary>
    private void AssertNothingLater(IRenderedComponent<Bench> cut, long until)
    {
        foreach (var play in _data.Plays.Where(p => p.Sequence > until))
            Assert.DoesNotContain(play.Text!, cut.Markup);

        Assert.DoesNotContain("Final/OT", cut.Markup);
        Assert.DoesNotContain("Walk-off", cut.Markup);
        Assert.DoesNotContain("99%", cut.Markup);
        Assert.DoesNotContain("Box Man", cut.Markup);
        if (until < 60)
            Assert.DoesNotContain("OT", cut.Find(".gametrack").TextContent);
        if (until < 40)
            Assert.DoesNotContain("Q3 7:10", cut.Markup);
    }

    [Fact]
    public async Task Unspoiled_nothing_later_than_the_play_is_on_the_page_in_any_reading()
    {
        Football();
        Bet(kept: 60);
        _data.Box = new GameBoxScore(GamecastPanel.AsGame(_data.Header!), [new BoxScoreLine(7, "Box Man", "QB", true, new Dictionary<string, string> { ["passingYards"] = "301" })], []);
        var cut = Render();
        Unspoil(cut);

        var last = _data.Plays[^1].Sequence;
        foreach (var play in _data.Plays)
        {
            if (play.Sequence > 10)
                await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(_data.Plays.IndexOf(play)));

            Assert.Equal(play.Sequence.ToString(), StoodOn(cut));
            Assert.Equal([play.AwayScore!.Value, play.HomeScore!.Value], Score(cut));
            if (play.Sequence == last)
                break;

            // Each of the side card's readings in turn, and the menus, open.
            await cut.Find(".gc__switch .popup__key").ClickAsync(new());
            var readings = cut.FindAll(".gc__switch [role='menuitemradio'] .menu__label").Select(l => l.TextContent.Trim()).ToArray();
            AssertNothingLater(cut, play.Sequence);
            await cut.Find(".gc__switch .popup__key").ClickAsync(new());
            foreach (var reading in readings)
            {
                Choose(cut, reading);
                AssertNothingLater(cut, play.Sequence);
                for (var tab = 0; tab < cut.FindAll(".gc__sidecard [role='tab']").Count; tab++)
                {
                    await cut.FindAll(".gc__sidecard [role='tab']")[tab].ClickAsync(new());
                    AssertNothingLater(cut, play.Sequence);
                }
            }

            await cut.Find(".gamecastdeck__lists [data-popover-return]").ClickAsync(new());
            AssertNothingLater(cut, play.Sequence);
            Assert.Contains("so far", cut.Find(".gamecastdeck__lists").TextContent);
            await cut.Find(".gamecastdeck__lists [data-popover-return]").ClickAsync(new());

            // The bet won; nothing says so yet.
            Assert.DoesNotContain(">Win<", cut.Markup);
        }

        Unspoil(cut, on: false);
        Assert.Equal([7, 13], Score(cut));
        Assert.Contains(Ending, cut.Markup);
    }

    [Fact]
    public async Task Unspoiled_on_the_court_nothing_later_is_on_the_page_and_next_goes_on()
    {
        Basketball();
        var cut = Render();
        Unspoil(cut);
        Assert.Equal("1", StoodOn(cut));

        foreach (var play in _data.Plays)
        {
            Assert.Equal(play.Sequence.ToString(), StoodOn(cut));
            Assert.Equal([play.AwayScore!.Value, play.HomeScore!.Value], Score(cut));
            if (play.Sequence < 4)
                Assert.DoesNotContain("Zed Hero", cut.Markup);
            if (play.Sequence < 5)
                await cut.InvokeAsync(() => cut.FindComponent<CourtGraphic>().Instance.OnStepPast.InvokeAsync());
        }
    }

    [Theory]
    [InlineData("Box score", "how the game ended")]
    [InlineData("Injuries", "later in this game")]
    public async Task Unspoiled_what_cannot_be_cut_waits_behind_show_the_final(string reading, string why)
    {
        Football();
        _data.Box = new GameBoxScore(GamecastPanel.AsGame(_data.Header!), [new BoxScoreLine(7, "Box Man", "QB", true, new Dictionary<string, string> { ["passingYards"] = "301" })], []);
        var cut = Render();
        Unspoil(cut);
        Choose(cut, reading);

        Assert.Contains(why, cut.Find(".gc__heldback").TextContent);
        await cut.Find(".gc__heldback button").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__heldback")));
        Assert.Equal([7, 13], Score(cut));
    }

    [Fact]
    public async Task Unspoiled_the_l_key_does_not_show_the_ending_and_a_drive_not_seen_opens_at_its_first_play()
    {
        Football();
        var cut = Render();
        Unspoil(cut);
        Assert.DoesNotContain("live", cut.Find(".gc__view").GetAttribute("data-viewkeys")!.Split(' '));
        await Key(cut, "live");
        Assert.Equal("10", StoodOn(cut));

        await Key(cut, "drive-next");
        Assert.Equal("30", StoodOn(cut));
        // One over is opened at its end.
        await Key(cut, "drive-back");
        Assert.Equal("20", StoodOn(cut));
    }

    [Fact]
    public async Task Rows_written_while_a_game_is_watched_unspoiled_are_kept_aside()
    {
        Football();
        var cut = Render();
        Unspoil(cut);

        _data.Plays[^1] = _data.Plays[^1] with { Text = "Corrected ending" };
        await cut.InvokeAsync(() => Services.GetRequiredService<XLines.Desk.Windowing.DeskSignals>().Publish(new HashSet<string> { $"plays:{BoardRows.GameId}", $"games:{BoardRows.GameId}" }));
        cut.WaitForAssertion(() => Assert.NotEmpty(_data.ChangeReadsSince));
        Assert.Equal([0, 0], Score(cut));
        Assert.DoesNotContain("Corrected ending", cut.Markup);
    }

    // ---- Asked for by the Replays window -------------------------------------------------------

    [Fact]
    public async Task A_replay_asked_for_waits_at_the_first_play_for_play()
    {
        Football();
        Cue.Ask(BoardRows.GameId);
        var cut = Render();
        Assert.Equal("10", StoodOn(cut));
        Assert.Contains("As of Q1 15:00", Status(cut));
        Assert.Equal(0, _waits.Count);
        Assert.Null(Cue.Waiting(BoardRows.GameId));

        await Key(cut, "play");
        Assert.Equal("20", StoodOn(cut));
        Assert.Contains("Play 2 of 6", cut.Find(".gamecastdeck__now").TextContent);

        // Asked again of the window now open, it starts over and waits.
        await cut.InvokeAsync(() => Cue.Ask(BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.Equal("10", StoodOn(cut)));
        Assert.True(_waits.Cancelled(0));
    }

    [Fact]
    public void Asked_for_unspoiled_the_window_never_says_how_it_ended_while_it_loads()
    {
        Football();
        _data.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Cue.Ask(BoardRows.GameId, unspoiled: true);
        var cut = Render(loaded: false);
        cut.WaitForAssertion(() => Assert.Contains("Unspoiled", Status(cut)));
        Assert.Empty(Score(cut));
        Assert.DoesNotContain("Final/OT", cut.Markup);
        Assert.DoesNotContain(Ending, cut.Markup);

        _data.Gate.SetResult();
        cut.WaitForAssertion(() => Assert.Equal("10", StoodOn(cut)));
        AssertNothingLater(cut, 10);
        Assert.Equal([0, 0], Score(cut));
    }

    [Fact]
    public async Task Unspoiled_the_windows_own_status_is_the_score_at_the_play()
    {
        Football();
        _data.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>();
        var window = manager.Open(XLines.Web.Windowing.WindowCatalog.Find(XLines.Web.Windowing.WindowCatalog.Gamecast)!,
            new Dictionary<string, object> { ["GameId"] = BoardRows.GameId });
        var said = new List<string>();
        manager.Changed += () => said.Add($"{window.Title} {window.StatusText}");
        manager.WindowChanged += _ => said.Add($"{window.Title} {window.StatusText}");

        Cue.Ask(BoardRows.GameId, unspoiled: true);
        var cut = RenderComponent<Bench>(p => p.Add(g => g.GameId, BoardRows.GameId).Add(g => g.Waits, _waits).AddCascadingValue("WindowId", window.Id));
        _data.Gate.SetResult();
        cut.WaitForAssertion(() => Assert.Equal("As of Q1 15:00 · PHI 0–0 WSH", window.StatusText));
        await Key(cut, "play");
        Assert.Equal("As of Q1 14:20 · PHI 7–0 WSH", window.StatusText);
        Assert.NotEmpty(said);
        Assert.DoesNotContain(said, s => s.Contains("13", StringComparison.Ordinal) || s.Contains("Final", StringComparison.Ordinal));

        Unspoil(cut, on: false);
        Assert.Contains("13", window.StatusText);
    }

    [Fact]
    public async Task Asked_for_plainly_over_a_game_being_watched_unspoiled_the_ending_stays_hidden()
    {
        Football();
        var cut = Render();
        Unspoil(cut);
        await cut.InvokeAsync(() => cut.FindComponent<GameTimeline>().Instance.PressAt(2));

        await cut.InvokeAsync(() => Cue.Ask(BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.Equal("10", StoodOn(cut)));
        AssertNothingLater(cut, 10);
    }

    [Fact]
    public void A_live_game_asked_for_is_only_followed()
    {
        Football();
        _data.Header = _data.Header! with { Status = GameStatus.Live, Period = 4 };
        Cue.Ask(BoardRows.GameId, unspoiled: true);
        var cut = Render();
        Assert.Empty(cut.FindAll(".gc__asof"));
        Assert.Null(Cue.Waiting(BoardRows.GameId));
    }

    // ---- The scoreboard's key ------------------------------------------------------------------

    [Fact]
    public async Task The_game_is_saved_from_the_scoreboard_and_let_go_only_when_confirmed()
    {
        Football();
        _replays.Game = new ReplayGame(GamecastPanel.AsGame(_data.Header!), 6, null, 0, null);
        var cut = Render();
        cut.WaitForAssertion(() => Assert.Equal("Save game", cut.Find(".savegame__key").TextContent.Trim()));

        cut.Find(".savegame__key").Click();
        cut.WaitForAssertion(() => Assert.Equal("Saved", cut.Find(".savegame__key").TextContent.Trim()));

        await cut.Find(".savegame__key").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Remove this game from your saved games?", cut.Markup));
        Assert.Equal([$"save {BoardRows.GameId}"], _replays.Writes);
        cut.FindAll(".savegame button").Single(b => b.TextContent.Trim() == "Remove").Click();
        cut.WaitForAssertion(() => Assert.Equal([$"save {BoardRows.GameId}", $"let go {BoardRows.GameId}"], _replays.Writes));
    }

    [Fact]
    public async Task Letting_go_of_a_game_with_a_wager_on_it_says_the_wager_keeps_it()
    {
        Football();
        _replays.Game = new ReplayGame(GamecastPanel.AsGame(_data.Header!), 6, FakeGamecastData.Epoch, 1, null);
        _replays.WagerUntil = new DateTimeOffset(2026, 12, 30, 20, 0, 0, TimeSpan.Zero);
        var cut = Render();

        await cut.WaitForElement(".savegame__key").ClickAsync(new());
        cut.FindAll(".savegame button").Single(b => b.TextContent.Trim() == "Remove").Click();

        cut.WaitForAssertion(() => Assert.EndsWith(
            "Your wager keeps it until Wed, Dec 30.", Services.GetRequiredService<XLines.Desk.Primitives.DeskToasts>().Last?.Message));
    }

    [Fact]
    public void A_game_a_wager_holds_says_until_when()
    {
        Football();
        _replays.Game = new ReplayGame(GamecastPanel.AsGame(_data.Header!), 6, null, 1, new DateTimeOffset(2026, 12, 30, 20, 0, 0, TimeSpan.Zero));
        var cut = Render();
        cut.WaitForAssertion(() => Assert.StartsWith("Kept until Wed, Dec 30", cut.Find(".savegame__why").TextContent.Trim()));
    }
}
