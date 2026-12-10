using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// A shot's flight: from its mark to its side's basket, longer in the air the farther out and for a
/// three; a free throw from its side's line; a miss kicked back toward the court and a block
/// stopped short; none for a play that is not a shot by one of the two sides, or a field goal with
/// no place.
/// </summary>
public class CourtFlightTests
{
    private static CourtFlight? Flight(XLines.Data.Gamecast.GamecastPlay play) => CourtFlight.For(play, Hoops.Home, Hoops.Away);

    [Fact]
    public void A_shot_flies_from_its_mark_to_its_side_s_basket()
    {
        var play = Hoops.Shot(1, Hoops.Home, made: true, 25, 20);
        var flight = Flight(play)!;
        var mark = CourtTelemetry.Shots([play], Hoops.Home, Hoops.Away).Single();

        Assert.Equal((mark.X, mark.Y), (flight.FromX, flight.FromY));
        Assert.Equal((CourtGeometry.Right.HoopX, CourtGeometry.Right.HoopY), (flight.HoopX, flight.HoopY));
        Assert.Equal(20, flight.Distance, precision: 6);
        Assert.Equal((true, 2, false, false), (flight.Made, flight.Points, flight.Blocked, flight.FreeThrow));
        Assert.Equal(flight.HangMs, flight.LandMs);

        var away = Flight(Hoops.Shot(2, Hoops.Away, made: true, 25, 20))!;
        Assert.Equal((CourtGeometry.Left.HoopX, CourtGeometry.Left.HoopY), (away.HoopX, away.HoopY));
    }

    [Fact]
    public void The_hang_grows_with_the_distance_a_three_hangs_longest_and_a_free_throw_takes_its_own()
    {
        Assert.Equal(800, CourtFlight.Hang(2, three: false, freeThrow: false));
        Assert.Equal(1000, CourtFlight.Hang(10, three: false, freeThrow: false));
        Assert.Equal(1300, CourtFlight.Hang(18, three: true, freeThrow: false));
        Assert.Equal(1450, CourtFlight.Hang(25, three: true, freeThrow: false));
        Assert.Equal(1600, CourtFlight.Hang(60, three: true, freeThrow: false));
        Assert.Equal(900, CourtFlight.Hang(15, three: false, freeThrow: true));

        var layup = Flight(Hoops.Shot(1, Hoops.Home, made: true, 25, 1))!;
        var three = Flight(Hoops.Shot(2, Hoops.Home, made: true, 25, 24, points: 3))!;
        Assert.True(three.HangMs > layup.HangMs);
        Assert.True(three.Lift > layup.Lift && three.Grow > layup.Grow);
        Assert.Equal(3, three.Points);
    }

    [Fact]
    public void A_free_throw_is_shot_from_its_side_s_line()
    {
        var home = Flight(Hoops.FreeThrow(1, Hoops.Home, made: true))!;
        Assert.Equal(CourtFlight.FreeThrowSpot(true), (home.FromX, home.FromY));
        Assert.Equal(CourtGeometry.X(CourtGeometry.Length - CourtGeometry.FreeThrowLine), home.FromX);
        Assert.Equal((true, 1, 900), (home.FreeThrow, home.Points, home.HangMs));

        var away = Flight(Hoops.FreeThrow(2, Hoops.Away, made: false))!;
        Assert.Equal(CourtGeometry.X(CourtGeometry.FreeThrowLine), away.FromX);
        Assert.Equal(CourtGeometry.Y(CourtGeometry.Middle), away.FromY);
        Assert.False(away.Made);
    }

    [Fact]
    public void A_miss_kicks_back_toward_the_court_to_a_side_by_its_sequence()
    {
        var home = Flight(Hoops.Shot(1, Hoops.Home, made: false, 25, 15))!;
        var away = Flight(Hoops.Shot(2, Hoops.Away, made: false, 25, 15))!;

        // The home basket is on the right, so back toward the court is leftward; the away side's the other way.
        Assert.True(home.KickX < 0);
        Assert.True(away.KickX > 0);
        Assert.NotEqual(Math.Sign(home.KickY), Math.Sign(away.KickY));
        Assert.Equal(0, Flight(Hoops.Shot(3, Hoops.Home, made: true, 25, 15))!.KickX);
    }

    [Fact]
    public void A_blocked_shot_is_stopped_short_and_settles_when_it_is_blocked()
    {
        var flight = Flight(Hoops.Shot(1, Hoops.Away, made: false, 25, 20, text: "Ivo Marsh blocks Kit Arden 's 20-foot jumper"))!;

        Assert.True(flight.Blocked);
        Assert.Equal(flight.Dx * (1 - CourtFlight.BlockedAt), flight.BlockX, precision: 2);
        Assert.True(flight.LandMs < flight.HangMs);
    }

    /// <summary>
    /// One test of a block, shared by the flight and the call-out, so the ball is stopped short
    /// exactly when the block is called: the word "blocks" in a missed field goal's sentence,
    /// wherever it falls in it.
    /// </summary>
    [Theory]
    [InlineData("Ivo Marsh blocks Kit Arden 's 20-foot jumper", false, true)]
    [InlineData("Kit Arden misses 20-foot jumper, Ivo Marsh blocks", false, true)]
    [InlineData("Kit Arden misses 20-foot jumper (Ivo Marsh blocks.)", false, true)]
    [InlineData("BLOCKS: Ivo Marsh", false, true)]
    [InlineData("Kit Arden misses 20-foot jumper", false, false)]
    [InlineData("Ivo Blocksworth misses 20-foot jumper", false, false)]
    [InlineData("Kit Arden makes 20-foot jumper, nobody blocks", true, false)]
    public void A_block_is_read_once_for_the_flight_and_the_call(string text, bool made, bool blocked)
    {
        var play = Hoops.Shot(1, Hoops.Away, made, 25, 20, text: text);

        Assert.Equal(blocked, CourtHeadline.IsBlocked(play));
        Assert.Equal(blocked, Flight(play)!.Blocked);
        Assert.Equal(blocked, CourtCall.For(play, Hoops.Home, Hoops.Away, "WSH", "PHI") is { Kind: CourtCallKind.Block });
    }

    [Fact]
    public void A_block_is_a_field_goal_s_and_never_a_free_throw_s_or_another_play_s()
    {
        Assert.False(CourtHeadline.IsBlocked(Hoops.FreeThrow(1, Hoops.Away, made: false) with { Text = "Lena Voss misses free throw, Ivo Marsh blocks" }));
        Assert.False(CourtHeadline.IsBlocked(Hoops.Play(2, "Defensive Rebound", "Ivo Marsh blocks and rebounds", Hoops.Home)));
    }

    [Fact]
    public void Watching_a_shot_back_waits_its_flight_and_a_settle()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1300 + CourtFlight.Settle), CourtFlight.Pace(1300));
        Assert.Equal(TimeSpan.FromMilliseconds(CourtFlight.Settle), CourtFlight.Pace(-5));
    }

    [Fact]
    public void A_play_that_is_not_a_placed_shot_by_a_side_does_not_fly()
    {
        Assert.Null(Flight(Hoops.Play(1, "Defensive Rebound", "rebound", Hoops.Home)));
        Assert.Null(Flight(Hoops.Shot(2, Hoops.Home, made: true, null, null)));
        Assert.Null(Flight(Hoops.Shot(3, Hoops.Home, made: true, -214748340, -214748340)));
        Assert.Null(Flight(Hoops.Shot(4, 99, made: true, 25, 10)));
    }

    [Fact]
    public void Its_figures_are_handed_to_the_sheet_as_custom_properties_in_the_court_s_units()
    {
        var flight = Flight(Hoops.Shot(1, Hoops.Home, made: true, 25, 10))!;
        var style = flight.Style();

        Assert.Contains("--dx: -10px", style, StringComparison.Ordinal);
        Assert.Contains("--dy: 0px", style, StringComparison.Ordinal);
        Assert.Contains("--hang: 1000ms", style, StringComparison.Ordinal);
        Assert.Contains("--land: 1000ms", style, StringComparison.Ordinal);
        Assert.Contains($"--lift: -{flight.Lift.ToString(System.Globalization.CultureInfo.InvariantCulture)}px", style, StringComparison.Ordinal);
    }
}
