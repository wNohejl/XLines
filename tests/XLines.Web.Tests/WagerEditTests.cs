using AngleSharp.Dom;
using Bunit;
using XLines.Core.Entities;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The wager window opened on a logged straight (the Journal's Edit): the same side board, price
/// and stake, saved over the entry instead of logged beside it. The window says it is editing,
/// ends in Save changes rather than Log, and closes once the entry is written.
/// </summary>
public class WagerEditTests : WagerTestContext
{
    private WindowManager Manager => Services.GetRequiredService<WindowManager>();

    /// <summary>The Chiefs moneyline, $50 at DraftKings -128 (the board's own price), still pending.</summary>
    private static JournalEntry Pending(bool manual = false) => new()
    {
        Id = 7,
        GameId = BoardRows.GameId,
        Game = BoardRows.Game(),
        Market = Markets.Moneyline,
        Outcome = BoardRows.Home,
        Book = "draftkings",
        PriceTaken = -128,
        Stake = 50m,
        ManualPrice = manual,
        PlacedAt = DateTimeOffset.UtcNow.AddHours(-1)
    };

    private (IRenderedComponent<BoardWager> Cut, WindowInstance Window) RenderEdit(JournalEntry entry)
    {
        Data.Entries[entry.Id] = entry;

        var parameters = WagerPrefill.ForEdit(entry);
        var window = Manager.Open(WindowCatalog.Find(WindowCatalog.Wager)!, parameters, "Edit wager");
        var cut = RenderComponent<BoardWager>(
            parameters.Select(p => ComponentParameter.CreateParameter(p.Key, p.Value))
                .Append(ComponentParameter.CreateCascadingValue("WindowId", window.Id)).ToArray());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wediting")), Settle);
        return (cut, window);
    }

    private static IElement SaveKey(IRenderedFragment cut)
        => cut.FindAll("button").First(b => b.TextContent.Trim() == "Save changes");

    private static void TypeStake(IRenderedFragment cut, string stake)
    {
        if (cut.FindAll("input[aria-label='Stake']").Count == 0)
            Change(cut, "Stake");

        cut.Find("input[aria-label='Stake']").Input(stake);
    }

    [Fact]
    public void An_entry_opens_as_an_edit_with_review_and_save_and_no_slip()
    {
        var (cut, _) = RenderEdit(Pending());

        Assert.Contains("Editing", cut.Find(".wediting").TextContent);
        Assert.Contains("Review and save", cut.FindAll(".wstep__title").Select(t => t.TextContent.Trim()));
        Assert.DoesNotContain("Review and log", cut.FindAll(".wstep__title").Select(t => t.TextContent.Trim()));
        Assert.NotNull(SaveKey(cut));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Add to slip") || b.TextContent.Contains("Add leg"));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim().StartsWith("Log", StringComparison.Ordinal));
    }

    [Fact]
    public void Saving_a_new_stake_keeps_the_price_taken_and_does_not_tag_it_typed()
    {
        var (cut, window) = RenderEdit(Pending());

        TypeStake(cut, "75");
        cut.WaitForAssertion(() => Assert.False(SaveKey(cut).HasAttribute("disabled")), Settle);
        SaveKey(cut).Click();

        cut.WaitForAssertion(() =>
        {
            var (id, draft) = Assert.Single(Data.Saved);
            Assert.Equal(7, id);
            Assert.Equal(75m, draft.Stake);
            Assert.Equal(-128m, draft.PriceTaken);
            Assert.False(draft.ManualPrice);
        }, Settle);

        Assert.Empty(Data.Straights);
        Assert.DoesNotContain(Manager.Windows, w => w.Id == window.Id);
    }

    [Fact]
    public void A_save_that_fails_says_so_and_keeps_the_window()
    {
        Data.FailWith = new InvalidOperationException("connection refused");
        var (cut, window) = RenderEdit(Pending());

        TypeStake(cut, "75");
        cut.WaitForAssertion(() => Assert.False(SaveKey(cut).HasAttribute("disabled")), Settle);
        SaveKey(cut).Click();

        cut.WaitForAssertion(() => Assert.Contains("The entry was not saved. Try again.", cut.Markup), Settle);
        Assert.DoesNotContain("connection refused", cut.Markup);
        Assert.Empty(Data.Saved);
        Assert.Contains(Manager.Windows, w => w.Id == window.Id);
    }

    [Fact]
    public void A_decimal_price_typed_here_is_saved_as_the_american_price_and_tagged_typed()
    {
        var (cut, _) = RenderEdit(Pending());

        if (cut.FindAll("input[aria-label='Price']").Count == 0)
        {
            if (!PricePickers.Shown(cut))
                Change(cut, "Bet");

            // The price opens typed, as it was taken; if the picker is offered, Custom price… types it.
            if (PricePickers.Shown(cut))
                PricePickers.TypePrice(cut);
        }

        cut.WaitForElement("input[aria-label='Price']", Settle);
        cut.Find("input[aria-label='Price']").Input("2.0435");
        cut.WaitForAssertion(() => Assert.Contains("Decimal 2.0435 = +104.35", cut.Markup), Settle);

        cut.WaitForAssertion(() => Assert.False(SaveKey(cut).HasAttribute("disabled")), Settle);
        SaveKey(cut).Click();

        cut.WaitForAssertion(() =>
        {
            var (_, draft) = Assert.Single(Data.Saved);
            Assert.Equal(104.35m, draft.PriceTaken);
            Assert.True(draft.ManualPrice);
        }, Settle);
    }

    /// <summary>
    /// The book is chosen where the money is: a fetched price shows its book's price with the
    /// picker beside the stake, and moving to another book there keeps the stake typed for it.
    /// </summary>
    [Fact]
    public void The_stake_step_has_a_book_row_whose_picker_keeps_the_stake()
    {
        var cut = RenderComponent<BoardWager>(p =>
        {
            p.Add(x => x.GameId, BoardRows.GameId);
            p.Add(x => x.Market, Markets.Moneyline);
            p.Add(x => x.Outcome, BoardRows.Home);
        });

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("input[aria-label='Stake']")), Settle);
        cut.Find("input[aria-label='Stake']").Input("40");

        var row = cut.FindAll(".pform .wgroup__row--form, .wstake .wgroup__row--form")
            .FirstOrDefault(r => r.QuerySelector(".wgroup__label")?.TextContent.Trim() == "Book");
        Assert.NotNull(row);
        Assert.NotNull(row!.QuerySelector(".price-picker"));
        Assert.Contains("DraftKings", row.QuerySelector(".popup__key")!.TextContent);

        row.QuerySelector(".popup__key")!.Click();
        cut.FindAll(".wstake__book [role=menuitemradio]").First(r => r.TextContent.Contains("FanDuel")).Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("FanDuel", cut.Find(".wstake__book .popup__key").TextContent), Settle);
        Assert.Equal("40", cut.Find("input[aria-label='Stake']").GetAttribute("value"));
    }
}
