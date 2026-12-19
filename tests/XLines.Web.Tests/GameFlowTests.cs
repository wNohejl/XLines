using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The basketball game flow: the margin over game time from the plays' scores and clocks — a
/// missing clock placed by order, an overtime five minutes — the largest leads, the lead changes,
/// the ties and the longest runs; and the chart, which names its sides and periods, tells the same
/// figures in words, and answers the pointer and the keyboard as the field does.
/// </summary>
public class GameFlowTests : DeskTestContext
{
    /// <summary>
    /// PHI (away) 2–0, WSH 3–2, WSH 5–2, level 5–5, PHI 7–5, PHI 9–5: two lead changes, one tie,
    /// WSH's 5–0 run and PHI's 7–0 run.
    /// </summary>
    private static List<GamecastPlay> Story() =>
    [
        Hoops.Play(1, "Jumpball", "Jump ball", clock: "12:00"),
        Hoops.Shot(2, Hoops.Away, true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(3, Hoops.Home, true, 3, 4, points: 3, clock: "10:00", home: 3, away: 2),
        Hoops.Play(4, "Defensive Rebound", "rebound", Hoops.Away, clock: "9:30", home: 3, away: 2),
        Hoops.Shot(5, Hoops.Home, true, 25, 3, clock: "9:00", home: 5, away: 2),
        Hoops.Shot(6, Hoops.Away, true, 3, 4, points: 3, clock: "8:00", home: 5, away: 5),
        Hoops.Shot(7, Hoops.Away, true, 25, 5, period: 2, clock: "11:00", home: 5, away: 7),
        Hoops.Shot(8, Hoops.Away, true, 25, 5, period: 2, clock: "45.5", home: 5, away: 9),
    ];

    // ---- The model --------------------------------------------------------------------------

    [Fact]
    public void Every_change_of_score_is_a_point_at_its_time_in_the_game()
    {
        var flow = GameFlowModel.Build(Story(), final: false);

        Assert.Equal(new long[] { 2, 3, 5, 6, 7, 8 }, flow.Points.Select(p => p.Sequence).ToArray());
        Assert.Equal(new[] { -2, 1, 3, 0, -2, -4 }, flow.Points.Select(p => p.Margin).ToArray());

        // Q1 11:00 is a minute in; Q2 11:00 is twelve and one; 45.5 left in Q2 is 23:14.5 in.
        Assert.Equal(new[] { 60d, 120, 180, 240, 780, 1394.5 }, flow.Points.Select(p => p.Seconds).ToArray());
        Assert.Equal(4 * GameFlowModel.Quarter, flow.Length);
        Assert.Equal(1394.5, flow.Drawn);
    }

    [Fact]
    public void The_story_is_the_largest_leads_the_lead_changes_the_ties_and_the_longest_runs()
    {
        var flow = GameFlowModel.Build(Story(), final: false);

        Assert.Equal(3, flow.HomeLargestLead);
        Assert.Equal(4, flow.AwayLargestLead);
        Assert.Equal(2, flow.LeadChanges);
        Assert.Equal(1, flow.Ties);
        Assert.Equal(new FlowRun(5, 3, 5), flow.HomeRun);
        Assert.Equal(new FlowRun(7, 6, 8), flow.AwayRun);
    }

    [Fact]
    public void The_tip_s_nothing_all_is_not_a_tie_and_a_side_that_never_led_has_no_lead()
    {
        var flow = GameFlowModel.Build(
        [
            Hoops.Shot(1, Hoops.Home, true, 25, 3, home: 2),
            Hoops.Shot(2, Hoops.Home, true, 25, 3, home: 4),
        ], final: true);

        Assert.Equal(0, flow.Ties);
        Assert.Equal(0, flow.LeadChanges);
        Assert.Equal(0, flow.AwayLargestLead);
        Assert.Null(flow.AwayRun);
        Assert.Equal(flow.Length, flow.Drawn);
    }

    [Fact]
    public void An_overtime_is_five_minutes_after_the_four_quarters_and_widens_the_chart()
    {
        var flow = GameFlowModel.Build(
        [
            Hoops.Shot(1, Hoops.Home, true, 25, 3, period: 4, clock: "0:01", home: 100, away: 98),
            Hoops.Shot(2, Hoops.Away, true, 25, 3, period: 5, clock: "4:00", home: 100, away: 100),
            Hoops.Shot(3, Hoops.Away, true, 25, 3, period: 6, clock: "5:00", home: 100, away: 102),
        ], final: true);

        Assert.Equal(4 * GameFlowModel.Quarter + 2 * GameFlowModel.Overtime, flow.Length);
        Assert.Equal(6, flow.PeriodSpans.Count);
        Assert.Equal(4 * GameFlowModel.Quarter + 60, flow.Points[1].Seconds);
        Assert.Equal(4 * GameFlowModel.Quarter + GameFlowModel.Overtime, flow.Points[2].Seconds);
    }

    [Fact]
    public void A_play_without_a_clock_is_placed_by_its_order_between_the_plays_either_side()
    {
        var plays = new List<GamecastPlay>
        {
            Hoops.Play(1, "Jump Shot", "a", clock: "11:00"),
            Hoops.Play(2, "Jump Shot", "b", clock: null),
            Hoops.Play(3, "Jump Shot", "c", clock: ""),
            Hoops.Play(4, "Jump Shot", "d", clock: "8:00"),
            Hoops.Play(5, "Jump Shot", "e", period: 2, clock: null),
            Hoops.Play(6, "Jump Shot", "f", period: 2, clock: "10:00"),
            Hoops.Play(7, "Jump Shot", "g", period: 2, clock: null),
        };

        var times = GameFlowModel.Times(plays);

        // Q1: 60 and 240 read, the two between at 120 and 180. Q2 (the period being played): the
        // first between its start and 10:00; the last, with nothing after it, where the one before is.
        Assert.Equal(new[] { 60d, 120, 180, 240, 780, 840, 840 }, times.ToArray());
    }

    [Theory]
    [InlineData("4:12", 252d)]
    [InlineData("45.2", 45.2)]
    [InlineData("0:00", 0d)]
    [InlineData("soon", null)]
    public void A_clock_reads_as_minutes_and_seconds_or_seconds_alone(string clock, double? seconds)
        => Assert.Equal(seconds, GameFlowModel.Remaining(Hoops.Play(1, "x", "x", clock: clock)));

    [Theory]
    [InlineData(4, 10)]
    [InlineData(10, 10)]
    [InlineData(11, 15)]
    [InlineData(23, 25)]
    public void The_scale_is_the_largest_lead_rounded_up_to_five_and_ten_at_least(int lead, int scale)
    {
        var flow = GameFlowModel.Empty with { HomeLargestLead = lead };
        Assert.Equal(scale, FlowChart.Scale(flow));
    }

    [Fact]
    public void The_line_steps_along_to_each_score_then_up_or_down_to_its_margin()
    {
        var flow = GameFlowModel.Build(Story().Take(3).ToList(), final: false);

        // 2880 seconds across 288 units from x 26: a minute is six units. Scale 10 over 54 units.
        Assert.Equal("M 26 62 H 32 V 72.8 H 38 V 56.6 H 38", FlowChart.Step(flow, 10));
        Assert.EndsWith(" V 62 H 26 Z", FlowChart.Area(flow, 10));
    }

    // ---- The chart --------------------------------------------------------------------------

    private IRenderedComponent<GameFlow> Render(IReadOnlyList<GamecastPlay> plays, PlayPointer? pointer = null, Action<long>? onPlay = null)
        => RenderComponent<GameFlow>(p =>
        {
            p.Add(g => g.Plays, plays).Add(g => g.HomeAbbrev, "WSH").Add(g => g.AwayAbbrev, "PHI");
            if (pointer is not null)
                p.Add(g => g.Pointer, pointer);
            if (onPlay is not null)
                p.Add(g => g.OnPlay, onPlay);
        });

    [Fact]
    public void The_chart_names_its_sides_and_periods_and_tells_its_story_in_words()
    {
        var cut = Render(Story());

        var svg = cut.Find("svg");
        Assert.Equal("slider", svg.GetAttribute("role"));
        Assert.Equal("6", svg.GetAttribute("aria-valuemax"));
        Assert.StartsWith("Game flow: the scoring margin over the game, WSH ahead above the line, PHI below.", svg.GetAttribute("aria-label"));
        Assert.Contains("2 lead changes; tied 1 time", svg.GetAttribute("aria-label"));

        Assert.Equal(new[] { "Q1", "Q2", "Q3", "Q4" }, cut.FindAll(".gameflow__period").Select(t => t.TextContent).ToArray());
        Assert.Equal(new[] { "WSH", "PHI" }, cut.FindAll(".gameflow__side").Select(t => t.TextContent).ToArray());
        Assert.Equal(3, cut.FindAll(".gameflow__grid").Count);

        var facts = cut.FindAll(".gameflow__fact").Select(f => f.TextContent.Trim().Replace("\n", " ", StringComparison.Ordinal)).ToArray();
        Assert.Contains(facts, f => f.Contains("Largest lead", StringComparison.Ordinal) && f.Contains("PHI 4 · WSH 3", StringComparison.Ordinal));
        Assert.Contains(facts, f => f.Contains("Longest run", StringComparison.Ordinal) && f.Contains("PHI 7–0 · WSH 5–0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_game_with_no_score_yet_is_an_image_that_says_so()
    {
        var cut = Render([Hoops.Play(1, "Jumpball", "Jump ball", home: null, away: null)]);

        Assert.Equal("img", cut.Find("svg").GetAttribute("role"));
        Assert.Contains("No score yet.", cut.Markup);
        Assert.Empty(cut.FindAll(".gameflow__band"));
    }

    [Fact]
    public void A_change_of_score_under_the_pointer_points_its_play_and_one_pointed_in_the_log_is_marked()
    {
        var pointer = new PlayPointer();
        var cut = Render(Story(), pointer);

        cut.FindAll(".gameflow__band")[1].TriggerEvent("onmouseenter", new MouseEventArgs());
        Assert.Equal(3, pointer.Sequence);
        cut.WaitForAssertion(() => Assert.Equal("3", cut.Find(".gameflow__cursor").GetAttribute("data-sequence")));
        Assert.Contains("PHI 2–3 WSH · WSH by 1", cut.Find(".gameflow__words").TextContent);

        cut.FindAll(".gameflow__band")[1].TriggerEvent("onmouseleave", new MouseEventArgs());
        Assert.Null(pointer.Sequence);

        cut.InvokeAsync(() => pointer.Point(6));
        cut.WaitForAssertion(() => Assert.Equal("6", cut.Find(".gameflow__cursor").GetAttribute("data-sequence")));
    }

    [Fact]
    public void The_keyboard_steps_through_the_changes_of_score_and_presses_one()
    {
        var pointer = new PlayPointer();
        long? pressed = null;
        var cut = Render(Story(), pointer, s => pressed = s);
        var svg = cut.Find("svg");

        Assert.Equal("6", svg.GetAttribute("aria-valuenow"));
        svg.KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal(7, pointer.Sequence);
        Assert.Equal("5", cut.Find("svg").GetAttribute("aria-valuenow"));

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "Home" });
        Assert.Equal(2, pointer.Sequence);
        Assert.StartsWith("Score 1 of 6: Q1 11:00 · PHI 2–0 WSH · PHI by 2", cut.Find("svg").GetAttribute("aria-valuetext"));

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(2, pressed);

        cut.Find("svg").Blur();
        Assert.Null(pointer.Sequence);
    }

    // ---- Momentum, and the newest step drawing in ----------------------------------------------

    [Fact]
    public void The_moment_is_the_run_a_change_of_score_belongs_to_and_whether_it_turned_the_lead()
    {
        var flow = GameFlowModel.Build(Story(), final: false);

        // PHI's 3, 2 and 2 since WSH last scored: a 7–0 run from the tying three, no turn on the last basket.
        Assert.Equal(new FlowMoment(8, -1, 7, 6, FlowTurn.None, 5, 9), flow.Moment());
        Assert.False(flow.Moment()!.NamedRun);

        Assert.Equal(FlowTurn.LeadChange, flow.Moment(3)!.Turn);
        Assert.Equal(FlowTurn.Tie, flow.Moment(6)!.Turn);
        Assert.Equal(FlowTurn.LeadChange, flow.Moment(7)!.Turn);

        // The first basket leads from 0–0, which is no lead change; a play between changes is told by the one before it.
        Assert.Equal(FlowTurn.None, flow.Moment(2)!.Turn);
        Assert.Equal(3, flow.Moment(4)!.Sequence);
        Assert.Null(flow.Moment(1));
        Assert.Null(GameFlowModel.Empty.Moment());
    }

    [Fact]
    public void A_run_is_named_from_eight_unanswered_and_a_basket_by_the_other_side_ends_it()
    {
        var plays = new List<GamecastPlay>();
        var home = 0;
        for (var i = 1; i <= 4; i++)
        {
            home += 2;
            plays.Add(Hoops.Shot(i, Hoops.Home, true, 25, 3, home: home));
        }

        var flow = GameFlowModel.Build(plays, final: false);
        Assert.Equal(8, flow.Moment()!.RunPoints);
        Assert.True(flow.Moment()!.NamedRun);
        Assert.Equal(1, flow.Moment()!.RunFrom);
        Assert.False(flow.Moment(3)!.NamedRun);

        plays.Add(Hoops.FreeThrow(5, Hoops.Away, true, home: home, away: 1));
        var answered = GameFlowModel.Build(plays, final: false).Moment()!;
        Assert.Equal((-1, 1), (answered.RunSide, answered.RunPoints));
        Assert.False(answered.NamedRun);
    }

    [Fact]
    public void The_settled_line_and_the_newest_step_together_are_the_whole_line()
    {
        var flow = GameFlowModel.Build(Story(), final: false);
        var scale = FlowChart.Scale(flow);

        var step = FlowChart.Step(flow, scale);
        var settled = FlowChart.Settled(flow, scale);
        var newest = FlowChart.Newest(flow, scale);

        Assert.StartsWith(settled, step, StringComparison.Ordinal);
        Assert.EndsWith(newest[newest.IndexOf(" H", StringComparison.Ordinal)..], step, StringComparison.Ordinal);
        Assert.StartsWith($"M {FlowChart.N(FlowChart.X(780, flow.Length))} {FlowChart.N(FlowChart.Y(-2, scale))}", newest, StringComparison.Ordinal);
        Assert.Equal(string.Empty, FlowChart.Newest(GameFlowModel.Empty, 10));
    }

    [Fact]
    public void A_change_of_score_that_lands_in_a_live_game_draws_its_step_in_once()
    {
        var plays = Story();
        var cut = Render(plays);

        // The first read is history: drawn whole.
        Assert.Empty(cut.FindAll(".gameflow__fresh"));

        var more = plays.Append(Hoops.Shot(9, Hoops.Home, true, 25, 3, period: 2, clock: "30.0", home: 7, away: 9)).ToList();
        cut.SetParametersAndRender(p => p.Add(g => g.Plays, more));
        Assert.Equal("9", cut.Find(".gameflow__fresh").GetAttribute("data-sequence"));
        Assert.Equal(2, cut.FindAll(".gameflow__line--fresh").Count);
        Assert.Contains("pathlength=\"1\"", cut.Find(".gameflow__fresh").OuterHtml, StringComparison.OrdinalIgnoreCase);

        // A play with no new score keeps the step drawing, by its key, rather than starting it again.
        var quiet = more.Append(Hoops.Play(10, "Defensive Rebound", "rebound", Hoops.Away, period: 2, clock: "20.0", home: 7, away: 9)).ToList();
        cut.SetParametersAndRender(p => p.Add(g => g.Plays, quiet));
        Assert.Equal("9", cut.Find(".gameflow__fresh").GetAttribute("data-sequence"));

        // Over, it is drawn whole.
        cut.SetParametersAndRender(p => p.Add(g => g.Final, true));
        Assert.Empty(cut.FindAll(".gameflow__fresh"));
    }

    [Fact]
    public void An_overtime_gets_its_mark_under_the_chart()
    {
        var plays = Story();
        plays.Add(Hoops.Shot(9, Hoops.Home, true, 25, 3, period: 5, clock: "4:00", home: 7, away: 9));

        var cut = Render(plays);

        Assert.Equal("OT", cut.FindAll(".gameflow__period")[^1].TextContent);
    }
}
