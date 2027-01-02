using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Game window is a flow of cards (user mock-up, Nov 22): the matchup one card, its teams
/// divided and its date a footnote at its foot with Gamecast and Place wager inside it; the score
/// by period, head to head and your bets each a card of their own; the tabs the row beneath, their
/// cards flowing again. Nothing is framed twice, and no card is stretched across a wide window.
/// </summary>
public class GameWindowCardsTests : DeskTestContext
{
    private readonly FakeGameWindowData _data = new();

    public GameWindowCardsTests() => Services.AddSingleton<IGameWindowData>(_data);

    private IRenderedComponent<GamePanel> Render()
    {
        var cut = RenderComponent<GamePanel>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ptitle")), Settle);
        return cut;
    }

    private static Game Final()
    {
        var game = BoardRows.Game();
        game.Status = GameStatus.Final;
        game.AwayScore = 46;
        game.HomeScore = 40;
        game.Linescore = """{"home":[7,10,13,10],"away":[14,3,22,7]}""";
        return game;
    }

    private static JournalEntry Bet(EntryResult result, decimal stake)
        => new() { Result = result, Stake = stake, Outcome = BoardRows.Home, Market = Markets.Moneyline, Book = "draftkings" };

    [Fact]
    public void The_window_is_a_card_flow()
    {
        var cut = Render();

        var flow = cut.Find(".wflow.gamewin");

        // The matchup leads the flow, and the lines are a card of it beside head to head, not a
        // card behind a tab: with nothing wide to show, nothing spans the row and there are no tabs.
        var cards = flow.Children.ToList();
        Assert.Contains("gamecard", cards[0].ClassName);
        Assert.Contains(cards, c => c.ClassList.Contains("gamelines"));
        Assert.DoesNotContain(cards, c => c.ClassList.Contains("wsection--span"));
        Assert.Empty(cut.FindAll("[role=tab]"));
    }

    [Fact]
    public void The_matchup_is_one_card_with_the_date_and_the_keys_at_its_foot()
    {
        var live = BoardRows.Game();
        live.Status = GameStatus.Live;
        _data.Row = BoardRows.Row() with { Game = live };

        var cut = Render();

        var group = cut.Find(".gamecard > .wgroup");
        var title = group.Children.FirstOrDefault(c => c.ClassList.Contains("ptitle"));
        Assert.NotNull(title);

        // Both clubs in the card's heading, in the scoreboard whose second row carries the divider.
        Assert.Equal(2, title!.QuerySelectorAll(".ptitle__name .scoreboard__row").Length);

        // The keys are inside the card, on the foot row beside the date line, not loose in the window.
        var foot = title.QuerySelector(".ptitle__meta");
        Assert.NotNull(foot);
        Assert.NotNull(foot!.QuerySelector(".ptitle__text"));
        Assert.Contains(foot.QuerySelectorAll(".ptitle__keys button"), b => b.TextContent.Trim() == "Gamecast");
    }

    [Fact]
    public void A_scheduled_game_s_foot_says_when_and_which_season()
    {
        var cut = Render();

        var foot = cut.Find(".gamecard .ptitle__meta .ptitle__text").TextContent;
        Assert.Contains("season", foot);
    }

    [Fact]
    public void The_score_by_period_is_a_card_of_its_own_with_no_second_frame()
    {
        _data.Row = BoardRows.Row() with { Game = Final() };

        var cut = Render();

        var card = cut.Find(".gamewin > .gamescore > .wgroup");
        var score = card.Children.FirstOrDefault(c => c.ClassList.Contains("linescore"));
        Assert.NotNull(score);
        Assert.Contains("linescore--inset", score!.ClassName);
        Assert.Equal(2, score.QuerySelectorAll("tbody tr").Length);
    }

    [Fact]
    public void A_game_with_no_line_score_draws_no_empty_card()
    {
        var cut = Render();

        Assert.Empty(cut.FindAll(".gamescore"));
    }

    /// <summary>
    /// Head to head folds as every card does — its title is the disclosure in the card's bar — and
    /// starts folded, the record being the answer most of the time.
    /// </summary>
    [Fact]
    public void Head_to_head_is_a_card_that_starts_folded_with_its_title_as_the_disclosure()
    {
        var cut = Render();

        var toggle = cut.Find(".gamewin > section.gameh2h > .wgroup > .wgroup__bar > h3.wgroup__title > button.wgroup__disclose");
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        Assert.Empty(cut.FindAll(".gameh2h__region"));
    }

    [Fact]
    public void Your_bets_are_a_card_named_in_its_bar_with_a_row_per_bet()
    {
        _data.Detail = GameWindowDetail.Empty with { Bets = [Bet(EntryResult.Pending, 110), Bet(EntryResult.Win, 50)] };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gamebets")));
        var card = cut.Find(".gamewin > section.gamebets");
        var heading = card.QuerySelector(".wgroup > .wgroup__bar > h3.wgroup__title");
        Assert.NotNull(heading);
        Assert.Equal("Your bets on this game", heading!.TextContent.Trim());
        Assert.Equal(heading.Id, card.GetAttribute("aria-labelledby"));
        Assert.Contains("Journal", card.QuerySelector(".wgroup__bar > .wgroup__keys")!.TextContent);
        Assert.Equal(2, card.QuerySelectorAll(".wgroup > .wgroup__row.gamebets__row").Length);
    }

    [Fact]
    public void Three_bets_fold_into_one_row_of_the_card()
    {
        _data.Detail = GameWindowDetail.Empty with
        {
            Bets = [Bet(EntryResult.Pending, 110), Bet(EntryResult.Pending, 125), Bet(EntryResult.Win, 50)]
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gamebets")));
        Assert.Single(cut.FindAll(".gamebets .wgroup > .wgroup__row.gamebets__fold"));
    }

    [Fact]
    public void The_lines_are_a_card_of_the_overview_named_in_its_bar()
    {
        var cut = Render();

        var lines = cut.Find(".gamewin > section.gamelines.gamewin__pair");
        var group = lines.Children.FirstOrDefault(c => c.ClassList.Contains("wgroup"));
        Assert.NotNull(group);
        var heading = group!.QuerySelector(".wgroup__bar > h3.wgroup__title");
        Assert.Equal("Lines", heading!.TextContent.Trim());
        Assert.Equal(heading.Id, lines.GetAttribute("aria-labelledby"));
        Assert.NotNull(group.QuerySelector(":scope > .wgroup__tail > .wgroup__foot"));
    }

    [Fact]
    public void A_live_game_s_lines_card_is_named_top_bets()
    {
        var live = BoardRows.Game();
        live.Status = GameStatus.Live;
        _data.Row = BoardRows.Row() with { Game = live };

        var cut = Render();

        Assert.Equal("Top bets", cut.Find(".gamelines .wgroup__title").TextContent.Trim());
    }

    /// <summary>A live game with only its close has nothing open to bet, so its card names the lines.</summary>
    [Fact]
    public void A_live_game_showing_its_close_has_lines_not_top_bets()
    {
        var live = BoardRows.Game();
        live.Status = GameStatus.Live;
        _data.Row = BoardRows.Row(closing: true) with { Game = live };

        Assert.Equal("Lines", Render().Find(".gamelines .wgroup__title").TextContent.Trim());
    }

    [Fact]
    public void A_game_no_longer_held_says_so_rather_than_loading_for_good()
    {
        _data.Row = null;

        var cut = RenderComponent<GamePanel>(p => p.Add(g => g.GameId, BoardRows.GameId));

        cut.WaitForAssertion(() => Assert.Contains("This game is not on the desk.", cut.Markup), Settle);
    }

    /// <summary>A missing box score says what would fill it, by whether ESPN is on.</summary>
    [Theory]
    [InlineData(true, "a range pull over this date fills them.")]
    [InlineData(false, "Box scores need ESPN, which is off; Ops says how to turn it on.")]
    public void A_final_without_a_box_score_says_what_would_fill_it(bool espn, string expected)
    {
        Services.Configure<XLines.Ingestion.Configuration.IngestionOptions>(o => o.Espn.Enabled = espn);
        _data.Row = BoardRows.Row(closing: true) with { Game = Final() };

        Assert.Contains(expected, Render().Markup);
    }

    /// <summary>A visitor can neither pull nor turn ESPN on, so is told neither.</summary>
    [Fact]
    public void A_visitor_is_told_only_that_no_box_score_is_held()
    {
        Services.AddSingleton<XLines.Desk.IDeskAccess>(new Visitor());
        _data.Row = BoardRows.Row(closing: true) with { Game = Final() };

        var markup = Render().Markup;
        Assert.Contains("No box score is held for this game", markup);
        Assert.DoesNotContain("ESPN", markup);
    }

    private sealed class Visitor : XLines.Desk.IDeskAccess
    {
        public bool CanOperate => false;
    }

    /// <summary>A side's number and its price are one unbreakable reading, apart from the side's name.</summary>
    [Fact]
    public void A_side_s_number_and_price_stay_together()
    {
        var cut = Render();

        var nums = cut.FindAll(".gamelines__price > .gamelines__num");
        Assert.NotEmpty(nums);
        Assert.All(nums, n => Assert.Null(n.QuerySelector(".gamelines__side")));

        var css = Support.Sheets.App;
        Assert.Matches(@"\.gamelines__num \{[^}]*white-space: nowrap", css);
        Assert.Matches(@"@container wflow \(min-width: 856px\) \{\s*\.gamewin > \.gamewin__pair \{ grid-column: span 2; \}", css);
    }

    [Fact]
    public void Team_data_is_a_card_of_the_overview_with_a_row_per_side()
    {
        var recent = new[] { new TeamRecentGame(90, DateTimeOffset.UtcNow.AddDays(-7), "Denver Broncos", true, 24, 17, GameStatus.Final) };
        _data.Detail = GameWindowDetail.Empty with
        {
            HomeTeam = new TeamForm(new Team { Name = BoardRows.Home, Abbrev = "KC" }, recent, []),
            AwayTeam = new TeamForm(new Team { Name = BoardRows.Away, Abbrev = "BUF" }, recent, [])
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gameteams")));
        var card = cut.Find(".gamewin > section.gameteams");
        var heading = card.QuerySelector(".wgroup > .wgroup__bar > h3.wgroup__title");
        Assert.Equal("Team data", heading!.TextContent.Trim());
        Assert.Equal(heading.Id, card.GetAttribute("aria-labelledby"));
        var rows = card.QuerySelectorAll(".wgroup > .wgroup__row.gameteams__row");
        Assert.Equal(2, rows.Length);
        Assert.Contains(BoardRows.Away, rows[0].TextContent);
        Assert.Contains(BoardRows.Home, rows[1].TextContent);
    }

    [Fact]
    public void The_season_switch_sits_in_the_team_data_card_s_bar()
    {
        var recent = new[] { new TeamRecentGame(90, DateTimeOffset.UtcNow.AddDays(-7), "Denver Broncos", true, 24, 17, GameStatus.Final) };
        _data.Detail = GameWindowDetail.Empty with
        {
            Seasons = [2025, 2026],
            SeasonYear = 2026,
            HomeTeam = new TeamForm(new Team { Name = BoardRows.Home, Abbrev = "KC" }, recent, []),
            AwayTeam = new TeamForm(new Team { Name = BoardRows.Away, Abbrev = "BUF" }, recent, [])
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gameteams")));
        Assert.NotNull(cut.Find(".gameteams .wgroup__bar > .wgroup__keys").QuerySelector("[role=radiogroup]"));
    }

    [Fact]
    public void The_players_are_a_capped_block_with_a_column_per_side()
    {
        _data.Detail = GameWindowDetail.Empty with
        {
            Matchup = new MatchupForm(BoardRows.Game(), [Player(2, "Patrick Mahomes", true)], [Player(1, "Josh Allen", false)], 2)
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gameroster")));
        // A header over the sides' own cards, not a card around them (FormGroup Cards), spanning the row.
        var block = cut.Find(".gamewin > section.wsection.wsection--span.wsection--cards.gameroster.gameroster__block");
        Assert.Equal("Players", block.QuerySelector(":scope > .wgroup__bar .wgroup__title")!.TextContent.Trim());
        Assert.Empty(block.QuerySelectorAll(":scope > .wgroup"));

        var sides = block.QuerySelectorAll(".wsection__cards > .gameroster__cols > .gameroster__side");
        Assert.Equal(2, sides.Length);
        Assert.Contains("Josh Allen", sides[0].TextContent);
        Assert.Contains("Patrick Mahomes", sides[1].TextContent);
        Assert.NotEmpty(sides[0].QuerySelectorAll(":scope > .psection"));

        // No tabs: a game has one wide reading, and the overview holds the rest.
        Assert.Empty(cut.FindAll("[role=tab]"));

        var css = Support.Sheets.App;
        // At the flow's leading edge, as the cards above it are, not centred away from them.
        Assert.Matches(@"\.gameroster__block \{[^}]*max-width: 1100px;[^}]*margin-inline: 0;", css);
        Assert.Matches(@"@container wflow \(min-width: 1320px\) \{[^}]*\}\s*\.gameroster__cols \{ grid-template-columns: repeat\(2, minmax\(0, 1fr\)\); \}", css);
    }

    /// <summary>
    /// Every stat card names its club with its crest, the home column's as well as the away's: a
    /// Game window once showed "[crest] Denver Broncos · Passing" over a gap before "Pittsburgh
    /// Steelers · Passing". Each card's header carries a crest for its own club, at the card size.
    /// </summary>
    [Fact]
    public void Both_columns_stat_cards_draw_their_own_club_s_crest()
    {
        var game = BoardRows.Game();
        _data.Detail = GameWindowDetail.Empty with
        {
            Matchup = new MatchupForm(game,
                [Player(2, "Patrick Mahomes", true), Player(3, "Travis Kelce", true)],
                [Player(1, "Josh Allen", false)], 2)
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gameroster__side")));
        foreach (var (side, club) in new[] { ("away", "buf"), ("home", "kc") })
        {
            var heads = cut.FindAll($".gameroster__side[data-side={side}] > .psection > .psection__head .panel-h");
            Assert.NotEmpty(heads);
            Assert.All(heads, head =>
            {
                var mark = head.QuerySelector("span.teammark.teammark--crest.teammark--lg");
                Assert.NotNull(mark);
                Assert.Contains($"/nfl/500-dark/{club}.png", mark!.QuerySelector("img.teammark__img--dark")!.GetAttribute("src"));
            });
        }
    }

    /// <summary>A club with no crest still draws its mark in a stat card: the colour disc, not a gap.</summary>
    [Fact]
    public void A_stat_card_for_a_club_with_no_crest_draws_its_disc()
    {
        var game = BoardRows.Game();
        game.Sport = new Sport { Key = "mlb", Name = "MLB" };
        game.HomeTeam = new Team { Name = "Arizona Diamondbacks", Abbrev = "AZ" };
        _data.Row = BoardRows.Row() with { Game = game };
        _data.Detail = GameWindowDetail.Empty with
        {
            Matchup = new MatchupForm(game, [Player(2, "Ketel Marte", true)], [Player(1, "Josh Allen", false)], 2)
        };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gameroster__side[data-side=home] .panel-h")));
        var head = cut.Find(".gameroster__side[data-side=home] > .psection > .psection__head .panel-h");
        Assert.NotNull(head.QuerySelector("span.teammark.teammark--disc.teammark--lg"));
        Assert.Empty(head.QuerySelectorAll("img"));
    }

    /// <summary>The More chip is the window's to keep: a market closed and opened again shows every book still.</summary>
    [Fact]
    public async Task An_opened_market_keeps_view_more_across_closing_and_reopening()
    {
        string[] ten = ["betmgm", "bovada", "caesars", "draftkings", "espnbet", "fanduel", "fanatics", "hardrock", "pinnacle", "wynnbet"];
        BestOffer Side(string outcome, int price)
            => new(outcome, ten[0], price, null, DateTimeOffset.UtcNow, null, false, true,
                ten.Select(b => new BookPrice(b, price, null, OddsMath.ImpliedProbability(price))).ToList());
        var row = BoardRows.Row(closing: true);
        _data.Row = row with { Moneyline = new MarketPair(Markets.Moneyline, Side(BoardRows.Home, -120), Side(BoardRows.Away, 110)) };

        var cut = Render();
        int Books() => cut.FindAll(".gamelines__detail .mud-table-body .mud-table-row").Count;

        // Each press is awaited to the end of its handler and the render it causes, and each state
        // waited for before the next press. Click() only starts the dispatch: on a busy renderer
        // the press is queued behind other work, so the markup read straight after it was the
        // window before the press, and the next press found a handler that render replaced.
        Task Toggle() => cut.FindAll("button.gamelines__toggle").First(b => b.TextContent.Contains("Moneyline")).ClickAsync(new());

        await Toggle();
        // DraftKings, FanDuel, BetMGM and Caesars: the main sportsbooks; the other six behind More.
        cut.WaitForAssertion(() => Assert.Equal(4, Books()), Settle);
        await cut.Find(".gamelines__detail .bookmore .desk-chip").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(10, Books()), Settle);

        await Toggle();
        cut.WaitForAssertion(() => Assert.Equal(0, Books()), Settle);
        await Toggle();
        cut.WaitForAssertion(() => Assert.Equal(10, Books()), Settle);
    }

    /// <summary>An upper bound on a wait for a drawn state under a loaded run, not a pause: a passing wait returns at once.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);
    private static PlayerForm Player(int id, string name, bool home)
        => new(id, name, "QB", home, 3, DateTimeOffset.UtcNow.AddDays(-7), new Dictionary<string, double>(), new Dictionary<string, int>(), new Dictionary<string, bool>());
}