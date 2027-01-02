using System.Globalization;
using System.Reflection;
using Bunit;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Ingestion.Services;
using XLines.Web.Components;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Performance window's words and figures. Its tables read in display names — "Spread",
/// "DraftKings" — under a first column named for what the rows are, and its money is signed with
/// a real minus rather than the regional format's accountant's parentheses. Read from the source
/// where the window needs a database to render; the bankroll row is rendered, with what a load
/// would have read placed on the panel and no JournalService behind it, so a write throws.
/// </summary>
public class PerformancePanelTests : DeskTestContext
{
    private static string Source() => PanelSource.Of("PerformancePanel");

    /// <summary>A loss is "−$20", never "($20)", whatever the machine's regional format says.</summary>
    [Fact]
    public void Money_carries_its_sign_and_its_thousands()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        try
        {
            // The window's money is the desk's (OddsText), whole dollars in its summaries.
            Assert.Equal("+$1,240", OddsText.Signed(1240m));
            Assert.Equal("−$20", OddsText.Signed(-20m));
            Assert.Equal("$0", OddsText.Signed(0m));
            Assert.Equal("$0", OddsText.Signed(-0.2m));

            Assert.Equal("$12,500", OddsText.Dollars(12500m));
            Assert.Equal("−$20", OddsText.Dollars(-20m));

            Assert.Equal("+12.3%", PerformancePanel.Percent(0.123m));
            Assert.Equal("−4.0%", PerformancePanel.Percent(-0.04m));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("h2h", "ML")]
    [InlineData("spread", "Spread")]
    [InlineData("total", "Total")]
    [InlineData("parlay", "Parlay")]
    [InlineData("other", "Other")]
    public void Markets_read_by_their_display_names(string key, string shown)
        => Assert.Equal(shown, PerformancePanel.MarketLabel(key));

    /// <summary>Books go by the desk's one map of names, in the tables and the Book picker alike.</summary>
    [Fact]
    public void Books_read_by_the_desks_one_map_of_names()
    {
        var source = Source();

        Assert.Contains("e => BookNames.Display(e.Book)", source);
        Assert.Contains("<XLines.Web.Components.Snippets.BookOptions Books=\"_books\" />", source);
        Assert.DoesNotContain("BookName(", source);
    }

    /// <summary>
    /// The three breakdowns name their first column for what the rows are, not "Key", and share
    /// one set of column classes so their figures line up down the page.
    /// </summary>
    [Fact]
    public void Breakdowns_name_their_first_column_and_share_widths()
    {
        var source = Source();

        Assert.DoesNotContain("Title=\"Key\"", source);
        Assert.Contains("@Breakdown(_byMarket, \"Market\")", source);
        Assert.Contains("@Breakdown(_bySport, \"Sport\")", source);
        Assert.Contains("@Breakdown(_byBook, \"Book\", netFirst: false)", source);
        Assert.Contains("Property=\"r => r.Label\" Title=\"@by\"", source);
        Assert.Contains("Class=\"perf-table\"", source);

        // No figure goes through C0, which follows the regional format.
        Assert.DoesNotContain(".ToString(\"C0\")", source);
    }

    /// <summary>The chart spans the column at its own proportions, and its summary keeps the span.</summary>
    [Fact]
    public void The_bankroll_chart_spans_its_column()
    {
        var source = Source();

        Assert.Contains("Height=\"auto\"", source);
        Assert.Contains("Class=\"perf-chart\"", source);
        Assert.Contains("Takeaway=\"@_takeaway\"", source);

        var css = Support.Sheets.App;
        Assert.Contains(".perf-chart .mud-chart svg.mud-chart-line { display: block; width: 100%; height: auto; margin: 0; }", css);
        Assert.Contains(".perf-chart .mud-chart text { font-size: var(--text-footnote); fill: var(--text-secondary); }", css);
    }

    private static void Set(object panel, string field, object? value)
    {
        for (var type = panel.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) is { } f)
            {
                f.SetValue(panel, value);
                return;
            }
        }

        throw new InvalidOperationException($"No field {field} on {panel.GetType().Name}.");
    }

    /// <summary>The section card whose bar names it <paramref name="title"/>.</summary>
    private static AngleSharp.Dom.IElement Card(IRenderedFragment panel, string title)
        => panel.FindAll("section.wsection")
            .Single(s => s.QuerySelector(".wgroup > .wgroup__bar > .wgroup__title")?.TextContent.Trim() == title);

    /// <summary>
    /// The sections are section cards in one card flow (the Desk's grouping contract): each named
    /// in the bar inside it, none under a rule standing above it, and the tiles above the flow
    /// rather than boxed in a card of their own. The curve is the large card beside the bankroll
    /// setting that leads the flow, so it is the flow's second card and takes the rest of the row.
    /// </summary>
    [Fact]
    public void The_sections_are_cards_in_a_flow()
    {
        var panel = RenderSettled();

        Assert.Empty(panel.FindAll(".perf .psection"));
        Assert.Empty(panel.FindAll(".perf .wgroup__head"));

        var cards = panel.FindAll(".perf > .wflow > section.wsection");
        Assert.Equal(
            new[]
            {
                "Bankroll", "Profit over settled bets", "By market", "By sport", "By book",
                "What CLV was measured against", "What value was measured against"
            },
            cards.Select(c => c.QuerySelector(".wgroup__title")!.TextContent.Trim()));
        Assert.All(cards, c => Assert.Equal(c.QuerySelector(".wgroup__title")!.Id, c.GetAttribute("aria-labelledby")));
        Assert.Contains("wsection--rest", cards[1].ClassName);
        Assert.All(cards.Skip(2), c => Assert.DoesNotContain("wsection--", c.ClassName));

        // The tiles stay one MetricRow above the flow, not a card around the tiles' own edges.
        Assert.Contains(panel.Find(".perf").Children, c => c.ClassList.Contains("metrics"));
        Assert.Empty(panel.FindAll(".wgroup .metrics"));
    }

    /// <summary>The window is no longer held to a 720px column; a table in a card draws no second frame.</summary>
    [Fact]
    public void The_cards_set_the_width_and_frame_their_tables()
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", "PerformancePanel.razor.css"));

        var app = Support.Sheets.App;
        Assert.Contains(".perf { container: perf / inline-size; }", app);
        // A table in a card is the Desk's rule, once (desk.css), not a copy in this window's sheet.
        var desk = Support.Sheets.Desk("desk.css");
        Assert.Contains(".wgroup .deskgrid .mud-table-body .mud-table-row:last-child > .mud-table-cell { border-bottom: 0; }", desk);
        Assert.DoesNotContain("mud-table-row:last-child", css);
    }

    /// <summary>
    /// The window with two settled bets read: the load itself fails (nothing serves the journal
    /// here), and the test places what it would have read and marks the panel loaded.
    /// </summary>
    private IRenderedComponent<PerformancePanel> RenderSettled()
    {
        var panel = RenderComponent<PerformancePanel>();
        panel.WaitForAssertion(() => Assert.NotEmpty(panel.FindAll(".empty--error")));

        Set(panel.Instance, "_anySettled", true);
        Set(panel.Instance, "_summary", new PerformanceSummary(2, 1, 1, 0, 200m, 10m));
        PanelProbe.MarkLoaded(panel.Instance);
        panel.Render();
        return panel;
    }

    /// <summary>
    /// The starting bankroll is a setting, so it is a row of a group: its name leads, the field
    /// and its key trail, and what the figure is for is the group's footer. It sat on the
    /// section's rule beside a label hidden from the screen reader, where a section's keys narrow
    /// what it shows and do not store anything.
    /// </summary>
    [Fact]
    public void Bankroll_is_a_setting_row()
    {
        var panel = RenderSettled();

        var section = Card(panel, "Bankroll");
        var row = section.QuerySelector(".wgroup__row--form")!;

        Assert.Equal("Starting bankroll", row.QuerySelector(".wgroup__label")!.TextContent.Trim());
        Assert.Equal("Starting bankroll", row.QuerySelector("input")!.GetAttribute("aria-label"));
        Assert.Contains("The curve starts here", section.QuerySelector(".wgroup__foot")!.TextContent);

        var set = row.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Set");
        Assert.DoesNotContain("desk-btn--filled", set.ClassName);

        Assert.Empty(panel.FindAll(".psection__keys .perf-bankroll"));
    }

    /// <summary>
    /// A Set that cannot be pressed says why in text on its row — a disabled key's title never
    /// shows — and the key is described by that sentence. A different figure clears both.
    /// </summary>
    [Fact]
    public void The_set_key_says_why_it_waits()
    {
        var panel = RenderSettled();
        Set(panel.Instance, "_bankrollInput", (decimal?)0m);
        panel.Render();

        var row = Card(panel, "Bankroll").QuerySelector(".keyrow")!;
        var reason = row.QuerySelector(".keyrow__reason")!;
        Assert.Equal("Type a different figure to set it.", reason.TextContent.Trim());

        var set = row.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Set");
        Assert.Equal(reason.Id, set.GetAttribute("aria-describedby"));
        Assert.Null(set.GetAttribute("title"));

        panel.Find("input[aria-label='Starting bankroll']").Change("500");

        Assert.Empty(panel.FindAll(".keyrow__reason"));
        Assert.Null(panel.FindAll("button").Single(b => b.TextContent.Trim() == "Set").GetAttribute("aria-describedby"));
    }

    /// <summary>A figure the journal would not store is said under the row, and stays in the field.</summary>
    [Fact]
    public void A_bankroll_that_fails_to_save_says_so()
    {
        var panel = RenderSettled();

        panel.Find("input[aria-label='Starting bankroll']").Change("500");
        panel.FindAll("button").Single(b => b.TextContent.Trim() == "Set").Click();

        panel.WaitForAssertion(() =>
            Assert.Contains("The bankroll was not saved. Try again.",
                Card(panel, "Bankroll").QuerySelector(".note")!.TextContent));
        Assert.Equal("500", panel.Find("input[aria-label='Starting bankroll']").GetAttribute("value"));
    }

    /// <summary>
    /// A journal held in memory that counts what Performance asks of it. Built on no database:
    /// the two reads the window makes are the ones overridden here, and anything else throws.
    /// </summary>
    private sealed class CountedJournal() : JournalService(null!, null!, TimeProvider.System)
    {
        public List<PerformanceFilter> Reads { get; } = [];

        public List<JournalEntry> Entries { get; } = [];

        public decimal Bankroll { get; init; }

        public override Task<PerformanceSet> PerformanceAsync(PerformanceFilter filter, CancellationToken ct = default)
        {
            Reads.Add(filter);
            var whole = new PerformanceSet(Entries.ToList(), Entries.Where(e => e.IsGraded).ToList());
            return Task.FromResult(Narrow(whole, filter));
        }

        public override Task<decimal> StartingBankrollAsync(CancellationToken ct = default) => Task.FromResult(Bankroll);
    }

    private static JournalEntry Won(string sport, string book) => new()
    {
        Game = new Game { Sport = new Sport { Key = sport, Name = sport.ToUpperInvariant() }, SeasonYear = 2026 },
        Market = "h2h",
        Outcome = "Home",
        Book = book,
        Stake = 100m,
        PriceTaken = 100,
        Result = EntryResult.Win,
        Payout = 200m,
        PlacedAt = DateTimeOffset.UtcNow.AddDays(-2),
        SettledAt = DateTimeOffset.UtcNow.AddDays(-1),
    };

    private CountedJournal UseJournal(decimal bankroll = 0m)
    {
        var journal = new CountedJournal { Bankroll = bankroll };
        journal.Entries.Add(Won("mlb", "draftkings"));
        journal.Entries.Add(Won("nfl", "fanduel"));
        Services.AddSingleton<JournalService>(journal);
        return journal;
    }

    /// <summary>
    /// One load is one read of the journal. It was two: the whole for the pickers, then the
    /// filtered set for the figures — a second trip for a subset of what the first brought back.
    /// </summary>
    [Fact]
    public void A_load_reads_the_journal_once()
    {
        var journal = UseJournal();

        var panel = RenderComponent<PerformancePanel>();
        panel.WaitForAssertion(() => Assert.Contains("2 bets", panel.Markup));

        Assert.Equal([new PerformanceFilter()], journal.Reads);
    }

    /// <summary>
    /// A filter narrows the figures from the one read, and the pickers keep coming from the
    /// whole, so choosing MLB still leaves NFL on the Sport switch to go back to.
    /// </summary>
    [Fact]
    public void A_filter_narrows_the_one_read_and_keeps_the_way_back()
    {
        var journal = UseJournal();

        var panel = RenderComponent<PerformancePanel>();
        panel.WaitForAssertion(() => Assert.Contains("2 bets", panel.Markup));

        panel.FindAll("[role=radiogroup][aria-label=Sport] [role=radio]")
            .Single(b => b.TextContent.Trim() == "MLB").Click();

        panel.WaitForAssertion(() => Assert.Contains("1 bet", panel.Markup));
        Assert.DoesNotContain("2 bets", panel.Markup);
        Assert.Equal([new PerformanceFilter(), new PerformanceFilter()], journal.Reads);

        var sports = panel.FindAll("[role=radiogroup][aria-label=Sport] [role=radio]")
            .Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(["All", "MLB", "NFL"], sports);
    }

    /// <summary>
    /// The bankroll is the starting figure and every settled bet, whatever is filtered: two bets
    /// won at $100 make $1,000 into $1,200 under MLB as under All. The curve of some of the bets
    /// is their profit, and is named so.
    /// </summary>
    [Fact]
    public void A_filter_leaves_the_bankroll_whole_and_the_curve_becomes_profit()
    {
        UseJournal(bankroll: 1000m);

        var panel = RenderComponent<PerformancePanel>();
        panel.WaitForAssertion(() => Assert.Contains("2 bets", panel.Markup));
        Assert.Contains("$1,200", panel.Find(".metrics").TextContent);
        Assert.NotNull(Card(panel, "Bankroll over settled bets"));

        panel.FindAll("[role=radiogroup][aria-label=Sport] [role=radio]")
            .Single(b => b.TextContent.Trim() == "MLB").Click();

        panel.WaitForAssertion(() => Assert.NotNull(Card(panel, "Profit over settled bets")));
        Assert.Contains("$1,200", panel.Find(".metrics").TextContent);
        Assert.Contains("from $1,000, over every bet", panel.Find(".metrics").TextContent);
    }

    /// <summary>
    /// The Book picker and the By book card lead with the main sportsbooks in their fixed order,
    /// the rest alphabetically after (ADR 0033, addendum 2026-11-27): the picker under two headings,
    /// the card in that order until a heading sorts it, rather than by Net.
    /// </summary>
    [Fact]
    public void The_book_picker_and_by_book_lead_with_the_main_sportsbooks()
    {
        var journal = new CountedJournal();
        foreach (var book in new[] { "pinnacle", "williamhill_us", "bovada", "fanduel", "ballybet", "draftkings" })
            journal.Entries.Add(Won("nfl", book));
        Services.AddSingleton<JournalService>(journal);

        var panel = RenderComponent<PerformancePanel>();
        panel.WaitForAssertion(() => Assert.Contains("6 bets", panel.Markup));

        var picker = panel.Find("select[aria-label=Book]");
        var groups = picker.QuerySelectorAll("optgroup");
        Assert.Equal(["Main sportsbooks", "More sportsbooks"], groups.Select(g => g.GetAttribute("label")));
        Assert.Equal(["DraftKings", "FanDuel", "Bally Bet", "Caesars"],
            groups[0].QuerySelectorAll("option").Select(o => o.TextContent.Trim()));
        Assert.Equal(["Bovada", "Pinnacle"], groups[1].QuerySelectorAll("option").Select(o => o.TextContent.Trim()));

        var byBook = Card(panel, "By book").QuerySelectorAll(".mud-table-body .mud-table-row")
            .Select(r => r.QuerySelector(".mud-table-cell")!.TextContent.Trim());
        Assert.Equal(["DraftKings", "FanDuel", "Bally Bet", "Caesars", "Bovada", "Pinnacle"], byBook);
    }
}
