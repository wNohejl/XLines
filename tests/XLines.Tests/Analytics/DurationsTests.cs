using XLines.Core.Analytics;

namespace XLines.Tests.Analytics;

/// <summary>
/// The desk writes how long in one form. One age read "12 min", "12m", "2h 14m" or "2.2h" by the
/// window that said it; these pin the form every window now shares.
/// </summary>
public class DurationsTests
{
    [Theory]
    [InlineData(0.4, "0m")]
    [InlineData(12, "12m")]
    [InlineData(59.9, "59m")]
    [InlineData(60, "1h")]
    [InlineData(134, "2h 14m")]
    [InlineData(1440, "1d")]
    [InlineData(1800, "1d 6h")]
    [InlineData(1799, "1d 5h")]
    [InlineData(14 * 1440 + 300, "14d")]
    [InlineData(122 * 1440, "122d")]
    public void A_span_is_its_two_largest_whole_units(double minutes, string expected)
        => Assert.Equal(expected, Durations.Short(minutes));

    [Fact]
    public void A_negative_span_is_none()
        => Assert.Equal("0m", Durations.Short(TimeSpan.FromMinutes(-5)));
}
