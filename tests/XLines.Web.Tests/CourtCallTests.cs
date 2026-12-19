using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The plays called on the court: what each is called, in whose ink, and over which half — where
/// it happened, the away side attacking the left basket and the home side the right — or centre
/// court for the game's own; a shot is not called unless it was blocked, nor a free throw or a
/// substitution.
/// </summary>
public class CourtCallTests
{
    private static CourtCall? Call(XLines.Data.Gamecast.GamecastPlay play)
        => CourtCall.For(play, Hoops.Home, Hoops.Away, "WSH", "PHI");

    [Fact]
    public void A_rebound_is_offensive_in_the_half_its_side_attacks_and_defensive_in_the_other()
    {
        var offensive = Call(Hoops.Play(1, "Offensive Rebound", "Ivo Marsh offensive rebound", Hoops.Home))!;
        Assert.Equal((CourtCallKind.OffensiveRebound, "WSH offensive rebound", true, CourtHalf.Right),
            (offensive.Kind, offensive.Text, offensive.Home, offensive.Half));

        var defensive = Call(Hoops.Play(2, "Defensive Rebound", "Kit Arden defensive rebound", Hoops.Away))!;
        Assert.Equal((CourtCallKind.DefensiveRebound, "PHI defensive rebound", false, CourtHalf.Right),
            (defensive.Kind, defensive.Text, defensive.Home, defensive.Half));
    }

    [Fact]
    public void A_steal_is_the_other_side_s_where_the_ball_was_lost_and_a_plain_turnover_the_side_that_lost_it()
    {
        var steal = Call(Hoops.Play(1, "Bad Pass\nTurnover", "Ivo Marsh bad pass (Kit Arden steals)", Hoops.Home) with { IsTurnover = true })!;
        Assert.Equal((CourtCallKind.Steal, "PHI steal", false, CourtHalf.Right), (steal.Kind, steal.Text, steal.Home, steal.Half));

        var turnover = Call(Hoops.Play(2, "Lost Ball Turnover", "Kit Arden lost ball", Hoops.Away))!;
        Assert.Equal((CourtCallKind.Turnover, "PHI turnover", false, CourtHalf.Left), (turnover.Kind, turnover.Text, turnover.Home, turnover.Half));
    }

    [Fact]
    public void A_blocked_shot_is_called_for_the_blocker_at_the_basket_the_shooter_attacked()
    {
        var block = Call(Hoops.Shot(1, Hoops.Away, made: false, 25, 3, text: "Ivo Marsh blocks Kit Arden 's 2-foot layup"))!;
        Assert.Equal((CourtCallKind.Block, "WSH block", true, CourtHalf.Left), (block.Kind, block.Text, block.Home, block.Half));

        // A shot that was not blocked flies and is not called.
        Assert.Null(Call(Hoops.Shot(2, Hoops.Away, made: false, 25, 3)));
        Assert.Null(Call(Hoops.FreeThrow(3, Hoops.Away, made: true)));
    }

    [Fact]
    public void A_foul_is_a_defender_s_unless_it_says_offensive_and_a_technical_is_at_centre_court()
    {
        var shooting = Call(Hoops.Play(1, "Shooting Foul", "Ivo Marsh shooting foul", Hoops.Home))!;
        Assert.Equal((CourtCallKind.Foul, "WSH shooting foul", CourtHalf.Left), (shooting.Kind, shooting.Text, shooting.Half));

        var offensive = Call(Hoops.Play(2, "Offensive Foul", "Ivo Marsh offensive foul", Hoops.Home))!;
        Assert.Equal(("WSH offensive foul", CourtHalf.Right), (offensive.Text, offensive.Half));

        var technical = Call(Hoops.Play(3, "Technical Foul", "Kit Arden technical foul", Hoops.Away))!;
        Assert.Equal(("PHI technical foul", CourtHalf.Centre), (technical.Text, technical.Half));
    }

    [Fact]
    public void The_game_s_own_plays_are_called_at_centre_court()
    {
        var timeout = Call(Hoops.Play(1, "Full Timeout", "Washington full timeout", Hoops.Home))!;
        Assert.Equal((CourtCallKind.Timeout, "WSH timeout", CourtHalf.Centre), (timeout.Kind, timeout.Text, timeout.Half));

        var league = Call(Hoops.Play(2, "Official TV Timeout", "Official timeout"))!;
        Assert.Equal(("Timeout", (bool?)null), (league.Text, league.Home));

        var tip = Call(Hoops.Play(3, "Jumpball", "Ivo Marsh vs. Kit Arden"))!;
        Assert.Equal((CourtCallKind.JumpBall, "Jump ball", CourtHalf.Centre), (tip.Kind, tip.Text, tip.Half));

        var end = Call(Hoops.Play(4, "End Period", "End of the 1st Quarter", period: 1))!;
        Assert.Equal((CourtCallKind.EndOfPeriod, "End of 1st quarter"), (end.Kind, end.Text));
    }

    [Fact]
    public void A_play_the_court_does_not_call_is_none_and_a_call_sits_over_its_half()
    {
        Assert.Null(Call(Hoops.Play(1, "Substitution", "Ivo Marsh enters the game", Hoops.Home)));
        Assert.Null(Call(Hoops.Play(2, "", "Something")));

        var left = Call(Hoops.Play(3, "Lost Ball Turnover", "lost ball", Hoops.Away))!.Spot;
        var right = Call(Hoops.Play(4, "Lost Ball Turnover", "lost ball", Hoops.Home))!.Spot;
        Assert.True(left.X < CourtGeometry.X(CourtGeometry.HalfCourt));
        Assert.True(right.X > CourtGeometry.X(CourtGeometry.HalfCourt));
    }
}
