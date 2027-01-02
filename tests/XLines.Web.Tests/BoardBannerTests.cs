using System.Reflection;
using Bunit;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Desk;
using XLines.Desk.Windowing;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Board offers the fix where it states the gap. The unpriced banner ended "Pull data → Pull
/// lines.", directions to a menu two levels away, while the open row already held the key that
/// does it; the banner now carries that key per league and drops the directions, keeping them
/// only where no key is offered. And a Total column of dashes down a priced board says why, once,
/// under the grid — a market never asked for, or one no book quoted.
/// </summary>
public class BoardBannerTests : WagerTestContext
{
    public BoardBannerTests()
    {
        Services.AddSingleton<RangePull>();
        Services.AddScoped<DeskJobRunner>();
    }

    private const string Stale = "No lines pulled in 3 days. Pull data → Pull lines.";

    private DateTimeOffset Now => Services.GetRequiredService<TimeProvider>().GetUtcNow();

    private static BoardRow Unpriced(int id, string league, DateTimeOffset startsAt, string reason = Stale,
        GameStatus status = GameStatus.Scheduled)
    {
        var game = BoardRows.Game(startsAt);
        game.Id = id;
        game.Sport = new Sport { Key = league, Name = league.ToUpperInvariant() };
        game.Status = status;

        var none = new MarketPair(Markets.Moneyline, null, null);
        return new BoardRow(game, none, none with { Market = Markets.Spread }, none with { Market = Markets.Total },
            BookCount: 0, PricedAt: null, PricesAreClosing: false, Unpriced: reason);
    }

    /// <summary>A priced row with no total on it: the standard row, its Total pair emptied.</summary>
    private static BoardRow NoTotal(string league)
    {
        var row = BoardRows.Row();
        row.Game.Sport = new Sport { Key = league, Name = league.ToUpperInvariant() };
        return row with { Total = new MarketPair(Markets.Total, null, null) };
    }

    // ---- The reason, without its directions ----------------------------------------------

    [Fact]
    public void The_reasons_that_name_the_press_end_in_the_one_hint()
    {
        var upcoming = new Game { StartsAt = DateTimeOffset.UnixEpoch.AddDays(2) };

        Assert.EndsWith(" " + BoardComposer.PullHint, BoardComposer.ExplainGap(upcoming, null, DateTimeOffset.UnixEpoch));
        Assert.EndsWith(" " + BoardComposer.PullHint,
            BoardComposer.ExplainGap(upcoming, DateTimeOffset.UnixEpoch.AddDays(-3), DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData(Stale, "No lines pulled in 3 days.")]
    [InlineData("No odds scan has run yet. Pull data → Pull lines.", "No odds scan has run yet.")]
    [InlineData("The last scan did not cover this fixture.", "The last scan did not cover this fixture.")]
    [InlineData("Under way — and no closing line was captured before it started.", "Under way — and no closing line was captured before it started.")]
    [InlineData("No closing line was captured for this game.", "No closing line was captured for this game.")]
    [InlineData("Postponed, with no line held.", "Postponed, with no line held.")]
    public void Gap_text_drops_only_the_directions(string reason, string expected)
        => Assert.Equal(expected, BoardPanel.GapText(reason));

    // ---- The leagues the banner offers a key for ------------------------------------------

    [Fact]
    public void An_operator_is_offered_each_league_a_pull_could_still_price_once_in_name_order()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        BoardRow[] rows =
        [
            Unpriced(1, "nfl", now.AddHours(3)),
            Unpriced(2, "mlb", now.AddHours(4)),
            Unpriced(3, "nfl", now.AddHours(5)),
            // Under way: no book re-quotes it, so no key for its league on its account.
            Unpriced(4, "nba", now.AddHours(-1), status: GameStatus.Live),
            // Priced: nothing to pull for.
            NoTotal("ufc")
        ];

        Assert.Equal(["mlb", "nfl"], BoardPanel.PullLeaguesFor(rows, canOperate: true, now));
        Assert.Empty(BoardPanel.PullLeaguesFor(rows, canOperate: false, now));
    }

    // ---- The banner, drawn ---------------------------------------------------------------

    /// <summary>
    /// The Board with these rows on it. Its first load fails here (no database), and the test places
    /// what a load would have read, as LineWatchTests does.
    /// </summary>
    private IRenderedComponent<BoardPanel> Board(List<BoardRow> rows)
    {
        var panel = RenderComponent<BoardPanel>();
        panel.WaitForAssertion(() => Assert.NotEmpty(panel.FindAll(".empty--error")), Settle);

        var desk = typeof(DeskPanelBase);
        desk.GetProperty("LoadError", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel.Instance, null);
        desk.GetProperty("Loaded", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel.Instance, true);

        var board = typeof(BoardPanel);
        board.GetField("_rows", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel.Instance, rows);
        board.GetField("_visible", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel.Instance, rows);
        board.GetField("_unpriced", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel.Instance, rows.Count(r => !r.HasPrices));

        panel.Render();
        return panel;
    }

    private static string Words(string text)
        => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void The_banner_states_the_gap_and_offers_the_pull_in_place_of_the_directions()
    {
        var board = Board([BoardRows.Row(startsAt: Now.AddHours(2)), Unpriced(8, "nfl", Now.AddHours(5))]);

        var banner = board.Find(".board__banners .note--warn");
        var text = Words(banner.TextContent);

        Assert.Contains("1 of 2 games has no price at all. No lines pulled in 3 days.", text);
        Assert.DoesNotContain(BoardComposer.PullHint, text);

        var key = Assert.Single(banner.QuerySelectorAll(".board__pullkeys button"));
        Assert.Equal("Pull NFL lines", Words(key.TextContent));
    }

    [Fact]
    public void A_visitor_is_offered_no_key_and_keeps_the_directions()
    {
        Services.AddSingleton<IDeskAccess>(new Visitor());

        var board = Board([BoardRows.Row(startsAt: Now.AddHours(2)), Unpriced(8, "nfl", Now.AddHours(5))]);

        var banner = board.Find(".board__banners .note--warn");
        Assert.Contains(Stale, Words(banner.TextContent));
        Assert.Empty(banner.QuerySelectorAll(".board__pullkeys"));
    }

    [Fact]
    public void A_gap_no_pull_can_close_keeps_the_directions_and_offers_no_key()
    {
        // Under way, and its reason the stale pull's: there is no key to offer, so the words stay.
        var board = Board([BoardRows.Row(startsAt: Now.AddHours(2)),
            Unpriced(8, "nfl", Now.AddHours(-1), status: GameStatus.Live)]);

        var banner = board.Find(".board__banners .note--warn");
        Assert.Contains(Stale, Words(banner.TextContent));
        Assert.Empty(banner.QuerySelectorAll("button"));
    }

    // ---- Why Total is all dashes ---------------------------------------------------------

    private static IngestionOptions Options(Action<IngestionOptions>? configure = null)
    {
        var options = new IngestionOptions();
        configure?.Invoke(options);
        return options;
    }

    private static void NoTotals(IngestionOptions o) => o.TheOddsApi.Markets = ["moneyline", "spread"];

    [Fact]
    public void Totals_never_asked_for_are_said_to_be_unpulled_by_league()
        => Assert.Equal("Totals are not pulled for MLB, NBA: the odds feed asks for moneyline and spread only, to save credits.",
            BoardPanel.TotalsNoteFor([NoTotal("nba"), NoTotal("mlb")], Options(NoTotals), StatsPort.TheOddsApi));

    [Fact]
    public void The_markets_named_are_the_ones_asked_for()
        => Assert.Equal("Totals are not pulled for MLB: the odds feed asks for moneyline only, to save credits.",
            BoardPanel.TotalsNoteFor([NoTotal("mlb")],
                Options(o => o.TheOddsApi.MarketsBySport["mlb"] = ["moneyline"]), StatsPort.TheOddsApi));

    [Fact]
    public void Totals_asked_for_somewhere_and_quoted_nowhere_are_said_to_be_unquoted()
    {
        const string quoted = "No book on this board has quoted a total.";

        // The default asks every market.
        Assert.Equal(quoted, BoardPanel.TotalsNoteFor([NoTotal("nfl")], Options(), StatsPort.TheOddsApi));

        // One league in view still asks for totals.
        Assert.Equal(quoted, BoardPanel.TotalsNoteFor([NoTotal("nfl"), NoTotal("ufc")],
            Options(o => { NoTotals(o); o.TheOddsApi.MarketsBySport["ufc"] = ["moneyline", "total"]; }), StatsPort.TheOddsApi));

        // ESPN's closing lines can carry a total whatever the odds feed asks.
        Assert.Equal(quoted, BoardPanel.TotalsNoteFor([NoTotal("nfl")], Options(NoTotals), StatsPort.Espn));

        // odds-api.io asks for every market.
        Assert.Equal(quoted, BoardPanel.TotalsNoteFor([NoTotal("nfl")],
            Options(o => { NoTotals(o); o.OddsApiIo.Enabled = true; o.OddsApiIo.ApiKey = "test"; }), StatsPort.TheOddsApi));
    }

    [Fact]
    public void Nothing_is_said_when_a_total_shows_or_nothing_is_priced()
    {
        Assert.Null(BoardPanel.TotalsNoteFor([BoardRows.Row(), NoTotal("nfl")], Options(NoTotals), StatsPort.TheOddsApi));
        Assert.Null(BoardPanel.TotalsNoteFor([Unpriced(8, "nfl", DateTimeOffset.UnixEpoch)], Options(NoTotals), StatsPort.TheOddsApi));
        Assert.Null(BoardPanel.TotalsNoteFor([], Options(NoTotals), StatsPort.TheOddsApi));
    }

    private sealed class Visitor : IDeskAccess
    {
        public bool CanOperate => false;
    }
}
