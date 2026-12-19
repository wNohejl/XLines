using XLines.Core.Entities;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;

namespace XLines.Web.Tests;

/// <summary>
/// What the Journal's edit form says about a field, beside the field. A price inside the dead
/// band is not a price any book quotes, a stake has to be money, and a spread or a total with
/// no number cannot be graded. Pure functions, so the rules are pinned here and the form only
/// decides when to show them.
/// </summary>
public class JournalValidationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-99)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(0.5)]
    // A whole number under 100 is a digit dropped, not decimal odds.
    [InlineData(15)]
    [InlineData(50)]
    public void A_price_that_is_neither_american_nor_decimal_says_what_a_price_is(double price)
        => Assert.Equal("A price is −100 or lower, +100 or higher, or decimal odds with a fraction, such as 2.05.",
            JournalPanel.PriceError((decimal)price));

    [Theory]
    [InlineData(-100)]
    [InlineData(100)]
    [InlineData(-110)]
    [InlineData(250)]
    [InlineData(-104.35)]
    [InlineData(2.0435)]
    [InlineData(1.5)]
    public void A_quoted_price_has_no_error(double price)
        => Assert.Null(JournalPanel.PriceError((decimal)price));

    [Theory]
    [InlineData(2.0435, 104.35)]
    [InlineData(1.5, -200)]
    [InlineData(-110, -110)]
    public void A_typed_price_is_read_as_the_american_price_the_wager_window_reads(double typed, double american)
        => Assert.Equal((decimal)american, JournalPanel.ReadPrice((decimal)typed));

    [Fact]
    public void Decimal_odds_are_said_back_and_american_ones_are_not()
    {
        Assert.Equal("Decimal 2.0435 = +104.35", JournalPanel.DecimalEcho(2.0435m));
        Assert.Null(JournalPanel.DecimalEcho(-110m));
        Assert.Null(JournalPanel.DecimalEcho(null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_stake_of_nothing_asks_for_one(decimal stake)
        => Assert.Equal("Enter a stake above zero.", JournalPanel.StakeError(stake));

    [Fact]
    public void A_stake_above_zero_has_no_error()
        => Assert.Null(JournalPanel.StakeError(0.5m));

    [Theory]
    [InlineData(Markets.Spread)]
    [InlineData(Markets.Total)]
    public void A_line_market_with_no_line_asks_for_it(string market)
        => Assert.Equal("Enter the line.", JournalPanel.LineError(market, null));

    [Theory]
    [InlineData(-0.5)]
    [InlineData(0)]
    public void A_total_at_or_below_zero_says_a_total_is_above_zero(double line)
        => Assert.Equal("A total is above zero.", JournalPanel.LineError(Markets.Total, (decimal)line));

    [Theory]
    [InlineData(Markets.Spread, -3.5)]
    [InlineData(Markets.Spread, 0)]
    [InlineData(Markets.Total, 8.5)]
    public void A_line_that_can_be_graded_has_no_error(string market, double line)
        => Assert.Null(JournalPanel.LineError(market, (decimal)line));

    [Fact]
    public void A_moneyline_needs_no_line()
        => Assert.Null(JournalPanel.LineError(Markets.Moneyline, null));
}
