using XLines.Core.Analytics;
using XLines.Web.Components;

namespace XLines.Web.Tests;

/// <summary>
/// A price, a line and a CLV reading, printed one way everywhere. The Game result snippet kept a
/// copy of its own that printed a scaled journal decimal as "-3.00"; the panels' copy did not.
/// </summary>
public class OddsTextTests
{
    [Theory]
    [InlineData(145, "+145")]
    [InlineData(-110, "-110")]
    [InlineData(0, "0")]
    public void An_american_price_carries_its_sign(int american, string expected)
        => Assert.Equal(expected, OddsText.Price(american));

    [Fact]
    public void A_price_taken_to_the_cent_is_the_core_format()
    {
        Assert.Equal(OddsMath.FormatPrice(104.35m), OddsText.Price(104.35m));
        Assert.Equal(OddsMath.FormatPrice(-110m), OddsText.Price(-110m));
        Assert.Equal(OddsMath.FormatPrice(0m), OddsText.Price(0m));
    }

    [Theory]
    [InlineData("-3", "-3")]
    [InlineData("4.5", "+4.5")]
    [InlineData("-1.5", "-1.5")]
    [InlineData("0", "0")]
    public void A_line_prints_as_a_book_prints_it(string value, string expected)
        => Assert.Equal(expected, OddsText.Line(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void A_scaled_decimal_line_prints_without_its_trailing_zeros()
    {
        // As the journal's numeric column reads it back.
        Assert.Equal("-3", OddsText.Line(-3.00m));
        Assert.Equal("+2.5", OddsText.Line(2.50m));
        Assert.Equal("0", OddsText.Line(0.00m));
        Assert.Equal("+0.25", OddsText.Line(0.250m));
    }


    [Fact]
    public void Clv_at_the_same_number_is_cents_in_percent()
    {
        var clv = new ClvResult(-105m, -120);

        Assert.True(clv.SameNumber);
        Assert.Equal(clv.CentsPercent.ToString("+0.0;−0.0", System.Globalization.CultureInfo.InvariantCulture) + "%", OddsText.Clv(clv));
        Assert.StartsWith("+", OddsText.Clv(clv));
    }

    [Theory]
    [InlineData("1.00", "+1 pts")]
    [InlineData("-1.50", "−1.5 pts")]
    public void Clv_where_the_line_moved_is_points(string points, string expected)
    {
        var clv = new ClvResult(-110m, -110, decimal.Parse(points, System.Globalization.CultureInfo.InvariantCulture));

        Assert.False(clv.SameNumber);
        Assert.Equal(expected, OddsText.Clv(clv));
    }

    /// <summary>
    /// Money in dollars on any host, with its cents only when it has them, and a loss with a true
    /// minus: "C0" wrote "¤520" in a Linux container and "($20)" on Windows, and rounded $521.75.
    /// </summary>
    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Money_is_dollars_on_any_host_with_its_cents_only_when_it_has_them(string culture)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.Equal("$520", OddsText.Money(520m));
            Assert.Equal("$521.75", OddsText.Money(521.75m));
            Assert.Equal("$1,021.75", OddsText.Money(1021.75m));
            Assert.Equal("$190.91", OddsText.Money(190.909090m));
            Assert.Equal("−$20.50", OddsText.Money(-20.5m));

            Assert.Equal("$1,000", OddsText.Dollars(1000m));
            Assert.Equal("−$20", OddsText.Dollars(-20m));

            Assert.Equal("+$1,240", OddsText.Signed(1240m));
            Assert.Equal("−$20", OddsText.Signed(-20m));
            Assert.Equal("+$521.75", OddsText.SignedToTheCent(521.75m));
            Assert.Equal("−$20", OddsText.SignedToTheCent(-20m));
            Assert.Equal("+$500", OddsText.SignedToTheCent(500m));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }
}
