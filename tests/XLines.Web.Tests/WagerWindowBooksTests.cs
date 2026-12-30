using AngleSharp.Dom;
using Bunit;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The wager window as the one form a bet is recorded with: the best price is the default, the
/// book is the operator's to change, a price of their own can be typed, and the Journal's door
/// opens it on a game search.
/// </summary>
public class WagerWindowBooksTests : WagerTestContext
{
    private IRenderedComponent<BoardWager> Render(string? market = null, string? outcome = null, bool withGame = true)
        => RenderComponent<BoardWager>(p =>
        {
            if (withGame) p.Add(x => x.GameId, BoardRows.GameId);
            if (market is not null) p.Add(x => x.Market, market);
            if (outcome is not null) p.Add(x => x.Outcome, outcome);
        });

    private static IElement Key(IRenderedFragment cut, string startsWith)
        => cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith(startsWith, StringComparison.Ordinal));

    private static IElement Log(IRenderedFragment cut) => cut.Find("button.desk-btn--filled");

    private static string Headline(IRenderedFragment cut) => cut.Find(".wager-offer__price").TextContent.Trim();

    /// <summary>
    /// The books are a menu on the price; their rows exist only while it is open, and the price
    /// step itself is folded once it is done, so this opens both.
    /// </summary>
    private static async Task OpenBooksAsync(IRenderedFragment cut)
    {
        if (!PricePickers.Shown(cut))
            await ChangeAsync(cut, "Bet");
        await cut.Find(PricePickers.Key).ClickAsync(new());
    }

    private static async Task OpenPriceAsync(IRenderedFragment cut)
    {
        if (!PricePickers.Shown(cut))
            await ChangeAsync(cut, "Bet");
    }

    /// <summary>The book menu's rows: one radio item per book quoting the side.</summary>
    private static IReadOnlyList<IElement> Books(IRenderedFragment cut) => PricePickers.Rows(cut);

    /// <summary>Text with its runs of whitespace folded, as it reads: a crest between two names adds layout, not words.</summary>
    private static string Squash(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Every press awaited to the end of its handler and its render, and every read after one a
    // wait: Click() only starts the dispatch, and while the renderer is busy with other work the
    // press is queued and the next line reads (or presses in) the window as it was before it.

    /// <summary>Opens a finished step again, its Change key pressed and awaited.</summary>
    private static Task ChangeAsync(IRenderedFragment cut, string title)
        => Step(cut, title).QuerySelector(".wstep__change")!.ClickAsync(new());

    /// <summary>The side chip with this label, pressed and awaited.</summary>
    private static Task ChipAsync(IRenderedFragment cut, string label)
        => cut.FindAll(".selection-chip").First(b => b.GetAttribute("aria-label") == label).ClickAsync(new());

    /// <summary>The book menu's row for this book, pressed and awaited.</summary>
    private static Task BookAsync(IRenderedFragment cut, string book)
        => Books(cut).First(r => r.TextContent.Contains(book)).ClickAsync(new());

    /// <summary>Opens the price list and chooses Custom price…, each press awaited.</summary>
    private static async Task TypePriceAsync(IRenderedFragment cut)
    {
        await cut.Find(PricePickers.Key).ClickAsync(new());
        await cut.FindAll(".price-picker [role=menuitem]").First(b => b.TextContent.Contains("Custom price")).ClickAsync(new());
    }

    private static void Eventually(IRenderedFragment cut, Action assertion) => cut.WaitForAssertion(assertion, Settle);

    /// <summary>
    /// Presses the key <paramref name="find"/> names, found afresh if a render lands between
    /// finding it and pressing it (a typed field's render, a refresh): the found element's
    /// handler is then the previous render's, and bUnit refuses it.
    /// </summary>
    private static async Task PressAsync(IRenderedFragment cut, Func<IElement> find)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await find().ClickAsync(new());
                return;
            }
            catch (Bunit.Rendering.UnknownEventHandlerIdException) when (attempt < 5)
            {
            }
        }
    }

    // ---- Books ----------------------------------------------------------------------------

    [Fact]
    public async Task Every_book_quoting_the_side_is_listed_best_first_and_marked()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenBooksAsync(cut);

        Eventually(cut, () =>
        {
            var rows = Books(cut);
            Assert.Equal(2, rows.Count);
            Assert.Contains("DraftKings", rows[0].TextContent);
            Assert.Contains("Best", rows[0].TextContent);
            Assert.Contains("-128", rows[0].TextContent);
            Assert.Contains("FanDuel", rows[1].TextContent);
            Assert.Contains("-135", rows[1].TextContent);
            Assert.DoesNotContain("Best", rows[1].TextContent);
        });
    }

    /// <summary>
    /// The book is a pop-up: a choice of one among several, so a radio menu with the current
    /// book checked, driven from the keyboard as every desk menu is — one Tab stop, arrows
    /// inside (DeskMenu). The key says it opens a menu and shows the book it is on.
    /// </summary>
    [Fact]
    public async Task Book_menu_has_radio_roles_and_one_checked()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenBooksAsync(cut);

        Eventually(cut, () =>
        {
            var trigger = cut.Find(PricePickers.Key);
            Assert.Equal("menu", trigger.GetAttribute("aria-haspopup"));
            Assert.Equal("true", trigger.GetAttribute("aria-expanded"));
            Assert.Equal("true", trigger.GetAttribute("data-popover-return"));

            Assert.NotNull(cut.Find("[role=menu]").GetAttribute("aria-label"));

            var rows = Books(cut);
            var checkedRow = Assert.Single(rows, r => r.GetAttribute("aria-checked") == "true");
            Assert.Contains("DraftKings", checkedRow.TextContent);
            Assert.Single(rows, r => r.GetAttribute("tabindex") == "0");
        });

        await cut.Find("[role=menu]").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        Eventually(cut, () =>
        {
            Assert.Empty(Books(cut));
            Assert.Equal("false", cut.Find(PricePickers.Key).GetAttribute("aria-expanded"));
        });
    }

    /// <summary>
    /// Typing a price does not take the books away (owner, 2026-12-28): the pop-up stays beside the
    /// typed fields, reading Custom price, and a book chosen from it is that book's price again.
    /// </summary>
    [Fact]
    public async Task A_typed_price_keeps_the_book_menu_and_a_book_chosen_from_it_is_that_books_price()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenPriceAsync(cut);
        await TypePriceAsync(cut);

        Eventually(cut, () =>
        {
            Assert.False(PricePickers.Shown(cut));
            Assert.NotEmpty(cut.FindAll("input[placeholder='-110']"));
            Assert.All(cut.FindAll(PricePickers.TypedKey), k => Assert.Contains(PricePicker.CustomChosen, k.TextContent));
            Assert.NotEmpty(cut.FindAll(".wbet " + PricePickers.TypedKey));
        });

        await cut.Find(".wbet " + PricePickers.TypedKey).ClickAsync(new());
        Eventually(cut, () => Assert.Equal(2, Books(cut).Count));
        await BookAsync(cut, "FanDuel");

        Eventually(cut, () =>
        {
            Assert.Empty(cut.FindAll(PricePickers.TypedKey));
            Assert.Empty(cut.FindAll("input[placeholder='-110']"));
            Assert.Contains("-135", cut.Markup);
        });

        await OpenPriceAsync(cut);
        Eventually(cut, () => Assert.Contains("FanDuel", cut.Find(PricePickers.Key).TextContent));
    }

    /// <summary>
    /// A started game's price is typed from its close, and the books are still offered, in the Bet
    /// step and beside the stake. A book's number there is its close, which could not have been
    /// taken, so choosing one types the price over again from that book's close.
    /// </summary>
    [Fact]
    public async Task A_started_game_still_offers_the_books_and_a_book_chosen_types_from_its_close()
    {
        Data.Row = BoardRows.Row(closing: true, startsAt: DateTimeOffset.UtcNow.AddMinutes(-42));
        var cut = Render(Markets.Moneyline, BoardRows.Home);

        Eventually(cut, () =>
        {
            Assert.Equal("-128", cut.Find("input[placeholder='-110']").GetAttribute("value"));
            Assert.NotEmpty(cut.FindAll(".wbet " + PricePickers.TypedKey));
            Assert.NotEmpty(cut.FindAll(".wstake " + PricePickers.TypedKey));
        });

        await cut.Find(".wstake " + PricePickers.TypedKey).ClickAsync(new());
        Eventually(cut, () => Assert.Equal(2, Books(cut).Count));
        await BookAsync(cut, "FanDuel");

        Eventually(cut, () =>
        {
            Assert.False(PricePickers.Shown(cut));
            Assert.Equal("-135", cut.Find("input[placeholder='-110']").GetAttribute("value"));
            Assert.Equal("FanDuel", cut.Find("input[aria-label='Book']").GetAttribute("value"));
            Assert.NotEmpty(cut.FindAll(".wcard + .wstatus--warning"));
        });
    }

    // ---- Unsaved input --------------------------------------------------------------------

    /// <summary>
    /// A wager with a side or a stake chosen is input the operator would lose by closing the
    /// window, so the window asks first (WindowManager.SetUnsaved); a window a door landed on a
    /// side has nothing of the operator's yet. Logging it hands it over, and the window is clean;
    /// banking it on the slip keeps the mark, because the bet stays on screen to be changed and
    /// banked again, and a clean window is one the desk may evict.
    /// </summary>
    [Fact]
    public async Task Wager_marks_its_window_unsaved_once_a_side_is_chosen()
    {
        var manager = Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>();
        var window = manager.Open(XLines.Web.Windowing.WindowCatalog.Find(XLines.Web.Windowing.WindowCatalog.Wager)!);

        var cut = RenderComponent<Microsoft.AspNetCore.Components.CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .Add(x => x.IsFixed, true)
            .AddChildContent<BoardWager>(w => w.Add(x => x.GameId, BoardRows.GameId)));

        Assert.False(window.HasUnsavedInput);

        await ChipAsync(cut, "ML · Bills");

        Eventually(cut, () =>
        {
            Assert.True(window.HasUnsavedInput);
            Assert.Equal("this wager", window.UnsavedInputLabel);
        });

        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        await PressAsync(cut, () => Log(cut));

        Eventually(cut, () =>
        {
            Assert.Single(Data.Straights);
            Assert.False(window.HasUnsavedInput);
        });
    }

    [Fact]
    public async Task A_stake_alone_marks_the_window_unsaved_and_adding_to_the_slip_keeps_it()
    {
        var manager = Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>();
        var window = manager.Open(XLines.Web.Windowing.WindowCatalog.Find(XLines.Web.Windowing.WindowCatalog.Wager)!);

        var cut = RenderComponent<Microsoft.AspNetCore.Components.CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .Add(x => x.IsFixed, true)
            .AddChildContent<BoardWager>(w => w
                .Add(x => x.GameId, BoardRows.GameId)
                .Add(x => x.Market, Markets.Moneyline)
                .Add(x => x.Outcome, BoardRows.Home)));

        Assert.False(window.HasUnsavedInput);

        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        Eventually(cut, () => Assert.True(window.HasUnsavedInput));

        await PressAsync(cut, () => Key(cut, "Add to slip"));

        Eventually(cut, () => Assert.True(window.HasUnsavedInput));
    }

    [Fact]
    public async Task Choosing_a_book_reprices_the_window_and_logs_at_that_book()
    {
        // FanDuel's scan forty minutes before a pinned now, and the window's clock pinned there:
        // the age read is the forty minutes the row says, not forty plus however long a loaded
        // run took to reach the check (which floors to 41 once a minute has passed).
        var clock = new PinnedClock(DateTimeOffset.UtcNow);
        Services.AddSingleton<TimeProvider>(clock);
        var row = BoardRows.Row();
        var home = row.Moneyline.First!;
        Data.Row = row with
        {
            Moneyline = row.Moneyline with
            {
                First = home with
                {
                    Rungs = home.Rungs
                        .Select(r => r.Book == "fanduel" ? r with { CapturedAt = clock.Now.AddMinutes(-40) } : r)
                        .ToList()
                }
            }
        };

        var cut = Render(Markets.Moneyline, BoardRows.Home);

        // Every press awaited to the end of its handler and its render: Click() only starts the
        // dispatch, and while the renderer is busy with other work the press is queued and the
        // next line reads (or presses in) the window as it was before it.
        if (!PricePickers.Shown(cut))
            await Step(cut, "Bet").QuerySelector(".wstep__change")!.ClickAsync(new());
        await cut.Find(PricePickers.Key).ClickAsync(new());
        await BookAsync(cut, "FanDuel");

        Eventually(cut, () =>
        {
            Assert.Equal("-135", Headline(cut));
            Assert.Equal("FanDuel", cut.Find(".wager-offer__book").TextContent.Trim());
            Assert.Contains("Price captured 40 min ago", cut.Markup);
        });

        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        await PressAsync(cut, () => Log(cut));

        Eventually(cut, () => Assert.Single(Data.Straights));
        var bet = Assert.Single(Data.Straights);
        Assert.Equal("fanduel", bet.Book);
        Assert.Equal(-135, bet.PriceTaken);
        Assert.False(bet.ManualPrice);
    }

    [Fact]
    public async Task Changing_the_book_clears_the_stake_and_the_note()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        cut.Find("input[aria-label='Note']").Input("fade the public");
        Eventually(cut, () => Assert.False(Log(cut).HasAttribute("disabled")));

        // The book changed back in step 1, out of sight of the stake. (The Stake step's own Book
        // row keeps the stake, as it is in view: WagerEditTests.)
        await ChangeAsync(cut, "Bet");
        await Step(cut, "Bet").QuerySelector(PricePickers.Key)!.ClickAsync(new());
        await BookAsync(cut, "FanDuel");

        // A bet at another book is another bet: the amount and the note were the old one's.
        Eventually(cut, () =>
        {
            Assert.True(Log(cut).HasAttribute("disabled"));
            Assert.Equal("Needs a stake above zero.", cut.Find(".keyrow__reason").TextContent.Trim());
            Assert.Empty(cut.Find("input[aria-label='Note']").GetAttribute("value") ?? string.Empty);
        });
    }

    [Fact]
    public async Task Choosing_the_book_already_chosen_keeps_the_stake()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        Eventually(cut, () => Assert.False(Log(cut).HasAttribute("disabled")));

        await OpenBooksAsync(cut);
        await BookAsync(cut, "DraftKings");

        Eventually(cut, () => Assert.False(Log(cut).HasAttribute("disabled")));
    }

    [Fact]
    public async Task The_chosen_book_is_kept_when_the_side_changes()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenBooksAsync(cut);
        await BookAsync(cut, "FanDuel");
        Eventually(cut, () => Assert.Equal("FanDuel", cut.Find(".wager-offer__book").TextContent.Trim()));

        await ChangeAsync(cut, "Bet");
        await ChipAsync(cut, "ML · Bills");

        Eventually(cut, () =>
        {
            Assert.Equal("FanDuel", cut.Find(".wager-offer__book").TextContent.Trim());
            Assert.Equal("+110", Headline(cut));
        });
    }

    [Fact]
    public async Task A_side_the_chosen_book_does_not_quote_falls_back_to_the_best_price()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenBooksAsync(cut);
        await BookAsync(cut, "FanDuel");
        Eventually(cut, () => Assert.Equal("FanDuel", cut.Find(".wager-offer__book").TextContent.Trim()));

        await ChangeAsync(cut, "Bet");
        await ChipAsync(cut, "Spread · Chiefs -2.5");

        Eventually(cut, () =>
        {
            Assert.Equal("DraftKings", cut.Find(".wager-offer__book").TextContent.Trim());
            Assert.Equal("-110", Headline(cut));
        });
    }

    // ---- A price of your own --------------------------------------------------------------

    [Fact]
    public async Task Enter_a_price_starts_from_the_number_on_screen_and_logs_it_as_manual()
    {
        var cut = Render(Markets.Spread, BoardRows.Home);
        await OpenPriceAsync(cut);

        await TypePriceAsync(cut);

        Eventually(cut, () =>
        {
            Assert.Equal("-110", cut.Find("input[placeholder='-110']").GetAttribute("value"));
            Assert.Equal("-2.5", cut.Find("input[placeholder='-3']").GetAttribute("value"));
        });

        cut.Find("input[placeholder='-110']").Input("-105");
        cut.Find("input[placeholder='-3']").Input("-3");
        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        await PressAsync(cut, () => Log(cut));

        Eventually(cut, () =>
        {
            var bet = Assert.Single(Data.Straights);
            Assert.Equal(-105, bet.PriceTaken);
            Assert.Equal(-3m, bet.LineTaken);
            Assert.Equal("draftkings", bet.Book);
            Assert.True(bet.ManualPrice);
            Assert.Contains("your own price", cut.Find(".wreceipt__bet").TextContent);
        });
    }

    [Fact]
    public async Task A_typed_price_is_read_by_the_checks_and_not_overwritten_by_a_refresh()
    {
        var cut = Render(Markets.Moneyline, BoardRows.Home);
        await OpenPriceAsync(cut);
        await TypePriceAsync(cut);
        cut.WaitForElement("input[placeholder='-110']", Settle);
        cut.Find("input[placeholder='-110']").Input("-120");

        Eventually(cut, () =>
        {
            Assert.Contains("Your own price", cut.Markup);
            Assert.DoesNotContain("Price captured", cut.Markup);
        });

        Data.Row = BoardRows.Row(homeMl: -140);
        await cut.InvokeAsync(() => Services.GetRequiredService<XLines.Desk.Windowing.DeskSignals>()
            .Publish(new HashSet<string> { XLines.Data.Changes.DataTopics.Odds }));

        cut.WaitForAssertion(() => Assert.True(Data.RowReads >= 2), TimeSpan.FromSeconds(5));
        Assert.Equal("-120", cut.Find("input[placeholder='-110']").GetAttribute("value"));
        Assert.Empty(cut.FindAll(".wager-moved"));
    }

    [Fact]
    public async Task A_started_game_opens_on_a_typed_price_from_its_close_and_logs_it()
    {
        // The window's clock pinned where the kick-off is measured from, so "42 min ago" reads
        // the same however long a loaded run takes to reach the check.
        var clock = new PinnedClock(DateTimeOffset.UtcNow);
        Services.AddSingleton<TimeProvider>(clock);
        Data.Row = BoardRows.Row(closing: true, startsAt: clock.Now.AddMinutes(-42));
        var cut = Render(Markets.Moneyline, BoardRows.Home);

        // Typed already, from the close, so the block never stands in the way.
        Assert.Equal("-128", cut.Find("input[placeholder='-110']").GetAttribute("value"));

        await PressAsync(cut, () => Key(cut, OddsText.Dollars(50m)));
        Eventually(cut, () =>
        {
            Assert.False(Log(cut).HasAttribute("disabled"));
            Assert.Contains("the game started 42 min ago, so this records the price you took", cut.Markup);
        });

        await PressAsync(cut, () => Log(cut));

        Eventually(cut, () =>
        {
            var bet = Assert.Single(Data.Straights);
            Assert.Equal(-128, bet.PriceTaken);
            Assert.True(bet.ManualPrice);
        });
    }

    [Fact]
    public async Task A_side_no_book_prices_can_be_chosen_and_opens_on_a_typed_price()
    {
        var row = BoardRows.Row();
        Data.Row = row with { Spread = new MarketPair(Markets.Spread, null, null) };
        var cut = Render();

        await ChipAsync(cut, "Spread · Chiefs");

        Eventually(cut, () =>
        {
            Assert.Contains("No book the desk scans prices this side", cut.Markup);
            Assert.False(PricePickers.Shown(cut));
            Assert.NotNull(cut.Find("input[placeholder='-110']"));
        });
    }

    // ---- The Journal's door ---------------------------------------------------------------

    private static Game Saints(int id, DateTimeOffset startsAt) => new()
    {
        Id = id,
        Sport = new Sport { Key = "nfl", Name = "NFL" },
        HomeTeam = new Team { Name = "New Orleans Saints", Abbrev = "NO" },
        AwayTeam = new Team { Name = "Pittsburgh Steelers", Abbrev = "PIT" },
        StartsAt = startsAt,
        Status = GameStatus.Scheduled
    };

    [Fact]
    public void Opened_without_a_game_it_is_a_search_with_one_list_beneath_it()
    {
        Data.Games = [Saints(BoardRows.GameId, DateTimeOffset.UtcNow.AddDays(1)), Saints(99, DateTimeOffset.UtcNow.AddDays(-6))];
        var cut = Render(withGame: false);

        Assert.Empty(cut.FindAll("select"));
        Assert.Contains("Find the game the bet was on", cut.Markup);

        cut.Find("input[aria-label='Find a game']").Input("steelers");

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".game-search__opt").Count), Settle);
        var options = cut.FindAll(".game-search__opt");
        Assert.Contains("Pittsburgh Steelers at New Orleans Saints", Squash(options[0].TextContent));
        Assert.Contains("No game", options[2].TextContent);
        Assert.Equal(new[] { "steelers" }, Data.Searches);
    }

    [Fact]
    public async Task Picking_a_game_shows_its_sides_and_assumes_none()
    {
        Data.Games = [BoardRows.Game()];
        var cut = Render(withGame: false);

        cut.Find("input[aria-label='Find a game']").Input("chiefs");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".game-search__opt")), Settle);
        await cut.FindAll(".game-search__opt")[0].ClickAsync(new());

        Eventually(cut, () =>
        {
            Assert.Contains("Buffalo Bills at Kansas City Chiefs", Squash(cut.Find(".whead .game-search__chosen").TextContent));
            Assert.Equal(6, cut.FindAll(".selection-chip").Count);
            Assert.Empty(cut.FindAll(".selection-chip--on"));
            Assert.Contains("Pick the side you bet", cut.Markup);
        });

        await ChipAsync(cut, "ML · Chiefs");
        Eventually(cut, () => Assert.Equal("-128", Headline(cut)));
    }

    [Fact]
    public void Arrow_keys_and_enter_pick_from_the_list()
    {
        Data.Games = [Saints(98, DateTimeOffset.UtcNow.AddDays(1)), BoardRows.Game()];
        var cut = Render(withGame: false);

        var field = cut.Find("input[aria-label='Find a game']");
        field.Input("a");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".game-search__opt")), Settle);

        cut.Find("input[aria-label='Find a game']").KeyDown("ArrowDown");
        cut.Find("input[aria-label='Find a game']").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Contains("Buffalo Bills at Kansas City Chiefs", Squash(cut.Find(".game-search__chosen").TextContent)), Settle);
    }

    [Fact]
    public async Task No_game_records_a_described_bet_at_a_typed_price()
    {
        var cut = Render(withGame: false);

        cut.Find("input[aria-label='Find a game']").Input("afc north");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".game-search__opt--none")), Settle);
        await cut.Find(".game-search__opt--none").ClickAsync(new());
        cut.WaitForElement("input[aria-label='The bet']", Settle);

        cut.Find("input[aria-label='The bet']").Input("Steelers to win the AFC North");
        cut.Find("input[placeholder='-110']").Input("250");
        cut.Find("input[placeholder='DraftKings']").Input("Caesars");
        await PressAsync(cut, () => Key(cut, OddsText.Dollars(25m)));

        Eventually(cut, () =>
        {
            Assert.False(Log(cut).HasAttribute("disabled"));
            Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Add to slip"));
        });
        await PressAsync(cut, () => Log(cut));

        Eventually(cut, () =>
        {
            var bet = Assert.Single(Data.Straights);
            Assert.Null(bet.GameId);
            Assert.Equal("Steelers to win the AFC North", bet.FreeTextMarket);
            Assert.Equal(250, bet.PriceTaken);
            Assert.Equal("caesars", bet.Book);
            Assert.True(bet.ManualPrice);
        });
    }
}
