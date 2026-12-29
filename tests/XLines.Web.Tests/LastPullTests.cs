using Bunit;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>The desk says how old its data is: on the footer, and on a Board with no games to show.</summary>
public class LastPullTests : WagerTestContext
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_recent_pull_states_its_age_and_asks_for_nothing()
    {
        var reading = new LastPull(Now.AddMinutes(-12), Now.AddHours(-3)).Reading(Now);

        Assert.Equal("Last pull 12 min ago", reading.Text);
        Assert.False(reading.Attention);
        Assert.Contains("Prices last pulled Dec 29 12:00 ET", reading.Title);
    }

    [Fact]
    public void An_old_pull_names_its_day_and_draws_the_eye()
    {
        var reading = new LastPull(Now.AddDays(-19), null).Reading(Now);

        Assert.Equal("Last pull Dec 10, 19 days ago", reading.Text);
        Assert.True(reading.Attention);
        Assert.Contains("No prices have been pulled", reading.Title);
    }

    [Fact]
    public void A_desk_that_has_never_pulled_says_so()
        => Assert.Equal("No data pulled yet", new LastPull(null, null).Reading(Now).Text);

    [Fact]
    public void An_empty_board_says_when_the_last_pull_was()
    {
        var cut = RenderComponent<BoardEmptyState>(p => p
            .Add(x => x.Port, StatsPort.TheOddsApi)
            .Add(x => x.LastPulled, DateTimeOffset.UtcNow.AddDays(-19)));

        Assert.Contains("19 days ago.", cut.Markup);
        Assert.Contains("Fixtures · free", cut.Markup);
    }
}
