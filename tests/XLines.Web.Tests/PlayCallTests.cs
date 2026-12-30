using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The call the field sets on the turf once a play's ball has landed, from the play's type and
/// flags: the moments worth stopping on, a score's and a turnover's in their weights, and a
/// routine play left uncalled.
/// </summary>
public class PlayCallTests
{
    /// <summary>An away play (the away side attacks toward a lower yard line) from <paramref name="start"/> to <paramref name="end"/>.</summary>
    private static GamecastPlay Play(string type, int start = 60, int end = 55, string text = "play", bool scoring = false,
        bool turnover = false, bool penalty = false, int down = 2, int distance = 10, int endDown = 3, int? endTeam = FakeGamecastData.AwayId)
        => FakeGamecastData.Play(1, 1, text) with
        {
            Type = type,
            IsScoring = scoring,
            IsTurnover = turnover,
            IsPenalty = penalty,
            Start = new GamecastSituation(down, distance, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(endDown, 5, end, null, null, null, endTeam),
        };

    private static PlayCall? Call(GamecastPlay play) => PlayCalls.For(play, homeOffence: false);

    [Theory]
    [InlineData("Passing Touchdown")]
    [InlineData("Rushing Touchdown")]
    [InlineData("Interception Return Touchdown")]
    [InlineData("Blocked Field Goal Touchdown")]
    public void A_touchdown_is_called_a_touchdown_in_the_score_s_weight(string type)
    {
        var call = Call(Play(type, scoring: true, turnover: type.StartsWith("Interception", StringComparison.Ordinal)));

        Assert.Equal(new PlayCall(PlayCallKind.Touchdown, "Touchdown", PlayCallTone.Score), call);
    }

    [Fact]
    public void A_field_goal_is_called_good_or_no_good()
    {
        Assert.Equal(new PlayCall(PlayCallKind.FieldGoal, "Field goal", PlayCallTone.Score),
            Call(Play("Field Goal Good", scoring: true)));
        Assert.Equal(new PlayCall(PlayCallKind.FieldGoalMissed, "Field goal no good", PlayCallTone.Plain),
            Call(Play("Field Goal Missed")));
        Assert.Equal("Field goal blocked", Call(Play("Blocked Field Goal"))?.Text);
    }

    [Fact]
    public void The_ball_given_away_is_called_as_it_was_given_away()
    {
        Assert.Equal(new PlayCall(PlayCallKind.Interception, "Interception", PlayCallTone.Turnover),
            Call(Play("Pass Interception Return", turnover: true)));
        Assert.Equal(new PlayCall(PlayCallKind.Fumble, "Fumble", PlayCallTone.Turnover),
            Call(Play("Fumble Recovery (Opponent)", turnover: true)));
        Assert.Equal(PlayCallKind.Fumble, Call(Play("Sack Opp Fumble Recovery", turnover: true))?.Kind);
        Assert.Equal(PlayCallKind.Fumble, Call(Play("Rush", text: "J.Hurts FUMBLES, recovered by WSH", turnover: true))?.Kind);
    }

    [Fact]
    public void A_safety_is_two_points_given_up_and_called_in_the_turnover_s_weight()
    {
        Assert.Equal(new PlayCall(PlayCallKind.Safety, "Safety", PlayCallTone.Turnover), Call(Play("Safety", scoring: true)));
        Assert.Equal(PlayCallKind.Safety, Call(Play("Sack", text: "sacked in end zone, SAFETY", scoring: true))?.Kind);
    }

    [Fact]
    public void A_fourth_down_left_short_is_a_turnover_on_downs()
    {
        // The side with the ball changed between the snap and the spot.
        Assert.Equal(new PlayCall(PlayCallKind.TurnoverOnDowns, "Turnover on downs", PlayCallTone.Turnover),
            Call(Play("Pass Incompletion", start: 40, end: 40, down: 4, distance: 2, endDown: 1, endTeam: FakeGamecastData.HomeId)));

        // With no side at the spot, short of the line on fourth down is the same.
        Assert.Equal(PlayCallKind.TurnoverOnDowns,
            Call(Play("Rush", start: 40, end: 39, down: 4, distance: 2, endDown: 1, endTeam: null))?.Kind);

        // A fourth down converted is a first down.
        Assert.Equal(PlayCallKind.FirstDown,
            Call(Play("Rush", start: 40, end: 37, down: 4, distance: 2, endDown: 1))?.Kind);
    }

    [Fact]
    public void A_kick_a_sack_and_a_flag_are_called_quietly()
    {
        Assert.Equal(new PlayCall(PlayCallKind.Punt, "Punt", PlayCallTone.Plain), Call(Play("Punt", start: 70, end: 30)));
        Assert.Equal(new PlayCall(PlayCallKind.Sack, "Sack", PlayCallTone.Plain), Call(Play("Sack", end: 66)));
        Assert.Equal(new PlayCall(PlayCallKind.Penalty, "Penalty", PlayCallTone.Plain), Call(Play("Penalty", end: 65, penalty: true)));

        // A flag that wiped a touchdown-length run out is the penalty, not the run.
        Assert.Equal(PlayCallKind.Penalty,
            Call(Play("Rush", text: "J.Hurts up the middle for 30 yards. PENALTY on PHI, Holding, 10 yards, enforced. NULLIFIED", penalty: true))?.Kind);
    }

    [Fact]
    public void A_first_down_earned_is_called_and_a_routine_play_is_not()
    {
        // Third and four, gained six: a conversion.
        Assert.Equal(new PlayCall(PlayCallKind.FirstDown, "First down", PlayCallTone.Plain),
            Call(Play("Pass Reception", start: 50, end: 44, down: 3, distance: 4, endDown: 1)));

        // Second and ten, gained five: nothing to call; nor an incompletion.
        Assert.Null(Call(Play("Rush")));
        Assert.Null(Call(Play("Pass Incompletion", end: 60)));
    }

    [Theory]
    [InlineData("Timeout")]
    [InlineData("Kickoff")]
    [InlineData("End Period")]
    [InlineData("Two-minute warning")]
    public void A_row_that_is_not_the_offence_moving_the_ball_is_not_called(string type)
        => Assert.Null(Call(Play(type)));

    /// <summary>A kickoff returned all the way is a touchdown, and called one; one that did not score is not called.</summary>
    [Theory]
    [InlineData("Kickoff Return Touchdown", "J.Smith 98 yd kickoff return for a TOUCHDOWN")]
    [InlineData("Kickoff", "J.Smith 100 yd kickoff return for a TOUCHDOWN")]
    public void A_kickoff_returned_for_a_touchdown_is_called(string type, string text)
    {
        Assert.Equal(new PlayCall(PlayCallKind.Touchdown, "Touchdown", PlayCallTone.Score), Call(Play(type, text: text, scoring: true)));
        Assert.Null(Call(Play(type, text: text.Replace("for a TOUCHDOWN", "to the 30", StringComparison.Ordinal))));
    }

    [Fact]
    public void The_home_side_s_first_down_is_measured_its_own_way()
    {
        // Home attacks toward a higher yard line: 30 to 42 on third and ten is a conversion.
        var play = Play("Rush", start: 30, end: 42, down: 3, distance: 10, endDown: 1, endTeam: FakeGamecastData.AwayId)
            with
        {
            Start = new GamecastSituation(3, 10, 30, null, null, null, FakeGamecastData.HomeId),
            End = new GamecastSituation(1, 10, 42, null, null, null, FakeGamecastData.HomeId)
        };

        Assert.Equal(PlayCallKind.FirstDown, PlayCalls.For(play, homeOffence: true)?.Kind);
    }
}
