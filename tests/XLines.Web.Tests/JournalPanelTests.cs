using Bunit;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Desk.Windowing;
using XLines.Web.Components;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Journal records new bets through the wager window and gives parlays to the slip; its own
/// form is for editing a parlay. Mostly read from the source: the Journal loads from the
/// database the moment it renders, and this project has none. Where the behaviour is the point —
/// a write that fails — it renders against the in-memory journal the parlay tests read through
/// the panel's virtual seams.
/// </summary>
public class JournalPanelTests : WagerTestContext
{
    private readonly JournalParlayTests.JournalOnHand _journal = new();

    public JournalPanelTests()
    {
        Services.AddSingleton(_journal);
        Services.AddSingleton<IDbContextFactory<XLinesDbContext>>(new JournalParlayTests.NoDatabase());
    }

    /// <summary>
    /// The Journal's source: its markup first, then its code-behind partials, the parlays ledger
    /// and the row wording it reads (JournalPanel*.cs, JournalParlays.razor, JournalDisplay.cs).
    /// </summary>
    internal static string Source()
    {
        var panels = Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels");

        var files = new List<string> { Path.Combine(panels, "JournalPanel.razor") };
        files.AddRange(Directory.EnumerateFiles(panels, "JournalPanel*.cs").Order(StringComparer.Ordinal));
        files.Add(Path.Combine(panels, "JournalParlays.razor"));
        files.Add(Path.Combine(panels, "JournalDisplay.cs"));

        return string.Join("\n", files.Select(File.ReadAllText));
    }

    /// <summary>A straight bet on the Chiefs, $50 at -110 with DraftKings, still pending.</summary>
    private static JournalEntry Pending()
    {
        var game = new Game
        {
            Id = 21,
            Sport = new Sport { Key = "nfl", Name = "NFL" },
            AwayTeam = new Team { Name = "Buffalo Bills", Abbrev = "BUF" },
            HomeTeam = new Team { Name = "Kansas City Chiefs", Abbrev = "KC" },
            StartsAt = DateTimeOffset.UtcNow.AddHours(4),
            Status = GameStatus.Scheduled,
            SeasonYear = 2026
        };

        return new JournalEntry
        {
            Id = 7,
            GameId = game.Id,
            Game = game,
            Market = Markets.Moneyline,
            Outcome = "Kansas City Chiefs",
            PriceTaken = -110,
            Stake = 50m,
            Book = "draftkings",
            PlacedAt = DateTimeOffset.UtcNow.AddHours(-1)
        };
    }

    /// <summary>
    /// A straight bet's Edit opens the wager window on the entry, not a form of the Journal's own:
    /// the window carries the entry's id and its price as typed, because the number taken is
    /// history and today's best price is not it.
    /// </summary>
    [Fact]
    public void Edit_on_a_straight_opens_the_wager_window_on_that_entry_at_its_price()
    {
        _journal.Entries.Add(Pending());

        var manager = Services.GetRequiredService<WindowManager>();
        var window = manager.Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        JournalParlayTests.RowAction(cut, "Edit");

        var wager = manager.Windows.Single(w => w.Definition.Key == WindowCatalog.Wager);
        Assert.Equal(7, wager.Parameters["EntryId"]);
        Assert.Equal("-110", wager.Parameters["PriceAmerican"]);
        Assert.Equal(21, wager.Parameters["GameId"]);
        Assert.Empty(cut.FindAll(".pform--grouped"));
        Assert.StartsWith("Edit wager", wager.Title);
    }

    /// <summary>The other writes catch theirs the same way, each saying which write did not happen.</summary>
    [Fact]
    public void Every_journal_write_says_when_it_did_not_happen()
    {
        var source = Source();

        foreach (var sentence in new[]
                 {
                     "The entry was not deleted. Try again.",
                     "The parlay was not deleted. Try again.",
                     "The result was not recorded. Try again.",
                     "Settlement did not run. Try again."
                 })
        {
            Assert.Contains($"_message = \"{sentence}\";", source);
        }
    }

    [Fact]
    public void Log_parlay_is_gone()
    {
        var source = Source();

        Assert.DoesNotContain("Log parlay", source);
        Assert.DoesNotContain("ParlayForm", source);
        Assert.DoesNotContain("SaveParlayAsync", source);
        Assert.DoesNotContain("FormMode.Parlay", source);
    }

    [Fact]
    public void The_slip_is_a_tab_of_the_journal_not_a_key_that_opens_a_window()
    {
        var source = Source();

        Assert.DoesNotContain("Open slip", source);
        Assert.Contains("<DeskTabs", source);
        Assert.Contains("<SlipPanel", source);
    }

    /// <summary>
    /// A parlay is built in Place wager's own window, by its kind switch, and logged from the slip:
    /// the Journal has no Build parlay door, and Settle is a key on the row, not an entry in the
    /// filter menu (owner, 2026-12-20).
    /// </summary>
    [Fact]
    public void Settle_is_a_key_beside_Place_wager_and_there_is_no_Build_parlay_door()
    {
        var source = Source();

        Assert.DoesNotContain("Build parlay", source);
        Assert.DoesNotContain("<SecondaryActions>", source);
        var actions = source[source.IndexOf("<Actions>", StringComparison.Ordinal)..source.IndexOf("</Actions>", StringComparison.Ordinal)];
        Assert.Contains("OnClick=\"SettleAsync\"", actions);
        Assert.Contains("<WagerKey Kind=\"WagerKind.Place\"", actions);
    }

    [Fact]
    public void An_entry_can_be_duplicated_into_the_wager_window_through_the_shared_door()
    {
        var source = Source();

        Assert.Contains("<DeskMenuItem Label=\"Duplicate\"", source);
        Assert.Contains("Manager.OpenWagerCopy(WagerPrefill.From(", source);
    }

    [Fact]
    public void Log_entry_opens_the_wager_window_and_there_is_no_second_new_entry_form()
    {
        var source = Source();

        Assert.Contains("Manager.Open(WindowCatalog.Find(WindowCatalog.Wager)!)", source);
        Assert.DoesNotContain("New entry", source);
        Assert.DoesNotContain("ShowEntryForm", source);

        var window = new WindowManager(new AppWindowCatalog()).Open(WindowCatalog.Find(WindowCatalog.Wager)!);
        Assert.Equal(typeof(BoardWager), window.Definition.ComponentType);
    }

    /// <summary>The disclaimer is the window's footnote, under the lists.</summary>
    [Fact]
    public void The_disclaimer_is_the_footnote()
    {
        var source = Source();

        Assert.Contains("<p class=\"wfoot journal-foot\">", source);
        Assert.True(source.IndexOf("journal-foot", StringComparison.Ordinal) > source.IndexOf("Title=\"Entries\"", StringComparison.Ordinal),
            "The disclaimer sits under the lists, not between the toolbar and the form.");
    }

    /// <summary>The straight-entry form is gone: a straight is edited in the wager window.</summary>
    [Fact]
    public void The_journal_has_no_straight_entry_form_of_its_own()
    {
        var source = Source();

        Assert.DoesNotContain("Title=\"Edit entry\"", source);
        Assert.DoesNotContain("FormMode.Entry", source);
        Assert.DoesNotContain("SaveEntryAsync", source);
        Assert.Contains("Manager.OpenWagerEdit(entry,", source);
    }

    /// <summary>
    /// A row carries two keys: Settle, and one Actions menu holding Edit, Duplicate and Delete,
    /// with Delete marked destructive (HIG 14). Three icon keys a row, each named only by a
    /// title, read as a toolbar in every row of the grid.
    /// </summary>
    [Fact]
    public void A_row_has_settle_and_one_actions_menu()
    {
        _journal.Entries.Add(Pending());
        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        var keys = cut.FindAll("tbody tr td:last-child button").Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(["Settle", "Actions"], keys);

        JournalParlayTests.ActionsKeys(cut)[0].Click();

        var items = cut.FindAll("[role=menu] .menu__item");
        Assert.Equal(["Edit", "Duplicate", "Delete…"], items.Select(i => i.QuerySelector(".menu__label")!.TextContent.Trim()));
        Assert.Contains("menu__item--destructive", items[2].ClassList);
        Assert.DoesNotContain("menu__item--destructive", items[0].ClassList);
    }

    /// <summary>
    /// Settling commits a result: a command, so a pull-down of commands rather than a pop-up
    /// of values that acted on change and snapped back to its placeholder (HIG pop-up buttons).
    /// Plain and small, because it sits in a row beside the row's other keys.
    /// </summary>
    [Fact]
    public void Settle_is_a_pull_down()
    {
        var source = Source();

        Assert.DoesNotContain("Settle…", source);
        Assert.Contains("<DeskPullDown Label=\"Settle\" Emphasis=\"DeskEmphasis.Plain\" Size=\"DeskKeySize.Small\"", source);

        foreach (var result in new[] { "Win", "Loss", "Push", "Void" })
            Assert.Contains($"<DeskMenuItem Label=\"{result}\" OnClick=\"@(() => SetResultAsync(context.Item.Id, EntryResult.{result}))\" />", source);

        // A parlay settles the same way, and offers a win only where there is a price to pay it at.
        Assert.Contains("<DeskMenuItem Label=\"Win\" OnClick=\"@(() => SetParlayResultAsync(context.Item, EntryResult.Win))\" />", source);
    }

    [Theory]
    [InlineData("JournalPanel.razor")]
    [InlineData("PerformancePanel.razor")]
    [InlineData("PlayersPanel.razor")]
    public void The_sport_filter_is_a_segment(string panel)
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", panel));

        // The desk's one sport picker, a segment (SportPickerTests), not a pop-up of its own.
        Assert.Contains("<SportPicker Sports=\"", source);
        Assert.DoesNotContain("All sports", source);
    }

    /// <summary>A narrow window keeps the toolbar on one line: the sport and book pickers fold into More.</summary>
    [Theory]
    [InlineData("JournalPanel.razor")]
    [InlineData("PerformancePanel.razor")]
    public void Sport_and_book_fold_into_more(string panel)
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", panel));
        var overflow = BoardToolbarTests.Slot(source, "Overflow");

        // The sport picker is a toolbar item with its folded label of its own (SportPickerTests).
        Assert.Contains("<SportPicker Sports=\"", overflow);
        Assert.Contains("All books", overflow);
        Assert.Contains("class=\"ptoolbar__label\" aria-hidden=\"true\">Book<", overflow);
    }

    /// <summary>
    /// Beside Performance, the Journal offered a Slip tab that opened onto "nothing on the slip".
    /// The tab keeps its place but is disabled while the slip is empty — named as such, and a
    /// click on it turns nothing — and comes alive the moment a wager is banked.
    /// </summary>
    [Fact]
    public void The_journals_slip_tab_is_disabled_while_the_slip_is_empty_and_live_once_a_bet_is_banked()
    {
        _journal.Entries.Add(Pending());
        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        var tabs = cut.FindAll("[role=tab]");
        Assert.Equal(["Entries", "Slip"], tabs.Select(t => t.TextContent.Trim()));
        Assert.True(tabs[1].HasAttribute("disabled"));
        Assert.Equal("true", tabs[1].GetAttribute("aria-disabled"));
        Assert.Equal("Slip: nothing here yet", tabs[1].GetAttribute("title"));

        tabs[1].Click();
        Assert.Equal("true", cut.FindAll("[role=tab]")[0].GetAttribute("aria-selected"));
        Assert.Empty(cut.FindAll(".slip-card"));

        cut.InvokeAsync(() => Slip.Add(new SlipItem(Guid.Empty, 7, "Buffalo Bills at Kansas City Chiefs",
            DateTimeOffset.UtcNow.AddHours(3), "nfl", Markets.Moneyline, "Kansas City Chiefs", null,
            "draftkings", -110m, DateTimeOffset.UtcNow, false, 50m, null, null, null)));

        cut.WaitForAssertion(() => Assert.False(cut.FindAll("[role=tab]")[1].HasAttribute("disabled")));
        Assert.Equal("1", cut.FindAll("[role=tab]")[1].QuerySelector(".badge")!.TextContent.Trim());
    }

    /// <summary>
    /// The list is ordered by the game, newest first, not by when the bet was placed: a bet
    /// placed on Monday for Sunday's game sits above one placed an hour ago on tonight's. The
    /// column says so — Game, its start, with the placement beneath it.
    /// </summary>
    [Fact]
    public void The_first_row_is_the_later_game_whenever_it_was_placed()
    {
        var tonight = Pending();
        var sunday = Pending();
        sunday.Id = 8;
        sunday.Game = new Game
        {
            Id = 22,
            Sport = new Sport { Key = "nfl", Name = "NFL" },
            AwayTeam = new Team { Name = "Dallas Cowboys", Abbrev = "DAL" },
            HomeTeam = new Team { Name = "Philadelphia Eagles", Abbrev = "PHI" },
            StartsAt = DateTimeOffset.UtcNow.AddDays(4),
            Status = GameStatus.Scheduled,
            SeasonYear = 2026
        };
        sunday.GameId = sunday.Game.Id;
        sunday.Outcome = "Philadelphia Eagles";
        sunday.PlacedAt = DateTimeOffset.UtcNow.AddDays(-2);
        _journal.Entries.AddRange([tonight, sunday]);   // read in placement order

        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        Assert.Equal("Closes", cut.FindAll("thead th").First().TextContent.Trim());
        var first = cut.FindAll("tbody tr").First().QuerySelector("td")!;
        Assert.Contains(DisplayTime.Stamp(sunday.Game.StartsAt), first.TextContent);
        // The placement is short under the close (JournalDisplay.Placed), its full stamp a tooltip.
        Assert.Equal(JournalDisplay.Placed(sunday.PlacedAt, sunday.Game.StartsAt), first.QuerySelector(".dim")!.TextContent.Trim());
        Assert.Equal("0", first.QuerySelector(".dim")!.GetAttribute("tabindex"));

        // The backed club by its short name beside its crest, the full name on the link.
        var selection = cut.FindAll("tbody tr").First().QuerySelector(".desklink")!;
        Assert.Contains("Eagles", selection.TextContent);
        Assert.DoesNotContain("Philadelphia", selection.QuerySelector(".desklink__label")!.TextContent);
        Assert.Equal("Philadelphia Eagles", selection.GetAttribute("title"));
    }

    /// <summary>
    /// Each ledger says its totals under its card: the count, the stake and what the settled rows
    /// netted. Two pending bets of $50 here, so no settled clause.
    /// </summary>
    [Fact]
    public void The_straight_bets_ledger_says_its_totals_under_the_card()
    {
        var second = Pending();
        second.Id = 8;
        _journal.Entries.AddRange([Pending(), second]);

        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        var foot = cut.Find("section[data-section-key=straight] > .wgroup > .wgroup__tail > p.wgroup__foot:not(.journal-folded)");
        Assert.Equal("2 bets · $100 staked · 2 pending", foot.TextContent.Trim());
    }

    /// <summary>
    /// A result picked on Settle is said back in a toast naming the bet, with Undo putting back the
    /// result the row had; the undo is said plainly, with no second Undo.
    /// </summary>
    [Fact]
    public void Settling_a_row_says_so_with_undo()
    {
        _journal.Entries.Add(Pending());

        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        cut.FindAll("button[aria-haspopup=menu]").First(b => b.TextContent.Trim() == "Settle").Click();
        cut.FindAll("[role=menu] .menu__item").First(i => i.QuerySelector(".menu__label")!.TextContent.Trim() == "Win").Click();

        cut.WaitForAssertion(() => Assert.Equal("Kansas City Chiefs ML settled as a win.", LastToast.Message), Settle);
        Assert.Equal("Undo", LastToast.ActionLabel);
        Assert.Equal(new[] { (7, EntryResult.Win) }, _journal.Results);

        PressToastKey();

        cut.WaitForAssertion(() => Assert.Equal("Kansas City Chiefs ML back to pending.", LastToast.Message), Settle);
        Assert.Null(LastToast.ActionLabel);
        Assert.Equal(new[] { (7, EntryResult.Win), (7, EntryResult.Pending) }, _journal.Results);
    }

    /// <summary>
    /// A bet logged against no tracked game has no start to show. Its Game cell used to fall back
    /// to the placement and print the same time on both lines; it says "No game", dim, and the
    /// placement once. Its stake is kept to the cent.
    /// </summary>
    [Fact]
    public void An_untracked_bet_says_no_game_and_its_placement_once()
    {
        using var dollars = new UsDollars();
        var untracked = Pending();
        untracked.GameId = null;
        untracked.Game = null;
        untracked.Market = "other";
        untracked.FreeTextMarket = "Player X over 1.5 receiving TDs";
        untracked.Stake = 12.5m;
        _journal.Entries.Add(untracked);

        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        var row = cut.FindAll("tbody tr").First();
        var cell = row.QuerySelector("td .journal-when")!;
        var lines = cell.QuerySelectorAll(".dim").Select(d => d.TextContent.Trim()).ToList();
        var placed = DisplayTime.Stamp(untracked.PlacedAt);

        Assert.Equal(["No game", $"placed {placed}"], lines);
        Assert.Equal(1, cell.TextContent.Split(placed).Length - 1);

        var headers = cut.FindAll("table").First().QuerySelectorAll("thead th").Select(h => h.TextContent.Trim()).ToList();
        Assert.Equal("$12.50", row.QuerySelectorAll("td")[headers.IndexOf("Stake")].TextContent.Trim());
    }

    /// <summary>Settle and Place wager are both on the row, in the slot that never folds into More.</summary>
    [Fact]
    public void Journal_keys_stay_on_the_row()
    {
        var actions = BoardToolbarTests.Slot(Source(), "Actions");

        Assert.Contains("OnClick=\"SettleAsync\"", actions);
        Assert.Contains("OnClick=\"OpenWager\"", actions);
    }

    /// <summary>A selection on a tracked game names the other side beneath it, and the score once it is final.</summary>
    [Fact]
    public void A_selection_names_the_opponent_and_shows_the_final_from_its_side()
    {
        var entry = Pending();
        entry.Game!.Status = GameStatus.Final;
        entry.Game.HomeScore = 27;
        entry.Game.AwayScore = 20;
        _journal.Entries.Add(entry);

        var manager = Services.GetRequiredService<WindowManager>();
        var window = manager.Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".journal-opp")));

        var line = cut.Find(".journal-opp");
        Assert.Contains("vs Bills", line.TextContent);
        Assert.Contains("W", line.QuerySelector(".journal-opp__result")!.TextContent);
        Assert.Contains("27-20", line.TextContent);
    }

    /// <summary>The Actions key reads the word, then the dots; the chevron is not drawn beside them.</summary>
    [Fact]
    public void Actions_reads_the_label_then_the_dots()
    {
        _journal.Entries.Add(Pending());

        var manager = Services.GetRequiredService<WindowManager>();
        var window = manager.Open(WindowCatalog.Find(WindowCatalog.Journal)!);
        var cut = RenderComponent<JournalParlayTests.JournalUnderTest>(p => p.AddCascadingValue("WindowId", window.Id));
        cut.WaitForAssertion(() => Assert.NotEmpty(JournalParlayTests.ActionsKeys(cut)));

        var html = JournalParlayTests.ActionsKeys(cut)[0].InnerHtml;
        Assert.True(html.IndexOf("Actions", StringComparison.Ordinal) < html.IndexOf("<svg", StringComparison.Ordinal));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<svg"));
    }
}
