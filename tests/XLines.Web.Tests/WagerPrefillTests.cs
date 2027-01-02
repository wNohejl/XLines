using Bunit;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// Duplicating a bet: the Journal and the wager window both open a new wager window on the same
/// bet through one door, carrying the game, the side, the book, the stake and — for a typed
/// price — the price, so the copy starts where the original ended.
/// </summary>
public class WagerPrefillTests : WagerTestContext
{
    private WindowManager Manager => Services.GetRequiredService<WindowManager>();

    [Fact]
    public void A_journal_entry_at_a_fetched_price_carries_the_side_book_and_stake_but_not_the_price()
    {
        var entry = new JournalEntry
        {
            GameId = BoardRows.GameId,
            Market = Markets.Spread,
            Outcome = BoardRows.Home,
            LineTaken = -2.5m,
            Book = "fanduel",
            PriceTaken = -112,
            Stake = 40m,
            Note = "fade",
            ManualPrice = false
        };

        var parameters = WagerPrefill.From(entry).ToParameters();

        Assert.Equal(BoardRows.GameId, parameters["GameId"]);
        Assert.Equal(Markets.Spread, parameters["Market"]);
        Assert.Equal(BoardRows.Home, parameters["Outcome"]);
        Assert.Equal("fanduel", parameters["Book"]);
        Assert.Equal("40", parameters["Stake"]);
        Assert.Equal("fade", parameters["Note"]);
        // Today's price at that book, not the one taken last week.
        Assert.False(parameters.ContainsKey("PriceAmerican"));
    }

    /// <summary>
    /// An edit is of the bet as it was taken: the price comes along typed even where it was a
    /// fetched one, because today's best price at the book is not the number in the journal.
    /// </summary>
    [Fact]
    public void An_edit_carries_the_entry_id_and_its_price_even_for_a_fetched_price()
    {
        var entry = new JournalEntry
        {
            Id = 42,
            GameId = BoardRows.GameId,
            Market = Markets.Spread,
            Outcome = BoardRows.Home,
            LineTaken = -2.5m,
            Book = "fanduel",
            PriceTaken = -112,
            Stake = 40m,
            ManualPrice = false
        };

        var parameters = WagerPrefill.ForEdit(entry);

        Assert.Equal(42, parameters["EntryId"]);
        Assert.Equal("-112", parameters["PriceAmerican"]);
        Assert.Equal("fanduel", parameters["Book"]);
        Assert.Equal("40", parameters["Stake"]);
    }

    [Fact]
    public void A_typed_or_free_text_entry_carries_its_price_and_description()
    {
        var entry = new JournalEntry
        {
            GameId = null,
            Market = "other",
            FreeTextMarket = "Steelers to win the AFC North",
            Book = "caesars",
            PriceTaken = 250,
            Stake = 25m,
            ManualPrice = true
        };

        var parameters = WagerPrefill.From(entry).ToParameters();

        Assert.False(parameters.ContainsKey("GameId"));
        Assert.Equal("250", parameters["PriceAmerican"]);
        Assert.Equal("Steelers to win the AFC North", parameters["Described"]);
        Assert.Equal("caesars", parameters["Book"]);
        Assert.Equal("25", parameters["Stake"]);
    }

    [Fact]
    public void The_door_opens_a_new_wager_window_on_the_bet()
    {
        var entry = new JournalEntry
        {
            GameId = BoardRows.GameId,
            Market = Markets.Moneyline,
            Outcome = BoardRows.Home,
            Book = "fanduel",
            PriceTaken = -135,
            Stake = 40m,
            Game = BoardRows.Game()
        };

        Manager.OpenWagerCopy(WagerPrefill.From(entry), "Buffalo Bills at Kansas City Chiefs");

        var window = Assert.Single(Manager.Windows);
        Assert.Equal(WindowCatalog.Wager, window.Definition.Key);
        Assert.Equal("Buffalo Bills at Kansas City Chiefs", window.Title);
        Assert.Equal("40", window.Parameters["Stake"]);
    }

    [Fact]
    public void A_copy_survives_the_desk_being_saved_and_restored()
    {
        var entry = new JournalEntry
        {
            GameId = BoardRows.GameId,
            Market = Markets.Spread,
            Outcome = BoardRows.Home,
            LineTaken = -2.50m,
            Book = "draftkings",
            PriceTaken = -110,
            Stake = 110.00m,
            ManualPrice = true
        };
        Manager.OpenWagerCopy(WagerPrefill.From(entry), "Buffalo Bills at Kansas City Chiefs");

        // A reload: the desk is written down as JSON and read back, which brings numbers back
        // as int or double. A decimal parameter could not be set from either, and the circuit died.
        var restored = new WindowManager(new AppWindowCatalog());
        restored.Restore(DeskLayout.Parse(Manager.Capture().Serialise())!);
        var parameters = restored.Windows.Single().Parameters;

        var cut = RenderComponent<BoardWager>(parameters.Select(p => ComponentParameter.CreateParameter(p.Key, p.Value)).ToArray());

        Assert.Contains($"You are logging {OddsText.Dollars(110m)}", cut.Find(".wreview").TextContent);
        Assert.Contains("-2.5", Step(cut, "Bet").QuerySelector(".wstep__summary")!.TextContent);
    }

    [Fact]
    public void A_copy_saved_by_the_first_build_with_numbers_still_restores()
    {
        // fb1130e handed the stake and line as decimals under "Stake" and "Line"; a desk saved
        // then reads them back as doubles. That desk must open, not take the circuit down.
        var cut = RenderComponent<BoardWager>(
            ComponentParameter.CreateParameter("GameId", BoardRows.GameId),
            ComponentParameter.CreateParameter("Market", Markets.Spread),
            ComponentParameter.CreateParameter("Outcome", BoardRows.Home),
            ComponentParameter.CreateParameter("Book", "draftkings"),
            ComponentParameter.CreateParameter("PriceAmerican", -110),
            ComponentParameter.CreateParameter("Line", -2.5d),
            ComponentParameter.CreateParameter("Stake", 110d));

        Assert.Contains($"You are logging {OddsText.Dollars(110m)}", cut.Find(".wreview").TextContent);
        Assert.Contains("-2.5", Step(cut, "Bet").QuerySelector(".wstep__summary")!.TextContent);
    }

    [Fact]
    public void Opened_with_a_stake_the_window_is_ready_to_log_at_that_book()
    {
        var cut = RenderComponent<BoardWager>(p => p
            .Add(x => x.GameId, BoardRows.GameId)
            .Add(x => x.Market, Markets.Moneyline)
            .Add(x => x.Outcome, BoardRows.Home)
            .Add(x => x.Book, "fanduel")
            .Add(x => x.Stake, "40")
            .Add(x => x.Note, "fade"));

        Assert.Equal("FanDuel", cut.Find(".wager-offer__book").TextContent.Trim());
        Assert.Contains($"You are logging {OddsText.Dollars(40m)}", cut.Find(".wreview").TextContent);
        Assert.False(cut.Find("button.desk-btn--filled").HasAttribute("disabled"));
        Assert.Equal("fade", cut.Find("input[aria-label='Note']").GetAttribute("value"));
    }

    [Fact]
    public void Opened_with_a_price_the_window_starts_on_that_typed_price()
    {
        var cut = RenderComponent<BoardWager>(p => p
            .Add(x => x.GameId, BoardRows.GameId)
            .Add(x => x.Market, Markets.Moneyline)
            .Add(x => x.Outcome, BoardRows.Home)
            .Add(x => x.Book, "caesars")
            .Add(x => x.PriceAmerican, -120)
            .Add(x => x.Stake, "40"));

        // Ready to log, so the price step is folded to what it carries; opened, the fields hold it.
        Assert.Contains("-120 at Caesars, your own price", Step(cut, "Bet").QuerySelector(".wstep__summary")!.TextContent);
        Assert.Contains("your own price", cut.Find(".wreview").TextContent);

        Change(cut, "Bet");
        Assert.Equal("-120", cut.Find("input[placeholder='-110']").GetAttribute("value"));
        Assert.Equal("Caesars", cut.Find("input[placeholder='DraftKings']").GetAttribute("value"));
    }

    /// <summary>A side no book quotes any more is still the copied bet's side: no second choosing, ready to log.</summary>
    [Fact]
    public void Opened_on_a_side_no_book_quotes_the_window_keeps_the_side()
    {
        Data.Row = BoardRows.Row() with { Total = new XLines.Core.Analytics.MarketPair(Markets.Total, null, null) };

        var cut = RenderComponent<BoardWager>(p => p
            .Add(x => x.GameId, BoardRows.GameId)
            .Add(x => x.Market, Markets.Total)
            .Add(x => x.Outcome, "over")
            .Add(x => x.Book, "williamhill_us")
            .Add(x => x.PriceAmerican, "-112")
            .Add(x => x.TakenLine, "47.5")
            .Add(x => x.Stake, "40"));

        Assert.DoesNotContain("Choose a side above.", cut.Markup);
        Assert.Contains("Over o47.5", cut.Find(".wreview").TextContent);
        Assert.Contains("with Caesars", cut.Find(".wreview").TextContent);
    }

    [Fact]
    public void Opened_on_a_described_bet_the_window_is_the_no_game_form_filled_in()
    {
        var cut = RenderComponent<BoardWager>(p => p
            .Add(x => x.Described, "Steelers to win the AFC North")
            .Add(x => x.Book, "caesars")
            .Add(x => x.PriceAmerican, 250)
            .Add(x => x.Stake, "25"));

        Assert.Equal("Steelers to win the AFC North", cut.Find("input[aria-label='The bet']").GetAttribute("value"));
        Assert.Equal("250", cut.Find("input[placeholder='-110']").GetAttribute("value"));
        Assert.Contains($"You are logging {OddsText.Dollars(25m)}", cut.Find(".wreview").TextContent);
    }

    [Fact]
    public async Task Duplicate_in_the_wager_window_opens_a_second_window_on_the_same_bet()
    {
        var cut = RenderComponent<BoardWager>(p => p
            .Add(x => x.GameId, BoardRows.GameId)
            .Add(x => x.Market, Markets.Moneyline)
            .Add(x => x.Outcome, BoardRows.Home));

        await cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith(OddsText.Dollars(50m), StringComparison.Ordinal)).ClickAsync(new());
        await cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith("Duplicate", StringComparison.Ordinal)).ClickAsync(new());

        var window = Assert.Single(Manager.Windows);
        Assert.Equal(WindowCatalog.Wager, window.Definition.Key);
        Assert.Equal(BoardRows.GameId, window.Parameters["GameId"]);
        Assert.Equal(BoardRows.Home, window.Parameters["Outcome"]);
        Assert.Equal("draftkings", window.Parameters["Book"]);
        Assert.Equal("50", window.Parameters["Stake"]);
    }
}
