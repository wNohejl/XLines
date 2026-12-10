using XLines.Web.Components.Snippets;

namespace XLines.Web.Tests;

/// <summary>
/// How long the ball takes to fly a play, how a catch splits it, how long a drive played back
/// waits on each play, and where the call-out sits. The order it plays in is the shared stepper's
/// (AutoplayTests).
/// </summary>
public class PlayFlightTests
{
    private static DriveArc Arc(DriveArcKind kind, double from, double to, double fromY = 24, double toY = 24,
        string? path = "M 0 0 L 1 1", string? after = null, double? catchX = null, double? throwX = null, double? throwY = null)
        => new(1, from, to, fromY, toY, kind, Score: false, Turnover: false, Latest: true, path,
            AfterCatch: after, CatchX: catchX, ThrowX: throwX, ThrowY: throwY);

    [Fact]
    public void Every_play_flies_between_the_shortest_and_the_longest_flight()
    {
        foreach (var kind in Enum.GetValues<DriveArcKind>())
        {
            foreach (var length in new[] { 0.5, 5, 20, 60, 100 })
            {
                var flight = GamecastTelemetry.FlightOf(Arc(kind, 20, 20 + length));
                Assert.InRange(flight.Seconds, GamecastTelemetry.FlightMin, GamecastTelemetry.FlightMax);
                Assert.Equal(flight.Seconds, flight.Throw);
                Assert.Equal(0, flight.AfterCatch);
            }
        }
    }

    [Fact]
    public void A_longer_play_takes_longer_and_a_kick_hangs_longest()
    {
        var shortRun = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Run, 50, 53));
        var longRun = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Run, 50, 80));
        var deepPass = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Pass, 50, 90, toY: 10));
        var punt = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Kick, 30, 75));

        Assert.Equal(0.95, shortRun.Seconds);
        Assert.True(longRun.Seconds > shortRun.Seconds);
        Assert.True(deepPass.Seconds > longRun.Seconds);
        Assert.True(punt.Seconds >= 1.6);
    }

    [Fact]
    public void An_incompletion_flies_as_far_as_it_was_thrown()
    {
        // Its To is the snap, where the ball stays; the flight is the throw to the cross, 22 deep.
        var flight = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Incomplete, 50, 50, throwX: 72, throwY: 24));

        Assert.Equal(1.4, flight.Seconds);
    }

    [Fact]
    public void A_catch_splits_the_flight_between_the_throw_and_the_run_after_it()
    {
        // Ten in the air, twenty after the catch: the throw's third is held up to its floor, 35%.
        // 1.5 × 0.35 is 0.525 exactly, a midpoint, which rounds up to 0.55 at a twentieth; the run
        // after the catch is the rest, 0.95. (In double arithmetic it was 0.52499… and went down.)
        var flight = GamecastTelemetry.FlightOf(Arc(DriveArcKind.Pass, 50, 80, after: "M 60 24 L 80 24", catchX: 60));

        Assert.Equal(1.5, flight.Seconds);
        Assert.Equal(0.55, flight.Throw);
        Assert.Equal(0.95, flight.AfterCatch);
        Assert.Equal(flight.Seconds, flight.Throw + flight.AfterCatch, 6);
    }

    [Fact]
    public void A_snap_for_nothing_at_its_spot_takes_no_time()
        => Assert.Equal(new PlayFlight(0, 0, 0), GamecastTelemetry.FlightOf(Arc(DriveArcKind.NoGain, 50, 50, path: null)));

    [Fact]
    public void A_played_back_play_waits_longer_when_it_is_called()
    {
        var flight = new PlayFlight(1.2, 1.2, 0);

        Assert.Equal(TimeSpan.FromSeconds(1.2 + GamecastTelemetry.CallHold), GamecastTelemetry.Pace(flight, called: true));
        Assert.Equal(TimeSpan.FromSeconds(1.2 + GamecastTelemetry.QuietHold), GamecastTelemetry.Pace(flight, called: false));
    }

    [Fact]
    public void The_call_sits_over_the_play_s_end_inside_the_field()
    {
        var (x, y) = GamecastTelemetry.CallSpot(Arc(DriveArcKind.Run, 50, 70, toY: 24), "First down");
        Assert.Equal((70d, 18d), (x, y));

        // Near the top sideline it goes under.
        Assert.Equal(9, GamecastTelemetry.CallSpot(Arc(DriveArcKind.Run, 50, 70, toY: 3), "Sack").Y);

        // At a goal line it is brought in so its words stay on the field.
        var (gx, _) = GamecastTelemetry.CallSpot(Arc(DriveArcKind.Pass, 90, 110), "Touchdown");
        Assert.True(gx + "Touchdown".Length * GamecastTelemetry.LabelGlyphEm * GamecastTelemetry.CallNarrowFontSize / 2 <= FieldGeometry.Width);

        // An incompletion's call is set by its cross.
        Assert.Equal(72, GamecastTelemetry.CallSpot(Arc(DriveArcKind.Incomplete, 50, 50, throwX: 72, throwY: 24), "Turnover on downs").X);
    }

    [Fact]
    public void The_call_keeps_to_the_other_side_of_a_finished_drive_s_result()
    {
        // The result under the end: the call goes over it; the result over the end: the call goes under.
        Assert.Equal(18, GamecastTelemetry.CallSpot(Arc(DriveArcKind.Pass, 60, 80), "Touchdown", resultY: 27.4).Y);
        Assert.Equal(30, GamecastTelemetry.CallSpot(Arc(DriveArcKind.Pass, 60, 80), "Touchdown", resultY: 20.6).Y);
    }

    [Fact]
    public void A_touchdown_is_pulsed_in_the_end_zone_the_ball_ended_in()
    {
        Assert.True(GamecastTelemetry.ScoredInHomeZone(Arc(DriveArcKind.Pass, 90, 110)));
        Assert.False(GamecastTelemetry.ScoredInHomeZone(Arc(DriveArcKind.Run, 15, 10)));
    }
}
