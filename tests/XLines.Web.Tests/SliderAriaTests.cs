using XLines.Web.Components.Snippets;

namespace XLines.Web.Tests;

/// <summary>
/// The attributes a Gamecast graphic's svg carries (SliderAria): a slider over what it draws while
/// there is something to move over, an image with its name while there is not, and a Tab stop only
/// where the graphic's own rule says so. An attribute that does not apply is absent, not empty.
/// </summary>
public class SliderAriaTests
{
    private static readonly string[] SliderState =
        ["aria-orientation", "aria-valuemin", "aria-valuemax", "aria-valuenow", "aria-valuetext"];

    [Fact]
    public void A_graphic_with_something_to_move_over_is_a_horizontal_slider_from_one()
    {
        var aria = SliderAria.For(true, "Field: PHI ball", tabStop: true, count: 9, value: 2, valueText: "Play 3 of 9: Rush");

        Assert.Equal("slider", aria["role"]);
        Assert.Equal("Field: PHI ball", aria["aria-label"]);
        Assert.Equal("0", aria["tabindex"]);
        Assert.Equal("horizontal", aria["aria-orientation"]);
        Assert.Equal("1", aria["aria-valuemin"]);
        Assert.Equal("9", aria["aria-valuemax"]);
        Assert.Equal("3", aria["aria-valuenow"]);
        Assert.Equal("Play 3 of 9: Rush", aria["aria-valuetext"]);
    }

    [Fact]
    public void A_graphic_with_nothing_to_move_over_is_an_image_with_no_slider_state()
    {
        var aria = SliderAria.For(false, "Shot chart", tabStop: false, count: 0, value: 0, valueText: "unused");

        Assert.Equal("img", aria["role"]);
        Assert.Equal("Shot chart", aria["aria-label"]);
        Assert.False(aria.ContainsKey("tabindex"));
        Assert.All(SliderState, name => Assert.False(aria.ContainsKey(name), name));
    }

    [Fact]
    public void An_image_can_still_be_a_tab_stop_where_the_graphic_keeps_one()
    {
        // A live field with no play drawn, and the game flow before its first score: focus held there is not dropped.
        var aria = SliderAria.For(false, "Field", tabStop: true, count: 0, value: 0, valueText: null);

        Assert.Equal("img", aria["role"]);
        Assert.Equal("0", aria["tabindex"]);
        Assert.All(SliderState, name => Assert.False(aria.ContainsKey(name), name));
    }

    [Fact]
    public void A_slider_that_is_no_tab_stop_carries_no_tabindex_and_no_words_carry_no_value_text()
    {
        var aria = SliderAria.For(true, "Court", tabStop: false, count: 4, value: 0, valueText: null);

        Assert.Equal("slider", aria["role"]);
        Assert.False(aria.ContainsKey("tabindex"));
        Assert.False(aria.ContainsKey("aria-valuetext"));
        Assert.Equal("1", aria["aria-valuenow"]);
    }

    [Theory]
    [InlineData("Play", 2, 9, "3rd & 4 at PHI 34", "Play 3 of 9: 3rd & 4 at PHI 34")]
    [InlineData("Shot", 0, 12, null, "Shot 1 of 12")]
    [InlineData("Score", 9, 10, "PHI 54–50 WSH · PHI by 4", "Score 10 of 10: PHI 54–50 WSH · PHI by 4")]
    public void The_value_is_said_as_n_of_m_and_what_that_one_was(string noun, int index, int count, string? words, string expected)
        => Assert.Equal(expected, SliderAria.ValueText(noun, index, count, words));
}
