using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>The timeline's layout and the game as of a play: the cases of the Vue desk's timeline.spec.js and asOf.spec.js.</summary>
public sealed class GameTimelineModelTests
{
    private static TimelineItem Item(long sequence, long group = 1, int? period = 1, TimelineMark mark = TimelineMark.None)
        => new(sequence, group, period, mark);

    private static TimelineItem[] InPeriods(params int?[] periods) => [.. periods.Select((p, i) => Item(i, period: p))];

    private static (string, int)[] Runs(int?[] periods, int? known = null)
        => [.. GameTimelineModel.Periods(InPeriods(periods), "nba", known).Select(r => (r.Label, (int)Math.Round(r.Start * periods.Length)))];

    [Fact]
    public void An_item_stands_in_the_middle_of_an_equal_share_and_is_found_again_from_there()
    {
        Assert.Equal([0.125, 0.375, 0.625, 0.875], Enumerable.Range(0, 4).Select(i => GameTimelineModel.PlaceOf(i, 4)));
        Assert.Equal(0, GameTimelineModel.PlaceOf(0, 0));
        Assert.Equal("12.5%", GameTimelineModel.Percent(0.125));

        foreach (var count in new[] { 1, 7, 155 })
            Assert.All(Enumerable.Range(0, count), i => Assert.Equal(i, GameTimelineModel.NearestIndex(GameTimelineModel.PlaceOf(i, count), count)));

        Assert.Equal(0, GameTimelineModel.NearestIndex(-0.2, 4));
        Assert.Equal(3, GameTimelineModel.NearestIndex(1, 4));
        Assert.Equal(3, GameTimelineModel.NearestIndex(1.5, 4));
        Assert.Equal(-1, GameTimelineModel.NearestIndex(0.5, 0));
    }

    [Fact]
    public void The_periods_are_as_wide_as_what_they_hold()
    {
        var runs = GameTimelineModel.Periods(InPeriods(1, 1, 2, 3, 3, 4, 5, 6), "nba");
        Assert.Equal(["Q1", "Q2", "Q3", "Q4", "OT", "2OT"], runs.Select(r => r.Label));
        Assert.Equal((3 / 8d, 2 / 8d), (runs[2].Start, runs[2].Width));
        Assert.Equal(1, runs.Sum(r => r.Width));
    }

    [Fact]
    public void A_play_that_names_no_period_is_in_the_one_before_it()
    {
        Assert.Equal([("Q1", 0.75), ("Q2", 0.25)], GameTimelineModel.Periods(InPeriods(null, 1, null, 2), "nfl").Select(r => (r.Label, r.Width)));
        Assert.Equal("", GameTimelineModel.Periods(InPeriods([null]), "nfl")[0].Label);
        Assert.Empty(GameTimelineModel.Periods([], "nfl"));
    }

    [Fact]
    public void Each_period_is_named_once_a_play_filed_out_of_its_own_left_in_the_one_round_it()
    {
        // As TOR at WSH came: a shot of the third quarter filed again among the first of the fourth.
        (string, int)[] inTurn = [("Q3", 0), ("Q4", 4)];
        Assert.Equal(inTurn, Runs([3, 3, 3, 3, 4, 4, 3, 4, 4, 4]));
        Assert.Equal(inTurn, Runs([3, 4, 3, 3, 4, 4, 4]));
        Assert.Equal(inTurn, Runs([4, 3, 3, 3, 4, 4]));
        Assert.Equal(inTurn, Runs([3, 3, 1, 3, 4, 4, 2, 4]));
        Assert.Equal([("Q1", 0), ("Q2", 2), ("Q3", 5), ("Q4", 7)], Runs([1, 1, 2, 2, 5, 3, 3, 4]));
    }

    [Fact]
    public void Nothing_is_told_of_a_period_not_yet_come_to()
        => Assert.Equal([("Q3", 0), ("Q4", 4)], Runs([3, 3, 4, 3, 4, 5], known: 5));

    [Fact]
    public void Where_two_labels_would_meet_the_shorter_period_loses_its_own_and_no_divider()
    {
        int?[] periods = [.. new int?[] { 1, 2, 3, 4 }.SelectMany(p => Enumerable.Repeat(p, 40)), 5, 5, 5, 6, 6];
        var runs = GameTimelineModel.Periods(InPeriods(periods), "nba");
        string[] Labels(double? ems) => [.. GameTimelineModel.RoomyLabels(runs, ems).Select(r => r.Label)];

        Assert.Equal(["Q1", "Q2", "Q3", "Q4", "OT", "2OT"], Labels(null));
        Assert.Equal(["Q1", "Q2", "Q3", "Q4", "OT", "2OT"], Labels(200));
        Assert.Equal(["Q1", "Q2", "Q3", "Q4", "OT", ""], Labels(60));
        Assert.Equal(["", "Q2", "", "Q4", "", ""], Labels(4));
        Assert.Equal(runs.Select(r => r.Start), GameTimelineModel.RoomyLabels(runs, 60).Select(r => r.Start));
    }

    [Fact]
    public void A_play_is_marked_as_the_deck_marks_it()
    {
        var play = FakeGamecastData.Play(1, 1, "A play") with { Type = "Rush" };
        Assert.Equal(TimelineMark.Turnover, GameTimelineModel.MarkOf(play with { IsScoring = true, IsTurnover = true }));
        Assert.Equal(TimelineMark.Score, GameTimelineModel.MarkOf(play with { IsScoring = true, IsPenalty = true }));
        Assert.Equal(TimelineMark.Penalty, GameTimelineModel.MarkOf(play with { IsPenalty = true }));
        Assert.Equal(TimelineMark.None, GameTimelineModel.MarkOf(play with { IsPenalty = true, Type = "Punt" }));
        Assert.Equal(TimelineMark.None, GameTimelineModel.MarkOf(play));
    }

    [Fact]
    public void The_marks_are_one_path_a_kind_and_none_for_a_kind_not_held()
    {
        TimelineItem[] items = [Item(1, mark: TimelineMark.Score), Item(2), Item(3, mark: TimelineMark.Turnover), Item(4, mark: TimelineMark.Score)];
        Assert.Equal(
            [(TimelineMark.Score, "M 125 1 V 16 M 875 1 V 16"), (TimelineMark.Turnover, "M 625 16 V 31")],
            GameTimelineModel.MarkPaths(items));

        // As far as an unspoiled game has come, in the places the whole strip gives them.
        Assert.Equal([(TimelineMark.Score, "M 125 1 V 16")], GameTimelineModel.MarkPaths(items, known: 2));
        Assert.Equal("", GameTimelineModel.TicksPath([], 0, 1));
    }

    [Fact]
    public void The_cursor_stands_on_the_play_the_drive_or_the_end()
    {
        TimelineItem[] items = [Item(10), Item(20), Item(30, 2), Item(40, 2)];
        Assert.Equal(3, GameTimelineModel.StandingAt(items));
        Assert.Equal(-1, GameTimelineModel.StandingAt([]));
        Assert.Equal(1, GameTimelineModel.StandingAt(items, 20, 1));
        Assert.Equal(1, GameTimelineModel.StandingAt(items, 25));
        Assert.Equal(0, GameTimelineModel.StandingAt(items, 5));
        Assert.Equal(1, GameTimelineModel.StandingAt(items, group: 1));
        Assert.Equal(3, GameTimelineModel.StandingAt(items, group: 9));
    }

    [Fact]
    public void A_play_in_words_says_when_then_what()
    {
        var kick = FakeGamecastData.Play(1, 1, "J.Elliott 45 yard field goal is GOOD", scoring: true) with
        {
            Period = 2, Clock = "13:28", Type = "Field Goal Good", Yardage = null,
        };
        Assert.Equal("Q2 13:28, field goal, 45 yards", GameTimelineModel.WordsOf(kick, "nfl"));

        var three = Hoops.Shot(2, Hoops.Home, true, 25, 8, 3, "Kit Arden makes 26-foot three point jumper", period: 2, clock: "4:12");
        Assert.Equal("Q2 4:12, Kit Arden, 3PT made, 26 ft", GameTimelineModel.WordsOf(three, "nba"));

        Assert.Null(GameTimelineModel.WordsOf(null, "nfl"));
    }

    // ---- The game as of a play -----------------------------------------------------------------

    private static readonly Data.Gamecast.GamecastPlay[] Plays =
    [
        At(1, 1, "15:00", null, null), At(2, 1, "9:10", 0, 7), At(4, 2, "13:28", 3, 7),
        At(5, null, null, null, null), At(6, 4, "0:00", 24, 17),
    ];

    private static Data.Gamecast.GamecastPlay At(long sequence, int? period, string? clock, int? home, int? away)
        => FakeGamecastData.Play(sequence, 1, $"Play {sequence}") with
        {
            Period = period, Clock = clock, ClockSeconds = null, HomeScore = home, AwayScore = away,
        };

    [Fact]
    public void As_of_a_play_the_game_has_that_plays_own_points_and_its_time()
        => Assert.Equal(new GamecastAsOf(4, 3, 7, 2, "13:28", "As of Q2 13:28"), GamecastAsOf.Of(Plays, 4, "nfl"));

    [Fact]
    public void As_of_a_play_that_came_without_them_it_has_the_score_and_the_period_before()
        => Assert.Equal((3, 7, "As of Q2"), GamecastAsOf.Of(Plays, 5, "nfl") is { } a ? (a.Home, a.Away, a.Words) : default);

    [Fact]
    public void As_of_no_play_and_no_score_it_makes_nothing_up()
    {
        Assert.Null(GamecastAsOf.Of(Plays, 1, "nfl")!.Home);
        // One no longer held stands on the play before it.
        Assert.Equal(2, GamecastAsOf.Of(Plays, 3, "nfl")!.Sequence);
        Assert.Null(GamecastAsOf.Of(Plays, null, "nfl"));
        Assert.Null(GamecastAsOf.Of(Plays, 0, "nfl"));
        Assert.Null(GamecastAsOf.Of([], 4, "nfl"));
        Assert.Equal("As of this play", GamecastAsOf.WordsFor(""));
        Assert.Equal("As of this play", GamecastAsOf.WordsFor(null));
    }
}
