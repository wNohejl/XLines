using XLines.Web.Components.Snippets;

namespace XLines.Web.Tests;

/// <summary>
/// Where across the field a play went, read from ESPN's sentence (<see cref="PlayLanes"/>): a
/// lateral from the offence's left (−1) to its right (1), and for a pass how far it was thrown.
/// The sentences are ESPN's own, as the play store holds them.
/// </summary>
public class PlayLanesTests
{
    [Theory]
    [InlineData("(Shotgun) J.Hurts pass short left to D.Smith to PHI 41 for 9 yards (K.Hamilton).", -PlayLanes.PassWide, PassDepth.Short)]
    [InlineData("(Shotgun) J.Daniels pass short right to A.Williams to WAS 41 for 16 yards (J.Battle).", PlayLanes.PassWide, PassDepth.Short)]
    [InlineData("(Shotgun) B.Young pass deep middle to X.Legette to ATL 10 for 55 yards (M.Hughes).", 0d, PassDepth.Deep)]
    [InlineData("J.Burrow pass deep left to J.Chase for 42 yards, TOUCHDOWN.", -PlayLanes.PassWide, PassDepth.Deep)]
    [InlineData("(Shotgun) J.Goff pass incomplete short right to A.St. Brown.", PlayLanes.PassWide, PassDepth.Short)]
    [InlineData("J.Allen pass incomplete deep middle to K.Coleman (T.Moehrig).", 0d, PassDepth.Deep)]
    public void A_pass_s_lane_and_depth_are_its_sentence_s(string text, double lateral, PassDepth depth)
        => Assert.Equal(new PlayLane(lateral, depth), PlayLanes.Of(text));

    [Theory]
    [InlineData("S.Barkley left end to PHI 30 for 5 yards (K.Hamilton).", -PlayLanes.EndLane)]
    [InlineData("S.Barkley left tackle to PHI 30 for 5 yards.", -PlayLanes.TackleLane)]
    [InlineData("S.Barkley left guard to PHI 30 for 5 yards.", -PlayLanes.GuardLane)]
    [InlineData("S.Barkley up the middle to PHI 30 for 5 yards.", 0d)]
    [InlineData("S.Barkley right guard to PHI 30 for 5 yards.", PlayLanes.GuardLane)]
    [InlineData("S.Barkley right tackle to PHI 30 for 5 yards.", PlayLanes.TackleLane)]
    [InlineData("S.Barkley right end to PHI 30 for 5 yards.", PlayLanes.EndLane)]
    [InlineData("(Shotgun) J.Hurts scrambles left end to PHI 38 for 7 yards.", -PlayLanes.EndLane)]
    [InlineData("J.Goff kneels to DET 30 for -1 yards.", 0d)]
    public void A_carry_s_lane_is_its_gap(string text, double lateral)
        => Assert.Equal(new PlayLane(lateral, null), PlayLanes.Of(text));

    /// <summary>The first direction in the sentence is the play's: the words after it are a penalty's or a return's.</summary>
    [Fact]
    public void The_first_direction_named_is_the_play_s()
    {
        var lane = PlayLanes.Of("S.Barkley right end to PHI 30 for 5 yards. PENALTY on WSH, Unnecessary Roughness, 15 yards, enforced at end of play. Next play left end.");

        Assert.Equal(new PlayLane(PlayLanes.EndLane, null), lane);
    }

    [Theory]
    [InlineData("J.Hurts sacked at PHI 33 for -7 yards (J.Allen).")]
    [InlineData("T.Way punts 48 yards to PHI 19, Center-T.Ott.")]
    [InlineData("PENALTY on PHI, False Start, 5 yards, enforced at PHI 25 - No Play.")]
    [InlineData("J.Goff spiked the ball to stop the clock.")]
    [InlineData("Timeout #1 by DET at 02:00.")]
    [InlineData("Leftover words about the leftist offence")]
    [InlineData("")]
    [InlineData(null)]
    public void A_sentence_that_names_no_direction_has_no_lane(string? text)
        => Assert.Null(PlayLanes.Of(text));
}
