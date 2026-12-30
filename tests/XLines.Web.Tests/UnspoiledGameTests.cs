using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>A final as it had been played by a play.</summary>
public sealed class UnspoiledGameTests
{
    private static GamecastPlay Play(long sequence, int drive, int period = 1, int home = 0, int away = 0)
        => FakeGamecastData.Play(sequence, drive, $"Play {sequence}") with
        {
            Period = period,
            Clock = "10:00",
            ClockSeconds = 600,
            Type = "Rush",
            HomeScore = home,
            AwayScore = away,
            Start = new GamecastSituation(null, null, 30, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(null, null, 40, null, null, null, FakeGamecastData.AwayId),
        };

    private static readonly GamecastPlay[] Plays =
    [
        Play(1, 1), Play(2, 1, away: 7),
        Play(3, 1, away: 7) with { Type = "Timeout", Start = null, End = null, Yardage = null },
        Play(4, 2, 2, away: 7), Play(5, 2, 3, home: 3, away: 7),
    ];

    private static readonly GamecastDrive[] Drives = [Drive(1, 1, 3), Drive(2, 4, 5)];

    private static GamecastDrive Drive(int sequence, long first, long last)
        => FakeGamecastData.Drive(sequence, first, last, current: false, result: "Touchdown", plays: 3, yards: 70, elapsed: "3:00", score: true) with
        {
            Description = "3 plays, 70 yards",
            EndYardLine = 100,
            EndPeriod = 2,
            EndClock = "1:00",
        };

    private static (List<GamecastPlay> Plays, IReadOnlyList<GamecastDrive> Drives) Until(long? sequence)
        => UnspoiledGame.Until(Plays, Drives, Plays.ToDictionary(p => p.Id, p => p.DriveSeq!.Value), sequence);

    [Fact]
    public void It_holds_the_plays_come_to_and_the_drives_begun_and_nothing_of_how_one_still_on_ends()
    {
        var cut = Until(1);
        Assert.Equal([1L], cut.Plays.Select(p => p.Sequence));

        var drive = Assert.Single(cut.Drives);
        Assert.Equal(1, drive.Sequence);
        Assert.True(drive.IsCurrent);
        Assert.False(drive.IsScore);
        Assert.Null(drive.Result);
        Assert.Null(drive.Description);
        Assert.Null(drive.Yards);
        Assert.Null(drive.TimeElapsed);
        Assert.Null(drive.EndYardLine);
        Assert.Equal(1, drive.OffensivePlays);
        Assert.Equal(1L, drive.LastSequence);
    }

    [Fact]
    public void A_drive_has_its_result_with_its_last_snap_whatever_is_filed_after_it()
    {
        var drive = Assert.Single(Until(2).Drives);
        Assert.Equal("Touchdown", drive.Result);
        Assert.True(drive.IsScore);

        Assert.Equal(5, Until(5).Plays.Count);
        Assert.Empty(Until(null).Plays);
        Assert.Empty(Until(null).Drives);
    }

    [Fact]
    public void The_line_counts_each_period_from_the_score_its_last_play_left()
    {
        var (home, away) = UnspoiledGame.LinescoreOf(Plays);
        Assert.Equal([0, 0, 3], home);
        Assert.Equal([7, 0, 0], away);
        Assert.Empty(UnspoiledGame.LinescoreOf([]).Home);

        // A period no play is held for has nothing.
        Assert.Equal([3, 0, 7], UnspoiledGame.LinescoreOf([Play(1, 1, away: 3), Play(2, 1, 3, away: 10)]).Away);
    }

    [Fact]
    public void The_header_is_the_game_at_the_play_still_a_final_its_close_kept()
    {
        var header = FakeGamecastData.Live(status: GameStatus.Final) with
        {
            StatusDetail = "Final/OT",
            HomeScore = 30,
            AwayScore = 27,
            HomeLinescore = [0, 0, 30],
            AwayLinescore = [27, 0, 0],
            Period = 5,
            DisplayClock = "0:00",
            LastPlay = "The winning kick",
        };
        var cut = Until(2);
        var at = UnspoiledGame.HeaderAsOf(header, cut.Plays, GamecastAsOf.Of(Plays, 2, "nfl"));

        Assert.Equal(GameStatus.Final, at.Status);
        Assert.Null(at.StatusDetail);
        Assert.Equal((0, 7), (at.HomeScore, at.AwayScore));
        Assert.Equal([0], at.HomeLinescore!);
        Assert.Equal([7], at.AwayLinescore!);
        Assert.Equal((1, "10:00", "Play 2"), (at.Period, at.DisplayClock, at.LastPlay));
        Assert.Equal(header.Close, at.Close);

        // With nothing to stand on it has no score at all.
        var none = UnspoiledGame.HeaderAsOf(header, [], null);
        Assert.Null(none.HomeScore);
        Assert.Null(none.AwayScore);
        Assert.Null(none.LastPlay);
        Assert.Null(none.Period);
    }

    [Theory]
    [InlineData(Markets.Spread, "Home", 3d, 0, 0, "covering")]
    [InlineData(Markets.Spread, "Home", 3d, 0, 3, "on the number")]
    [InlineData(Markets.Moneyline, "Away", null, 7, 0, "behind")]
    [InlineData(Markets.Total, "Under", 44.5, 14, 17, "31 of 44.5")]
    [InlineData(Markets.Total, "Under", 44.5, 28, 17, "past 44.5")]
    public void Every_bet_is_open_and_stands_as_in_a_game_that_is_on(string market, string outcome, double? line, int home, int away, string words)
    {
        var game = GamecastPanel.AsGame(FakeGamecastData.Live() with { HomeScore = home, AwayScore = away });
        var settled = new JournalEntry { Id = 4, Market = market, Outcome = outcome, LineTaken = (decimal?)line, Result = EntryResult.Win, Payout = 19 };

        var open = Assert.Single(UnspoiledGame.BetsAsOf([settled]));
        Assert.Equal(EntryResult.Pending, open.Result);
        Assert.Null(open.Payout);
        Assert.Equal(words, BetStanding.Of(open, game)!.Words);
        // The window's own row is the journal's, and is left as it was.
        Assert.Equal(EntryResult.Win, settled.Result);
    }
}
