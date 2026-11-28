using XLines.Core.Entities;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast window's words as functions of the game alone (<see cref="GamecastText"/>), pinned
/// without rendering: the title's period and clock, the field's label and the side with the ball,
/// a span, a side's timeouts and whether the clock names a break.
/// </summary>
public sealed class GamecastTextTests
{
    private static Game Live() => GamecastPanel.AsGame(FakeGamecastData.Live());

    [Fact]
    public void A_running_quarter_is_two_tags_the_period_and_the_clock()
    {
        var (period, clock) = GamecastText.ClockParts(Live());

        Assert.Equal("4:12", clock);
        Assert.False(string.IsNullOrWhiteSpace(period));
        Assert.DoesNotContain("4:12", period);
    }

    [Fact]
    public void A_game_not_started_has_no_clock_tags()
        => Assert.Equal((null, null), GamecastText.ClockParts(GamecastPanel.AsGame(FakeGamecastData.Live(status: GameStatus.Scheduled) with
        {
            Period = null,
            DisplayClock = null,
            ClockSeconds = null,
            StatusDetail = null
        })));

    [Fact]
    public void The_side_with_the_ball_is_home_away_or_neither()
    {
        var header = FakeGamecastData.Live();

        Assert.False(GamecastText.HomeBall(header));
        Assert.True(GamecastText.HomeBall(header with { PossessionTeamId = FakeGamecastData.HomeId }));
        Assert.Null(GamecastText.HomeBall(header with { PossessionTeamId = null }));
        Assert.Null(GamecastText.HomeBall(header with { PossessionTeamId = 99 }));
    }

    [Fact]
    public void The_field_label_spells_the_situation_or_says_no_ball_is_spotted()
    {
        var game = Live();

        Assert.Equal("Field: PHI ball, 2nd and 6 at WSH 34", GamecastText.FieldLabel(game, "PHI ball, 2nd & 6 at WSH 34"));
        Assert.Equal("Field: PHI on the left, WSH on the right; no ball spotted", GamecastText.FieldLabel(game, null));
    }

    [Theory]
    [InlineData(1, "second")]
    [InlineData(45, "45 seconds")]
    [InlineData(89, "89 seconds")]
    [InlineData(120, "2 minutes")]
    public void A_span_is_said_in_seconds_under_ninety_and_minutes_after(int seconds, string words)
        => Assert.Equal(words, GamecastText.Span(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(0, "WSH, no timeouts left")]
    [InlineData(1, "WSH, 1 timeout left")]
    [InlineData(3, "WSH, 3 timeouts left")]
    public void A_sides_timeouts_are_named_in_words(int left, string words)
        => Assert.Equal(words, GamecastText.TimeoutsLabel("WSH", left));

    [Theory]
    [InlineData("Halftime", true)]
    [InlineData("End of 3rd", true)]
    [InlineData("Delayed", true)]
    [InlineData("4:12 - 2nd", false)]
    [InlineData(null, false)]
    public void A_break_is_what_the_detail_line_names(string? detail, bool isBreak)
        => Assert.Equal(isBreak, GamecastText.IsBreak(new Game { StatusDetail = detail }));
}
