using Bunit;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The window's graphics are stamped with the lists behind them (review 2026-12-09 §2.2): a
/// scoreboard pass that moves the title and nothing a graphic draws leaves every graphic and the
/// open play list alone, and an append redraws each of them once. And the title's line (§2.4): the
/// close, the operator's open bets, and the wager key beside Game.
/// </summary>
public partial class GamecastPanelTests
{
    [Fact]
    public void A_scoreboard_pass_redraws_the_title_and_not_the_court_the_flow_or_the_log()
    {
        NbaGame();
        var cut = Render();
        var court = cut.FindComponent<CourtGraphic>();
        var flow = cut.FindComponent<GameFlow>();
        var log = cut.FindComponent<PlayLog>();
        var before = (court.RenderCount, flow.RenderCount, log.RenderCount);

        // The scoreboard pass: the title's score moves, nothing a graphic draws does.
        _data.Header = _data.Header! with { HomeScore = 9 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("9", cut.Find(".gc__scoreline").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(before, (court.RenderCount, flow.RenderCount, log.RenderCount));

        // A play appended: each draws it, once.
        _data.Plays.Add(Hoops.Shot(6, Hoops.Home, true, 20, 10, period: 2, clock: "6:30", home: 5, away: 3, win: 0.6));
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gc__play[data-seq='6']")), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Equal(
            (before.Item1 + 1, before.Item2 + 1, before.Item3 + 1),
            (court.RenderCount, flow.RenderCount, log.RenderCount)), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_scoreboard_pass_redraws_neither_the_field_nor_the_drive_chart()
    {
        TwoDrives();
        var cut = Render();
        var field = cut.FindComponent<FieldGraphic>();
        var chart = cut.FindComponent<DriveChart>();
        var before = (field.RenderCount, chart.RenderCount);

        _data.Header = _data.Header! with { HomeScore = 10 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("10", cut.Find(".gc__scoreline").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(before, (field.RenderCount, chart.RenderCount));

        // A play on the drive in progress: the field and the chart draw it, once each.
        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 11 yards"));
        _data.Drives[1] = FakeGamecastData.Drive(2, 3, 5, current: true, plays: 3, yards: 14);
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gc__play[data-seq='5']")), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Equal((before.Item1 + 1, before.Item2 + 1), (field.RenderCount, chart.RenderCount)),
            TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// An append that only adds after the last play extends what the window holds: the drives'
    /// spans, the indexes and the swings come out as a load would lay them out from the start.
    /// </summary>
    [Fact]
    public void An_append_extended_in_place_reads_as_a_fresh_load_of_the_same_plays()
    {
        TwoDrives();
        var cut = Render();

        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 11 yards", win: 0.4));
        _data.Plays.Add(FakeGamecastData.Play(6, 3, "Punt", win: 0.35));
        _data.Drives.Add(FakeGamecastData.Drive(3, 6, 6, current: true));
        _data.Drives[1] = FakeGamecastData.Drive(2, 3, 5, current: false, plays: 3, yards: 14, result: "Punt");
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-drive='3']")), TimeSpan.FromSeconds(5));

        var appended = cut.FindComponent<DriveChart>().Instance.Drives
            .Select(d => (d.Sequence, d.PlayCount, d.FirstSequence, d.LastSequence)).ToArray();

        var fresh = Render();
        var loaded = fresh.FindComponent<DriveChart>().Instance.Drives
            .Select(d => (d.Sequence, d.PlayCount, d.FirstSequence, d.LastSequence)).ToArray();

        Assert.Equal(loaded, appended);
        Assert.Equal(new[] { (2, 3, (long?)3, (long?)5) }, appended.Where(d => d.Sequence == 2).ToArray());
        Assert.Equal(Seqs(fresh, ".gc__plays .gc__play"), Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public void The_title_says_the_close_and_the_open_bets_with_the_wager_key_beside_game()
    {
        _data.OpenBets = 2;
        var cut = Render();

        Assert.Equal("Closed PHI -3, total 44.5", cut.Find(".ptitle .gc__close").TextContent.Trim());
        Assert.Equal("2 open bets", cut.Find(".ptitle .gc__bets").TextContent.Trim());
        Assert.Single(cut.FindComponents<WagerKey>());

        // A journal notice reads the bets again, and the window's other parts not at all.
        var (titles, rows) = (_data.TitleReads, _data.RowReads);
        _data.OpenBets = 1;
        Signal("journal");
        cut.WaitForAssertion(() => Assert.Equal("1 open bet", cut.Find(".gc__bets").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Equal((titles, rows), (_data.TitleReads, _data.RowReads));

        _data.OpenBets = 0;
        Signal("journal");
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__bets")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void The_title_stays_in_view_with_the_score_the_clock_and_the_line()
    {
        var cut = Render();

        var head = cut.Find(".gc__head");
        Assert.NotNull(head.QuerySelector(".ptitle .gc__scoreline"));
        Assert.NotNull(head.QuerySelector(".gc__clock"));
        Assert.NotNull(head.QuerySelector(".gc__close"));

        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", "GamecastPanel.razor.css"));
        Assert.Matches(@"\.gc__head\s*\{[^}]*position:\s*sticky", css);
    }
}
