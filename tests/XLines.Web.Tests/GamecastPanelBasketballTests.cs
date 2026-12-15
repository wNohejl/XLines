using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast on an NBA game: offered, loaded, appended to and watched as an NFL game is; the
/// shot chart where the field is and the game flow where the drive chart is, and no football card or reading;
/// the log by quarter, the latest open, with no Scoring section; a shot pressed on the court opens
/// its quarter; the basketball comparison and leaders; and the live region speaking basketball.
/// </summary>
public partial class GamecastPanelTests
{
    /// <summary>A live NBA game, two quarters in: three plays in Q1, two in Q2.</summary>
    private void NbaGame(GameStatus status = GameStatus.Live)
    {
        _data.Header = FakeGamecastData.Live("nba", status);
        _data.Plays.AddRange([
            Hoops.Shot(1, Hoops.Away, true, 11, 14, clock: "11:00", away: 2, win: 0.45),
            Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2, win: 0.52,
                text: "Tobin Reyes makes 26-foot three point jumper"),
            Hoops.Play(3, "Defensive Rebound", "Ivo Marsh defensive rebound", Hoops.Home, clock: "9:40", home: 3, away: 2, win: 0.53),
            Hoops.Shot(4, Hoops.Away, false, 30, 8, period: 2, clock: "7:30", home: 3, away: 2, win: 0.55),
            Hoops.FreeThrow(5, Hoops.Away, true, period: 2, clock: "7:00", home: 3, away: 3),
        ]);
    }

    [Fact]
    public void An_nba_game_draws_the_shot_chart_and_the_game_flow_and_no_football_card()
    {
        NbaGame();
        var cut = Render();

        Assert.Single(cut.FindComponents<CourtGraphic>());
        Assert.Single(cut.FindComponents<GameFlow>());
        Assert.Empty(cut.FindComponents<FieldGraphic>());
        Assert.Empty(cut.FindComponents<DriveChart>());

        // Over the court, football's strip by basketball's reading: each side's team fouls, no red zone.
        Assert.Equal(new[] { "PHI, 2 timeouts left, 0 team fouls this period", "WSH, 3 timeouts left, 0 team fouls this period" },
            cut.FindAll(".gc__fieldstatus [role='img']").Select(s => s.GetAttribute("aria-label")).ToArray());
        Assert.Empty(cut.FindAll(".gc__redzone"));

        // The court leads the stage, and the side card opens on the game flow, where the drive chart is.
        Assert.Equal("view", cut.Find(".gc__courtcard").GetAttribute("data-section-key"));
        Assert.Contains("gc__viewcard", cut.Find(".gc__courtcard").ClassList);
        Assert.Equal("drives", Reading(cut));
        Assert.Single(cut.FindAll(".gc__sidecard .gc__flowcard"));
        Assert.Equal(1, _data.SnapshotReads);
    }

    [Fact]
    public void An_nba_game_has_no_scoring_section()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");

        // The box score is a reading of its own ("box"), as it is in football's window.
        Assert.Equal(new[] { "Plays", "Win probability" },
            cut.FindAll("[role='tab']").Select(t => t.TextContent.Trim()).ToArray());
    }

    [Fact]
    public void The_log_is_grouped_by_quarter_the_latest_open_and_the_rest_closed()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");

        // Newest first while the game is on: Q2 then Q1, only Q2's plays drawn.
        Assert.Equal(new[] { "2", "1" }, cut.FindAll("[data-period]").Select(r => r.GetAttribute("data-period")!).ToArray());
        Assert.Equal(new string?[] { "5", "4" }, Seqs(cut));
        Assert.Contains("2nd quarter", cut.Find("[data-period='2']").TextContent);
        Assert.Contains("PHI 3–3 WSH", cut.Find("[data-period='2']").TextContent);

        // Opening Q1 closes Q2: one quarter at a time, as one drive is.
        cut.Find("[data-period='1'] > summary").Click();
        Assert.Equal(new string?[] { "3", "2", "1" }, Seqs(cut));
    }

    [Fact]
    public void A_window_moved_to_another_game_opens_its_log_on_the_new_games_latest_quarter()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");
        cut.Find("[data-period='1'] > summary").Click();
        Assert.Equal(new string?[] { "3", "2", "1" }, Seqs(cut));

        // Another live game, two quarters in: the quarter opened on the old game was the old game's.
        var other = BoardRows.GameId + 1;
        _data.Header = FakeGamecastData.Live("nba") with { GameId = other };
        _data.Plays.Clear();
        _data.Plays.AddRange([
            Hoops.Shot(101, Hoops.Home, true, 25, 2, clock: "11:00", home: 2),
            Hoops.Shot(102, Hoops.Away, true, 11, 14, period: 2, clock: "8:00", home: 2, away: 2),
        ]);

        cut.SetParametersAndRender(p => p.Add(g => g.GameId, other));

        cut.WaitForAssertion(() => Assert.Equal(new string?[] { "102" }, Seqs(cut)), TimeSpan.FromSeconds(5));
        Assert.Contains("gc__drive--open", cut.Find("[data-period='2']").ClassName);
        Assert.DoesNotContain("gc__drive--open", cut.Find("[data-period='1']").ClassName);
    }

    [Fact]
    public void A_final_reads_from_the_tip_down_and_opens_on_its_last_quarter()
    {
        NbaGame(GameStatus.Final);
        var cut = Render(reading: "Play by play");

        Assert.Equal(new[] { "1", "2" }, cut.FindAll("[data-period]").Select(r => r.GetAttribute("data-period")!).ToArray());
        Assert.Equal(new string?[] { "4", "5" }, Seqs(cut));
    }

    [Fact]
    public void A_basketball_row_leads_with_its_headline_and_a_make_carries_the_score()
    {
        NbaGame(GameStatus.Final);
        var cut = Render(reading: "Play by play");
        cut.Find("[data-period='1'] > summary").Click();

        var three = cut.Find(".gc__play[data-seq='2']");
        Assert.Equal("3PT made · 26 ft", three.QuerySelector(".gc__headline")!.TextContent);
        Assert.Equal("PHI 2–3 WSH", three.QuerySelector(".gc__made")!.TextContent);
        Assert.Empty(cut.FindAll(".gc__play .mud-chip, .gc__play .tag"));
        Assert.Equal("Defensive rebound", cut.Find(".gc__play[data-seq='3'] .gc__headline").TextContent);
    }

    [Fact]
    public void Pressing_a_shot_on_the_court_opens_its_quarter_and_marks_its_row()
    {
        NbaGame();
        var cut = Render();
        Assert.Null(cut.FindAll(".gc__play[data-seq='2']").FirstOrDefault());

        cut.Find(".court__shot[data-sequence='2']").Click();

        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find(".gc__play[data-seq='2']").GetAttribute("aria-current")));
        Assert.Contains("gc__drive--open", cut.Find("[data-period='1']").ClassName);
    }

    [Fact]
    public void A_shot_on_the_court_and_its_row_in_the_log_light_together()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");

        // The log hears its rows in the browser (playhover.js), which tells it the row the pointer settled on.
        var log = cut.FindComponents<PlayLog>().First(l => l.Instance.Plays.Any(p => p.Sequence == 4));
        cut.InvokeAsync(() => log.Instance.Hover(4));
        cut.WaitForAssertion(() => Assert.Equal("4", cut.Find(".court__shot--pointed").GetAttribute("data-sequence")));

        cut.Find(".court__shot[data-sequence='4']").TriggerEvent("onmouseleave", new MouseEventArgs());
        cut.Find(".court__shot[data-sequence='1']").TriggerEvent("onmouseenter", new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__play--pointed")));
    }

    [Fact]
    public void A_live_nba_game_is_watched_and_appends_on_its_plays_notice()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");
        Assert.Equal(1, _data.Count("watch"));

        _data.Plays.Add(Hoops.Shot(6, Hoops.Home, true, 3, 4, points: 3, period: 2, clock: "6:40", home: 6, away: 3,
            text: "Tobin Reyes makes 24-foot three point jumper"));
        Signal("plays", Id);

        cut.WaitForAssertion(() => Assert.Equal(new string?[] { "6", "5", "4" }, Seqs(cut)), TimeSpan.FromSeconds(5));
        Assert.Single(_data.ChangeReadsSince);
        Assert.Equal("Tobin Reyes: 3PT made, 24 ft. PHI 3, WSH 6.", cut.Find(".gc__announce").TextContent);
        Assert.Equal(new[] { "1", "2", "4", "6" }, cut.FindAll(".court__shot").Select(m => m.GetAttribute("data-sequence")).ToArray());
    }

    [Fact]
    public void The_comparison_and_the_leaders_are_basketball_s()
    {
        NbaGame(GameStatus.Final);
        _data.Box = new GameBoxScore(new Game { Id = BoardRows.GameId },
            [new BoxScoreLine(41, "Tobin Reyes", "G", true, new Dictionary<string, string>
                { ["FG"] = "11-20", ["3PT"] = "4-9", ["FT"] = "4-4", ["REB"] = "3", ["AST"] = "5", ["TO"] = "2", ["PTS"] = "30" })],
            [new BoxScoreLine(31, "Kit Arden", "G", false, new Dictionary<string, string>
                { ["FG"] = "9-17", ["3PT"] = "3-8", ["FT"] = "2-2", ["REB"] = "5", ["AST"] = "7", ["TO"] = "3", ["PTS"] = "23" })]);
        var cut = Render(reading: "Stats");

        Assert.Equal(new[] { "Field goals", "Threes", "Free throws", "Rebounds", "Assists", "Turnovers" },
            cut.FindAll(".teamcmp__row").Select(r => r.GetAttribute("data-row")!).ToArray());
        Assert.Equal("Points", cut.FindAll(".leaders__row")[0].GetAttribute("data-row"));
    }

    [Fact]
    public void The_box_score_and_the_probability_are_shared_with_football()
    {
        NbaGame(GameStatus.Final);
        var cut = Render(reading: "Play by play");

        Assert.False(cut.FindAll("[role='tab']").Single(t => t.TextContent.Trim() == "Win probability").HasAttribute("disabled"));

        // The box score, once held, is a reading of the side card in both leagues.
        Assert.DoesNotContain("Box score", Offered(cut));
        _data.Box = new GameBoxScore(new Game { Id = BoardRows.GameId },
            [new BoxScoreLine(41, "Tobin Reyes", "G", true, new Dictionary<string, string> { ["PTS"] = "30" })], []);
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("Box score", Offered(cut)), TimeSpan.FromSeconds(5));
        Read(cut, "Box score");
        Assert.Contains("Tobin Reyes", cut.Find(".gc__sidecard .gc__box").TextContent);
    }

    [Fact]
    public void A_basketball_play_is_announced_in_basketball_words()
    {
        var game = GamecastPanel.AsGame(FakeGamecastData.Live("nba"));
        var play = Hoops.FreeThrow(1, Hoops.Away, made: false, home: 10, away: 8, which: "2 of 2");

        Assert.Equal("Lena Voss: Free throw 2 of 2 missed. PHI 8, WSH 10.", GamecastPanel.CourtAnnouncement(play, game));
    }

    [Fact]
    public void The_court_card_says_live_and_a_shot_stepped_to_is_reviewing_with_the_way_back()
    {
        NbaGame();
        var cut = Render();
        Assert.Equal("live", cut.Find(".gc__courtcard .gc__mode").GetAttribute("data-mode"));

        // Previous under the court pins the shot before the latest: the bar says so, as the field's does,
        // the strip over the court (a reading of now) is put away, and the side card keeps its reading.
        cut.Find(".gc__courtcard button[title='Previous shot']").Click();

        cut.WaitForAssertion(() => Assert.Equal("reviewing", cut.Find(".gc__courtcard .gc__mode").GetAttribute("data-mode")));
        Assert.Contains("Reviewing · Q1 10:00", cut.Find(".gc__courtcard .gc__mode").TextContent);
        Assert.Equal("2", cut.Find(".court__pin").GetAttribute("data-sequence"));
        Assert.Empty(cut.FindAll(".gc__fieldstatus"));
        Assert.Equal("drives", Reading(cut));

        // A play that lands while reviewing is counted on the way back, and not flown over the pin.
        _data.Plays.Add(Hoops.Shot(6, Hoops.Home, true, 3, 4, points: 3, period: 2, clock: "6:40", home: 6, away: 3));
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.Contains("Back to live · 1 new", cut.Find(".gc__backlive").TextContent), TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(cut.FindComponents<CourtShotFlight>(), f => f.Instance.Flight.Sequence == 6);

        cut.Find(".gc__backlive").Click();
        cut.WaitForAssertion(() => Assert.Equal("live", cut.Find(".gc__courtcard .gc__mode").GetAttribute("data-mode")));
        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.Single(cut.FindAll(".gc__fieldstatus"));
    }

    [Fact]
    public void The_strip_over_a_live_court_tells_the_team_fouls_and_the_bonus()
    {
        NbaGame();
        for (var i = 0; i < 4; i++)
            _data.Plays.Add(Hoops.Play(10 + i, "Personal Foul", "Kit Arden personal foul", Hoops.Away, period: 2, clock: "6:00") with { IsPenalty = true });
        var cut = Render();

        Assert.Equal(new[] { "PHI, 2 timeouts left, 4 team fouls this period", "WSH, 3 timeouts left, 0 team fouls this period, in the bonus" },
            cut.FindAll(".gc__fieldstatus [role='img']").Select(s => s.GetAttribute("aria-label")).ToArray());
        Assert.Equal("Bonus", cut.Find(".gc__timeouts--home .gc__bonus").TextContent.Trim());
        Assert.Empty(cut.FindAll(".gc__timeouts--away .gc__bonus"));
    }

    [Fact]
    public void A_play_the_court_does_not_place_marks_its_row_and_leaves_the_court_live()
    {
        NbaGame();
        var cut = Render(reading: "Play by play");

        // The rebound, chosen from the ticker: no shot to pin, so the bar goes on saying Live and the strip stays.
        cut.InvokeAsync(() => cut.FindComponent<GamecastTicker>().Instance.OnPlay.InvokeAsync(3));

        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find(".gc__play[data-seq='3']").GetAttribute("aria-current")));
        Assert.Equal("live", cut.Find(".gc__courtcard .gc__mode").GetAttribute("data-mode"));
        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.Single(cut.FindAll(".gc__fieldstatus"));
    }
}
