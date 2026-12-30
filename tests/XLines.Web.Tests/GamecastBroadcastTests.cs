using Bunit;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The field as a broadcast shows it (2026-12-10): a stage the field is tilted in, a camera that
/// stands on the ball and goes with a play, a ball that leaves the ground, and a play's moment over
/// the field. From above, the field is as it was.
/// </summary>
public sealed class GamecastBroadcastTests : DeskTestContext
{
    private const int Away = FakeGamecastData.AwayId;

    /// <summary>An away play on the home-goal frame (the away side attacks toward a lower yard line).</summary>
    private static GamecastPlay Play(long seq, int start, int end, string type, string text, int down = 1, int endDown = 2,
        bool scoring = false, bool turnover = false, int yards = 5, int? yac = null, int? away = 7, int? home = 3)
        => FakeGamecastData.Play(seq, 1, text, scoring) with
        {
            Type = type,
            IsTurnover = turnover,
            Yardage = yards,
            YardsAfterCatch = yac,
            TeamId = Away,
            AwayScore = away,
            HomeScore = home,
            Start = new GamecastSituation(down, 10, start, null, $"{down} & 10", null, Away),
            End = new GamecastSituation(endDown, 10, end, null, null, null, Away),
        };

    private static readonly GamecastPlay[] Drive =
    [
        Play(1, 75, 68, "Rush", "S.Barkley left tackle for 7 yards", yards: 7),
        Play(2, 68, 56, "Pass Reception", "J.Hurts pass short right to D.Smith for 12 yards", down: 2, endDown: 1, yards: 12, yac: 5),
    ];

    private static GamecastPlay Touchdown => Play(3, 56, 0, "Passing Touchdown", "J.Hurts pass deep left to A.Brown for 56 yards, TOUCHDOWN", scoring: true, yards: 56, away: 14);

    private static GamecastPlay Sack => Play(3, 56, 63, "Sack", "J.Hurts sacked at PHI 37 for -7 yards (F.Luvu)", endDown: 3, yards: -7);

    private static GamecastPlay LongRun => Play(3, 56, 31, "Rush", "S.Barkley right end for 25 yards", endDown: 1, yards: 25);

    private static GamecastPlay Punt => Play(3, 56, 12, "Punt", "B.Mann punts 44 yards to WSH 12", down: 4, yards: 44);

    private static GamecastPlay Pick => Play(3, 56, 34, "Pass Interception Return", "J.Hurts pass deep right intended for A.Brown INTERCEPTED by K.Joseph at WSH 34", turnover: true, yards: 0);

    private IRenderedComponent<FieldGraphic> Field(bool broadcast = true, Action<bool>? onView = null)
        => RenderComponent<FieldGraphic>(p =>
        {
            p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
                .Add(s => s.Label, "Field").Add(s => s.HomeBall, false).Add(s => s.Broadcast, broadcast)
                .Add(s => s.YardLine, 56).Add(s => s.Distance, 10)
                .Add(s => s.Drive, 1).Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, Drive);
            if (onView is not null)
                p.Add(s => s.OnView, onView);
        });

    /// <summary>The field with <paramref name="play"/> just landed on the drive: it flies.</summary>
    private IRenderedComponent<FieldGraphic> After(GamecastPlay play, bool broadcast = true, bool over = false)
    {
        var cut = Field(broadcast);
        GamecastPlay[] plays = [.. Drive, play];
        cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, plays).Add(s => s.Over, over)
            .Add(s => s.YardLine, over ? null : play.End!.YardLine));
        return cut;
    }

    // ---- The camera ------------------------------------------------------------------------------

    [Fact]
    public void The_camera_stands_close_on_the_ball_and_a_little_ahead_of_it()
    {
        var right = GamecastTelemetry.Camera(60, leftward: false, null, whole: false, null);
        var left = GamecastTelemetry.Camera(60, leftward: true, null, whole: false, null);

        Assert.Equal(GamecastTelemetry.CameraClose, right.Zoom);
        Assert.Equal(60 + GamecastTelemetry.CameraLead, right.Focus);
        Assert.Equal(60 - GamecastTelemetry.CameraLead, left.Focus);
        Assert.False(right.PullsBack);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(120)]
    public void The_camera_never_looks_past_the_end_of_the_field(double x)
    {
        var half = FieldGeometry.Width / (2 * GamecastTelemetry.CameraClose);

        var focus = GamecastTelemetry.CameraFocus(x, GamecastTelemetry.CameraClose);

        Assert.InRange(focus, half, FieldGeometry.Width - half);
    }

    [Fact]
    public void With_no_ball_and_no_play_the_camera_is_the_wide_shot()
    {
        var camera = GamecastTelemetry.Camera(null, false, null, whole: true, null);

        Assert.Equal(1, camera.Zoom);
        Assert.Equal("0%", camera.Pan);
    }

    [Fact]
    public void The_broadcast_field_sits_in_a_dark_stage_with_the_camera_on_it()
    {
        var stage = Field().Find(".fieldgraphic__stage");

        Assert.Contains("fieldgraphic__stage--broadcast", stage.ClassName);
        Assert.Equal("apple-dark", stage.GetAttribute("data-theme"));
        Assert.Contains("--cam-zoom: 1.6", stage.GetAttribute("style"));
        Assert.Contains("--cam-pan:", stage.GetAttribute("style"));
    }

    [Fact]
    public void From_above_the_field_has_no_camera_no_theme_of_its_own_and_no_moment()
    {
        var cut = After(Touchdown, broadcast: false);
        var stage = cut.Find(".fieldgraphic__stage");

        Assert.DoesNotContain("fieldgraphic__stage--broadcast", stage.ClassName);
        Assert.Null(stage.GetAttribute("data-theme"));
        Assert.Null(stage.GetAttribute("style"));
        Assert.Empty(cut.FindAll(".fieldmoment"));
        Assert.NotEmpty(cut.FindAll(".fieldgraphic__call"));
    }

    [Fact]
    public void A_long_play_pulls_the_camera_back_and_a_short_one_does_not()
    {
        Assert.Contains("fieldgraphic__stage--pull-", After(Touchdown).Find(".fieldgraphic__stage").ClassName);
        Assert.DoesNotContain("fieldgraphic__stage--pull-", After(Sack).Find(".fieldgraphic__stage").ClassName);
    }

    // ---- The ball --------------------------------------------------------------------------------

    [Fact]
    public void A_pass_leaves_the_ground_over_its_shadow()
    {
        var cut = After(Touchdown);

        var air = cut.Find(".fieldgraphic__flight--air");
        Assert.True(double.Parse(air.GetAttribute("data-lift")!, System.Globalization.CultureInfo.InvariantCulture) > 0);
        Assert.NotEmpty(cut.FindAll(".fieldgraphic__shadow"));
        Assert.Empty(cut.FindAll(".fieldgraphic__football--tumble"));
    }

    [Fact]
    public void A_punt_goes_highest_and_turns_end_over_end()
    {
        var cut = After(Punt);

        Assert.Equal("7", cut.Find(".fieldgraphic__flight--air").GetAttribute("data-lift"));
        Assert.NotEmpty(cut.FindAll(".fieldgraphic__football--tumble"));
    }

    [Fact]
    public void A_run_stays_on_the_ground()
        => Assert.Empty(After(LongRun).FindAll(".fieldgraphic__flight--air"));

    [Fact]
    public void A_sack_flashes_where_it_ended_and_a_run_does_not()
    {
        Assert.Single(After(Sack).FindAll(".fieldgraphic__impact"));
        Assert.Empty(After(LongRun).FindAll(".fieldgraphic__impact"));
    }

    // ---- The moment ------------------------------------------------------------------------------

    [Fact]
    public void A_touchdown_takes_the_lower_third_with_the_score()
    {
        var moment = After(Touchdown).Find(".fieldmoment");

        Assert.Contains("fieldmoment--banner", moment.ClassName);
        Assert.Contains("fieldmoment--score", moment.ClassName);
        Assert.Equal("Touchdown", moment.QuerySelector(".fieldmoment__title")!.TextContent);
        Assert.Equal("PHI 14–3 WSH", moment.QuerySelector(".fieldmoment__detail")!.TextContent);
        Assert.NotNull(moment.QuerySelector(".fieldmoment__wash"));
        Assert.Equal("true", moment.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void An_interception_says_whose_ball_it_is_now()
    {
        var moment = After(Pick, over: true).Find(".fieldmoment");

        Assert.Contains("fieldmoment--turnover", moment.ClassName);
        Assert.Equal("Interception", moment.QuerySelector(".fieldmoment__title")!.TextContent);
        Assert.Equal("WSH ball", moment.QuerySelector(".fieldmoment__detail")!.TextContent);
    }

    [Fact]
    public void A_long_gain_is_a_big_play_without_a_states_colour()
    {
        var moment = After(LongRun).Find(".fieldmoment");

        Assert.Contains("fieldmoment--banner", moment.ClassName);
        Assert.Contains("fieldmoment--plain", moment.ClassName);
        Assert.Equal("Big play", moment.QuerySelector(".fieldmoment__title")!.TextContent);
        Assert.Null(moment.QuerySelector(".fieldmoment__wash"));
    }

    [Fact]
    public void A_sack_is_a_chip_that_says_it_once()
    {
        var moment = After(Sack).Find(".fieldmoment");

        Assert.Contains("fieldmoment--chip", moment.ClassName);
        Assert.Equal("7-yard sack", moment.QuerySelector(".fieldmoment__title")!.TextContent);
        Assert.Null(moment.QuerySelector(".fieldmoment__detail"));
    }

    [Fact]
    public void A_field_at_rest_has_no_moment()
        => Assert.Empty(Field().FindAll(".fieldmoment"));

    // ---- The key ---------------------------------------------------------------------------------

    [Fact]
    public void The_key_asks_for_the_other_view()
    {
        bool? asked = null;
        var cut = Field(onView: to => asked = to);

        var key = cut.Find(".fieldgraphic__view");
        Assert.Equal("Overhead", key.TextContent.Trim());
        key.Click();

        Assert.False(asked);
    }

    [Fact]
    public void From_above_the_key_offers_the_broadcast()
    {
        bool? asked = null;
        var cut = Field(broadcast: false, onView: to => asked = to);

        var key = cut.Find(".fieldgraphic__view");
        Assert.Equal("Broadcast", key.TextContent.Trim());
        key.Click();

        Assert.True(asked);
    }

    [Fact]
    public void A_field_nobody_listens_to_has_no_key()
        => Assert.Empty(Field().FindAll(".fieldgraphic__view"));

    // ---- The crest, the posts and the ball -------------------------------------------------------

    private static GamecastPlay FieldGoal => Play(3, 56, 0, "Field Goal Good", "J.Elliott 41 yard field goal is GOOD", down: 4, scoring: true, yards: 41, away: 10);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_home_club_s_crest_is_painted_at_midfield_in_both_drawings(bool broadcast)
    {
        var crests = Field(broadcast).FindAll("image.fieldgraphic__crest");

        Assert.Equal(2, crests.Count);
        Assert.Contains("/nfl/500-dark/wsh.png", crests[0].GetAttribute("href"));
        Assert.Contains("/nfl/500/wsh.png", crests[1].GetAttribute("href"));
        Assert.All(crests, c => Assert.Equal((GamecastTelemetry.Midfield - GamecastTelemetry.CrestSize / 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), c.GetAttribute("x")));
    }

    [Fact]
    public void A_club_with_no_crest_on_file_leaves_midfield_bare()
    {
        var cut = RenderComponent<FieldGraphic>(p => p.Add(s => s.HomeAbbrev, "XYZ").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl").Add(s => s.Label, "Field"));

        Assert.Empty(cut.FindAll(".fieldgraphic__crest"));
    }

    [Fact]
    public void The_posts_are_marked_behind_each_end_zone_and_stand_only_in_the_broadcast_view()
    {
        var above = Field(broadcast: false);
        var broadcast = Field();

        Assert.Equal(["away", "home"], above.FindAll(".fieldgraphic__post").Select(p => p.GetAttribute("data-end")));
        Assert.Empty(above.FindAll(".fieldgraphic__upright"));
        Assert.Equal(["away", "home"], broadcast.FindAll(".fieldgraphic__upright").Select(p => p.GetAttribute("data-end")));
        Assert.Equal(2, broadcast.FindAll(".fieldgraphic__post").Count);
    }

    [Fact]
    public void A_field_goal_that_is_good_lights_the_posts_the_offence_kicked_at()
    {
        // The away side attacks the home goal, on the right.
        var cut = After(FieldGoal);

        Assert.Equal("home", cut.Find(".fieldgraphic__post--good").GetAttribute("data-end"));
        Assert.Equal("home", cut.Find(".fieldgraphic__upright--good").GetAttribute("data-end"));
        Assert.Contains("--fly:", cut.Find(".fieldgraphic__stage").GetAttribute("style"));
        Assert.Empty(After(Touchdown).FindAll(".fieldgraphic__post--good, .fieldgraphic__upright--good"));
    }

    [Fact]
    public void A_banner_carries_the_crest_of_the_side_whose_moment_it_is()
    {
        Assert.Equal("PHI", After(Touchdown).Find(".fieldmoment__crest").GetAttribute("data-crest"));
        Assert.Equal("WSH", After(Pick, over: true).Find(".fieldmoment__crest").GetAttribute("data-crest"));
        Assert.Empty(After(LongRun).FindAll(".fieldmoment__crest"));
        Assert.Empty(After(Sack).FindAll(".fieldmoment__crest"));
    }

    [Fact]
    public void A_pass_points_the_way_it_was_thrown_and_a_kick_tumbles_laces_and_all()
    {
        var pass = After(Touchdown).Find(".fieldgraphic__spiral");
        Assert.Contains("--heading:", pass.GetAttribute("style"));
        Assert.Single(pass.QuerySelectorAll(".fieldgraphic__laces"));

        var kick = After(Punt).Find(".fieldgraphic__tumble");
        Assert.Single(kick.QuerySelectorAll(".fieldgraphic__football--tumble"));
        Assert.Single(kick.QuerySelectorAll(".fieldgraphic__laces"));
    }

    [Fact]
    public void Dump_for_the_eye()
    {
        var dir = Environment.GetEnvironmentVariable("XL_DUMP");
        if (dir is null) return;
        File.WriteAllText(Path.Combine(dir, "wide.html"), RenderComponent<FieldGraphic>(p => p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.HomeColor, "5a1414").Add(s => s.AwayColor, "004c54").Add(s => s.Label, "Field").Add(s => s.Broadcast, true)).Markup);
        File.WriteAllText(Path.Combine(dir, "td.html"), After(Touchdown).Markup);
        File.WriteAllText(Path.Combine(dir, "fg.html"), After(FieldGoal).Markup);
        File.WriteAllText(Path.Combine(dir, "above.html"), After(FieldGoal, broadcast: false).Markup);
    }
}
