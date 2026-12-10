using Bunit;
using XLines.Web.Components.Desk;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The sport picker: one control, one label and one way of spelling its positions wherever a
/// window narrows to a sport (review 2026-12-09 §4.1). It was a pop-up on the Board, a segment on
/// three windows and "League" on Teams, each window writing its own options.
/// </summary>
public class SportPickerTests : DeskTestContext
{
    private IRenderedComponent<SportPicker> Picker(
        IReadOnlyList<SportChoice> sports, string? value = null, bool all = true, int? allCount = null,
        Action<string>? changed = null)
        => RenderComponent<SportPicker>(p => p
            .Add(x => x.Sports, sports)
            .Add(x => x.Value, value)
            .Add(x => x.AllowAll, all)
            .Add(x => x.AllCount, allCount)
            .Add(x => x.ValueChanged, (string s) => changed?.Invoke(s)));

    private static readonly IReadOnlyList<SportChoice> Two =
        [new("mlb", "Major League Baseball"), new("nfl", "National Football League", Count: 5)];

    [Fact]
    public void It_is_a_segment_named_Sport_with_its_folded_label()
    {
        var cut = Picker(Two);

        Assert.Equal("Sport", cut.Find(".ptoolbar__item > .ptoolbar__label[aria-hidden=true]").TextContent);
        Assert.Equal("Sport", cut.Find("[role=radiogroup]").GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll("select"));
    }

    [Fact]
    public void All_comes_first_then_each_league_by_its_key_with_its_count_and_name()
    {
        var cut = Picker(Two, allCount: 12);
        var positions = cut.FindAll("[role=radio]");

        Assert.Equal(["All · 12", "MLB", "NFL · 5"], positions.Select(p => p.TextContent.Trim()));
        Assert.Equal(["Every sport", "Major League Baseball", "National Football League"], positions.Select(p => p.GetAttribute("title")));
    }

    [Fact]
    public void All_is_the_empty_value_and_a_press_reports_the_league_key()
    {
        string? chosen = null;
        var cut = Picker(Two, value: null, changed: s => chosen = s);

        Assert.Equal("true", cut.FindAll("[role=radio]")[0].GetAttribute("aria-checked"));

        cut.FindAll("[role=radio]")[2].Click();
        Assert.Equal("nfl", chosen);
    }

    [Fact]
    public void Without_All_the_window_draws_one_league_at_a_time()
    {
        var cut = Picker(SportChoice.Of(["nfl", "nba", "mlb"]), value: "nba", all: false);

        Assert.Equal(["NFL", "NBA", "MLB"], cut.FindAll("[role=radio]").Select(p => p.TextContent.Trim()));
        Assert.Equal("true", cut.FindAll("[role=radio]")[1].GetAttribute("aria-checked"));
    }

    [Fact]
    public void Fewer_than_two_positions_is_not_a_choice_and_draws_nothing()
    {
        Assert.Equal(string.Empty, Picker([]).Markup.Trim());
        Assert.Equal(string.Empty, Picker(SportChoice.Of(["nfl"]), all: false).Markup.Trim());
    }
}
