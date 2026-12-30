using Bunit;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Desk.Primitives;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast's stage (review 2026-12-13): the field or the court beside one side card whose
/// reading is swapped by a pop-up in its bar — two keyed cards, both enlarging, neither folding. The
/// switch offers only the readings the game has and says what each holds; it opens on the drive
/// chart or the game flow, else the play by play; one reading is drawn at a time, so one not shown
/// costs nothing; the choice survives plays landing; a play pressed on the field or the ticker brings
/// the play by play with its row marked; the operator's bets and both clubs' injury reports are
/// readings of their own, the injuries read only once chosen.
/// </summary>
public partial class GamecastPanelTests
{
    private static string?[] Keys(IRenderedFragment cut)
        => cut.Find(".gc__stage > .gc__pair").Children.Select(c => c.GetAttribute("data-section-key")).ToArray();

    private static AngleSharp.Dom.IElement Card(IRenderedFragment cut, string key)
        => cut.Find($".gc__pair > section[data-section-key='{key}']");

    private static JournalEntry Bet(string market, string outcome, decimal? line, EntryResult result = EntryResult.Pending) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        GameId = BoardRows.GameId,
        Market = market,
        Outcome = outcome,
        LineTaken = line,
        Book = "draftkings",
        PriceTaken = -110,
        Stake = 50,
        Result = result
    };

    private static InjuredPlayer Hurt(int id, string name, string status) => new(id, name, "WR", status, null, DateTimeOffset.UtcNow);

    // ---- The scheme --------------------------------------------------------------------------

    [Fact]
    public void An_nba_game_stages_the_court_beside_the_side_card_and_names_its_readings_for_basketball()
    {
        NbaGame();
        var cut = Render();

        Assert.Equal(new[] { "view", "side" }, Keys(cut));
        Assert.Contains("gc__courtcard", Card(cut, "view").ClassList);
        Assert.Equal("Shot chart", Card(cut, "view").QuerySelector(".wgroup__bar > .wgroup__title")!.TextContent.Trim());

        // The game flow where the drive chart is, first and the default; nothing of football's, and no
        // injuries: the NBA's report is not read (EspnStatsAdapter.InjuryLeagues).
        var offered = Offered(cut);
        Assert.Equal("Game flow", offered[0]);
        Assert.Contains("Play by play", offered);
        Assert.DoesNotContain("Drive chart", offered);
        Assert.DoesNotContain("Injuries", offered);
        Assert.Equal("Game flow", cut.Find(".gc__switch .popup__label").TextContent.Trim());
        Assert.Equal("Largest lead PHI 2", Details(cut)["Game flow"]);
    }

    [Fact]
    public void The_keys_are_the_ones_the_spec_records()
    {
        var keys = new[]
        {
            GamecastPanel.Sections.View, GamecastPanel.Sections.Side,
            GamecastPanel.Sections.Drives, GamecastPanel.Sections.Stats, GamecastPanel.Sections.Plays,
            GamecastPanel.Sections.Bets, GamecastPanel.Sections.Injuries, GamecastPanel.Sections.Box
        };
        Assert.Equal(new[] { "view", "side", "drives", "stats", "plays", "bets", "injuries", "box" }, keys);

        var spec = File.ReadAllText(Path.Combine(Repo.Root(), "docs", "work", "specs", "2026-12-08-nba-gamecast-research.md"));
        foreach (var key in keys)
            Assert.Contains($"`{key}`", spec);
    }

    [Fact]
    public void The_two_cards_enlarge_and_neither_folds()
    {
        TwoDrives();
        var cut = Render("gc-1");

        foreach (var key in new[] { "view", "side" })
        {
            Assert.NotNull(Card(cut, key).QuerySelector(".wgroup__bar > button.wgroup__enlarge"));
            Assert.Null(Card(cut, key).QuerySelector("button.wgroup__disclose"));
            Assert.False(Card(cut, key).HasAttribute("data-collapsed"));
        }

        // The side card is a header over cards (Cards), so a reading's own cards are never a box in a box.
        Assert.Contains("wsection--cards", Card(cut, "side").ClassList);
        Assert.Empty(Card(cut, "side").QuerySelectorAll(".wgroup .wgroup"));
    }

    [Fact]
    public void The_newest_play_is_the_scoreboard_s_second_band_rather_than_a_card_of_its_own()
    {
        TwoDrives();
        var cut = Render();

        var ticker = cut.Find(".gc__head .gc__board > .gc__boardticker > .gc__ticker");
        Assert.DoesNotContain("wgroup", ticker.ClassList);
        Assert.NotNull(ticker.QuerySelector(".gc__ticker-lead"));
        Assert.Single(cut.FindAll(".gc__ticker-lead"));
        Assert.Null(Card(cut, "view").QuerySelector(".gc__ticker-lead"));

        // Two bands: the score and the ticker; the features left the head for the side card's switch.
        Assert.Equal(2, cut.Find(".gc__head .gc__board").Children.Length);
        Assert.Empty(cut.FindAll(".gc__boardbar, .gc__picker"));
    }

    // ---- The switch ----------------------------------------------------------------------------

    [Fact]
    public void The_switch_offers_only_the_readings_the_game_has()
    {
        TwoDrives();
        var cut = Render();

        // No bets on the game and no box score held: neither is offered empty.
        // Placing a wager is a reading of its own for an operator, beside the gamecast.
        Assert.Equal(new[] { "Drive chart", "Stats", "Play by play", "Place wager", "Injuries" }, Offered(cut));
        Assert.Equal("Show, Drive chart", cut.Find(".gc__switch .popup__key").GetAttribute("aria-label"));
    }

    [Fact]
    public void A_game_not_started_has_one_reading_said_rather_than_offered()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Scheduled) with { AwayLinescore = [], HomeLinescore = [] };
        _data.InjuriesServed = false;
        var cut = Render();

        // No field, no drive chart, no figures: the play by play, the whole stage, saying why it is
        // empty; the only other reading is the operator's wager form, which a game not started takes too.
        Assert.Equal(new[] { "side" }, Keys(cut));
        Assert.Contains("gc__pair--alone", cut.Find(".gc__pair").ClassList);
        Assert.Equal(new[] { "Play by play", "Place wager" }, Offered(cut));
        Assert.Equal("plays", Reading(cut));
        Assert.Contains("Plays appear once the game kicks off.", Card(cut, "side").TextContent);
    }

    [Fact]
    public void The_side_card_opens_on_the_drive_chart_while_there_is_one_else_the_play_by_play()
    {
        TwoDrives();
        Assert.Equal("drives", Reading(Render()));

        _data.Drives.Clear();
        var cut = Render();
        Assert.Equal("plays", Reading(cut));
        Assert.Equal("Play by play", Card(cut, "side").QuerySelector(".wgroup__bar > .wgroup__title")!.TextContent.Trim());
    }

    [Fact]
    public void Swapping_the_reading_draws_that_reading_and_no_other()
    {
        TwoDrives();
        _data.Box = LeadersBox();
        _data.Injuries = new GameInjuries([Hurt(21, "A.J. Brown", "Questionable")], []);
        var cut = Render();

        void Only(string reading, string key, Func<bool> drawn)
        {
            Read(cut, reading);
            Assert.Equal(key, Reading(cut));
            Assert.Equal(reading, Card(cut, "side").QuerySelector(".wgroup__bar > .wgroup__title")!.TextContent.Trim());
            cut.WaitForAssertion(() => Assert.True(drawn(), reading));

            Assert.Equal(key == "drives", cut.FindComponents<DriveChart>().Count == 1);
            Assert.Equal(key == "stats", cut.FindComponents<TeamComparison>().Count == 1);
            Assert.Equal(key == "plays", cut.FindComponents<GamecastPlayGroups>().Count == 1);
            Assert.Equal(key == "injuries", cut.FindComponents<GamecastInjuries>().Count == 1);
            Assert.Equal(key == "box", cut.FindAll(".gc__box").Count == 1);

            // The field stays beside whichever reading is shown.
            Assert.Single(cut.FindComponents<FieldGraphic>());
        }

        Only("Stats", "stats", () => cut.FindComponents<GameLeaders>().Count == 1);
        Only("Play by play", "plays", () => cut.FindComponents<PlayLog>().Count > 0);
        Only("Injuries", "injuries", () => cut.FindComponents<InjuryList>().Count == 2);
        Only("Box score", "box", () => cut.FindComponents<BoxScoreSide>().Count == 2);
        Only("Drive chart", "drives", () => true);
    }

    /// <summary>
    /// What a folded card used to say in its bar, each reading now says in the switch's list, so the
    /// operator sees what each holds before choosing it.
    /// </summary>
    [Fact]
    public void The_switch_says_what_each_reading_holds_in_one_line()
    {
        TwoDrives();
        var cut = Render();

        var details = Details(cut);
        Assert.Equal("2 drives · PHI 1 score, WSH 0", details["Drive chart"]);
        Assert.Equal("PHI 7 · WSH 3", details["Stats"]);
        Assert.Equal("4 plays · last: pass", details["Play by play"]);
        Assert.Null(details["Injuries"]);
    }

    [Fact]
    public void An_nba_game_s_flow_line_is_the_largest_lead()
    {
        Assert.Equal("Largest lead PHI 2", GamecastPanel.LargestLead(
            [Hoops.Shot(1, Hoops.Away, true, 11, 14, away: 2), Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, home: 3, away: 2)],
            "PHI", "WSH"));
        Assert.Null(GamecastPanel.LargestLead([], "PHI", "WSH"));
    }

    [Fact]
    public void A_reading_not_shown_draws_nothing_and_a_play_landing_redraws_none_of_it()
    {
        TwoDrives();
        var cut = Render();
        Assert.Equal("drives", Reading(cut));
        Assert.Empty(cut.FindComponents<PlayLog>());
        Assert.Empty(cut.FindComponents<GamecastPlayGroups>());

        // A play lands: the switch's line for the play by play moves, and still no log is drawn.
        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 12 yards"));
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.Equal("5 plays · last: pass", Details(cut)["Play by play"]), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindComponents<PlayLog>());
        Assert.Equal("drives", Reading(cut));
    }

    [Fact]
    public void The_choice_survives_a_play_landing_a_scoreboard_pass_and_a_redraw()
    {
        TwoDrives();
        var cut = Render(reading: "Stats");

        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 12 yards"));
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.Equal("5 plays · last: pass", Details(cut)["Play by play"]), TimeSpan.FromSeconds(5));
        Assert.Equal("stats", Reading(cut));

        _data.Header = _data.Header! with { HomeScore = 10 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("10", cut.Find(".gc__scoreline").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal("stats", Reading(cut));

        cut.Render();
        Assert.Equal("stats", Reading(cut));
        Assert.Single(cut.FindComponents<TeamComparison>());
    }

    [Fact]
    public async Task A_play_pressed_on_the_field_swaps_to_the_play_by_play_and_marks_its_row()
    {
        TwoDrives();
        var cut = Render("gc-1", "Stats");
        Assert.Empty(cut.FindComponents<PlayLog>());

        await cut.InvokeAsync(() => cut.FindComponent<FieldGraphic>().Instance.OnPlay.InvokeAsync(3));

        cut.WaitForAssertion(() => Assert.Equal("plays", Reading(cut)), TimeSpan.FromSeconds(5));
        var row = cut.Find(".gc__play--chosen");
        Assert.Equal("3", row.GetAttribute("data-seq"));
        Assert.Equal("Play by play", cut.Find(".gc__switch .popup__label").TextContent.Trim());

        // On the Plays tab, whichever tab the play by play was last left on.
        Assert.Equal("true", cut.FindAll("[role='tab']").Single(t => t.TextContent.Trim() == "Plays").GetAttribute("aria-selected"));
    }

    // ---- Width ---------------------------------------------------------------------------------

    /// <summary>
    /// The stage's two columns are the stage's to decide, from its own width: the gamecast the larger
    /// share, the side card never under 26rem, and side by side the side card as tall as the field's
    /// and scrolling inside itself. Below that, one above the other.
    /// </summary>
    [Fact]
    public void The_stage_pairs_the_cards_from_its_own_width_and_the_side_card_scrolls_inside_itself()
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", "GamecastPanel.razor.css"));

        Assert.Matches(@"\.gc__stage\s*\{[^}]*container-name:\s*gcstage", css);
        Assert.Contains("@container gcstage (min-width: 64rem)", css);
        Assert.Contains("grid-template-columns: minmax(0, 3fr) minmax(26rem, 2fr);", css);
        Assert.Matches(@"\.gc__sidecard:not\(\[data-enlarged\]\)\s*\{[^}]*height:\s*0;[^}]*min-height:\s*100%", css);
        Assert.Matches(@"\.gc__sidecard:not\(\[data-enlarged\]\) > \.wsection__cards\s*\{[^}]*overflow-y:\s*auto", css);
    }

    // ---- Enlarged ------------------------------------------------------------------------------

    [Fact]
    public void The_field_enlarged_is_the_window_s_one_card_and_escape_puts_the_side_card_back()
    {
        TwoDrives();
        var cut = Render("gc-1");

        Card(cut, "view").QuerySelector("button.wgroup__enlarge")!.Click();

        Assert.True(Card(cut, "view").HasAttribute("data-enlarged"));
        Assert.True(Card(cut, "side").HasAttribute("hidden"));

        // The field is still drawn in it, and the newest play stays over it in the scoreboard.
        Assert.Single(cut.FindComponents<FieldGraphic>());
        Assert.NotNull(cut.Find(".gc__head .gc__ticker-lead"));

        Card(cut, "view").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        Assert.False(Card(cut, "view").HasAttribute("data-enlarged"));
        Assert.False(Card(cut, "side").HasAttribute("hidden"));
    }

    [Fact]
    public void Enlarged_the_broadcast_field_stands_back_on_the_whole_field_and_comes_close_again_in_its_card()
    {
        TwoDrives();
        var cut = Render("gc-1");
        string Camera() => cut.Find(".fieldgraphic__stage").GetAttribute("style") ?? string.Empty;
        var inCard = Camera();

        Card(cut, "view").QuerySelector("button.wgroup__enlarge")!.Click();
        cut.WaitForAssertion(() => Assert.StartsWith("--cam-pan: 0%; --cam-zoom: 1", Camera()));
        Assert.DoesNotContain("--cam-zoom: 1.", Camera());

        Card(cut, "view").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.WaitForAssertion(() => Assert.Equal(inCard, Camera()));
    }

    [Fact]
    public void The_side_card_enlarged_takes_the_window_keeps_its_switch_and_the_chart_is_told_it_has_the_room()
    {
        TwoDrives();
        var cut = Render("gc-1", "Play by play");

        Card(cut, "side").QuerySelector("button.wgroup__enlarge")!.Click();

        Assert.True(Card(cut, "side").HasAttribute("data-enlarged"));
        Assert.True(Card(cut, "view").HasAttribute("hidden"));
        Assert.NotEmpty(cut.FindComponents<PlayLog>());

        // Enlarged, the reading can still be swapped, and stays enlarged.
        Read(cut, "Stats");
        Assert.True(Card(cut, "side").HasAttribute("data-enlarged"));
        Assert.Single(cut.FindComponents<TeamComparison>());

        // The sheet grows the chart and the pictures from the card's own enlarged state.
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", "GamecastPanel.razor.css"));
        Assert.Contains(".gc__sidecard[data-enlarged] .gc__chart", css);
        Assert.Contains(".gc__viewcard[data-enlarged] .fieldgraphic", css);
        Assert.Contains(".gc__viewcard[data-enlarged] .court", css);
        Assert.Contains(".gc__pair ::deep > .wsection[data-enlarged]", css);
    }

    [Fact]
    public async Task A_play_pressed_on_the_enlarged_field_swaps_the_reading_behind_it_and_leaves_the_field_enlarged()
    {
        TwoDrives();
        var cut = Render("gc-1");
        Card(cut, "view").QuerySelector("button.wgroup__enlarge")!.Click();

        await cut.InvokeAsync(() => cut.FindComponent<FieldGraphic>().Instance.OnPlay.InvokeAsync(3));

        cut.WaitForAssertion(() => Assert.Equal("plays", Reading(cut)), TimeSpan.FromSeconds(5));
        Assert.True(Card(cut, "view").HasAttribute("data-enlarged"));
        Assert.True(Card(cut, "side").HasAttribute("hidden"));
    }

    /// <summary>
    /// The review's fault (2026-12-11): enlarging a card set aside the score head and the hidden
    /// announcer with everything else beside the stage, so the operator lost the score and a screen
    /// reader stopped hearing plays. The head is marked to stay and the announcer is a live region,
    /// both of which the Desk's rule spares; the pictures are sized under the head, never to nothing.
    /// The head is two bands since the feature buttons left it (review 2026-12-13), some 3rem shorter.
    /// </summary>
    [Fact]
    public void Enlarged_the_score_head_and_the_play_announcer_stay_and_the_pictures_fit_under_the_head()
    {
        TwoDrives();
        var cut = Render("gc-1");
        Card(cut, "view").QuerySelector("button.wgroup__enlarge")!.Click();
        Assert.True(Card(cut, "view").HasAttribute("data-enlarged"));

        var head = cut.Find(".gc__head");
        Assert.True(head.HasAttribute("data-section-stay"));
        Assert.Null(head.Closest(".wsection"));
        Assert.Equal("status", cut.Find("p.gc__announce").GetAttribute("role"));

        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", "GamecastPanel.razor.css"));
        Assert.Contains("min-height: max(16rem, calc(100cqh - 16rem))", css);
        Assert.Contains("calc(max(100cqh - 27rem, 16rem) * 2.5)", css);
        Assert.Contains("calc(max(100cqh - 27rem, 16rem) * 2)", css);
        Assert.Contains("calc(max(100cqh - 25rem, 16rem) * 1.8)", css);

        // Under 40rem of window the score band's lines go under the score: 4rem more off each.
        Assert.Contains("min-height: max(16rem, calc(100cqh - 20rem))", css);
        Assert.Contains("calc(max(100cqh - 31rem, 16rem) * 2.5)", css);
        Assert.Contains("calc(max(100cqh - 31rem, 16rem) * 2)", css);
        Assert.Contains("calc(max(100cqh - 29rem, 16rem) * 1.8)", css);
        Assert.DoesNotContain("calc((100cqh", css);
    }

    // ---- Bets ----------------------------------------------------------------------------------

    [Fact]
    public void The_bets_reading_lists_the_operator_s_bets_on_the_game_with_where_each_stands_now()
    {
        _data.Bets.AddRange([
            Bet(Markets.Spread, "Philadelphia Eagles", -3.5m),
            Bet(Markets.Total, "Over", 44.5m)
        ]);
        var cut = Render();

        // Offered, saying in the list what is riding and where the first stands.
        Assert.Contains("Your bets", Offered(cut));
        Assert.Equal("2 open · PHI -3.5 covering", Details(cut)["Your bets"]);
        Assert.Equal("2 open bets", cut.Find(".ptitle .gc__bets").TextContent.Trim());

        // A row a bet, as the Game window's; each open one says where it stands against the score now.
        Read(cut, "Your bets");
        var card = cut.Find(".gc__sidecard .gc__betscard");
        var standings = card.QuerySelectorAll(".gamebets__standing").Select(t => t.TextContent.Trim()).ToArray();
        Assert.Equal(new[] { "covering", "10 of 44.5" }, standings);

        // The Journal is a press away, in the card's footer.
        Assert.Contains("Journal", card.QuerySelector(".wgroup__foot")!.TextContent);
    }

    [Fact]
    public void An_operator_with_no_bets_on_the_game_is_offered_no_bets_reading()
    {
        var cut = Render();

        Assert.DoesNotContain("Your bets", Offered(cut));
        Assert.Empty(cut.FindAll(".gamebets"));
        Assert.Empty(cut.FindAll(".gc__bets"));
    }

    [Fact]
    public void Where_a_bet_stands_is_the_journal_s_own_grading_asked_early_and_a_total_is_not_guessed()
    {
        var game = GamecastPanel.AsGame(FakeGamecastData.Live());

        Assert.Equal("covering", BetStanding.Of(Bet(Markets.Spread, "Philadelphia Eagles", -3.5m), game)!.Words);
        Assert.Equal("not covering", BetStanding.Of(Bet(Markets.Spread, "Philadelphia Eagles", -4.5m), game)!.Words);
        Assert.Equal("on the number", BetStanding.Of(Bet(Markets.Spread, "Philadelphia Eagles", -4m), game)!.Words);
        Assert.Equal("behind", BetStanding.Of(Bet(Markets.Moneyline, "Washington Commanders", null), game)!.Words);
        Assert.Equal("10 of 44.5", BetStanding.Of(Bet(Markets.Total, "Under", 44.5m), game)!.Words);
        Assert.Equal("past 9.5", BetStanding.Of(Bet(Markets.Total, "Over", 9.5m), game)!.Words);
        Assert.Equal(DeskState.Negative, BetStanding.Of(Bet(Markets.Total, "Under", 9.5m), game)!.State);

        // Settled, or a game not on: nothing to say.
        Assert.Null(BetStanding.Of(Bet(Markets.Spread, "Philadelphia Eagles", -3.5m, EntryResult.Win), game));
        Assert.Null(BetStanding.Of(Bet(Markets.Spread, "Philadelphia Eagles", -3.5m),
            GamecastPanel.AsGame(FakeGamecastData.Live(status: GameStatus.Final))));
    }

    // ---- Injuries ------------------------------------------------------------------------------

    [Fact]
    public void The_injuries_are_read_only_once_chosen_and_not_again_for_a_play()
    {
        _data.Injuries = new GameInjuries(
            [Hurt(21, "A.J. Brown", "Questionable")],
            [Hurt(31, "Terry McLaurin", "Out"), Hurt(32, "Zach Ertz", "Doubtful")]);
        var cut = Render();

        Assert.Contains("Injuries", Offered(cut));
        Assert.Empty(cut.FindComponents<GamecastInjuries>());
        Assert.Equal(0, _data.InjuryReads);

        Read(cut, "Injuries");
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindComponents<InjuryList>().Count));
        Assert.Equal(1, _data.InjuryReads);

        // Both sides, away first, each named and each the Team window's own list.
        var sides = cut.FindAll(".gc__sidecard .gc__injuryside");
        Assert.Equal(2, sides.Count);
        Assert.Equal("Philadelphia Eagles", sides[0].QuerySelector("h4")!.TextContent.Trim());
        Assert.Contains("A.J. Brown", sides[0].TextContent);
        Assert.Contains("Terry McLaurin", sides[1].TextContent);

        // A play landing reads the report again no more than it redraws it.
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.True(_data.RowReads > 1), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _data.InjuryReads);

        // Swapped away, nothing is read, and the switch counts each side from what was read.
        Read(cut, "Play by play");
        Assert.Empty(cut.FindComponents<GamecastInjuries>());
        Assert.Equal(1, _data.InjuryReads);
        Assert.Equal("PHI 1 · WSH 2", Details(cut)["Injuries"]);
    }

    [Fact]
    public void An_injury_read_that_fails_says_so_once_and_is_asked_again_only_when_chosen_again()
    {
        _data.InjuriesError = new InvalidOperationException("the database is away");
        var cut = Render();

        Read(cut, "Injuries");
        cut.WaitForAssertion(() => Assert.Contains("did not load", cut.Find(".gc__injuries").TextContent));

        // No tables, so no club said to have nobody hurt, and no count on the switch.
        Assert.Empty(cut.FindComponents<InjuryList>());
        Assert.Null(Details(cut)["Injuries"]);

        // Plays landing re-render the window; the failed read is not asked again for them.
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.True(_data.RowReads > 1), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _data.InjuryReads);

        // Chosen again, it is asked again, and a read that lands then is shown.
        _data.InjuriesError = null;
        _data.Injuries = new GameInjuries([Hurt(21, "A.J. Brown", "Questionable")], []);
        Read(cut, "Play by play");
        Read(cut, "Injuries");

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindComponents<InjuryList>().Count));
        Assert.Equal(2, _data.InjuryReads);
    }

    [Fact]
    public void A_reader_not_served_the_injury_report_is_offered_no_injuries()
    {
        _data.InjuriesServed = false;
        var cut = Render();

        Assert.DoesNotContain("Injuries", Offered(cut));
    }
}

/// <summary>
/// A visitor's Gamecast (ADR 0018): the journal is the operator's own, so a visitor's window offers
/// no bets reading and never reads it. A class of its own, since the desk's access is fixed before the
/// first render and the Gamecast's bench resolves services as it is built.
/// </summary>
public class GamecastVisitorSectionsTests : DeskTestContext
{
    private readonly FakeGamecastData _data = new();

    private sealed class Visitor : XLines.Desk.IDeskAccess
    {
        public bool CanOperate => false;
    }

    public GamecastVisitorSectionsTests()
    {
        Services.AddSingleton<XLines.Desk.IDeskAccess>(new Visitor());
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());
        Services.AddSingleton(TimeProvider.System);
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void A_visitor_s_gamecast_offers_no_bets_and_reads_no_journal()
    {
        _data.OpenBets = 2;
        var cut = RenderComponent<GamecastPanelTests.Bench>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gc__stage .gc__sidecard")));

        cut.Find(".gc__switch .popup__key").Click();
        var offered = cut.FindAll(".gc__switch [role='menuitemradio'] .menu__label").Select(l => l.TextContent.Trim()).ToArray();
        Assert.NotEmpty(offered);
        Assert.DoesNotContain("Your bets", offered);
        Assert.Empty(cut.FindAll(".gamebets"));
        Assert.Empty(cut.FindAll(".gc__bets"));
        Assert.Equal(0, _data.BetReads);
    }
}
