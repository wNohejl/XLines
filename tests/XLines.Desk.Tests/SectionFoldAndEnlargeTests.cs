using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using XLines.Desk.Primitives;
using XLines.Desk.Testing;
using XLines.Desk.Windowing;

namespace XLines.Desk.Tests;

/// <summary>
/// Every section card on the desk folds and enlarges the same way (ADR 0032, addendum 2026-12-10):
/// a keyed card's title is a disclosure in its bar, folded it is its bar and one line, an enlargeable
/// card fills its window with every other card set aside, folds are remembered per kind of window in
/// the saved layout, and an enlargement is the window's own while it is open.
/// </summary>
public class SectionFoldAndEnlargeTests : DeskTestContext
{
    private WindowManager Manager => Services.GetRequiredService<WindowManager>();

    private WindowInstance OpenWindow(string key = FakeWindowCatalog.One)
    {
        var catalog = Services.GetRequiredService<IWindowCatalog>();
        return key == FakeWindowCatalog.One
            ? Manager.Open(catalog.Find(key)!)
            : Manager.Open(catalog.Find(key)!, new Dictionary<string, object> { ["Id"] = Guid.NewGuid().ToString() });
    }

    /// <summary>What a card tells its content, drawn where a test can read it.</summary>
    private sealed class Probe : ComponentBase
    {
        [CascadingParameter] public DeskSectionState? State { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "class", "probe");
            builder.AddAttribute(2, "data-state", State is null ? "none" : $"{State.Key}:{State.Enlarged}:{State.Depth}");
            builder.CloseElement();
        }
    }

    private sealed record Card(
        string Title,
        string? Key,
        bool Enlargeable = false,
        bool StartsCollapsed = false,
        string? Summary = null,
        string? Keys = null,
        bool KeepAlive = false,
        bool? Collapsible = null,
        bool Cards = false);

    private static RenderFragment Cards(params Card[] cards) => builder =>
    {
        var seq = 0;
        foreach (var card in cards)
        {
            builder.OpenComponent<FormGroup>(seq++);
            builder.AddAttribute(seq++, nameof(FormGroup.Title), card.Title);
            builder.AddAttribute(seq++, nameof(FormGroup.Key), card.Key);
            builder.AddAttribute(seq++, nameof(FormGroup.Enlargeable), card.Enlargeable);
            builder.AddAttribute(seq++, nameof(FormGroup.StartsCollapsed), card.StartsCollapsed);
            builder.AddAttribute(seq++, nameof(FormGroup.KeepAlive), card.KeepAlive);
            builder.AddAttribute(seq++, nameof(FormGroup.Collapsible), card.Collapsible);
            builder.AddAttribute(seq++, nameof(FormGroup.Cards), card.Cards);
            builder.AddAttribute(seq++, nameof(FormGroup.Footer), (RenderFragment)(b => b.AddContent(0, $"{card.Title} footer.")));
            if (card.Summary is { } summary)
                builder.AddAttribute(seq++, nameof(FormGroup.Summary), (RenderFragment)(b => b.AddContent(0, summary)));
            else
                seq++;
            if (card.Keys is { } keys)
                builder.AddAttribute(seq++, nameof(FormGroup.Keys), (RenderFragment)(b => b.AddMarkupContent(0, keys)));
            else
                seq++;
            builder.AddAttribute(seq++, nameof(FormGroup.ChildContent), (RenderFragment)(b =>
            {
                b.AddMarkupContent(0, $"<div class=\"wgroup__row\">{card.Title} row</div>");
                b.OpenComponent<Probe>(1);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        }
    };

    private IRenderedComponent<CascadingValue<string>> InWindow(WindowInstance window, params Card[] cards)
        => RenderComponent<CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .AddChildContent(Cards(cards)));

    private static AngleSharp.Dom.IElement Section(IRenderedFragment cut, string key)
        => cut.Find($"section.wsection[data-section-key='{key}']");

    // ---- Folding ------------------------------------------------------------------------------

    [Fact]
    public void A_keyed_card_s_title_is_a_disclosure_button_in_its_heading()
    {
        var cut = InWindow(OpenWindow(), new Card("Lines", "lines"));

        var section = Section(cut, "lines");
        var heading = section.QuerySelector(".wgroup > .wgroup__bar > h3.wgroup__title")!;
        var button = heading.QuerySelector(":scope > button.wgroup__disclose")!;

        Assert.Equal("button", button.GetAttribute("type"));
        Assert.Equal("true", button.GetAttribute("aria-expanded"));
        Assert.Equal(section.QuerySelector(":scope > .wgroup")!.Id, button.GetAttribute("aria-controls"));
        Assert.Equal("true", button.QuerySelector(".wgroup__mark")!.GetAttribute("aria-hidden"));
        Assert.Equal("Lines", heading.TextContent.Trim());
        Assert.Equal(heading.Id, section.GetAttribute("aria-labelledby"));
    }

    [Fact]
    public void Folded_the_card_is_its_bar_and_summary_and_draws_nothing_below()
    {
        var cut = InWindow(OpenWindow(), new Card("Plays", "plays", Summary: "12 plays · last: punt"));

        Assert.Empty(cut.FindAll(".wgroup__summary"));
        cut.Find("button.wgroup__disclose").Click();

        var section = Section(cut, "plays");
        Assert.True(section.HasAttribute("data-collapsed"));
        Assert.Equal("false", cut.Find("button.wgroup__disclose").GetAttribute("aria-expanded"));
        Assert.Equal("12 plays · last: punt", cut.Find("button.wgroup__disclose > .wgroup__summary").TextContent);

        // The bar alone: no rows, no footer, nothing the rows would have drawn.
        Assert.Equal(["wgroup__bar"], section.QuerySelector(":scope > .wgroup")!.Children.Select(c => c.ClassName!));
        Assert.Empty(section.QuerySelectorAll(".wgroup__foot"));
        Assert.Empty(cut.FindAll(".probe"));

        cut.Find("button.wgroup__disclose").Click();
        Assert.NotNull(cut.Find(".probe"));
        Assert.False(Section(cut, "plays").HasAttribute("data-collapsed"));
    }

    [Fact]
    public void A_card_without_a_key_or_told_not_to_does_not_fold()
    {
        var cut = InWindow(OpenWindow(), new Card("Plain", null), new Card("Form", "form", Collapsible: false));

        Assert.Empty(cut.FindAll("button.wgroup__disclose"));
        Assert.Equal(2, cut.FindAll("h3.wgroup__title").Count);
    }

    [Fact]
    public void A_card_can_start_folded_and_the_bar_s_keys_keep_their_own_presses()
    {
        var cut = InWindow(OpenWindow(),
            new Card("Head to head", "h2h", StartsCollapsed: true, Summary: "Level 2–2", Keys: "<button type=\"button\" class=\"own\">Open</button>"));

        Assert.Equal("false", cut.Find("button.wgroup__disclose").GetAttribute("aria-expanded"));
        Assert.Equal("Level 2–2", cut.Find(".wgroup__summary").TextContent);

        // The keys sit beside the disclosure, not inside it, and the bar itself takes no press: a
        // key's click reaches no handler of the card's, so it can fold nothing.
        var own = cut.Find(".wgroup__bar > .wgroup__keys > button.own");
        Assert.Null(own.Closest("button.wgroup__disclose"));
        Assert.Throws<MissingEventHandlerException>(() => own.Click());
        Assert.Equal("false", cut.Find("button.wgroup__disclose").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void A_card_that_keeps_its_rows_alive_keeps_them_drawn_while_folded()
    {
        var cut = InWindow(OpenWindow(), new Card("Timeline", "timeline", KeepAlive: true));

        cut.Find("button.wgroup__disclose").Click();

        Assert.True(Section(cut, "timeline").HasAttribute("data-collapsed"));
        Assert.NotNull(cut.Find(".probe"));
    }

    [Fact]
    public void Option_click_folds_and_unfolds_every_card_in_the_window()
    {
        var cut = InWindow(OpenWindow(), new Card("One", "one"), new Card("Two", "two"), new Card("Three", "three"));

        cut.FindAll("button.wgroup__disclose")[1].Click(new MouseEventArgs { AltKey = true });
        Assert.All(cut.FindAll("button.wgroup__disclose"), b => Assert.Equal("false", b.GetAttribute("aria-expanded")));

        cut.FindAll("button.wgroup__disclose")[0].Click(new MouseEventArgs { AltKey = true });
        Assert.All(cut.FindAll("button.wgroup__disclose"), b => Assert.Equal("true", b.GetAttribute("aria-expanded")));
    }

    [Fact]
    public void A_card_outside_a_window_still_folds_and_offers_no_enlarging()
    {
        var cut = RenderComponent<FormGroup>(p => p
            .Add(x => x.Title, "Loose")
            .Add(x => x.Key, "loose")
            .Add(x => x.Enlargeable, true)
            .AddChildContent("<div class=\"wgroup__row\">row</div>"));

        Assert.Empty(cut.FindAll("button.wgroup__enlarge"));
        cut.Find("button.wgroup__disclose").Click();
        Assert.Empty(cut.FindAll(".wgroup__row"));
    }

    // ---- Enlarging ----------------------------------------------------------------------------

    [Fact]
    public void Only_a_card_that_asks_offers_to_enlarge()
    {
        var cut = InWindow(OpenWindow(), new Card("Chart", "chart", Enlargeable: true), new Card("Form", "form"));

        Assert.NotNull(Section(cut, "chart").QuerySelector(".wgroup__bar > button.wgroup__enlarge"));
        Assert.Null(Section(cut, "form").QuerySelector("button.wgroup__enlarge"));

        var key = cut.Find("button.wgroup__enlarge");
        Assert.Equal("Enlarge Chart", key.GetAttribute("aria-label"));
        Assert.Equal("true", key.QuerySelector("svg")!.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Enlarged_the_card_stands_alone_and_its_content_hears_it()
    {
        var cut = InWindow(OpenWindow(),
            new Card("Lines", "lines"),
            new Card("Box score", "box", Enlargeable: true),
            new Card("Bets", "bets"));

        Assert.Equal("box:False:0", Section(cut, "box").QuerySelector(".probe")!.GetAttribute("data-state"));

        cut.Find("button.wgroup__enlarge").Click();

        var box = Section(cut, "box");
        Assert.True(box.HasAttribute("data-enlarged"));
        Assert.False(box.HasAttribute("hidden"));
        Assert.Equal("box:True:0", box.QuerySelector(".probe")!.GetAttribute("data-state"));
        Assert.True(Section(cut, "lines").HasAttribute("hidden"));
        Assert.True(Section(cut, "bets").HasAttribute("hidden"));

        var back = box.QuerySelector("button.wgroup__enlarge")!;
        Assert.Equal("Back to all sections", back.GetAttribute("aria-label"));
        Assert.Equal("All sections", back.QuerySelector(".wgroup__enlarge-word")!.TextContent);
        Assert.Equal("Escape", back.GetAttribute("aria-keyshortcuts"));

        // Enlarged, the card shows its rows: there is no folding it while it fills the window.
        Assert.Empty(box.QuerySelectorAll("button.wgroup__disclose"));
    }

    [Fact]
    public void Escape_puts_every_card_back_and_focus_returns_to_the_key()
    {
        var cut = InWindow(OpenWindow(), new Card("Lines", "lines"), new Card("Chart", "chart", Enlargeable: true));

        cut.Find("button.wgroup__enlarge").Click();
        JSInterop.VerifyFocusAsyncInvoke(calledTimes: 1);

        Section(cut, "chart").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.False(Section(cut, "chart").HasAttribute("data-enlarged"));
        Assert.False(Section(cut, "lines").HasAttribute("hidden"));
        Assert.Equal("Enlarge Chart", cut.Find("button.wgroup__enlarge").GetAttribute("aria-label"));
        JSInterop.VerifyFocusAsyncInvoke(calledTimes: 2);
    }

    [Fact]
    public void A_key_other_than_escape_does_not_restore()
    {
        var cut = InWindow(OpenWindow(), new Card("Chart", "chart", Enlargeable: true), new Card("Lines", "lines"));

        cut.Find("button.wgroup__enlarge").Click();
        Section(cut, "chart").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.True(Section(cut, "chart").HasAttribute("data-enlarged"));
    }

    [Fact]
    public void One_card_per_window_is_enlarged_and_enlarging_another_swaps()
    {
        var window = OpenWindow();
        var cut = InWindow(window, new Card("A", "a", Enlargeable: true), new Card("B", "b", Enlargeable: true));

        Section(cut, "a").QuerySelector("button.wgroup__enlarge")!.Click();
        Assert.True(Section(cut, "a").HasAttribute("data-enlarged"));

        // The other card is set aside, so its key is reached by the window's own state.
        cut.InvokeAsync(() => Manager.Sections.SetEnlarged(window.Id, FakeWindowCatalog.One, "b"));

        Assert.False(Section(cut, "a").HasAttribute("data-enlarged"));
        Assert.True(Section(cut, "a").HasAttribute("hidden"));
        Assert.True(Section(cut, "b").HasAttribute("data-enlarged"));
        Assert.Single(cut.FindAll("section[data-enlarged]"));
    }

    [Fact]
    public void A_card_inside_a_card_offers_no_enlarging_and_is_never_set_aside()
    {
        var window = OpenWindow();
        var cut = RenderComponent<CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .AddChildContent<FormGroup>(outer => outer
                .Add(x => x.Title, "Outer")
                .Add(x => x.Key, "outer")
                .Add(x => x.Enlargeable, true)
                .AddChildContent(Cards(new Card("Inner", "inner", Enlargeable: true)))));

        var inner = Section(cut, "inner");
        Assert.Null(inner.QuerySelector("button.wgroup__enlarge"));
        Assert.Equal("inner:False:1", inner.QuerySelector(".probe")!.GetAttribute("data-state"));

        Section(cut, "outer").QuerySelector(":scope > .wgroup > .wgroup__bar > button.wgroup__enlarge")!.Click();
        Assert.False(Section(cut, "inner").HasAttribute("hidden"));
    }

    [Fact]
    public void A_section_of_cards_is_an_unframed_header_that_folds_and_enlarges()
    {
        var cut = InWindow(OpenWindow(), new Card("Box score", "box", Enlargeable: true, Cards: true), new Card("Lines", "lines"));

        var box = Section(cut, "box");
        Assert.Contains("wsection--cards", box.ClassList);
        Assert.Empty(box.QuerySelectorAll(":scope > .wgroup"));
        Assert.NotNull(box.QuerySelector(":scope > .wgroup__bar > h3.wgroup__title > button.wgroup__disclose"));
        Assert.NotNull(box.QuerySelector(":scope > .wsection__cards .probe"));

        box.QuerySelector("button.wgroup__disclose")!.Click();
        Assert.Empty(Section(cut, "box").QuerySelectorAll(".probe"));
    }

    // ---- Remembered ---------------------------------------------------------------------------

    [Fact]
    public void A_fold_survives_the_layout_being_written_down_and_read_back_and_an_enlargement_does_not()
    {
        var window = OpenWindow();
        var cut = InWindow(window, new Card("Lines", "lines"), new Card("Chart", "chart", Enlargeable: true));
        Section(cut, "lines").QuerySelector("button.wgroup__disclose")!.Click();
        cut.Find("button.wgroup__enlarge").Click();

        var json = Manager.Capture().Serialise();
        Assert.DoesNotContain("enlarged", json, StringComparison.OrdinalIgnoreCase);

        var layout = DeskLayout.Parse(json)!;
        var saved = Assert.Contains(FakeWindowCatalog.One, layout.Sections!);
        Assert.True(saved.Collapsed!["lines"]);

        var after = new WindowManager(Services.GetRequiredService<IWindowCatalog>());
        after.Restore(layout);
        var restored = after.Windows.Single();

        Assert.True(after.Sections.IsCollapsed(restored.Id, FakeWindowCatalog.One, "lines", byDefault: false));
        after.Sections.Register(restored.Id, FakeWindowCatalog.One, "chart", collapsible: true, byDefault: false, enlargeable: true);
        Assert.Null(after.Sections.Enlarged(restored.Id, FakeWindowCatalog.One));
    }

    /// <summary>
    /// The review's fault (2026-12-11): the enlargement was remembered for the kind of window, so the
    /// next Game window opened showing Lines and nothing else. A new window opens with every card in
    /// place; the folds are still the kind's.
    /// </summary>
    [Fact]
    public void A_new_window_of_the_kind_opens_with_nothing_enlarged_and_the_kind_s_folds()
    {
        var first = OpenWindow(FakeWindowCatalog.Two);
        var sections = Manager.Sections;
        sections.Register(first.Id, FakeWindowCatalog.Two, "lines", collapsible: true, byDefault: false, enlargeable: true);
        sections.Register(first.Id, FakeWindowCatalog.Two, "h2h", collapsible: true, byDefault: false);
        sections.SetCollapsed(first.Id, FakeWindowCatalog.Two, "h2h", collapsed: true, byDefault: false);
        sections.SetEnlarged(first.Id, FakeWindowCatalog.Two, "lines");
        Assert.Equal("lines", sections.Enlarged(first.Id, FakeWindowCatalog.Two));

        var second = OpenWindow(FakeWindowCatalog.Two);
        var cut = RenderComponent<CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, second.Id)
            .AddChildContent(Cards(new Card("Lines", "lines", Enlargeable: true), new Card("H2h", "h2h"))));

        Assert.Empty(cut.FindAll("section[data-enlarged]"));
        Assert.Empty(cut.FindAll("section[hidden]"));
        Assert.True(Section(cut, "h2h").HasAttribute("data-collapsed"));

        // The first window keeps its own until it closes, and then it goes with it.
        Assert.Equal("lines", sections.Enlarged(first.Id, FakeWindowCatalog.Two));
        cut.InvokeAsync(() => Manager.Close(first.Id));
        Assert.Null(sections.Enlarged(first.Id, FakeWindowCatalog.Two));
    }

    [Fact]
    public void Only_a_choice_that_differs_from_the_card_s_default_is_written_down()
    {
        var window = OpenWindow();
        var cut = InWindow(window, new Card("Lines", "lines"), new Card("H2h", "h2h", StartsCollapsed: true));

        Assert.Null(Manager.Capture().Sections);

        // Folded and back again: nothing differs, so nothing is kept.
        Section(cut, "lines").QuerySelector("button.wgroup__disclose")!.Click();
        Section(cut, "lines").QuerySelector("button.wgroup__disclose")!.Click();
        Assert.Null(Manager.Capture().Sections);

        // A card folded by default and opened is the choice kept, as "not folded".
        Section(cut, "h2h").QuerySelector("button.wgroup__disclose")!.Click();
        Assert.False(Manager.Capture().Sections![FakeWindowCatalog.One].Collapsed!["h2h"]);
    }

    [Fact]
    public void A_layout_from_before_that_carries_an_enlargement_is_read_and_the_enlargement_ignored()
    {
        var layout = DeskLayout.Parse(
            "{\"version\":1,\"maxConcurrentWindows\":3,\"windows\":[{\"key\":\"one\",\"weight\":1,\"minimised\":false}],"
            + "\"sections\":{\"one\":{\"collapsed\":{\"lines\":true},\"enlarged\":\"chart\"}}}")!;
        Manager.Restore(layout);
        var window = Manager.Windows.Single();

        var cut = InWindow(window, new Card("Lines", "lines"), new Card("Chart", "chart", Enlargeable: true));

        Assert.Empty(cut.FindAll("section[hidden]"));
        Assert.Empty(cut.FindAll("section[data-enlarged]"));
        Assert.Null(Manager.Sections.Enlarged(window.Id, FakeWindowCatalog.One));
        Assert.True(Section(cut, "lines").HasAttribute("data-collapsed"));
    }

    [Fact]
    public void When_the_enlarged_card_leaves_the_page_the_others_come_back()
    {
        var window = OpenWindow();
        var cut = RenderComponent<CascadingValue<string>>(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .AddChildContent(Cards(new Card("Lines", "lines"), new Card("Chart", "chart", Enlargeable: true))));

        cut.Find("button.wgroup__enlarge").Click();
        Assert.True(Section(cut, "lines").HasAttribute("hidden"));

        cut.SetParametersAndRender(p => p
            .Add(x => x.Name, "WindowId")
            .Add(x => x.Value, window.Id)
            .AddChildContent(Cards(new Card("Lines", "lines"))));

        Assert.False(Section(cut, "lines").HasAttribute("hidden"));
    }

    // ---- Following the card's parameters --------------------------------------------------------

    private IRenderedComponent<CascadingValue<string>> Redraw(IRenderedComponent<CascadingValue<string>>? cut, WindowInstance window, RenderFragment content)
    {
        if (cut is null)
        {
            return RenderComponent<CascadingValue<string>>(p => p
                .Add(x => x.Name, "WindowId").Add(x => x.Value, window.Id).AddChildContent(content));
        }

        cut.SetParametersAndRender(p => p
            .Add(x => x.Name, "WindowId").Add(x => x.Value, window.Id).AddChildContent(content));
        return cut;
    }

    /// <summary>
    /// Ops' open alerts are enlargeable only while there are some (the review, 2026-12-11): a card
    /// that became enlargeable after its first render kept what it said then, so its key did nothing.
    /// </summary>
    [Fact]
    public void A_card_that_becomes_enlargeable_after_its_first_render_enlarges()
    {
        var window = OpenWindow();
        var cut = Redraw(null, window, Cards(new Card("Lines", "lines"), new Card("Alerts", "alerts", Enlargeable: false)));
        Assert.Empty(cut.FindAll("button.wgroup__enlarge"));

        cut = Redraw(cut, window, Cards(new Card("Lines", "lines"), new Card("Alerts", "alerts", Enlargeable: true)));
        cut.Find("button.wgroup__enlarge").Click();

        Assert.True(Section(cut, "alerts").HasAttribute("data-enlarged"));
        Assert.True(Section(cut, "lines").HasAttribute("hidden"));
    }

    /// <summary>
    /// Enlarged, and then the last alert clears: the card loses its restore key and its Escape, so the
    /// window puts every card back rather than standing aside for a card that cannot be restored.
    /// </summary>
    [Fact]
    public void An_enlarged_card_that_stops_being_enlargeable_puts_every_card_back()
    {
        var window = OpenWindow();
        var cut = Redraw(null, window, Cards(new Card("Lines", "lines"), new Card("Alerts", "alerts", Enlargeable: true)));
        cut.Find("button.wgroup__enlarge").Click();
        Assert.True(Section(cut, "lines").HasAttribute("hidden"));

        cut = Redraw(cut, window, Cards(new Card("Lines", "lines"), new Card("Alerts", "alerts", Enlargeable: false)));

        Assert.Empty(cut.FindAll("section[hidden]"));
        Assert.False(Section(cut, "alerts").HasAttribute("data-enlarged"));
        Assert.Null(Manager.Sections.Enlarged(window.Id, FakeWindowCatalog.One));

        // Put back, not merely out of view: offered again, it is not enlarged until pressed.
        cut = Redraw(cut, window, Cards(new Card("Lines", "lines"), new Card("Alerts", "alerts", Enlargeable: true)));
        Assert.Empty(cut.FindAll("section[data-enlarged]"));
    }

    /// <summary>
    /// The Game window draws paired branches under one key ("players", "lines"), one enlargeable and
    /// one not: each a card of its own. Enlarged on the one, and the window swaps to the other, every
    /// card comes back rather than the key keeping the first card's answer.
    /// </summary>
    [Fact]
    public void Paired_branches_under_one_key_each_say_their_own_and_a_swap_while_enlarged_restores()
    {
        var window = OpenWindow();

        RenderFragment Branch(bool table) => builder =>
        {
            // Two places in the tree, so two components, as an @if and its @else are.
            if (table)
                builder.OpenComponent<FormGroup>(10);
            else
                builder.OpenComponent<FormGroup>(20);

            builder.AddAttribute(1, nameof(FormGroup.Title), table ? "Box score" : "Players");
            builder.AddAttribute(2, nameof(FormGroup.Key), "players");
            builder.AddAttribute(3, nameof(FormGroup.Enlargeable), table);
            builder.AddAttribute(4, nameof(FormGroup.ChildContent), (RenderFragment)(b => b.AddMarkupContent(0, "<div class=\"wgroup__row\">row</div>")));
            builder.CloseComponent();
            builder.AddContent(30, Cards(new Card("Lines", "lines")));
        };

        var cut = Redraw(null, window, Branch(table: false));
        Assert.Empty(Section(cut, "players").QuerySelectorAll("button.wgroup__enlarge"));

        cut = Redraw(cut, window, Branch(table: true));
        Section(cut, "players").QuerySelector("button.wgroup__enlarge")!.Click();
        Assert.True(Section(cut, "lines").HasAttribute("hidden"));

        cut = Redraw(cut, window, Branch(table: false));
        Assert.Empty(cut.FindAll("section[hidden]"));
        Assert.Null(Manager.Sections.Enlarged(window.Id, FakeWindowCatalog.One));
    }

    [Fact]
    public void Two_windows_of_one_kind_fold_apart_and_the_next_opens_as_the_last_was_left()
    {
        var first = OpenWindow(FakeWindowCatalog.Two);
        var second = OpenWindow(FakeWindowCatalog.Two);
        var sections = Manager.Sections;

        // Both windows are drawn, so each has its card in hand before either is folded.
        sections.Register(first.Id, FakeWindowCatalog.Two, "lines", collapsible: true, byDefault: false);
        sections.Register(second.Id, FakeWindowCatalog.Two, "lines", collapsible: true, byDefault: false);
        sections.SetCollapsed(first.Id, FakeWindowCatalog.Two, "lines", collapsed: true, byDefault: false);

        Assert.False(sections.IsCollapsed(second.Id, FakeWindowCatalog.Two, "lines", byDefault: false));

        var third = OpenWindow(FakeWindowCatalog.Two);
        Assert.True(sections.IsCollapsed(third.Id, FakeWindowCatalog.Two, "lines", byDefault: false));
    }

    [Fact]
    public void A_layout_from_before_sections_reads_as_every_card_at_its_default()
    {
        var layout = DeskLayout.Parse("""{"version":1,"maxConcurrentWindows":3,"windows":[{"key":"one","weight":1,"minimised":false}]}""")!;
        Assert.Null(layout.Sections);

        var manager = new WindowManager(Services.GetRequiredService<IWindowCatalog>());
        manager.Restore(layout);

        var id = manager.Windows.Single().Id;
        Assert.False(manager.Sections.IsCollapsed(id, FakeWindowCatalog.One, "lines", byDefault: false));
        Assert.True(manager.Sections.IsCollapsed(id, FakeWindowCatalog.One, "h2h", byDefault: true));
    }
}

/// <summary>
/// The stylesheet's side of folding and enlarging: an enlarged card fills the row and the window,
/// everything outside it stands aside, the press is a ring-focused control, and motion stills under
/// reduced motion.
/// </summary>
public class SectionFoldAndEnlargeCssTests
{
    private static string Css => DeskConventions.WithoutComments(Support.DeskCss.Sheet("desk.css"));

    private static string Rule(string selector)
    {
        var match = System.Text.RegularExpressions.Regex.Match(Css, @"(?m)^" + System.Text.RegularExpressions.Regex.Escape(selector) + @"\s*\{[^}]*\}");
        Assert.True(match.Success, $"{selector} is not declared");
        return match.Value;
    }

    [Fact]
    public void An_enlarged_card_takes_the_whole_row_and_the_window_s_height()
    {
        Assert.Contains("grid-column: 1 / -1", Rule(".wflow > .wsection[data-enlarged]"));
        Assert.Contains("min-height: 100cqh", Rule(".wsection[data-enlarged]"));
        Assert.Contains("container-type: size", Rule(".win__body:has(.wsection[data-enlarged])"));
        Assert.Contains("display: none", Rule(".wsection[hidden]"));
        Assert.Contains(":not(.wsection[data-enlarged], :has(.wsection[data-enlarged]),", Css);
    }

    /// <summary>
    /// The review's fault (2026-12-11): the rule set aside everything beside the enlarged card's line
    /// of ancestors — the Gamecast's score head and its live announcer, a failure's Retry, the form an
    /// Edit inside the card opened. What is marked to stay and every live region are spared, and a
    /// wrapper kept for what it holds is trimmed down to that.
    /// </summary>
    [Fact]
    public void What_stays_and_every_live_region_are_never_set_aside_while_a_card_is_enlarged()
    {
        const string spared = "[data-section-stay], [role=\"status\"], [role=\"alert\"], [aria-live]";

        var setAside = System.Text.RegularExpressions.Regex.Matches(Css, @"(?m)^[^{}\n]*\.wsection\[data-enlarged\][^{}]*\{\s*display: none;\s*\}")
            .Select(m => m.Value)
            .ToList();

        Assert.Equal(2, setAside.Count);
        Assert.All(setAside, rule =>
        {
            Assert.Contains(spared, rule);
            Assert.Contains(":has(" + spared + ")", rule);
        });

        // The trimming rule never reaches into the enlarged card or into what stays.
        Assert.Contains(".wsection[data-enlarged] *", setAside[1]);
        Assert.Contains("[data-section-stay] *", setAside[1]);
    }

    /// <summary>
    /// An open card's title sat centred in its bar (desk review, 2026-12-11): MudBlazor's reset centres
    /// a flex button's content, and with no summary to take the free space the name drifted to the
    /// middle. Leading in every state.
    /// </summary>
    [Fact]
    public void A_card_s_title_sits_at_the_bar_s_leading_edge_open_or_folded()
    {
        var rule = Rule(".wgroup__disclose");
        Assert.Contains("justify-content: flex-start", rule);
        Assert.Contains("text-align: left", rule);
    }

    [Fact]
    public void Both_presses_ring_with_the_focus_token_and_reach_the_desk_s_control_height()
    {
        Assert.Contains("box-shadow: var(--focus-ring)", Rule(".wgroup__disclose:focus-visible"));
        Assert.Contains("box-shadow: var(--focus-ring)", Rule(".wgroup__enlarge:focus-visible"));
        Assert.Contains("min-height: var(--control-h)", Rule(".wgroup__disclose"));
        Assert.Contains("height: var(--control-h)", Rule(".wgroup__enlarge"));
    }

    [Fact]
    public void The_fold_and_the_enlargement_move_on_the_desk_s_tempo_and_stand_still_under_reduced_motion()
    {
        Assert.Contains("var(--dur-fast)", Rule(".wgroup__mark"));
        Assert.Contains("var(--dur-base)", Rule(".wsection[data-enlarged]"));

        var still = System.Text.RegularExpressions.Regex.Matches(Css, @"@media \(prefers-reduced-motion: reduce\) \{\s*\.wgroup__mark \{ transition: none; \}[^@]*?animation: none;");
        Assert.Single(still);
    }
}

/// <summary>
/// What an enlarged card never sets aside (ADR 0032, addendum 2026-12-10): the Desk's own window
/// chrome, forms and notes carry <c>data-section-stay</c>, and a load failure is a live region, so
/// the stylesheet's rule spares them whichever window draws them.
/// </summary>
public class SectionStayTests : DeskTestContext
{
    [Fact]
    public void The_window_s_title_toolbar_forms_notes_and_dialogs_are_marked_to_stay()
    {
        Assert.True(RenderComponent<PanelTitle>(p => p.AddChildContent("Mets at Braves"))
            .Find(".ptitle").HasAttribute("data-section-stay"));
        Assert.True(RenderComponent<PanelToolbar>(p => p.AddChildContent("<select></select>"))
            .Find(".ptoolbar").HasAttribute("data-section-stay"));
        Assert.True(RenderComponent<PanelForm>(p => p.Add(x => x.Title, "Edit parlay").AddChildContent("<input />"))
            .Find(".pform").HasAttribute("data-section-stay"));
        Assert.True(RenderComponent<Note>(p => p.AddChildContent("The refresh did not land."))
            .Find(".note").HasAttribute("data-section-stay"));
        Assert.True(RenderComponent<DeskDialog>(p => p.Add(x => x.Title, "Every book"))
            .Find(".deskdialog").HasAttribute("data-section-stay"));

        // A note at word scale sits in a row of a card, which is set aside or not with its card.
        Assert.False(RenderComponent<Note>(p => p.Add(x => x.Inline, true).AddChildContent("stale"))
            .Find("span").HasAttribute("data-section-stay"));
    }

    [Fact]
    public void A_load_failure_and_its_retry_are_a_live_region()
    {
        var cut = RenderComponent<PanelLoadFailure>(p => p
            .Add(x => x.Message, "The list did not load.")
            .Add(x => x.OnRetry, Microsoft.AspNetCore.Components.EventCallback.Empty));

        var region = cut.Find("[role=status]");
        Assert.NotNull(region.QuerySelector("button"));
    }
}
