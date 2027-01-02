using AngleSharp.Dom;
using Bunit;
using XLines.Desk.Primitives;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The slip: cards that say whether each wager can be logged and why not, a switch between
/// straight bets and one parlay, and a Log that writes what it can and reports what it left.
/// </summary>
public class SlipPanelTests : WagerTestContext
{
    private static SlipItem Item(int price = -110, decimal stake = 50m, bool closing = false,
        string outcome = BoardRows.Home, int gameId = BoardRows.GameId,
        string market = Markets.Moneyline, decimal? line = null)
        => new(Guid.Empty, gameId, "Buffalo Bills at Kansas City Chiefs", DateTimeOffset.UtcNow.AddHours(3), "nfl",
            market, outcome, line, "draftkings", price, DateTimeOffset.UtcNow, closing, stake, null, null, null);

    private static IElement Key(IRenderedFragment cut, string startsWith)
        => cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith(startsWith, StringComparison.Ordinal));

    [Fact]
    public void The_slip_is_a_singleton_window_that_needs_no_subject()
    {
        var definition = WindowCatalog.Find(WindowCatalog.Slip)!;

        Assert.Equal("Slip", definition.Title);
        Assert.Equal(typeof(SlipPanel), definition.ComponentType);
        Assert.True(definition.Singleton);
        Assert.False(definition.RequiresSubject);
        Assert.Equal(380, definition.MinWidth);
    }

    [Fact]
    public void An_empty_slip_says_where_wagers_come_from()
    {
        var cut = RenderComponent<SlipPanel>();

        var empty = cut.Find(".empty").TextContent;
        Assert.Contains("Add to slip in a Place wager window banks the wager here", empty);
        Assert.Contains("Shift-click a price on the Board", empty);
        Assert.Empty(cut.FindAll(".slip-card"));
    }

    /// <summary>
    /// The slip's sections are section cards in one flow (the Desk's grouping contract). The
    /// wagers' card names its count in the bar inside it, with the mode gate trailing — it was a
    /// card of its own whose bar said "Logged as" over a row that said "Log" — and its rows alone
    /// are the list. The parlay is a card beside it, its legs' count trailing its title and the
    /// multiplication its footer, under the card. No name floats above a group.
    /// </summary>
    [Fact]
    public async Task The_wagers_and_the_parlay_are_cards_in_a_flow()
    {
        Slip.Add(Item(-128));
        Slip.Add(Item(-105, outcome: BoardRows.Away, gameId: 8));

        var cut = RenderComponent<SlipPanel>();

        Assert.Empty(cut.FindAll(".wgroup__head"));
        var wagers = Assert.Single(cut.FindAll(".slip > .wflow > section.wsection"));
        var bar = wagers.QuerySelector(".wgroup > .wgroup__bar")!;
        Assert.Equal("2 wagers", bar.QuerySelector(".wgroup__title")!.TextContent.Trim());
        Assert.Equal(bar.QuerySelector(".wgroup__title")!.Id, wagers.GetAttribute("aria-labelledby"));
        Assert.Equal("Logged as", bar.QuerySelector(".wgroup__keys [role=radiogroup]")!.GetAttribute("aria-label"));
        Assert.Null(bar.QuerySelector("[role=listitem]"));
        Assert.Equal(2, wagers.QuerySelectorAll(".wgroup [role=list] > [role=listitem].slip-card").Length);
        Assert.Equal("Belongs to this desk session, not to a game.", wagers.QuerySelector(".wgroup > .wgroup__tail > .wgroup__foot")!.TextContent.Trim());

        await cut.FindAll("button.gate__opt").First(b => b.TextContent.Trim() == "One parlay").ClickAsync(new());

        var cards = cut.FindAll(".slip > .wflow > section.wsection");
        Assert.Equal(2, cards.Count);
        var parlay = cards[1];
        Assert.Equal("Parlay", parlay.QuerySelector(".wgroup__bar .wgroup__title")!.TextContent.Trim());
        Assert.Equal("2 legs", parlay.QuerySelector(".wgroup__bar .wgroup__keys")!.TextContent.Trim());
        Assert.NotNull(parlay.QuerySelector(".wgroup.slip-parlay .slip-leg"));
        Assert.NotNull(parlay.QuerySelector(".wgroup > .wgroup__tail > .wgroup__foot .slip-parlay__note"));
        // The keys stay under the flow, the one Filled key last.
        Assert.NotNull(cut.Find(".slip > .wflow + .waction button.desk-btn--filled"));
    }

    [Fact]
    public void Each_card_says_whether_it_can_be_logged()
    {
        Slip.Add(Item(stake: 50m));
        Slip.Add(Item(closing: true, gameId: 9));

        var cut = RenderComponent<SlipPanel>();

        var tags = cut.FindAll(".slip-card .tag").Select(t => t.TextContent.Trim()).ToList();
        Assert.Equal(new[] { "Ready", "Price needed" }, tags);

        // A started game's card asks for the price that was taken, starting from the close.
        var take = cut.Find(".slip-card__take");
        Assert.Equal("Price you got", take.QuerySelector(".slip-card__take-label")!.TextContent.Trim());
        Assert.Equal("-110", take.QuerySelector("input")!.GetAttribute("value"));
        Assert.Contains("Use this price", take.TextContent);
    }

    /// <summary>
    /// A retroactive parlay: cards on games that have started, each given the price taken, are
    /// legs; the Parlay group lists each leg's price with its decimal multiplier, the Combined row
    /// is their product, and the footer writes the multiplication out.
    /// </summary>
    [Fact]
    public async Task A_retroactive_parlay_shows_each_legs_odds_and_their_product()
    {
        Slip.Add(Item(price: -132, closing: true, gameId: 1));
        Slip.Add(Item(price: -176, closing: true, gameId: 2));
        Slip.SetMode(SlipMode.Parlay);

        var cut = RenderComponent<SlipPanel>();
        Assert.Empty(cut.FindAll(".slip-leg"));
        Assert.Contains("Enter the price you got", cut.Find(".keyrow__reason").TextContent);

        // The first at the close as printed, the second typed.
        await cut.FindAll(".slip-card__take button")[0].ClickAsync(new());
        cut.FindAll(".slip-card__take input")[0].Input("-170");
        await cut.FindAll(".slip-card__take button")[0].ClickAsync(new());

        var legs = cut.FindAll(".slip-leg");
        Assert.Equal(2, legs.Count);
        Assert.Equal(["-132", "-170"], legs.Select(l => l.QuerySelector(".slip-leg__price")!.TextContent.Trim()));
        Assert.Equal(["×1.76", "×1.59"], legs.Select(l => l.QuerySelector(".slip-leg__x")!.TextContent.Trim()));
        // What the multiplier means is a tooltip that keyboard focus raises too, not a title (HIG 12).
        Assert.All(cut.FindAll(".slip-leg .slip-leg__x"), x => { Assert.Null(x.GetAttribute("title")); Assert.Equal("0", x.GetAttribute("tabindex")); });

        var combined = OddsMath.CombinedAmerican([-132, -170]);
        Assert.Equal(OddsMath.FormatPrice(combined), cut.Find(".slip-parlay__price").TextContent.Trim());
        Assert.Contains("1.758 × 1.588 = 2.791", cut.Find(".slip-parlay__note").TextContent);
        Assert.All(cut.FindAll(".slip-card__meta"), m => Assert.Contains("your price", m.TextContent));
    }

    /// <summary>
    /// The footer's multiplication checks: three places, and the product of the exact odds. At
    /// two places, three short favourites read 1.11 × 1.33 × 1.29 = 1.91, which multiplies to 1.90.
    /// </summary>
    [Fact]
    public void The_parlay_footer_multiplies_to_three_places_and_names_the_price()
    {
        Slip.AddLeg(Item(-900, gameId: 1));
        Slip.AddLeg(Item(-300, gameId: 2));
        Slip.AddLeg(Item(-350, gameId: 3));
        var cut = RenderComponent<SlipPanel>();

        var note = System.Text.RegularExpressions.Regex.Replace(cut.Find(".slip-parlay__note").TextContent, @"\s+", " ");
        Assert.Contains("1.111 × 1.333 × 1.286 = 1.905, which is -111.", note);
    }

    // ---- The empty slip's key ------------------------------------------------------------

    [Fact]
    public async Task An_empty_slip_on_its_own_offers_place_wager_on_the_game_search()
    {
        var cut = RenderComponent<SlipPanel>();

        var key = cut.Find(".empty__action button");
        Assert.Equal("Place wager", key.TextContent.Trim());

        await key.ClickAsync(new());

        var manager = Services.GetRequiredService<WindowManager>();
        var window = Assert.Single(manager.Windows, w => w.Definition.Key == WindowCatalog.Wager);
        Assert.DoesNotContain("GameId", window.Parameters.Keys);
    }

    [Fact]
    public async Task A_host_that_sets_OnPickBet_gets_pick_a_bet_and_the_call()
    {
        var picked = 0;
        var cut = RenderComponent<SlipPanel>(p => p.Add(x => x.OnPickBet,
            (EventCallback?)EventCallback.Factory.Create(this, () => picked++)));

        var key = cut.Find(".empty__action button");
        Assert.Equal("Pick a bet", key.TextContent.Trim());

        await key.ClickAsync(new());

        Assert.Equal(1, picked);
        Assert.Empty(Services.GetRequiredService<WindowManager>().Windows);
    }

    [Fact]
    public void A_visitor_is_not_offered_a_wager_from_the_empty_slip()
    {
        Services.AddSingleton<XLines.Desk.IDeskAccess>(new Visitor());

        var cut = RenderComponent<SlipPanel>();

        Assert.Contains("Nothing on the slip.", cut.Find(".empty").TextContent);
        Assert.Empty(cut.FindAll(".empty__action"));
        Assert.Empty(cut.FindAll(".empty button"));
    }

    private sealed class Visitor : XLines.Desk.IDeskAccess
    {
        public bool CanOperate => false;
    }

    [Fact]
    public async Task A_number_that_is_not_a_price_stays_on_the_card_and_says_so()
    {
        Slip.Add(Item(closing: true));
        var cut = RenderComponent<SlipPanel>();

        cut.Find(".slip-card__take input").Input("-50");
        await cut.Find(".slip-card__take button").ClickAsync(new());

        Assert.True(Slip.Items.Single().IsClosing);
        cut.WaitForAssertion(() => Assert.Contains("A price is −100 or lower, +100 or higher, or decimal odds such as 2.05.", cut.Find(".slip-card__take").TextContent), Settle);
    }

    [Fact]
    public async Task Decimal_odds_typed_on_a_closing_card_are_taken_as_the_american_price()
    {
        Slip.Add(Item(closing: true));
        var cut = RenderComponent<SlipPanel>();

        cut.Find(".slip-card__take input").Input("2.0435");
        Assert.Contains("Decimal 2.0435 = +104.35", cut.Find(".slip-card__take-label").TextContent);

        await cut.Find(".slip-card__take button").ClickAsync(new());

        var item = Slip.Items.Single();
        Assert.False(item.IsClosing);
        Assert.Equal(104.35m, item.PriceAmerican);
    }

    [Fact]
    public void The_books_parlay_price_takes_cents_and_decimal_odds()
    {
        Slip.AddLeg(Item(-110, market: Markets.Spread, line: -3m));
        Slip.AddLeg(Item(-110, market: Markets.Total, outcome: "over", line: 47.5m));
        Slip.SetParlay(20m, null, "draftkings");
        var cut = RenderComponent<SlipPanel>();

        var field = cut.Find("input[aria-label='Parlay price']");
        Assert.Equal("any", field.GetAttribute("step"));

        field.Change("3.6435");
        Assert.Equal(264.35m, Slip.ParlayPriceQuoted);
        Assert.Contains("Decimal 3.6435 = +264.35", cut.Find("input[aria-label='Parlay price']").Closest(".wgroup__row")!.QuerySelector(".wbet__echo")!.TextContent);

        cut.Find("input[aria-label='Parlay price']").Change("241.5");
        Assert.Equal(241.5m, Slip.ParlayPriceQuoted);

        // A dropped digit is refused out loud: the number stays in the field with the reason,
        // and the slip holds no quote until a price replaces it.
        cut.Find("input[aria-label='Parlay price']").Change("15");
        Assert.Null(Slip.ParlayPriceQuoted);
        Assert.Equal("15", cut.Find("input[aria-label='Parlay price']").GetAttribute("value"));
        Assert.Contains("decimal odds with a fraction, such as 2.05", cut.Markup);

        // And nothing is logged at another price while it stands.
        Assert.Contains("The book's price is", cut.Find(".keyrow__reason").TextContent);
        Assert.True(cut.Find("button.desk-btn--filled").HasAttribute("disabled"));
    }

    [Fact]
    public async Task The_cross_drops_a_card()
    {
        Slip.Add(Item());
        var cut = RenderComponent<SlipPanel>();

        await cut.Find(".slip-card button.desk-btn--destructive").ClickAsync(new());

        Assert.Empty(Slip.Items);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".slip-card")), Settle);
    }

    [Fact]
    public void Typing_a_zero_stake_on_a_card_is_refused_and_said()
    {
        var stored = Slip.Add(Item(stake: 50m));
        var cut = RenderComponent<SlipPanel>();

        cut.Find("input[aria-label^='Stake on']").Input("0");

        Assert.Equal(50m, Slip.Items.Single().Stake);
        Assert.Contains($"Needs a stake above zero. The slip keeps {OddsText.Dollars(50m)} until you type one.", cut.Find(".slip-card__zero").TextContent);

        cut.Find("input[aria-label^='Stake on']").Input("75");

        Assert.Equal(75m, Slip.Items.Single().Stake);
        Assert.Empty(cut.FindAll(".slip-card__zero"));
        Assert.Equal(stored.Id, Slip.Items.Single().Id);
    }

    [Fact]
    public async Task The_parlay_switch_hides_the_stakes_and_shows_the_combined_price()
    {
        Slip.Add(Item(-128));
        Slip.Add(Item(-105, outcome: BoardRows.Away, gameId: 8));
        var cut = RenderComponent<SlipPanel>();
        Assert.Equal(2, cut.FindAll(".slip-card__stake").Count);

        await cut.FindAll("button.gate__opt").First(b => b.TextContent.Trim() == "One parlay").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".slip-card__stake")), Settle);
        Assert.Equal("+248", cut.Find(".slip-parlay__price").TextContent.Trim());
    }

    [Fact]
    public async Task Log_with_a_closing_item_logs_the_rest_and_reports_what_it_left()
    {
        Slip.Add(Item(stake: 50m));
        Slip.Add(Item(stake: 25m, outcome: BoardRows.Away));
        Slip.Add(Item(closing: true, gameId: 9));
        var cut = RenderComponent<SlipPanel>();

        await cut.Find("button.desk-btn--filled").ClickAsync(new());

        Assert.Equal(2, Data.Straights.Count);
        Assert.True(Assert.Single(Slip.Items).IsClosing);
        cut.WaitForAssertion(() => Assert.Contains("2 logged · 1 left on the slip", cut.Find(".slip-report").TextContent), Settle);

        // The steps are a disclosure now (HIG 15): its summary opens them.
        await cut.Find(".slip-report summary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".slip-steps li").Count), Settle);
    }

    [Fact]
    public async Task A_parlay_logs_one_parlay_with_zero_stake_legs()
    {
        Slip.Add(Item(-128, stake: 10m));
        Slip.Add(Item(-105, stake: 10m, outcome: BoardRows.Away, gameId: 8));
        Slip.SetMode(SlipMode.Parlay);
        Slip.SetParlay(25m, null, "draftkings");
        var cut = RenderComponent<SlipPanel>();

        await cut.Find("button.desk-btn--filled").ClickAsync(new());

        var parlay = Assert.Single(Data.Parlays);
        Assert.Equal(25m, parlay.Stake);
        Assert.Equal(2, parlay.Legs.Count);
        Assert.Empty(Slip.Items);
        Assert.Equal("Parlay logged · 2 legs", LastToast.Message);
    }

    [Fact]
    public void In_a_parlay_a_second_item_on_one_game_is_not_a_leg_and_says_why()
    {
        Slip.Add(Item(-332));
        Slip.Add(Item(-345));
        Slip.SetMode(SlipMode.Parlay);
        Slip.SetParlay(25m, null, "draftkings");
        var cut = RenderComponent<SlipPanel>();

        var blocked = Assert.Single(cut.FindAll(".slip-card--blocked"));
        Assert.Contains("Not a leg", blocked.TextContent);
        Assert.Contains("one leg per market on a game", blocked.TextContent);
        Assert.True(cut.Find("button.desk-btn--filled").HasAttribute("disabled"));
        Assert.Contains("needs two legs", cut.Find(".keyrow__reason").TextContent);
    }

    [Fact]
    public async Task A_same_game_parlay_waits_for_the_books_price_and_logs_at_it()
    {
        Slip.AddLeg(Item(-110, market: Markets.Spread, line: -3m));
        Slip.AddLeg(Item(-110, market: Markets.Total, outcome: "over", line: 47.5m));
        Slip.SetParlay(20m, null, "draftkings");
        var cut = RenderComponent<SlipPanel>();

        Assert.Empty(cut.FindAll(".slip-card--blocked"));
        Assert.Contains("do not multiply", cut.Find(".slip-parlay__note").TextContent);
        Assert.Equal("—", cut.Find(".slip-parlay__price").TextContent.Trim());
        Assert.Contains("book's own parlay price", cut.Find(".keyrow__reason").TextContent);

        Slip.SetParlay(20m, 240, "draftkings");
        cut.Render();
        await cut.Find("button.desk-btn--filled").ClickAsync(new());

        var parlay = Assert.Single(Data.Parlays);
        Assert.Equal(240, parlay.PriceQuoted);
        Assert.Equal(2, parlay.Legs.Count);
        Assert.Equal(new[] { Markets.Spread, Markets.Total }, parlay.Legs.Select(l => l.Market));
    }

    [Fact]
    public void A_leg_on_a_straight_slip_says_it_has_no_stake()
    {
        Slip.Add(Item(stake: 50m));
        Slip.AddLeg(Item(outcome: BoardRows.Away, gameId: 8));
        var cut = RenderComponent<SlipPanel>();

        var leg = cut.FindAll(".slip-card")[1];
        Assert.Contains("Parlay leg", leg.TextContent);
        Assert.Contains("Type a stake", leg.TextContent);
        Assert.Contains("Log 1 ready", cut.Find("button.desk-btn--filled").TextContent);
    }

    [Fact]
    public void A_card_banked_over_a_journal_bet_says_so()
    {
        Slip.Add(Item() with { InJournal = "$25 at -128 (draftkings), Sep 26 13:18 ET" });
        var cut = RenderComponent<SlipPanel>();

        var card = cut.Find(".slip-card");
        Assert.Contains("Worth knowing", card.TextContent);
        Assert.Contains("Already in the journal: $25 at -128 (draftkings)", card.TextContent);
    }

    [Fact]
    public void Ready_is_green_only_where_the_price_has_value()
    {
        Slip.Add(Item() with { Ev = -0.043 });
        var cut = RenderComponent<SlipPanel>();

        var tag = cut.Find(".slip-card__state .tag");
        Assert.Contains("Ready", tag.TextContent);
        Assert.DoesNotContain("tag--good", tag.ClassName);
    }

    [Fact]
    public async Task A_failed_save_leaves_the_slip_intact()
    {
        Slip.Add(Item());
        Slip.Add(Item(outcome: BoardRows.Away));
        Data.FailWith = new InvalidOperationException("database is down");
        var cut = RenderComponent<SlipPanel>();

        await cut.Find("button.desk-btn--filled").ClickAsync(new());

        Assert.Equal(2, Slip.Items.Count);
        // A sentence for the operator; the exception's own text goes to the log, not the slip.
        cut.WaitForAssertion(() => Assert.Contains("The entry was not logged. Try again.", cut.Find(".note--warn").TextContent), Settle);
        Assert.DoesNotContain("database is down", cut.Markup);
    }

    [Fact]
    public void Nothing_loggable_disables_Log_and_says_why()
    {
        Slip.Add(Item(closing: true));
        var cut = RenderComponent<SlipPanel>();

        Assert.True(cut.Find("button.desk-btn--filled").HasAttribute("disabled"));
        Assert.Equal("Nothing on the slip can be logged as it stands.", cut.Find(".keyrow__reason").TextContent.Trim());
    }

    /// <summary>
    /// The keys read one way (KeyRow, HIG 3): Start over, then what Log waits for, then Log —
    /// the one Filled key last. Log led the row before, with its reason after it.
    /// </summary>
    [Fact]
    public void Start_over_comes_before_log()
    {
        Slip.Add(Item(closing: true));
        var cut = RenderComponent<SlipPanel>();

        var order = cut.Find(".slip .keyrow").Children
            .Select(c => c.ClassList.Contains("keyrow__reason") ? "reason" : c.TextContent.Trim())
            .ToList();

        Assert.Equal(3, order.Count);
        Assert.Equal("Start over", order[0]);
        Assert.Equal("reason", order[1]);
        Assert.StartsWith("Log", order[2]);
    }

    [Fact]
    public void The_log_key_names_what_it_waits_for()
    {
        Slip.Add(Item(closing: true));
        var cut = RenderComponent<SlipPanel>();

        var id = cut.Find("button.desk-btn--filled").GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrEmpty(id));
        Assert.Equal("Nothing on the slip can be logged as it stands.", cut.Find($"#{id}").TextContent.Trim());
        Assert.Empty(cut.FindAll(".slip-why"));
    }

    [Fact]
    public void A_log_key_with_nothing_to_wait_for_points_at_nothing()
    {
        Slip.Add(Item());
        var cut = RenderComponent<SlipPanel>();

        Assert.Null(cut.Find("button.desk-btn--filled").GetAttribute("aria-describedby"));
        Assert.Empty(cut.FindAll(".keyrow__reason"));
    }

    /// <summary>
    /// The parlay's book reads as the book's name, as every other window names it (HIG 17), and
    /// the empty choice says what the field is rather than "Choose…".
    /// </summary>
    [Fact]
    public void The_book_select_shows_book_names()
    {
        Slip.AddLeg(Item(-110, gameId: 1));
        Slip.AddLeg(Item(-120, gameId: 2));
        var cut = RenderComponent<SlipPanel>();

        var options = cut.FindAll("select[aria-label='Book the parlay was placed at'] option");

        Assert.Equal("", options[0].GetAttribute("value"));
        Assert.Equal("Book", options[0].TextContent.Trim());
        var draftkings = options.Single(o => o.GetAttribute("value") == "draftkings");
        Assert.Equal("DraftKings", draftkings.TextContent.Trim());
    }

    /// <summary>A report's steps are a disclosure (HIG 15), not a key that swaps its own label.</summary>
    [Fact]
    public async Task The_reports_steps_are_a_disclosure()
    {
        Slip.Add(Item(stake: 50m));
        Slip.Add(Item(closing: true, gameId: 9));
        var cut = RenderComponent<SlipPanel>();

        await cut.Find("button.desk-btn--filled").ClickAsync(new());

        var steps = cut.Find(".slip-report details.disclosure");
        Assert.Equal("Steps", steps.QuerySelector(".disclosure__label")!.TextContent.Trim());
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("steps", StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".slip-steps li"));

        await cut.Find(".slip-report summary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".slip-steps li").Count), Settle);
    }

    [Fact]
    public async Task Start_over_confirms_when_the_slip_holds_more_than_one()
    {
        Slip.Add(Item());
        Slip.Add(Item(outcome: BoardRows.Away));
        var cut = RenderComponent<SlipPanel>();

        await Key(cut, "Start over").ClickAsync(new());

        Assert.Single(Alerts.Asked);
        Assert.Empty(Slip.Items);
    }
}

/// <summary>
/// Additions and removals on the slip are told apart by colour as well as by word: a dropped
/// card is a red toast with Undo, and every ready card wears the same Ready, the value carrying
/// its own colour.
/// </summary>
public class SlipRemovalTests : WagerTestContext
{
    private static SlipItem Item(int price = -110, double? ev = null, int gameId = BoardRows.GameId)
        => new(Guid.Empty, gameId, "Buffalo Bills at Kansas City Chiefs", DateTimeOffset.UtcNow.AddHours(3), "nfl",
            Markets.Moneyline, BoardRows.Home, null, "draftkings", price, DateTimeOffset.UtcNow, false, 50m, null, null, ev);

    [Fact]
    public async Task Dropping_a_card_is_a_red_toast_whose_Undo_puts_it_back_where_it_was()
    {
        Slip.Add(Item(-110, gameId: 1));
        var middle = Slip.Add(Item(-120, gameId: 2));
        Slip.Add(Item(-130, gameId: 3));
        var cut = RenderComponent<SlipPanel>();

        await cut.FindAll(".slip-card button.desk-btn--destructive")[1].ClickAsync(new());

        Assert.Equal(2, Slip.Items.Count);
        Assert.Equal($"Removed from the slip: {middle.Selection}.", LastToast.Message);
        Assert.Equal(DeskState.Negative, LastToast.State);
        Assert.Equal("Undo", LastToast.ActionLabel);

        PressToastKey();

        cut.WaitForAssertion(() => Assert.Equal(3, Slip.Items.Count));
        Assert.Equal(middle.Id, Slip.Items[1].Id);
    }

    [Fact]
    public async Task Start_over_has_an_Undo_that_brings_back_the_cards_in_order_and_the_parlay_money()
    {
        var first = Slip.Add(Item(-110, gameId: 1));
        var second = Slip.Add(Item(-120, gameId: 2));
        Slip.SetParlay(25m, 550m, "draftkings");
        var cut = RenderComponent<SlipPanel>();

        await cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith("Start over", StringComparison.Ordinal)).ClickAsync(new());

        Assert.Empty(Slip.Items);
        Assert.Equal("Undo", LastToast.ActionLabel);

        PressToastKey();

        cut.WaitForAssertion(() => Assert.Equal(2, Slip.Items.Count));
        Assert.Equal(first.Id, Slip.Items[0].Id);
        Assert.Equal(second.Id, Slip.Items[1].Id);
        Assert.Equal(25m, Slip.ParlayStake);
        Assert.Equal(550m, Slip.ParlayPriceQuoted);
        Assert.Equal("draftkings", Slip.ParlayBook);
    }

    [Fact]
    public void Ready_is_one_colour_and_the_value_carries_the_green()
    {
        Slip.Add(Item(-110, ev: 0.003, gameId: 1));
        Slip.Add(Item(-120, ev: -0.022, gameId: 2));
        var cut = RenderComponent<SlipPanel>();

        var tags = cut.FindAll(".slip-card .tag");
        Assert.All(tags, t => Assert.Equal("Ready", t.TextContent.Trim()));
        Assert.Single(tags.Select(t => t.ClassName).Distinct());

        var states = cut.FindAll(".slip-card__state");
        Assert.NotNull(states[0].QuerySelector(".up"));
        Assert.Null(states[1].QuerySelector(".up"));
    }
}
