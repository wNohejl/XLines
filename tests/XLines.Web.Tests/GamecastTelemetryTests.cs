using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The numbers behind the Gamecast's field graphic and team comparison
/// (<see cref="GamecastTelemetry"/>), pinned without rendering: where each play of the drive
/// sits on the field's x (110 − yard line, on the home-goal frame), and each comparison row,
/// including the ones left out when the data cannot say them.
/// </summary>
public class GamecastTelemetryTests
{
    private const int Home = FakeGamecastData.HomeId;
    private const int Away = FakeGamecastData.AwayId;

    private static GamecastPlay Play(int? start, int? end, int? team = Away, string type = "Rush",
        bool penalty = false, bool scoring = false, bool turnover = false, long sequence = 1)
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = type,
            TeamId = team,
            IsPenalty = penalty,
            IsScoring = scoring,
            IsTurnover = turnover,
            Start = start is null ? null : new GamecastSituation(1, 10, start, null, null, null, team),
            End = end is null ? null : new GamecastSituation(2, 6, end, null, null, null, team),
        };

    // ---- The play map ------------------------------------------------------------------------

    private static GamecastPlay Said(GamecastPlay play, string text) => play with { Text = text };

    /// <summary>
    /// The away side at its own 25 is 75 yards from the home goal (x 35); four yards gained
    /// rightward puts it at 71 (x 39). A carry the sentence gives no lane stays on its snap's row,
    /// the middle of the field for a drive's first play.
    /// </summary>
    [Fact]
    public void An_away_rush_from_its_own_25_for_four_runs_rightward_on_the_middle_row()
    {
        var arc = Assert.Single(GamecastTelemetry.DriveArcs([Play(75, 71)], homeOffence: false));

        Assert.Equal((35d, 39d), (arc.From, arc.To));
        Assert.Equal((GamecastTelemetry.Middle, GamecastTelemetry.Middle), (arc.FromY, arc.ToY));
        Assert.Equal(DriveArcKind.Run, arc.Kind);
        Assert.True(arc.Latest);
        Assert.False(arc.Score || arc.Turnover);
        Assert.Null(arc.Mark);
        Assert.Equal("M 35 24 L 39 24", arc.Path);
    }

    /// <summary>The home side at its own 30 (x 80) gains twelve to its 42 (x 68): leftward.</summary>
    [Fact]
    public void A_home_gain_runs_leftward()
    {
        var arc = Assert.Single(GamecastTelemetry.DriveArcs([Play(30, 42, Home)], homeOffence: true));

        Assert.Equal((80d, 68d), (arc.From, arc.To));
        Assert.Equal(DriveArcKind.Run, arc.Kind);
    }

    /// <summary>
    /// The offence's left turns with the way it is going. The away side attacks rightward, so its
    /// left hand is the top sideline (y 0); the home side attacks leftward, its left the bottom one
    /// (y 48). A lane of ±1 reaches <see cref="GamecastTelemetry.LaneHalf"/> from the middle.
    /// </summary>
    [Fact]
    public void The_offence_s_left_is_the_top_sideline_for_the_away_side_and_the_bottom_for_the_home_side()
    {
        Assert.Equal(9, GamecastTelemetry.LaneY(-1, homeOffence: false));
        Assert.Equal(39, GamecastTelemetry.LaneY(1, homeOffence: false));
        Assert.Equal(39, GamecastTelemetry.LaneY(-1, homeOffence: true));
        Assert.Equal(9, GamecastTelemetry.LaneY(1, homeOffence: true));
        Assert.Equal(24, GamecastTelemetry.LaneY(0, homeOffence: true));
        Assert.Equal(39, GamecastTelemetry.LaneY(3, homeOffence: false));
    }

    /// <summary>
    /// "left end" is the offence's left: for the away side, toward the top sideline; for the home
    /// side, toward the bottom. A carry goes across to its gap within a yard and a half of the snap
    /// and then straight down the field along its lane.
    /// </summary>
    [Fact]
    public void A_carry_round_the_left_end_bends_to_the_offence_s_own_left()
    {
        var away = Assert.Single(GamecastTelemetry.DriveArcs(
            [Said(Play(75, 71), "S.Barkley left end to PHI 29 for 4 yards")], homeOffence: false));
        var home = Assert.Single(GamecastTelemetry.DriveArcs(
            [Said(Play(30, 42, Home), "B.Robinson left end to WSH 42 for 12 yards")], homeOffence: true));

        Assert.Equal(13.5, away.ToY, 6);
        Assert.Equal("M 35 24 L 36.5 13.5 L 39 13.5", away.Path);

        Assert.Equal(34.5, home.ToY, 6);
        Assert.Equal("M 80 24 L 78.5 34.5 L 68 34.5", home.Path);
    }

    /// <summary>
    /// A pass is a curve to its lane, bowed outward from the middle; a carry of the same length is
    /// angular. "pass short right" for the away side lands below the middle.
    /// </summary>
    [Fact]
    public void A_pass_is_a_curve_to_its_lane_and_a_run_is_angular()
    {
        var arcs = GamecastTelemetry.DriveArcs(
        [
            Said(Play(75, 65, type: "Rush", sequence: 1), "S.Barkley right tackle to PHI 35 for 10 yards"),
            Said(Play(65, 55, type: "Pass Reception", sequence: 2), "J.Hurts pass short right to A.Brown to PHI 45 for 10 yards"),
            Said(Play(55, 25, type: "Pass Reception", sequence: 3), "J.Hurts pass deep middle to D.Smith to WSH 25 for 30 yards"),
            Play(25, 0, type: "Passing Touchdown", scoring: true, sequence: 4),
        ], homeOffence: false);

        Assert.Equal(new[] { DriveArcKind.Run, DriveArcKind.Pass, DriveArcKind.Pass, DriveArcKind.Pass }, arcs.Select(a => a.Kind));
        Assert.Contains(" L ", arcs[0].Path);
        Assert.DoesNotContain(" Q ", arcs[0].Path);

        Assert.StartsWith("M 45 ", arcs[1].Path);
        Assert.Contains(" Q ", arcs[1].Path);
        Assert.EndsWith("55 35.25", arcs[1].Path);

        // The right tackle ended at y 30.3, outside the hashes: the next snap is brought in to the bottom hash.
        Assert.Equal(GamecastTelemetry.HashBottom, arcs[1].FromY);

        // Each starts where the one before ended, down the field.
        for (var i = 1; i < arcs.Count; i++)
            Assert.Equal(arcs[i - 1].To, arcs[i].From);

        // A pass down the middle still bows, toward the top sideline, so it never reads as a carry:
        // thirty yards long, its bow is the most a pass's is, 3.5, its control twice that off.
        Assert.Equal("M 55 27 Q 70 18.5 85 24", arcs[2].Path);

        Assert.True(arcs[^1].Score);
        Assert.Equal(110, arcs[^1].To);
    }

    /// <summary>
    /// The ball is spotted where the play before it ended, brought in to the nearer row of hashes;
    /// a drive's first snap is in the middle.
    /// </summary>
    [Fact]
    public void A_snap_is_spotted_between_the_hashes()
    {
        Assert.Equal(GamecastTelemetry.Middle, GamecastTelemetry.SnapY(null));
        Assert.Equal(GamecastTelemetry.HashBottom, GamecastTelemetry.SnapY(35));
        Assert.Equal(GamecastTelemetry.HashTop, GamecastTelemetry.SnapY(9));
        Assert.Equal(25, GamecastTelemetry.SnapY(25));
    }

    /// <summary>A fumble after a catch is typed as the fumble, but its words say it was thrown.</summary>
    [Fact]
    public void A_play_whose_words_say_pass_is_drawn_as_one()
    {
        var play = Play(68, 48, type: "Fumble Recovery (Opponent)", turnover: true) with
        {
            Text = "(Shotgun) J.Browning pass short right to J.Chase to CIN 47 for 15 yards. FUMBLES",
        };

        var arc = Assert.Single(GamecastTelemetry.DriveArcs([play], homeOffence: false));

        Assert.Equal(DriveArcKind.Pass, arc.Kind);
        Assert.True(arc.Turnover);
        Assert.False(arc.Score);
    }

    /// <summary>
    /// An away sack from the home 40 (60 out, x 50) back to its own 33 (67 out, x 43) is a loss of
    /// seven: straight back along its row, with a bar where the passer was brought down.
    /// </summary>
    [Fact]
    public void A_sack_goes_straight_back_to_a_bar()
    {
        var arcs = GamecastTelemetry.DriveArcs(
            [Said(Play(60, 67, type: "Sack"), "J.Hurts sacked at PHI 33 for -7 yards"), Play(67, 99, type: "Rush", sequence: 2)],
            homeOffence: false);

        Assert.Equal(DriveArcKind.Loss, arcs[0].Kind);
        Assert.Equal((50d, 43d), (arcs[0].From, arcs[0].To));
        Assert.Equal("M 50 24 L 43 24", arcs[0].Path);
        Assert.Equal("M 43 22.8 L 43 25.2", arcs[0].Mark);

        // A run for a loss is a loss too.
        Assert.Equal(DriveArcKind.Loss, arcs[1].Kind);
        Assert.NotNull(arcs[1].Mark);
    }

    [Fact]
    public void A_penalty_is_a_straight_line_along_its_row_whichever_way_it_went()
    {
        var arcs = GamecastTelemetry.DriveArcs(
            [Said(Play(50, 45, penalty: true), "PENALTY on WSH, Defensive Offside, 5 yards, left end"),
             Play(45, 50, type: "Penalty", sequence: 2)], homeOffence: false);

        Assert.All(arcs, a => Assert.Equal(DriveArcKind.Penalty, a.Kind));
        Assert.Equal("M 60 24 L 65 24", arcs[0].Path);
        Assert.Equal("M 65 24 L 60 24", arcs[1].Path);
        Assert.All(arcs, a => Assert.Equal(a.FromY, a.ToY));
    }

    /// <summary>
    /// An incompletion has no end spot: it is drawn from its spot as far as it was thrown — 8 yards
    /// short, 22 deep, 12 when the sentence does not say — toward its lane, ending in a cross; the
    /// ball stays where it was, so the next snap is on the same spot and row.
    /// </summary>
    [Fact]
    public void An_incompletion_is_drawn_as_far_as_it_was_thrown_and_ends_in_a_cross()
    {
        var arcs = GamecastTelemetry.DriveArcs(
        [
            Said(Play(50, 50, type: "Pass Incompletion"), "J.Hurts pass incomplete deep left to A.Brown."),
            Said(Play(50, 45, type: "Rush", sequence: 2), "S.Barkley up the middle to WSH 45 for 5 yards"),
        ], homeOffence: false);

        var incomplete = arcs[0];
        Assert.Equal(DriveArcKind.Incomplete, incomplete.Kind);
        Assert.Equal((60d, 60d), (incomplete.From, incomplete.To));
        Assert.Equal((24d, 24d), (incomplete.FromY, incomplete.ToY));

        // Deep is 22 yards rightward for the away side (x 82); its left is the top sideline (y 12.75).
        Assert.StartsWith("M 60 24 Q ", incomplete.Path);
        Assert.EndsWith(" 82 12.75", incomplete.Path);
        Assert.Equal("M 81.1 11.85 L 82.9 13.65 M 81.1 13.65 L 82.9 11.85", incomplete.Mark);

        // The next snap is where the incompletion left the ball.
        Assert.Equal((60d, 24d), (arcs[1].From, arcs[1].FromY));
    }

    [Theory]
    [InlineData(PassDepth.Short, false, 68)]
    [InlineData(PassDepth.Deep, false, 82)]
    [InlineData(null, false, 72)]
    [InlineData(PassDepth.Short, true, 52)]
    [InlineData(PassDepth.Deep, true, 38)]
    public void An_incompletion_s_reach_is_its_depth_toward_the_goal_attacked(PassDepth? depth, bool home, double x)
    {
        var lane = depth is null ? null : new PlayLane(0, depth);

        Assert.Equal((x, 24d), GamecastTelemetry.ThrowTarget(60, 24, lane, home));
    }

    [Fact]
    public void An_incompletion_never_reaches_past_the_end_of_the_end_zone_and_keeps_its_row_with_no_lane()
    {
        Assert.Equal((120d, 24d), GamecastTelemetry.ThrowTarget(108, 25, new PlayLane(0, PassDepth.Deep), homeOffence: false));
        Assert.Equal((0d, 22d), GamecastTelemetry.ThrowTarget(12, 22, null, homeOffence: true));
        Assert.Equal((120d, 22d), GamecastTelemetry.ThrowTarget(108, 22, null, homeOffence: false));
    }

    /// <summary>A spike is a snap for nothing, a dot at its spot; a run up the middle for none, the same.</summary>
    [Fact]
    public void A_spike_and_a_run_for_nothing_are_dots_and_a_run_for_nothing_to_a_side_goes_across()
    {
        var arcs = GamecastTelemetry.DriveArcs(
        [
            Said(Play(50, 50, type: "Pass Incompletion"), "J.Goff spiked the ball to stop the clock."),
            Said(Play(50, 50, type: "Rush", sequence: 2), "D.Montgomery up the middle to WSH 50 for no gain"),
            Said(Play(50, 50, type: "Rush", sequence: 3), "D.Montgomery left end to WSH 50 for no gain"),
        ], homeOffence: false);

        Assert.All(arcs, a => Assert.Equal(DriveArcKind.NoGain, a.Kind));
        Assert.Null(arcs[0].Path);
        Assert.Null(arcs[1].Path);
        Assert.Equal("M 60 24 L 60 13.5", arcs[2].Path);
    }

    /// <summary>
    /// Kickoffs are left out: ESPN files one under the receiving side's drive, but its ball goes
    /// from the kicker's 35 toward the receiver's own goal and would read as the drive's first play
    /// losing sixty yards. Game 2049's first drive opens with one (35 → 76, under CIN).
    /// </summary>
    [Fact]
    public void A_play_missing_either_end_is_skipped_as_are_timeouts_period_ends_and_kickoffs()
    {
        var arcs = GamecastTelemetry.DriveArcs(
        [
            Play(null, 40),
            Play(40, null),
            Play(35, 76, type: "Kickoff"),
            Play(40, 40, type: "Official Timeout"),
            Play(40, 40, type: "Timeout"),
            Play(75, 75, type: "Two-minute warning"),
            Play(75, 75, type: "End Period"),
            Play(75, 75, type: "End of Half"),
            Play(75, 75, type: "End of Game"),
            Play(30, 30, type: "Kickoff Return Touchdown"),
            Play(75, 70),
        ], homeOffence: false);

        var arc = Assert.Single(arcs);
        Assert.Equal(35, arc.From);
    }

    /// <summary>
    /// A punt is the long ball, dotted: from game 2049's first drive, CIN punting from its 24
    /// (76 out, x 34) to where WSH took it at its 19 (x 91), drawn to the middle of the field and
    /// bowed toward the top sideline.
    /// </summary>
    [Fact]
    public void A_punt_is_a_kick_to_where_it_was_taken()
    {
        var arc = Assert.Single(GamecastTelemetry.DriveArcs([Play(76, 19, type: "Punt")], homeOffence: false));

        Assert.Equal(DriveArcKind.Kick, arc.Kind);
        Assert.Equal((34d, 91d), (arc.From, arc.To));
        Assert.Equal(GamecastTelemetry.Middle, arc.ToY);
        Assert.Equal("M 34 24 Q 62.5 14.88 91 24", arc.Path);
    }

    /// <summary>
    /// A field goal goes at the posts: ESPN ends a good one on the goal line and a missed one at its
    /// own spot, and both are drawn to the goal line the offence attacks — home's is the away goal
    /// (100 out, x 10), away's the home goal (x 110) — at the middle, where the posts are.
    /// </summary>
    [Fact]
    public void A_field_goal_is_a_kick_to_the_goal_attacked()
    {
        var good = Assert.Single(GamecastTelemetry.DriveArcs([Play(76, 100, Home, type: "Field Goal Good", scoring: true)], homeOffence: true));
        var missed = Assert.Single(GamecastTelemetry.DriveArcs([Play(53, 53, type: "Field Goal Missed")], homeOffence: false));

        Assert.Equal(DriveArcKind.Kick, good.Kind);
        // To the posts on the end line, ten yards behind the goal line, not to the goal line.
        Assert.Equal((34d, GamecastTelemetry.PostX(home: false)), (good.From, good.To));
        Assert.Equal(GamecastTelemetry.Middle, good.ToY);
        Assert.True(good.Score);

        Assert.Equal(DriveArcKind.Kick, missed.Kind);
        Assert.Equal((57d, GamecastTelemetry.PostX(home: true)), (missed.From, missed.To));
        Assert.False(missed.Score);
    }

    /// <summary>From the away 45 (55 out, x 55) to the home 40 (x 70): across the fifty at x 60.</summary>
    [Fact]
    public void A_drive_crosses_midfield_and_only_its_last_arc_is_the_latest()
    {
        var arcs = GamecastTelemetry.DriveArcs(
            [Play(75, 55), Play(55, 40, sequence: 2)], homeOffence: false);

        Assert.Equal(2, arcs.Count);
        Assert.Equal((35d, 55d), (arcs[0].From, arcs[0].To));
        Assert.Equal((55d, 70d), (arcs[1].From, arcs[1].To));
        Assert.True(arcs[1].From < GamecastTelemetry.Midfield && arcs[1].To > GamecastTelemetry.Midfield);
        Assert.False(arcs[0].Latest);
        Assert.True(arcs[1].Latest);
        Assert.Equal(new long[] { 1, 2 }, arcs.Select(a => a.Sequence));
    }

    /// <summary>
    /// An interception is drawn as the pass it was, whichever way it was returned, and marked; a
    /// pick-six is the turnover, not the offence's score; a safety scores for the defence and is
    /// not the offence's either. Ends are clamped to the field.
    /// </summary>
    [Fact]
    public void A_score_and_a_turnover_are_marked_and_ends_are_clamped_to_the_field()
    {
        var arcs = GamecastTelemetry.DriveArcs(
        [
            Play(8, -3, type: "Rushing Touchdown", scoring: true),
            Play(79, 74, Home, type: "Pass Interception Return", turnover: true, sequence: 2),
            Play(36, 100, Home, type: "Interception Return Touchdown", scoring: true, turnover: true, sequence: 3),
            Play(2, 0, Home, type: "Safety", scoring: true, sequence: 4),
        ], homeOffence: true);

        Assert.True(arcs[0].Score);
        Assert.Equal(110, arcs[0].To);

        Assert.Equal(DriveArcKind.Pass, arcs[1].Kind);
        Assert.True(arcs[1].Turnover);
        Assert.Contains(" Q ", arcs[1].Path);

        Assert.True(arcs[2].Turnover);
        Assert.False(arcs[2].Score);

        Assert.False(arcs[3].Score);
    }

    [Fact]
    public void No_plays_is_no_arcs()
    {
        Assert.Empty(GamecastTelemetry.DriveArcs([], homeOffence: true));
        Assert.Empty(GamecastTelemetry.DriveArcs(null, homeOffence: true));
        Assert.Empty(GamecastTelemetry.DriveArcs([Play(null, null), Play(40, 40, type: "Timeout")], homeOffence: true));
    }

    // ---- The catch and the run after it ----------------------------------------------------------

    private static string N(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The away side at its own 25 (x 35) completes a pass for sixteen, seven of them after the
    /// catch: caught nine yards on, at its 34 (yard line 66, x 44), and run on to its 41 (x 51). The
    /// throw is a curve from the snap to the catch on the lane; the run after it a straight line
    /// along the lane to the end.
    /// </summary>
    [Fact]
    public void A_pass_with_yards_after_the_catch_splits_into_the_throw_and_the_run_after_it()
    {
        var play = Said(Play(75, 59, type: "Pass Reception"), "J.Hurts pass short right to A.Brown to PHI 41 for 16 yards")
            with
        { Yardage = 16, YardsAfterCatch = 7 };

        var arc = Assert.Single(GamecastTelemetry.DriveArcs([play], homeOffence: false));

        Assert.Equal(DriveArcKind.Pass, arc.Kind);
        Assert.Equal((35d, 51d), (arc.From, arc.To));
        Assert.Equal(44d, arc.CatchX);
        Assert.Equal(66, GamecastTelemetry.CatchYardLine(play, 75, 59, homeOffence: false));
        Assert.StartsWith("M 35 24 Q ", arc.Path);
        Assert.EndsWith($" 44 {N(arc.ToY)}", arc.Path);
        Assert.Equal($"M 44 {N(arc.ToY)} L 51 {N(arc.ToY)}", arc.AfterCatch);
        Assert.True(arc.Latest);
    }

    /// <summary>
    /// A home screen for three with six after the catch was caught three yards behind the line: the
    /// arithmetic never puts the catch behind the snap, so it is caught at the snap (x 80), the
    /// throw a short straight line across to the lane and the whole gain the run after it.
    /// </summary>
    [Fact]
    public void A_screen_caught_behind_the_line_is_caught_at_the_snap_and_thrown_across()
    {
        var play = Said(Play(30, 33, Home, type: "Pass Reception"), "J.Daniels pass short left to A.Ekeler to WSH 33 for 3 yards")
            with
        { Yardage = 3, YardsAfterCatch = 6 };

        var arc = Assert.Single(GamecastTelemetry.DriveArcs([play], homeOffence: true));

        Assert.Equal(30, GamecastTelemetry.CatchYardLine(play, 30, 33, homeOffence: true));
        Assert.Equal(80d, arc.CatchX);
        Assert.Equal($"M 80 24 L 80 {N(arc.ToY)}", arc.Path);
        Assert.Equal($"M 80 {N(arc.ToY)} L 77 {N(arc.ToY)}", arc.AfterCatch);
        Assert.Equal("−3 air, 6 after catch", GamecastTelemetry.AirAndAfter(play));
    }

    /// <summary>
    /// Without yards after the catch, with none, on a pass that lost ground, or on one given away
    /// after the catch, a pass is drawn whole, as before: no catch and no run after it.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(5, true)]
    public void A_pass_without_a_known_catch_is_drawn_whole(int? afterCatch, bool turnover)
    {
        var play = Play(75, 63, type: "Pass Reception", turnover: turnover) with { Yardage = 12, YardsAfterCatch = afterCatch };

        var arc = Assert.Single(GamecastTelemetry.DriveArcs([play], homeOffence: false));

        Assert.Null(arc.AfterCatch);
        Assert.Null(arc.CatchX);
        Assert.Null(GamecastTelemetry.AirAndAfter(play));
        Assert.Null(GamecastTelemetry.CatchYardLine(Play(75, 80, type: "Pass Reception") with { YardsAfterCatch = 3 }, 75, 80, homeOffence: false));
    }

    /// <summary>The words under the field say how a completed pass's yards split, after its headline.</summary>
    [Fact]
    public void The_play_in_words_says_the_yards_in_the_air_and_after_the_catch()
    {
        var play = Play(75, 59, type: "Pass Reception") with { Yardage = 16, YardsAfterCatch = 7 };

        Assert.Equal("9 air, 7 after catch", GamecastTelemetry.AirAndAfter(play));
        Assert.EndsWith("(9 air, 7 after catch)", GamecastTelemetry.PlayWords(play));
        Assert.DoesNotContain("after catch", GamecastTelemetry.PlayWords(play with { YardsAfterCatch = null }));
    }

    // ---- A club's colour in its end zone -----------------------------------------------------------

    /// <summary>
    /// The end zone's style is built only from six hex digits, checked here where it becomes
    /// markup: anything else — a '#', a short form, a name, an attempt to close the declaration and
    /// open another — builds no style at all.
    /// </summary>
    [Theory]
    [InlineData("5a1414", "--zone-club: #5a1414")]
    [InlineData("FFB612", "--zone-club: #ffb612")]
    [InlineData("#5a1414", null)]
    [InlineData("fff", null)]
    [InlineData("red", null)]
    [InlineData("5a14; background: url(x)", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void An_end_zones_tint_is_built_only_from_six_hex_digits(string? color, string? style)
        => Assert.Equal(style, GamecastTelemetry.ZoneStyle(color));

    // ---- The stepper's slice -------------------------------------------------------------------

    [Fact]
    public void Stepping_shows_the_drive_as_far_as_the_play_stepped_to_drawn_as_the_latest()
    {
        var arcs = GamecastTelemetry.DriveArcs(
            [Play(75, 70), Play(70, 60, sequence: 2), Play(60, 50, sequence: 3)], homeOffence: false);

        var second = GamecastTelemetry.Through(arcs, 1);
        Assert.Equal(new long[] { 1, 2 }, second.Select(a => a.Sequence));
        Assert.Equal(new[] { false, true }, second.Select(a => a.Latest));

        // Past either end is brought back to it; the whole drive is the last play's step.
        Assert.Equal(arcs, GamecastTelemetry.Through(arcs, 9));
        Assert.Equal(new long[] { 1 }, GamecastTelemetry.Through(arcs, -1).Select(a => a.Sequence));
        Assert.True(GamecastTelemetry.Through(arcs, -1)[0].Latest);
        Assert.Empty(GamecastTelemetry.Through([], 0));

        // The drive itself is left as it was.
        Assert.True(arcs[2].Latest);
        Assert.False(arcs[1].Latest);
    }

    // ---- First downs ---------------------------------------------------------------------------

    private static GamecastPlay Downs(int down, int distance, int start, int end, int endDown, int? endTeam = Away,
        string type = "Rush", bool penalty = false, bool scoring = false, bool turnover = false, long sequence = 1)
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = type,
            IsPenalty = penalty,
            IsScoring = scoring,
            IsTurnover = turnover,
            Start = new GamecastSituation(down, distance, start, null, null, null, Away),
            End = new GamecastSituation(endDown, 10, end, null, null, null, endTeam),
        };

    [Theory]
    [InlineData(3, 4, 66, 60, 1, 3)]     // third and four, six gained: a conversion
    [InlineData(4, 1, 41, 39, 1, 4)]     // fourth and one, two gained
    [InlineData(2, 6, 60, 52, 1, 2)]     // second and six, eight gained
    [InlineData(1, 10, 75, 60, 1, 1)]    // first and ten, fifteen gained: a new set
    [InlineData(1, 10, 75, 80, 1, null)] // a flag back to first and fifteen: no new set
    [InlineData(1, 10, 75, 70, 1, null)] // offside to first and five: no new set
    [InlineData(3, 2, 50, 49, 4, null)]  // third and two, one gained: fourth down
    [InlineData(2, 6, 60, 58, 3, null)]  // short of the line
    public void A_first_down_is_earned_on_its_down_and_a_first_down_moved_by_a_flag_is_not_one(
        int down, int distance, int start, int end, int endDown, int? expected)
        => Assert.Equal(expected, GamecastTelemetry.FirstDownOn(Downs(down, distance, start, end, endDown), homeOffence: false));

    [Fact]
    public void A_first_down_by_penalty_counts_and_the_home_side_gains_up_the_frame()
    {
        Assert.Equal(3, GamecastTelemetry.FirstDownOn(Downs(3, 8, 50, 45, 1, type: "Penalty", penalty: true), homeOffence: false));
        Assert.Equal(1, GamecastTelemetry.FirstDownOn(Downs(1, 10, 25, 40, 1) with
        {
            Start = new GamecastSituation(1, 10, 25, null, null, null, Home),
            End = new GamecastSituation(1, 10, 40, null, null, null, Home),
        }, homeOffence: true));
    }

    [Fact]
    public void A_score_a_turnover_a_kick_or_a_change_of_side_is_not_a_first_down()
    {
        Assert.Null(GamecastTelemetry.FirstDownOn(Downs(3, 4, 10, 0, 1, scoring: true, type: "Rushing Touchdown"), homeOffence: false));
        Assert.Null(GamecastTelemetry.FirstDownOn(Downs(3, 4, 50, 40, 1, turnover: true, type: "Pass Interception Return"), homeOffence: false));
        Assert.Null(GamecastTelemetry.FirstDownOn(Downs(4, 9, 70, 30, 1, type: "Punt"), homeOffence: false));
        Assert.Null(GamecastTelemetry.FirstDownOn(Downs(4, 2, 40, 39, 1, endTeam: Home, type: "Rush"), homeOffence: false));
        Assert.Null(GamecastTelemetry.FirstDownOn(Downs(1, 10, 40, 40, 1, type: "Timeout"), homeOffence: false));
        Assert.Null(GamecastTelemetry.FirstDownOn(FakeGamecastData.Play(1, 1, "no spot"), homeOffence: false));
    }

    [Fact]
    public void The_drive_s_paths_carry_the_down_each_first_down_was_earned_on()
    {
        var arcs = GamecastTelemetry.DriveArcs(
            [Downs(1, 10, 75, 72, 2), Downs(2, 7, 72, 70, 3, sequence: 2), Downs(3, 5, 70, 62, 1, sequence: 3)],
            homeOffence: false);

        Assert.Equal(new int?[] { null, null, 3 }, arcs.Select(a => a.FirstDownOn));
    }

    // ---- The play in words ---------------------------------------------------------------------

    [Fact]
    public void A_play_in_words_is_its_down_and_spot_then_its_headline()
    {
        var play = FakeGamecastData.Play(1, 1, "J.Hurts pass short right to A.Brown to WSH 18 for 16 yards") with
        {
            Type = "Pass Reception",
            Yardage = 16,
            Start = new GamecastSituation(3, 4, 34, null, "3rd & 4 at WSH 34", null, Away),
        };

        Assert.Equal($"3rd & 4 at WSH 34 · {PlayHeadline.For(play)}", GamecastTelemetry.PlayWords(play));
        Assert.Equal(PlayHeadline.For(play), GamecastTelemetry.PlayWords(play with { Start = null }));
        Assert.Null(GamecastTelemetry.PlayWords(play with { Start = null, Type = null, Text = " " }));
        Assert.Equal("3rd & 4 at WSH 34", GamecastTelemetry.PlayWords(play with { Type = null, Text = null }));
    }

    // ---- The plays that moved the game ----------------------------------------------------------

    private static GamecastPlay Win(long sequence, double? home, long? id = null, int? drive = 1)
        => FakeGamecastData.Play(sequence, drive, "play", win: home, id: id);

    /// <summary>
    /// A play's swing is the home side's win probability less the latest earlier play's that holds
    /// one, in points: a play with none is skipped and has none, and the first play that holds one
    /// has nothing to measure from. The order is the game's, by sequence, whatever order they come in.
    /// </summary>
    [Fact]
    public void A_swing_is_from_the_latest_earlier_play_with_a_probability_and_the_first_has_none()
    {
        var plays = new[] { Win(4, .40), Win(1, null), Win(2, .50), Win(3, .64), Win(5, null), Win(6, .70) };

        var swings = GamecastTelemetry.WinSwings(plays);

        Assert.False(swings.ContainsKey(Win(1, null).Id));
        Assert.False(swings.ContainsKey(Win(2, null).Id));
        Assert.Equal(14, swings[Win(3, null).Id], 6);
        Assert.Equal(-24, swings[Win(4, null).Id], 6);
        Assert.False(swings.ContainsKey(Win(5, null).Id));
        Assert.Equal(30, swings[Win(6, null).Id], 6);

        Assert.Empty(GamecastTelemetry.WinSwings([]));
        Assert.Empty(GamecastTelemetry.WinSwings([Win(1, .5)]));
    }

    [Fact]
    public void A_swing_is_signed_for_home_and_turned_toward_the_side_with_the_ball()
    {
        Assert.Equal(12, GamecastTelemetry.ForOffence(12, homeOffence: true));
        Assert.Equal(-12, GamecastTelemetry.ForOffence(12, homeOffence: false));
        Assert.Equal(8, GamecastTelemetry.ForOffence(-8, homeOffence: false));

        // In words the side whose chance rose is named, never a bare sign.
        Assert.Equal("WSH +14", GamecastTelemetry.SwingText(14.2, "WSH", "PHI"));
        Assert.Equal("PHI +21", GamecastTelemetry.SwingText(-20.6, "WSH", "PHI"));
        Assert.Equal("Away +5", GamecastTelemetry.SwingText(-5, null, " "));
        Assert.Null(GamecastTelemetry.SwingText(0.4, "WSH", "PHI"));

        Assert.Equal(("+12", "−8", "0"), (GamecastTelemetry.Signed(12), GamecastTelemetry.Signed(-8), GamecastTelemetry.Signed(0)));
    }

    /// <summary>
    /// Five points either way is told in words; ten is big, and marked on the field — both on the
    /// whole points printed, so 9.6, printed "+10", is big, and 4.4, printed "+4", is not told.
    /// </summary>
    [Theory]
    [InlineData(4.4, false, false)]
    [InlineData(4.5, true, false)]
    [InlineData(5, true, false)]
    [InlineData(-5, true, false)]
    [InlineData(9.4, true, false)]
    [InlineData(9.6, true, true)]
    [InlineData(-9.5, true, true)]
    [InlineData(10, true, true)]
    [InlineData(-14, true, true)]
    public void A_swing_of_five_is_notable_and_of_ten_big(double swing, bool notable, bool big)
    {
        Assert.Equal(notable, GamecastTelemetry.IsNotable(swing));
        Assert.Equal(big, GamecastTelemetry.IsBig(swing));
    }

    /// <summary>
    /// The field marks every swing of ten or more, and the drive's single biggest when it is five
    /// or more: a drive whose biggest play moved it seven points still shows which play that was.
    /// </summary>
    [Fact]
    public void The_field_marks_every_big_swing_and_the_drive_s_biggest_from_five()
    {
        Assert.Equal(new long[] { 2, 4 }, GamecastTelemetry.FlaggedSwings([(1, 3d), (2, -12d), (3, null), (4, 10d)]).Order());
        Assert.Equal(new long[] { 3 }, GamecastTelemetry.FlaggedSwings([(1, 3d), (2, -4d), (3, 7d), (4, -7d)]).Order());
        Assert.Empty(GamecastTelemetry.FlaggedSwings([(1, 3d), (2, -4.4d), (3, null)]));

        // On the points printed: a 9.6 is a ten, and a drive's biggest of 4.6 prints as a five.
        Assert.Equal(new long[] { 2 }, GamecastTelemetry.FlaggedSwings([(1, 3d), (2, 9.6d)]).Order());
        Assert.Equal(new long[] { 2 }, GamecastTelemetry.FlaggedSwings([(1, 3d), (2, -4.6d)]).Order());
        Assert.Empty(GamecastTelemetry.FlaggedSwings([]));
    }

    [Fact]
    public void The_line_under_the_field_ends_with_a_notable_swing_naming_the_side_that_gained()
    {
        var play = FakeGamecastData.Play(1, 1, "J.Hurts pass short right to A.Brown to WSH 18 for 16 yards") with
        {
            Type = "Pass Reception",
            Yardage = 16,
            Start = new GamecastSituation(3, 4, 34, null, "3rd & 4 at WSH 34", null, Away),
        };
        var words = GamecastTelemetry.PlayWords(play);

        Assert.Equal($"{words} · PHI +14 win", GamecastTelemetry.PlayWords(play, -14, "WSH", "PHI"));
        Assert.Equal(words, GamecastTelemetry.PlayWords(play, 4, "WSH", "PHI"));
        Assert.Equal(words, GamecastTelemetry.PlayWords(play, null, "WSH", "PHI"));
    }

    // ---- The swings' labels on the field ----------------------------------------------------------

    private static GamecastPlay Snap(long sequence, string type, string text, int start, int end, double win, bool scoring = false)
        => FakeGamecastData.Play(sequence, 1, text, scoring: scoring, win: win) with
        {
            Type = type,
            TeamId = Home,
            Start = new GamecastSituation(1, 10, start, null, null, null, Home),
            End = new GamecastSituation(1, 10, end, null, null, null, Home),
        };

    /// <summary>
    /// CIN @ WSH, the last drive: WSH (home, attacking leftward) from its 28 to a field goal at the
    /// CIN 8, its chance after each play 17.6 (the kickoff), 40.2, 27.5, 79.9, 90.7 and 100. Four
    /// plays swing ten points or more — the completion to the 50 (WSH +23), the spike there (CIN +13),
    /// the completion to the 8 (WSH +52) and the spike there (WSH +11) — and the field goal's result
    /// is named at the 8 too.
    /// </summary>
    internal static readonly GamecastPlay[] LastDrive =
    [
        Snap(1, "Kickoff", "E.McPherson kicks 65 yards from CIN 35 to WSH 0. B.Robinson to WSH 28 for 28 yards", 65, 28, .176),
        Snap(2, "Pass Reception", "J.Daniels pass short right to T.McLaurin to 50 for 22 yards", 28, 50, .402),
        Snap(3, "Pass Incompletion", "J.Daniels spiked the ball to stop the clock.", 50, 50, .275),
        Snap(4, "Pass Reception", "J.Daniels pass deep middle to Z.Ertz to CIN 8 for 42 yards", 50, 92, .799),
        Snap(5, "Pass Incompletion", "J.Daniels spiked the ball to stop the clock.", 92, 92, .907),
        Snap(6, "Field Goal Good", "Z.Gonzalez 26 yard field goal is GOOD", 92, 92, 1.0, scoring: true),
    ];

    private static IReadOnlyList<SwingLabel> LabelsOf(IReadOnlyList<GamecastPlay> plays, string? result, int? endYardLine, out (string, double, double)? resultAt)
    {
        var arcs = GamecastTelemetry.DriveArcs(plays, homeOffence: true);
        var bySequence = plays.ToDictionary(p => p.Sequence);
        var swings = GamecastTelemetry.WinSwings(plays);
        double? SwingOf(long sequence) => swings.TryGetValue(bySequence[sequence].Id, out var s) ? s : null;

        var flagged = GamecastTelemetry.FlaggedSwings(arcs.Where(GamecastTelemetry.CarriesSwing).Select(a => (a.Sequence, SwingOf(a.Sequence))));
        resultAt = result is not null && endYardLine is { } end
            ? (result, GamecastTelemetry.ResultX(FieldGeometry.X(end)), GamecastTelemetry.ResultY(arcs[^1].ToY))
            : null;

        return GamecastTelemetry.SwingLabels(arcs, flagged, SwingOf, "WSH", "CIN", resultAt);
    }

    /// <summary>
    /// The drive above, laid out: the two completions are named, the spikes on their ends are not
    /// (a snap for nothing carries no label), and no label's box meets another's or the result's.
    /// </summary>
    [Fact]
    public void A_last_drive_s_swings_are_laid_out_so_no_label_meets_another_or_the_result()
    {
        var labels = LabelsOf(LastDrive, "Field Goal", 92, out var resultAt);

        Assert.Equal(new[] { "WSH +23", "WSH +52" }, labels.Select(l => l.Text));
        Assert.Equal(new long[] { 2, 4 }, labels.Select(l => l.Sequence));
        Assert.True(labels.Single(l => l.Sequence == 4).Lead);
        Assert.All(labels, l => Assert.True(l.Big));

        var (text, x, y) = resultAt!.Value;
        var boxes = labels.Select(l => GamecastTelemetry.TextBox(l.Text, l.X, l.Y)).Append(GamecastTelemetry.TextBox(text, x, y)).ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Intersects(boxes[j]), $"{boxes[i]} meets {boxes[j]}");
        }

        // The +52 ended where the result is named under the end, so it is set over the end instead.
        var lead = labels.Single(l => l.Sequence == 4);
        Assert.True(lead.Y < GamecastTelemetry.Middle, $"lead at {lead.Y}");
    }

    /// <summary>
    /// A fourth-down incompletion that turns the game: its ball stays at the snap, the end of the
    /// play before, but its throw is drawn on to a cross, and the label is set by the cross — the
    /// arc carries where it was thrown to — not beside the previous play's end.
    /// </summary>
    [Fact]
    public void An_incompletion_s_swing_is_set_by_its_cross_not_by_the_play_before()
    {
        GamecastPlay[] plays =
        [
            Snap(1, "Rush", "B.Robinson left end to WSH 40 for 12 yards", 28, 40, .50),
            Snap(2, "Pass Incompletion", "J.Daniels pass incomplete deep right intended for T.McLaurin", 40, 40, .36),
        ];

        var arcs = GamecastTelemetry.DriveArcs(plays, homeOffence: true);
        var thrown = arcs[1];
        Assert.Equal(DriveArcKind.Incomplete, thrown.Kind);
        Assert.Equal(thrown.From, thrown.To);
        Assert.NotNull(thrown.ThrowX);
        Assert.NotNull(thrown.ThrowY);
        Assert.True(Math.Abs(thrown.ThrowX!.Value - thrown.To) > 10, $"thrown to {thrown.ThrowX}, from {thrown.To}");
        Assert.Equal((thrown.ThrowX.Value, thrown.ThrowY!.Value), GamecastTelemetry.SwingAnchor(thrown));
        Assert.Null(arcs[0].ThrowX);
        Assert.Equal((arcs[0].To, arcs[0].ToY), GamecastTelemetry.SwingAnchor(arcs[0]));

        var label = Assert.Single(LabelsOf(plays, result: null, endYardLine: null, out _));
        Assert.Equal(2, label.Sequence);
        Assert.Equal("CIN +14", label.Text);
        Assert.Equal(GamecastTelemetry.SwingLabelX(thrown.ThrowX.Value), label.X, 6);
        Assert.Equal(GamecastTelemetry.SwingGap, Math.Abs(label.Y - thrown.ThrowY.Value), 6);
    }

    /// <summary>
    /// Many big swings crowded together: the biggest are kept first, at most three, a play ending on
    /// a kept play's spot is left off, and every kept box is clear of every other and of the result.
    /// </summary>
    [Fact]
    public void Crowded_swings_keep_the_biggest_three_clear_of_one_another()
    {
        DriveArc At(long sequence, double to, double toY, int? firstDownOn = null)
            => new(sequence, to + 5, to, toY, toY, DriveArcKind.Run, false, false, Latest: false, Path: "M 0 0", FirstDownOn: firstDownOn);

        var arcs = new[]
        {
            At(1, 60, 24),
            At(2, 60.5, 24.5),                 // the same spot as play 1, a bigger swing
            At(3, 64, 24),
            At(4, 58, 18, firstDownOn: 3),     // a conversion's down over its end
            At(5, 62, 30),
            At(6, 61, 27),
        };
        var swings = new Dictionary<long, double> { [1] = 12, [2] = -30, [3] = 15, [4] = 20, [5] = 11, [6] = 25 };
        var result = ("Touchdown", 62d, 27.4d);

        var labels = GamecastTelemetry.SwingLabels(arcs, swings.Keys.ToHashSet(), s => swings[s], "WSH", "CIN", result);

        Assert.InRange(labels.Count, 1, GamecastTelemetry.MaxSwingLabels);
        Assert.Contains(labels, l => l.Sequence == 2 && l.Lead && l.Text == "CIN +30");
        Assert.DoesNotContain(labels, l => l.Sequence == 1);
        Assert.Equal(labels.OrderBy(l => l.Sequence).Select(l => l.Sequence), labels.Select(l => l.Sequence));

        var boxes = labels.Select(l => GamecastTelemetry.TextBox(l.Text, l.X, l.Y))
            .Append(GamecastTelemetry.TextBox(result.Item1, result.Item2, result.Item3))
            .Append(GamecastTelemetry.TextBox("3", 58, 18 - GamecastTelemetry.ConversionGap))
            .ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Intersects(boxes[j]), $"{boxes[i]} meets {boxes[j]}");
        }

        Assert.All(labels, l => Assert.InRange(l.Y, 1.5, GamecastTelemetry.BandTop - 1));
    }

    /// <summary>A label sits under its end, over it where under is taken, and never on a snap for nothing.</summary>
    [Fact]
    public void A_swing_s_label_sits_under_its_end_else_over_it_and_never_on_a_snap_for_nothing()
    {
        var run = new DriveArc(1, 70, 60, 24, 24, DriveArcKind.Run, false, false, Latest: true, Path: "M 70 24 L 60 24");
        var spike = run with { Sequence = 2, Kind = DriveArcKind.NoGain, Path = null };

        var alone = Assert.Single(GamecastTelemetry.SwingLabels([run], new HashSet<long> { 1 }, _ => 14, "WSH", "CIN"));
        Assert.Equal((60d, 27d), (alone.X, alone.Y));

        var underTaken = Assert.Single(GamecastTelemetry.SwingLabels([run], new HashSet<long> { 1 }, _ => 14, "WSH", "CIN", ("Touchdown", 60, 27.4)));
        Assert.Equal(21, underTaken.Y);

        Assert.False(GamecastTelemetry.CarriesSwing(spike));
        Assert.Empty(GamecastTelemetry.SwingLabels([spike], new HashSet<long> { 2 }, _ => 14, "WSH", "CIN"));

        Assert.Equal(GamecastTelemetry.SwingInset, GamecastTelemetry.SwingLabelX(2));
        Assert.Equal(FieldGeometry.Width - GamecastTelemetry.SwingInset, GamecastTelemetry.SwingLabelX(119));
    }

    /// <summary>
    /// A drive's net swing is the probability after its last play that holds one less the value
    /// before its first play, for the side that had the ball; unknown with no value before it, none
    /// in it, no plays held, or no side.
    /// </summary>
    [Fact]
    public void A_drive_s_net_swing_is_for_the_side_with_the_ball()
    {
        var plays = new[]
        {
            Win(1, .50, drive: 1), Win(2, .55, drive: 1),
            Win(3, .58, drive: 2), Win(4, null, drive: 2), Win(5, .40, drive: 2),
            Win(6, null, drive: 3),
            Win(7, .45, drive: 4),
        };
        GamecastDrive D(int sequence, int? team, long? first, long? last)
            => FakeGamecastData.Drive(sequence, first ?? 0, last ?? 0, current: false) with { TeamId = team, FirstSequence = first, LastSequence = last };

        var swings = GamecastTelemetry.DriveSwings(plays,
            [D(1, Home, 1, 2), D(2, Home, 3, 5), D(3, Away, 6, 6), D(4, Away, 7, 7), D(5, null, 7, 7), D(6, Away, null, null)],
            Home);

        Assert.False(swings.ContainsKey(1));       // nothing before the game's first play
        Assert.Equal(-15, swings[2], 6);           // home .55 → .40: the home drive lost fifteen
        Assert.False(swings.ContainsKey(3));       // no probability in it
        Assert.Equal(-5, swings[4], 6);            // home .40 → .45: the away drive lost five
        Assert.False(swings.ContainsKey(5));       // nobody's drive
        Assert.False(swings.ContainsKey(6));       // no plays held
    }

    [Fact]
    public void A_drive_s_first_downs_are_its_plays_that_earned_one_at_their_end_spots()
    {
        var spots = GamecastTelemetry.FirstDownSpots(
            [Downs(1, 10, 75, 72, 2), Downs(2, 7, 72, 70, 3, sequence: 2), Downs(3, 5, 70, 62, 1, sequence: 3),
             Downs(1, 10, 62, 50, 1, sequence: 4)],
            homeOffence: false);

        Assert.Equal(new[] { 62, 50 }, spots);
        Assert.Equal(15, GamecastTelemetry.ChartSpot(92), 3);   // x 18 of 120
        Assert.Equal(GamecastTelemetry.ChartSpot(100), GamecastTelemetry.ChartSpot(140));
    }

    [Fact]
    public void The_band_runs_from_the_drive_s_start_to_the_ball()
    {
        Assert.Equal(new DriveBand(35, 20), GamecastTelemetry.Band(75, 55));
        Assert.Equal(new DriveBand(80, GamecastTelemetry.MinSegment), GamecastTelemetry.Band(30, 30));
        Assert.Null(GamecastTelemetry.Band(null, 55));
        Assert.Null(GamecastTelemetry.Band(75, null));
    }

    [Fact]
    public void The_arrow_points_the_way_the_ball_is_going_about_the_ball()
    {
        Assert.Equal("-1.4,-1.8 -4,0 -1.4,1.8", GamecastTelemetry.ArrowPoints(leftward: true));
        Assert.Equal("1.4,-1.8 4,0 1.4,1.8", GamecastTelemetry.ArrowPoints(leftward: false));
    }

    [Fact]
    public void The_result_is_kept_inside_the_field_s_edges()
    {
        Assert.Equal(GamecastTelemetry.ResultInset, GamecastTelemetry.ResultX(10));
        Assert.Equal(FieldGeometry.Width - GamecastTelemetry.ResultInset, GamecastTelemetry.ResultX(110));
        Assert.Equal(60, GamecastTelemetry.ResultX(60));

        // Under the end, or over it where under would reach the band along the bottom sideline.
        Assert.Equal(27.4, GamecastTelemetry.ResultY(24), 6);
        Assert.Equal(40.6, GamecastTelemetry.ResultY(44), 6);
    }

    // ---- The drive chart's numbers -----------------------------------------------------------

    /// <summary>
    /// Game 2049's drive 7: CIN (away) from its 9 (91 out, x 19) to the WSH 20 (x 90), a field goal.
    /// In percent of the 120-unit field: 15.833 to 75.
    /// </summary>
    [Fact]
    public void A_drive_s_bar_is_its_start_to_its_end_in_percent_of_the_field()
    {
        var bar = GamecastTelemetry.ChartBar(91, 20, homeSide: false)!;

        Assert.Equal(15.833, bar.Left);
        Assert.Equal(59.167, bar.Width);
        Assert.Equal(75, bar.End);
        Assert.False(bar.Leftward);
    }

    /// <summary>A home touchdown ends at 100 on the home-goal frame: the away goal line, x 10, 8.333%.</summary>
    [Fact]
    public void A_home_touchdown_ends_on_the_away_goal_line_going_left()
    {
        var bar = GamecastTelemetry.ChartBar(21, 100, homeSide: true)!;

        Assert.Equal(8.333, bar.End);
        Assert.True(bar.Leftward);
    }

    [Fact]
    public void A_drive_that_went_nowhere_still_has_a_mark_and_one_lacking_an_end_has_no_bar()
    {
        var still = GamecastTelemetry.ChartBar(55, 55, homeSide: true)!;
        Assert.Equal(Math.Round(100 * GamecastTelemetry.MinChartBar / FieldGeometry.Width, 3), still.Width);
        Assert.True(still.Leftward);

        // A drive that lost ground goes the other way.
        Assert.True(GamecastTelemetry.ChartBar(69, 75, homeSide: false)!.Leftward);

        Assert.Null(GamecastTelemetry.ChartBar(null, 20, homeSide: false));
        Assert.Null(GamecastTelemetry.ChartBar(35, null, homeSide: false));
    }

    [Theory]
    [InlineData("Touchdown", true, DriveOutcome.Score)]
    [InlineData("Field Goal", true, DriveOutcome.Score)]
    [InlineData("Punt", false, DriveOutcome.Other)]
    [InlineData("Downs", false, DriveOutcome.Other)]
    [InlineData("Missed FG", false, DriveOutcome.Other)]
    [InlineData("End of Half", false, DriveOutcome.Other)]
    [InlineData("Interception", false, DriveOutcome.Turnover)]
    [InlineData("Interception Touchdown", true, DriveOutcome.Turnover)]
    [InlineData("Fumble", false, DriveOutcome.Turnover)]
    [InlineData("Safety", false, DriveOutcome.Turnover)]
    [InlineData("Blocked FG", false, DriveOutcome.Turnover)]
    [InlineData("Punt Touchdown", true, DriveOutcome.Turnover)]
    [InlineData(null, false, DriveOutcome.Other)]
    public void A_drive_s_outcome_is_whose_points_they_were(string? result, bool isScore, DriveOutcome expected)
        => Assert.Equal(expected, GamecastTelemetry.Outcome(result, isScore));

    [Theory]
    [InlineData("Touchdown", false, "TD")]
    [InlineData("Field Goal", false, "FG")]
    [InlineData("Punt", false, "Punt")]
    [InlineData("Interception", false, "INT")]
    [InlineData("Downs", false, "Downs")]
    [InlineData("Missed FG", false, "FG miss")]
    [InlineData("End of Half", false, "Half")]
    [InlineData("Blocked FG, Downs", false, "Blk FG")]
    [InlineData("Something new", false, "Something new")]
    [InlineData(null, true, "Now")]
    [InlineData(" ", false, null)]
    public void A_drive_s_result_has_a_short_mark(string? result, bool current, string? expected)
        => Assert.Equal(expected, GamecastTelemetry.ShortResult(result, current));

    [Fact]
    public void The_yard_numbers_read_ten_to_fifty_and_back()
    {
        Assert.Equal(new[] { 10, 20, 30, 40, 50, 40, 30, 20, 10 }, GamecastTelemetry.YardNumbers.Select(n => n.Number));
        Assert.Equal(60, GamecastTelemetry.YardNumbers[4].X);
        Assert.Equal(10, GamecastTelemetry.FiveYardLines.Count);
        Assert.Equal(15, GamecastTelemetry.FiveYardLines[0]);
    }

    /// <summary>
    /// Every yard the fives and tens do not line has four ticks — two rows of hashes and one in
    /// from each sideline — in one path: 80 yards of them, four subpaths each.
    /// </summary>
    [Fact]
    public void The_hash_marks_are_every_other_yard_s_ticks_in_one_path()
    {
        var d = GamecastTelemetry.HashMarks;

        Assert.Equal(80 * 4, d.Split('M', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.StartsWith("M 11 20.4 V 21.6 M 11 26.4 V 27.6 M 11 0 V 1.2 M 11 46.8 V 48", d);
        Assert.DoesNotContain("M 15 ", d);
        Assert.DoesNotContain("M 60 ", d);
        Assert.EndsWith("M 109 46.8 V 48", d);
    }

    // ---- The comparison --------------------------------------------------------------------

    private static GamecastDrive Drive(int? team, int? yards, string? elapsed, bool score = false, int sequence = 1)
        => FakeGamecastData.Drive(sequence, 1, 2, current: false, yards: yards, elapsed: elapsed, score: score) with { TeamId = team };

    private static GamecastHeader Header => FakeGamecastData.Live();

    [Fact]
    public void Time_of_possession_sums_each_side_s_drives_and_skips_a_time_that_does_not_read()
    {
        var rows = GamecastTelemetry.Compare(Header,
        [
            Drive(Away, 75, "3:48"), Drive(Away, 10, "10:45"), Drive(Away, 5, "garbage"), Drive(Away, 5, "1:75"),
            Drive(Home, 20, "0:59"), Drive(Home, 0, null),
        ], [], null);

        var top = rows.Single(r => r.Label == "Time of possession");
        Assert.Equal("14:33", top.AwayText);
        Assert.Equal("0:59", top.HomeText);
        Assert.Equal(100, top.AwayShare + top.HomeShare, 6);
        Assert.True(top.AwayShare > top.HomeShare);
    }

    [Fact]
    public void Seconds_reads_m_ss_and_nothing_else()
    {
        Assert.Equal(228, GamecastTelemetry.Seconds("3:48"));
        Assert.Equal(0, GamecastTelemetry.Seconds("0:00"));
        Assert.Null(GamecastTelemetry.Seconds("3:5"));
        Assert.Null(GamecastTelemetry.Seconds("3:60"));
        Assert.Null(GamecastTelemetry.Seconds("3.48"));
        Assert.Null(GamecastTelemetry.Seconds(""));
        Assert.Null(GamecastTelemetry.Seconds(null));
    }

    [Fact]
    public void The_rows_come_in_order_and_each_side_is_its_own_team()
    {
        var rows = GamecastTelemetry.Compare(Header,
            [Drive(Away, 75, "3:48", score: true), Drive(Home, -4, "1:12"), Drive(Away, 30, "2:00")],
            [Play(50, 45, turnover: true), Play(40, 45, Home, turnover: true), Play(40, 45, Home, turnover: true), Play(30, 35, Home)],
            Box(away: [Line(false, ("passing.YDS", "142"))], home: [Line(true, ("passing.YDS", "208"))]));

        Assert.Equal(
            new[] { "Time of possession", "Total yards", "Passing yards", "Drives", "Scoring drives", "Turnovers" },
            rows.Select(r => r.Label));

        var yards = rows.Single(r => r.Label == "Total yards");
        Assert.Equal(("105", "-4"), (yards.AwayText, yards.HomeText));
        // A side that has lost ground counts as none toward the bar; its figure still says so.
        Assert.Equal((100d, 0d), (yards.AwayShare, yards.HomeShare));

        Assert.Equal(("2", "1"), Texts(rows, "Drives"));
        Assert.Equal(("1", "0"), Texts(rows, "Scoring drives"));

        var turnovers = rows.Single(r => r.Label == "Turnovers");
        Assert.Equal(("1", "2"), (turnovers.AwayText, turnovers.HomeText));
        Assert.False(turnovers.HigherIsBetter);
        Assert.True(yards.HigherIsBetter);
    }

    [Fact]
    public void Passing_and_rushing_sum_the_box_score_s_qualified_keys_per_side()
    {
        var box = Box(
            away: [Line(false, ("passing.YDS", "289"), ("rushing.YDS", "17")), Line(false, ("rushing.YDS", "94")), Line(false, ("receiving.YDS", "120"))],
            home: [Line(true, ("passing.YDS", "150")), Line(true, ("rushing.YDS", "-2")), Line(true, ("rushing.YDS", "60"))]);

        var rows = GamecastTelemetry.Compare(Header, [], [], box);

        Assert.Equal(("289", "150"), Texts(rows, "Passing yards"));
        Assert.Equal(("111", "58"), Texts(rows, "Rushing yards"));
        Assert.Equal(new[] { "Passing yards", "Rushing yards" }, rows.Select(r => r.Label));
    }

    [Fact]
    public void A_box_score_row_one_side_lacks_or_cannot_read_is_left_out()
    {
        var oneSided = Box(away: [Line(false, ("passing.YDS", "142"))], home: [Line(true, ("CAR", "4"))]);
        Assert.Empty(GamecastTelemetry.Compare(Header, [], [], oneSided));

        var unreadable = Box(away: [Line(false, ("rushing.YDS", "12"))], home: [Line(true, ("rushing.YDS", "--"))]);
        Assert.Empty(GamecastTelemetry.Compare(Header, [], [], unreadable));

        // A bare YDS is not a passing or a rushing figure: the box-score read never hands one over for the NFL.
        var bare = Box(away: [Line(false, ("YDS", "142"))], home: [Line(true, ("YDS", "99"))]);
        Assert.Empty(GamecastTelemetry.Compare(Header, [], [], bare));
    }

    [Fact]
    public void Nothing_the_data_cannot_say_is_returned()
    {
        Assert.Empty(GamecastTelemetry.Compare(Header, [], [], null));
        Assert.Empty(GamecastTelemetry.Compare(Header, null, null, null));

        // Drives nobody can be charged with, and plays with no side, say nothing.
        Assert.Empty(GamecastTelemetry.Compare(Header, [Drive(null, 40, "3:00"), Drive(99, 40, "3:00")], [Play(40, 45, team: null)], null));

        // Drives with no yards and no readable time still count as drives.
        var rows = GamecastTelemetry.Compare(Header, [Drive(Away, null, "x"), Drive(Home, null, null)], [], null);
        Assert.Equal(new[] { "Drives", "Scoring drives" }, rows.Select(r => r.Label));
    }

    [Fact]
    public void Penalties_are_never_compared()
    {
        var rows = GamecastTelemetry.Compare(Header, [], [Play(40, 45, penalty: true), Play(40, 35, Home, penalty: true)], null);

        Assert.DoesNotContain(rows, r => r.Label.Contains("Penalt", StringComparison.Ordinal));
    }

    [Fact]
    public void Shares_never_split_nothing_down_the_middle()
    {
        Assert.Equal((0d, 0d), GamecastTelemetry.Shares(0, 0));
        Assert.Equal((25d, 75d), GamecastTelemetry.Shares(1, 3));
        Assert.Equal((100d, 0d), GamecastTelemetry.Shares(5, 0));

        var rows = GamecastTelemetry.Compare(Header, [Drive(Away, 10, "1:00"), Drive(Home, 10, "1:00")], [Play(40, 45)], null);
        var turnovers = rows.Single(r => r.Label == "Turnovers");
        Assert.Equal(("0", "0"), (turnovers.AwayText, turnovers.HomeText));
        Assert.Equal((0d, 0d), (turnovers.AwayShare, turnovers.HomeShare));
    }

    private static (string, string) Texts(IReadOnlyList<ComparisonRow> rows, string label)
    {
        var row = rows.Single(r => r.Label == label);
        return (row.AwayText, row.HomeText);
    }

    private static BoxScoreLine Line(bool home, params (string Key, string Value)[] stats)
        => new(1, "Player", null, home, stats.ToDictionary(s => s.Key, s => s.Value));

    private static GameBoxScore Box(IReadOnlyList<BoxScoreLine> away, IReadOnlyList<BoxScoreLine> home)
        => new(new Game { Id = BoardRows.GameId }, home, away);
}
