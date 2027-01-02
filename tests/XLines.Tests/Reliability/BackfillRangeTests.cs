using XLines.Ingestion.Services;

namespace XLines.Tests.Reliability;

/// <summary>
/// A range the operator names in the History window is walked newest day first, as the season
/// walk is, and never reaches past today: a season's last slate is finalized the day it is
/// played, and tomorrow has nothing to fetch.
/// </summary>
public class BackfillRangeTests
{
    private static readonly DateOnly Today = new(2026, 10, 30);

    [Fact]
    public void RangeDates_WalksNewestFirstAndInclusive()
    {
        var dates = HistoryBackfillService.RangeDates(
            new BackfillRange(["mlb"], new DateOnly(2026, 10, 25), new DateOnly(2026, 10, 27)), Today);

        Assert.Equal([new(2026, 10, 27), new(2026, 10, 26), new DateOnly(2026, 10, 25)], dates);
    }

    [Fact]
    public void RangeDates_StopsAtToday()
    {
        var dates = HistoryBackfillService.RangeDates(
            new BackfillRange(["mlb"], new DateOnly(2026, 10, 29), new DateOnly(2026, 11, 5)), Today);

        Assert.Equal([Today, new DateOnly(2026, 10, 29)], dates);
    }

    [Fact]
    public void RangeDates_IsEmptyWhenFromIsAfterTo()
        => Assert.Empty(HistoryBackfillService.RangeDates(
            new BackfillRange(["nfl"], new DateOnly(2026, 10, 28), new DateOnly(2026, 10, 27)), Today));

    /// <summary>
    /// "Season to date" over every sport starts at UFC's 2024-04-13; the NBA is still walked only
    /// from its own opening night, and nothing before it is pulled.
    /// </summary>
    [Fact]
    public void SportsOn_LeavesOutASportBeforeItsOwnSeasonStart()
    {
        var starts = new Dictionary<string, DateOnly>
        {
            ["nba"] = new(2026, 10, 20),
            ["nfl"] = new(2025, 9, 4),
            ["ufc"] = new(2024, 4, 13)
        };

        IEnumerable<string> On(DateOnly date) => HistoryBackfillService.SportsOn(date, starts.Keys, s => starts[s]).Order();

        Assert.Equal(["ufc"], On(new DateOnly(2024, 4, 13)));
        Assert.Equal(["nfl", "ufc"], On(new DateOnly(2026, 10, 19)));
        Assert.Equal(["nba", "nfl", "ufc"], On(new DateOnly(2026, 10, 20)));
        Assert.Empty(On(new DateOnly(2024, 4, 12)));
    }
}
