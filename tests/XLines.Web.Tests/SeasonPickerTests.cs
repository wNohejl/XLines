using Bunit;
using XLines.Desk.Primitives;
using XLines.Web.Components.Desk;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The season picker: a segment up to five positions, a pop-up of the same options past that,
/// nothing for fewer than two — the one control Team, Player, Teams, Performance and Game share
/// (review 2026-12-09 §4.1), where each carried its own pair or half of one.
/// </summary>
public class SeasonPickerTests : DeskTestContext
{
    private static IReadOnlyList<DeskSwitchOption<int>> Seasons(int count)
        => [.. Enumerable.Range(0, count).Select(i => new DeskSwitchOption<int>(2026 - i, (2026 - i).ToString(), $"{2026 - i} season"))];

    private IRenderedComponent<SeasonPicker> Picker(int count, int value = 2026, bool toolbar = false, string? label = null, Action<int>? changed = null)
        => RenderComponent<SeasonPicker>(p =>
        {
            p.Add(x => x.Options, Seasons(count))
             .Add(x => x.Value, value)
             .Add(x => x.Toolbar, toolbar)
             .Add(x => x.ValueChanged, (int y) => changed?.Invoke(y));
            if (label is not null)
                p.Add(x => x.Label, label);
        });

    [Fact]
    public void Up_to_five_seasons_are_a_segment_of_tabular_years()
    {
        var cut = Picker(5, value: 2025);

        var group = cut.Find("[role=radiogroup]");
        Assert.Equal("Season", group.GetAttribute("aria-label"));
        Assert.Contains("gate--num", group.ClassName);
        Assert.Equal(5, cut.FindAll("[role=radio]").Count);
        Assert.Equal("true", cut.FindAll("[role=radio]")[1].GetAttribute("aria-checked"));
        Assert.Empty(cut.FindAll("select"));
    }

    [Fact]
    public void Past_five_the_same_options_are_a_pop_up_newest_first()
    {
        int? chosen = null;
        var cut = Picker(6, changed: y => chosen = y);

        var select = cut.Find("select");
        Assert.Equal("Season", select.GetAttribute("aria-label"));
        Assert.Equal(["2026", "2025", "2024", "2023", "2022", "2021"], cut.FindAll("option").Select(o => o.TextContent.Trim()));
        Assert.Empty(cut.FindAll("[role=radiogroup]"));

        select.Change("2023");
        Assert.Equal(2023, chosen);
    }

    [Fact]
    public void One_season_is_not_a_choice_and_draws_nothing()
    {
        Assert.Equal(string.Empty, Picker(1).Markup.Trim());
        Assert.Equal(string.Empty, Picker(1, toolbar: true).Markup.Trim());
    }

    [Fact]
    public void In_a_toolbar_it_carries_its_folded_label_and_a_window_can_say_what_it_is_for()
    {
        var bar = Picker(3, toolbar: true);
        Assert.Equal("Season", bar.Find(".ptoolbar__item > .ptoolbar__label[aria-hidden=true]").TextContent);

        var card = Picker(3, label: "Season for team data");
        Assert.Empty(card.FindAll(".ptoolbar__label"));
        Assert.Equal("Season for team data", card.Find("[role=radiogroup]").GetAttribute("aria-label"));
    }
}
