using Bunit;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast's field graphic: the field always, seen from above, and once a side has the ball
/// the ball, the line of scrimmage, the line to gain and the drive played out on it — one path a
/// play, down the field and across it, in the side's colour — with the play in words under it,
/// never on the turf. In replay, a finished drive: its plays, its start and its end with the
/// result named, no ball or lines, and a stepper. The plays answer the pointer and the keyboard.
/// </summary>
public class FieldGraphicTests : DeskTestContext
{
    private static GamecastPlay Play(long sequence, int start, int end, bool penalty = false, string type = "Pass Reception",
        bool scoring = false, bool turnover = false)
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = type,
            IsPenalty = penalty,
            IsScoring = scoring,
            IsTurnover = turnover,
            Start = new GamecastSituation(1, 10, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(2, 6, end, null, null, null, FakeGamecastData.AwayId),
        };

    private IRenderedComponent<FieldGraphic> Render(Action<ComponentParameterCollectionBuilder<FieldGraphic>>? more = null)
        => RenderComponent<FieldGraphic>(p =>
        {
            p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
                .Add(s => s.Label, "Field: PHI ball, 2nd and 6 at WSH 34");
            more?.Invoke(p);
        });

    [Fact]
    public void A_spotted_ball_draws_the_ball_the_line_to_gain_and_the_line_of_scrimmage()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.Distance, 6).Add(s => s.HomeBall, false));

        var svg = cut.Find("svg");
        Assert.Equal("img", svg.GetAttribute("role"));
        Assert.Equal("Field: PHI ball, 2nd and 6 at WSH 34", svg.GetAttribute("aria-label"));

        // WSH 34 is x 76; six to go rightward puts the line to gain at x 82.
        var ball = cut.Find(".fieldgraphic__ball");
        Assert.Equal("76", ball.GetAttribute("data-spot"));
        Assert.Contains("translate(76px, 24px)", ball.GetAttribute("style"));
        Assert.Contains("translateX(82px)", cut.Find(".fieldgraphic__gain").GetAttribute("style"));
        Assert.Single(cut.FindAll(".fieldgraphic__scrim"));
        Assert.Empty(cut.FindAll(".fieldgraphic__red"));

        // With no play drawn the ball is spotted in the middle of the field, its arrow pointing
        // rightward for the away side; and with nothing to step through the field is an image —
        // still a Tab stop while it is live, so focus held on it between drives is not dropped.
        Assert.Equal("24", ball.GetAttribute("data-y"));
        Assert.Equal("0", cut.Find(".fieldgraphic__spot").GetAttribute("cy"));
        Assert.Equal(GamecastTelemetry.ArrowPoints(leftward: false), cut.Find(".fieldgraphic__arrow").GetAttribute("points"));
        Assert.Equal("0", svg.GetAttribute("tabindex"));
        Assert.Null(svg.GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void With_nobody_on_the_ball_the_field_draws_alone()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.Distance, 6)
            .Add(s => s.DrivePlays, [Play(1, 75, 70)]).Add(s => s.DriveStartYardLine, 75));

        Assert.Empty(cut.FindAll(".fieldgraphic__ball"));
        Assert.Empty(cut.FindAll(".fieldgraphic__gain"));
        Assert.Empty(cut.FindAll(".fieldgraphic__scrim"));
        Assert.Empty(cut.FindAll(".fieldgraphic__arc"));
        Assert.Empty(cut.FindAll(".fieldgraphic__band"));
        Assert.Empty(cut.FindAll(".fieldgraphic__start"));
        Assert.Equal(2, cut.FindAll(".fieldgraphic__zone").Count);
        Assert.Equal(9, cut.FindAll(".fieldgraphic__yard").Count);
        Assert.Equal("0 0 120 48", cut.Find("svg").GetAttribute("viewBox"));

        // Seen from above: every yard's ticks in one path, and a line at each five.
        Assert.Single(cut.FindAll(".fieldgraphic__hash"));
        Assert.Equal(10, cut.FindAll(".fieldgraphic__five").Count);
    }

    [Fact]
    public void Each_play_with_both_ends_is_one_arc_in_the_side_s_colour()
    {
        var plays = new[]
        {
            Play(1, 75, 71, type: "Rush"),
            Play(2, 71, 71, type: "Pass Incompletion"),
            FakeGamecastData.Play(3, 1, "no spot"),
            Play(4, 71, 66, penalty: true, type: "Penalty"),
            Play(5, 66, 70, type: "Sack"),
            Play(6, 70, 34),
        };

        var cut = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.Distance, 10).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, plays).Add(s => s.DriveStartYardLine, 75));

        var arcs = cut.FindAll(".fieldgraphic__arc");
        Assert.Equal(5, arcs.Count);
        Assert.Equal(new[] { "run", "incomplete", "penalty", "loss", "pass" }, arcs.Select(a => a.GetAttribute("data-kind")));
        Assert.All(arcs, a => Assert.Contains("fieldgraphic__arc--away", a.ClassName));
        Assert.DoesNotContain(arcs, a => a.ClassName!.Contains("fieldgraphic__arc--home"));

        // A path for every play: the incompletion is no longer a dot at its spot (71 out, x 39) but
        // a line from it, as far as it was thrown, ending in its cross; the sack ends in its bar.
        Assert.All(arcs, a => Assert.Equal("path", a.TagName, ignoreCase: true));
        Assert.StartsWith("M 39 ", arcs[1].GetAttribute("d"));
        var groups = cut.FindAll(".fieldgraphic__play");
        Assert.Equal(new[] { "1", "2", "4", "5", "6" }, groups.Select(g => g.GetAttribute("data-sequence")));
        Assert.Single(groups[1].QuerySelectorAll(".fieldgraphic__stop"));
        Assert.Single(groups[3].QuerySelectorAll(".fieldgraphic__stop"));
        Assert.Empty(groups[0].QuerySelectorAll(".fieldgraphic__stop"));

        // The latest is emphasised and draws itself in; no other arc does.
        Assert.Contains("fieldgraphic__arc--latest", arcs[^1].ClassName);
        Assert.Equal("1", arcs[^1].GetAttribute("pathLength"));
        Assert.Single(cut.FindAll(".fieldgraphic__arc--latest"));
        Assert.Single(cut.FindAll(".fieldgraphic__arc--draw"));
        Assert.Null(arcs[0].GetAttribute("pathLength"));

        // The covered ground runs from the drive's start (x 35) to the ball (x 76), and the start is marked.
        var band = cut.Find(".fieldgraphic__band");
        Assert.Equal("35", band.GetAttribute("x"));
        Assert.Equal("41", band.GetAttribute("width"));
        Assert.Equal("35", cut.Find(".fieldgraphic__start").GetAttribute("data-x"));
    }

    [Fact]
    public void A_home_drive_s_arcs_are_the_home_colour()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 40).Add(s => s.Distance, 10).Add(s => s.HomeBall, true)
            .Add(s => s.DrivePlays, [Play(1, 25, 40, type: "Rush")]).Add(s => s.DriveStartYardLine, 25));

        var arc = cut.Find(".fieldgraphic__arc");
        Assert.Contains("fieldgraphic__arc--home", arc.ClassName);
        Assert.DoesNotContain("fieldgraphic__arc--away", arc.ClassName);
        Assert.Equal(GamecastTelemetry.ArrowPoints(leftward: true), cut.Find(".fieldgraphic__arrow").GetAttribute("points"));
    }

    [Fact]
    public void The_scoring_play_and_the_turnover_are_marked_and_a_dashed_latest_does_not_draw_in()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 0).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays,
            [
                Play(1, 40, 20, turnover: true, type: "Pass Interception Return"),
                Play(2, 20, 0, scoring: true, type: "Passing Touchdown"),
                Play(3, 0, 0, penalty: true, type: "Penalty"),
            ]));

        Assert.Contains("fieldgraphic__arc--turnover", cut.Find("[data-kind='pass']").ClassName);
        Assert.Single(cut.FindAll(".fieldgraphic__arc--turnover"));
        Assert.Single(cut.FindAll(".fieldgraphic__arc--score"));
        Assert.Contains("fieldgraphic__arc--latest", cut.Find(".fieldgraphic__arc--penalty").ClassName);
        Assert.Empty(cut.FindAll(".fieldgraphic__arc--draw"));
    }

    [Fact]
    public void The_red_zone_is_washed_once_the_ball_is_inside_it()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 15).Add(s => s.Distance, 5).Add(s => s.HomeBall, false));

        Assert.Equal("90", cut.Find(".fieldgraphic__red").GetAttribute("x"));
    }

    [Fact]
    public void The_caption_says_the_situation_and_the_last_play_under_the_field()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.HomeBall, false)
            .Add(s => s.Situation, "2nd & 6 at WSH 34")
            .Add(s => s.LastPlay, "J.Hurts pass short right to A.Brown for 9 yards"));

        var caption = cut.Find("p.fieldgraphic__caption");
        Assert.Contains("2nd &amp; 6 at WSH 34", caption.InnerHtml);
        Assert.Contains("PHI", cut.Find(".fieldgraphic__side").TextContent);
        Assert.Equal("J.Hurts pass short right to A.Brown for 9 yards", cut.Find(".fieldgraphic__lastplay").TextContent);

        // The play in words is under the field, not on it: the SVG's text is numbers and abbreviations.
        var onField = cut.FindAll("svg text").Select(t => t.TextContent.Trim()).ToList();
        Assert.All(onField, t => Assert.True(int.TryParse(t, out _) || t is "PHI" or "WSH", t));
    }

    [Fact]
    public void With_neither_the_situation_nor_a_play_there_is_no_caption()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.HomeBall, true).Add(s => s.Situation, " "));

        Assert.Empty(cut.FindAll(".fieldgraphic__caption"));
    }

    // ---- Replay: a drive that is over ---------------------------------------------------------

    /// <summary>
    /// Game 2049's drive 9, abridged: CIN (away) from its 23 (77 out, x 33) to a touchdown, which
    /// ESPN ends at 0 on the home-goal frame — the home goal line, x 110.
    /// </summary>
    private static readonly GamecastPlay[] Drive9 =
    [
        Play(1, 77, 72),
        Play(2, 72, 78, type: "Sack"),
        Play(3, 78, 78, type: "Timeout"),
        Play(4, 78, 31),
        Play(5, 31, 0, scoring: true, type: "Passing Touchdown"),
    ];

    // Each parameter once: bUnit refuses one added twice, so a test's variation is an argument.
    private IRenderedComponent<FieldGraphic> Replay(string? result = "Touchdown", int? end = 0, bool? homeBall = false,
        string label = "Field: drive 9, PHI", IReadOnlyList<GamecastPlay>? plays = null)
        => RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Replay, true).Add(s => s.HomeBall, homeBall)
            .Add(s => s.Label, label)
            .Add(s => s.YardLine, 50).Add(s => s.Distance, 10)
            .Add(s => s.DriveStartYardLine, 77).Add(s => s.DriveEndYardLine, end)
            .Add(s => s.DriveResult, result)
            .Add(s => s.DrivePlays, plays ?? Drive9));

    [Fact]
    public void A_replay_draws_the_drive_s_arcs_with_no_ball_and_no_lines()
    {
        var cut = Replay();

        Assert.Empty(cut.FindAll(".fieldgraphic__ball"));
        Assert.Empty(cut.FindAll(".fieldgraphic__gain"));
        Assert.Empty(cut.FindAll(".fieldgraphic__scrim"));
        Assert.Empty(cut.FindAll(".fieldgraphic__red"));

        var arcs = cut.FindAll(".fieldgraphic__arc");
        Assert.Equal(new[] { "pass", "loss", "pass", "pass" }, arcs.Select(a => a.GetAttribute("data-kind")));
        Assert.Contains("fieldgraphic__arc--score", arcs[^1].ClassName);
        Assert.Contains("fieldgraphic--replay", cut.Find(".fieldgraphic").ClassName);
    }

    [Fact]
    public void A_replay_marks_where_the_drive_started_and_where_it_ended_with_its_result()
    {
        var cut = Replay();

        Assert.Equal("33", cut.Find(".fieldgraphic__start").GetAttribute("data-x"));

        var end = cut.Find(".fieldgraphic__end");
        Assert.Equal("110", end.GetAttribute("data-x"));
        Assert.Contains("fieldgraphic__end--score", end.ClassName);

        // The result under the end, drawn in from the edge so a long one fits.
        var result = cut.Find(".fieldgraphic__result");
        Assert.Equal("Touchdown", result.TextContent);
        Assert.Equal("107", result.GetAttribute("x"));

        // The covered ground runs from the start (x 33) to the end (x 110).
        var band = cut.Find(".fieldgraphic__band");
        Assert.Equal(("33", "77"), (band.GetAttribute("x"), band.GetAttribute("width")));

        // And the result is in the image's name.
        Assert.Equal("Field: drive 9, PHI. Result: Touchdown", cut.Find("svg").GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData("Punt", "fieldgraphic__end--away")]
    [InlineData("Interception", "fieldgraphic__end--turnover")]
    [InlineData("Field Goal", "fieldgraphic__end--score")]
    public void A_replay_s_end_is_weighted_by_what_the_drive_came_to(string result, string expected)
    {
        var cut = Replay(result: result, end: 40);

        Assert.Contains(expected, cut.Find(".fieldgraphic__end").ClassName);
        Assert.Equal(result, cut.Find(".fieldgraphic__result").TextContent);
    }

    [Fact]
    public void A_replay_whose_label_already_says_the_result_does_not_say_it_twice()
    {
        var cut = Replay(label: "Field: PHI drive, 5 plays, 77 yards, Touchdown");

        Assert.Equal("Field: PHI drive, 5 plays, 77 yards, Touchdown", cut.Find("svg").GetAttribute("aria-label"));
    }

    [Fact]
    public void A_replay_with_no_end_or_result_draws_its_arcs_and_where_the_last_landed()
    {
        var cut = Replay(result: null, end: null);

        Assert.Empty(cut.FindAll(".fieldgraphic__end"));
        Assert.Empty(cut.FindAll(".fieldgraphic__result"));
        Assert.Equal("110", cut.Find(".fieldgraphic__landing").GetAttribute("cx"));
        Assert.Equal(4, cut.FindAll(".fieldgraphic__arc").Count);
        Assert.Equal("Field: drive 9, PHI", cut.Find("svg").GetAttribute("aria-label"));
    }

    /// <summary>A drive whose plays carry no situations still has its start, end and result.</summary>
    [Fact]
    public void A_replay_whose_plays_have_no_spots_still_marks_its_ends()
    {
        var cut = Replay(plays: [FakeGamecastData.Play(1, 1, "no spot"), FakeGamecastData.Play(2, 1, "no spot")]);

        Assert.Empty(cut.FindAll(".fieldgraphic__arc"));
        Assert.Single(cut.FindAll(".fieldgraphic__start"));
        Assert.Single(cut.FindAll(".fieldgraphic__end"));
        Assert.Equal("Touchdown", cut.Find(".fieldgraphic__result").TextContent);
    }

    [Fact]
    public void A_replay_with_no_side_draws_the_field_alone()
    {
        var cut = Replay(homeBall: null);

        Assert.Empty(cut.FindAll(".fieldgraphic__arc"));
        Assert.Empty(cut.FindAll(".fieldgraphic__end"));
        Assert.Empty(cut.FindAll(".fieldgraphic__start"));
        Assert.Equal("Field: drive 9, PHI", cut.Find("svg").GetAttribute("aria-label"));
    }

    [Fact]
    public void The_sheet_draws_no_outline_spends_the_accent_only_as_a_sides_ink_and_stops_under_reduced_motion()
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", "FieldGraphic.razor.css"));

        Assert.DoesNotContain("border:", css);
        // The accent reaches the field only through the home side's chart tone, a series' colour; nothing wears it directly.
        Assert.DoesNotContain("var(--accent", css);
        Assert.Contains("max-width: 1040px", css);

        // The keyboard on the field is shown by the desk's own ring, through its token.
        Assert.Matches(@"\.fieldgraphic__svg:focus-visible\s*\{[^}]*box-shadow:\s*var\(--focus-ring\)", css);
        Assert.Contains("prefers-reduced-motion: reduce", css);

        // One animation, the latest arc drawing in, and it stops under reduced motion.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(css, @"animation:\s*fieldgraphic-draw"));
        var reduced = css[css.IndexOf("prefers-reduced-motion: reduce", StringComparison.Ordinal)..];
        Assert.Contains(".fieldgraphic__arc--draw", reduced);
        Assert.Contains("animation: none", reduced);

        // The sides spend the desk's chart-side pair — DeskChart's two series with no state, the
        // accent's ink and the chart neutral, re-pointed on Graphite — never the raw tokens; no literal colour.
        Assert.Contains("var(--chart-side-home)", css);
        Assert.Contains("var(--chart-side-away)", css);
        Assert.DoesNotContain("var(--chart-neutral", css);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|rgba?\(", css);

        // The away side's hollow core draws in with its arc, and stops with it.
        Assert.Contains(".fieldgraphic__core--draw", reduced);
    }

    /// <summary>
    /// Not by colour alone: an away drive's solid arcs are hollow — each a core in the field's own
    /// fill laid down its middle — and its dots and landing rings, while a home drive's are solid.
    /// A dashed penalty or a dotted kick is already told by its dashes, and gets no core.
    /// </summary>
    [Fact]
    public void An_away_drive_is_drawn_hollow_and_a_home_drive_solid()
    {
        var plays = new[]
        {
            Play(1, 75, 71, type: "Rush"),
            Play(2, 71, 71, type: "Pass Incompletion"),
            Play(3, 71, 66, penalty: true, type: "Penalty"),
            Play(4, 66, 34),
        };

        var away = Render(p => p.Add(s => s.YardLine, 34).Add(s => s.Distance, 10).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, plays).Add(s => s.DriveStartYardLine, 75));

        var cores = away.FindAll(".fieldgraphic__core");
        Assert.Equal(2, cores.Count);
        var arcs = away.FindAll(".fieldgraphic__arc");
        Assert.Equal(arcs[0].GetAttribute("d"), cores[0].GetAttribute("d"));
        Assert.Equal(arcs[^1].GetAttribute("d"), cores[1].GetAttribute("d"));
        Assert.Contains("fieldgraphic__arc--hollow", arcs[0].ClassName);
        Assert.DoesNotContain("fieldgraphic__arc--hollow", arcs[2].ClassName);

        // The latest's core draws in with it: one unit long, as its arc is.
        Assert.Contains("fieldgraphic__core--draw", cores[1].ClassName);
        Assert.Equal("1", cores[1].GetAttribute("pathLength"));
        Assert.Single(away.FindAll(".fieldgraphic__arc--draw"));

        var home = Render(p => p.Add(s => s.YardLine, 40).Add(s => s.Distance, 10).Add(s => s.HomeBall, true)
            .Add(s => s.DrivePlays, [Play(1, 25, 40, type: "Rush")]).Add(s => s.DriveStartYardLine, 25));
        Assert.Empty(home.FindAll(".fieldgraphic__core"));

        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", "FieldGraphic.razor.css"));
        Assert.Matches(@"\.fieldgraphic__core\s*\{[^}]*stroke:\s*var\(--surface-1\)", css);
        Assert.Matches(@"\.fieldgraphic__arc--nogain\.fieldgraphic__arc--away\s*\{[^}]*fill:\s*var\(--surface-1\)[^}]*stroke:\s*var\(--chart-side-away\)", css);
        Assert.Matches(@"\.fieldgraphic__end--home\s*\{[^}]*fill:\s*var\(--chart-side-home\)", css);
    }

    // ---- The play map: across the field, first downs ------------------------------------------

    private static GamecastPlay Said(GamecastPlay play, string text) => play with { Text = text };

    /// <summary>
    /// "left end" is the offence's left. The away side attacks rightward, so its left is the top
    /// sideline; the home side attacks leftward, so its left is the bottom one. The ball for the
    /// next snap is spotted where the carry ended, brought in to the nearer hash.
    /// </summary>
    [Fact]
    public void A_carry_round_the_left_end_is_drawn_toward_the_offence_s_own_left()
    {
        var away = Render(p => p.Add(s => s.YardLine, 71).Add(s => s.Distance, 6).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, [Said(Play(1, 75, 71, type: "Rush"), "S.Barkley left end to PHI 29 for 4 yards")]));
        Assert.Equal("M 35 24 L 36.5 13.5 L 39 13.5", away.Find(".fieldgraphic__arc").GetAttribute("d"));
        Assert.Equal("21", away.Find(".fieldgraphic__ball").GetAttribute("data-y"));

        var home = Render(p => p.Add(s => s.YardLine, 42).Add(s => s.Distance, 10).Add(s => s.HomeBall, true)
            .Add(s => s.DrivePlays, [Said(Play(1, 30, 42, type: "Rush"), "B.Robinson left end to WSH 42 for 12 yards")]));
        Assert.Equal("M 80 24 L 78.5 34.5 L 68 34.5", home.Find(".fieldgraphic__arc").GetAttribute("d"));
        Assert.Equal("27", home.Find(".fieldgraphic__ball").GetAttribute("data-y"));
    }

    private static GamecastPlay Down(long sequence, int down, int distance, int start, int end, int endDown, string type = "Rush")
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = type,
            Start = new GamecastSituation(down, distance, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(endDown, 10, end, null, null, null, FakeGamecastData.AwayId),
        };

    [Fact]
    public void Each_first_down_is_marked_at_its_spot_and_a_third_down_conversion_carries_its_down()
    {
        var cut = Replay(plays:
        [
            Down(1, 1, 10, 77, 65, 1),
            Down(2, 1, 10, 65, 62, 2),
            Down(3, 2, 7, 62, 60, 3),
            Down(4, 3, 5, 60, 50, 1, "Pass Reception"),
        ]);

        var firsts = cut.FindAll(".fieldgraphic__first");
        Assert.Equal(new[] { "1", "3" }, firsts.Select(f => f.GetAttribute("data-down")));
        Assert.Empty(firsts[0].QuerySelectorAll("text"));
        Assert.DoesNotContain("fieldgraphic__down--conv", firsts[0].QuerySelector("line")!.ClassName);

        // The conversion is stronger and numbered, at the spot its play ended: 50 out is x 60.
        Assert.Equal("3", firsts[1].QuerySelector("text")!.TextContent);
        Assert.Contains("fieldgraphic__down--conv", firsts[1].QuerySelector("line")!.ClassName);
        Assert.Equal("60", firsts[1].QuerySelector("line")!.GetAttribute("x1"));
        Assert.Equal("true", cut.Find(".fieldgraphic__downs").GetAttribute("aria-hidden"));
    }

    // ---- The slider and the stepper ------------------------------------------------------------

    private IRenderedComponent<FieldGraphic> ReplayDrive(PlayPointer? pointer = null, Action<long>? onPlay = null, int? drive = 9)
        => RenderComponent<FieldGraphic>(p =>
        {
            p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
                .Add(s => s.Replay, true).Add(s => s.HomeBall, false).Add(s => s.Label, "Field: drive 9, PHI")
                .Add(s => s.DriveStartYardLine, 77).Add(s => s.DriveEndYardLine, 0).Add(s => s.DriveResult, "Touchdown")
                .Add(s => s.DrivePlays, Drive9).Add(s => s.Drive, drive).Add(s => s.Pointer, pointer);
            if (onPlay is not null)
                p.Add(s => s.OnPlay, onPlay);
        });

    private static void Key(IRenderedFragment cut, string key, bool alt = false)
        => cut.Find("svg").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = key, AltKey = alt });

    private static string? Now(IRenderedFragment cut) => cut.Find("svg").GetAttribute("aria-valuenow");

    private static IReadOnlyList<string?> Pointed(IRenderedFragment cut)
        => cut.FindAll(".fieldgraphic__play--pointed").Select(p => p.GetAttribute("data-sequence")).ToList();

    /// <summary>
    /// The field is one Tab stop however many plays it holds: a slider over them, named for the
    /// drive, its value the play it is on, said in words. No play is a stop of its own.
    /// </summary>
    [Fact]
    public void A_drive_on_the_field_is_one_stop_a_slider_over_its_plays()
    {
        var cut = Replay();

        var svg = cut.Find("svg");
        Assert.Equal("slider", svg.GetAttribute("role"));
        Assert.Equal("0", svg.GetAttribute("tabindex"));
        Assert.Equal(("1", "4", "4"), (svg.GetAttribute("aria-valuemin"), svg.GetAttribute("aria-valuemax"), svg.GetAttribute("aria-valuenow")));
        Assert.Equal($"Play 4 of 4: {GamecastTelemetry.PlayWords(Drive9[^1])}", svg.GetAttribute("aria-valuetext"));
        Assert.Equal("Field: drive 9, PHI. Result: Touchdown", svg.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll(".fieldgraphic__play[tabindex]"));

        // Under the field, the latest play in words.
        Assert.Equal(GamecastTelemetry.PlayWords(Drive9[^1]), cut.Find(".fieldgraphic__words").TextContent);
    }

    /// <summary>
    /// Stepping back shows the drive as far as the play stepped to, drawn as the latest; the drive
    /// is not over there, so its end and result go and the stepped play's end is marked instead.
    /// </summary>
    [Fact]
    public void The_stepper_shows_the_drive_as_far_as_the_play_stepped_to()
    {
        var cut = Replay();
        Assert.Equal("Play 4 of 4", cut.Find(".fieldgraphic__count").TextContent.Trim());
        Assert.True(cut.Find("button[title='Next play']").HasAttribute("disabled"));

        cut.Find("button[title='Previous play']").Click();

        Assert.Equal("Play 3 of 4", cut.Find(".fieldgraphic__count").TextContent.Trim());
        var arcs = cut.FindAll(".fieldgraphic__arc");
        Assert.Equal(3, arcs.Count);
        Assert.Contains("fieldgraphic__arc--latest", arcs[^1].ClassName);
        Assert.Single(cut.FindAll(".fieldgraphic__arc--latest"));
        Assert.Empty(cut.FindAll(".fieldgraphic__end"));
        Assert.Empty(cut.FindAll(".fieldgraphic__result"));

        // The third play went from 78 out to 31 (x 79); the ground covered runs from the start (x 33) to it.
        Assert.Equal("79", cut.Find(".fieldgraphic__landing").GetAttribute("cx"));
        var band = cut.Find(".fieldgraphic__band");
        Assert.Equal(("33", "46"), (band.GetAttribute("x"), band.GetAttribute("width")));
        Assert.Equal(GamecastTelemetry.PlayWords(Drive9[3]), cut.Find(".fieldgraphic__words").TextContent);

        cut.Find("button[title='Next play']").Click();
        Assert.Equal("Play 4 of 4", cut.Find(".fieldgraphic__count").TextContent.Trim());
        Assert.Single(cut.FindAll(".fieldgraphic__end"));
    }

    [Fact]
    public void Arrows_step_a_replayed_drive_and_home_and_end_reach_its_ends()
    {
        var cut = Replay();

        Key(cut, "ArrowLeft");
        Assert.Equal("3", Now(cut));
        Assert.Equal(3, cut.FindAll(".fieldgraphic__arc").Count);

        Key(cut, "Home");
        Assert.Equal("1", Now(cut));
        Assert.Single(cut.FindAll(".fieldgraphic__arc"));
        Assert.True(cut.Find("button[title='Previous play']").HasAttribute("disabled"));

        // A shortcut is the browser's.
        Key(cut, "ArrowRight", alt: true);
        Assert.Equal("1", Now(cut));

        Key(cut, "End");
        Assert.Equal("4", Now(cut));
        Assert.Equal(4, cut.FindAll(".fieldgraphic__arc").Count);
        Assert.Single(cut.FindAll(".fieldgraphic__end"));
    }

    /// <summary>
    /// The slider's arrows, not a radiogroup's: Right and Up move to the next play, Left and Down
    /// to the one before, stopping at the ends.
    /// </summary>
    [Fact]
    public void Up_and_right_move_the_slider_on_and_down_and_left_move_it_back()
    {
        var cut = Replay();

        Key(cut, "Home");
        Assert.Equal("1", Now(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("1", Now(cut));
        Key(cut, "ArrowUp");
        Assert.Equal("2", Now(cut));
        Key(cut, "ArrowRight");
        Assert.Equal("3", Now(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("2", Now(cut));
        Key(cut, "ArrowLeft");
        Assert.Equal("1", Now(cut));
        Key(cut, "End");
        Key(cut, "ArrowUp");
        Assert.Equal("4", Now(cut));
    }

    /// <summary>
    /// "Play n of m" is a polite status, so a step by Previous or Next is announced; the line of
    /// words above it, which changes as the pointer crosses the plays, is not live.
    /// </summary>
    [Fact]
    public void The_stepper_s_count_is_a_polite_status_and_the_words_are_not_live()
    {
        var cut = Replay();

        var count = cut.Find(".fieldgraphic__count");
        Assert.Equal(("status", "polite"), (count.GetAttribute("role"), count.GetAttribute("aria-live")));

        var words = cut.Find(".fieldgraphic__words");
        Assert.Null(words.GetAttribute("role"));
        Assert.Null(words.GetAttribute("aria-live"));
    }

    [Fact]
    public void A_new_drive_on_the_field_opens_whole()
    {
        var cut = ReplayDrive();
        Key(cut, "Home");
        Assert.Equal("1", Now(cut));

        cut.SetParametersAndRender(p => p.Add(s => s.Drive, 10));

        Assert.Equal("4", Now(cut));
        Assert.Equal(4, cut.FindAll(".fieldgraphic__arc").Count);
    }

    /// <summary>
    /// A live drive is followed, not stepped: no stepper, and its keys only point — the play the
    /// keyboard is on is lit and the rest fade, every play still drawn — until the field is left.
    /// </summary>
    [Fact]
    public void A_live_drive_has_no_stepper_and_its_keys_only_point()
    {
        var cut = Render(p => p.Add(s => s.YardLine, 60).Add(s => s.Distance, 10).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, [Play(1, 75, 71, type: "Rush"), Play(2, 71, 60)]).Add(s => s.DriveStartYardLine, 75));

        Assert.Empty(cut.FindAll(".fieldgraphic__steps"));
        Assert.Equal("slider", cut.Find("svg").GetAttribute("role"));
        Assert.Equal("2", Now(cut));

        Key(cut, "ArrowLeft");
        Assert.Equal("1", Now(cut));
        Assert.Equal(2, cut.FindAll(".fieldgraphic__arc").Count);
        Assert.Equal(new[] { "1" }, Pointed(cut));
        Assert.Contains("fieldgraphic__plays--pointing", cut.Find(".fieldgraphic__plays").ClassName);

        cut.Find("svg").Blur();
        Assert.Empty(Pointed(cut));
        Assert.Equal("2", Now(cut));
    }

    private IRenderedComponent<FieldGraphic> LiveDrive(PlayPointer pointer, int drive, IReadOnlyList<GamecastPlay> plays, int yardLine)
        => Render(p => p.Add(s => s.YardLine, yardLine).Add(s => s.Distance, 10).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, plays).Add(s => s.DriveStartYardLine, 75).Add(s => s.Drive, drive).Add(s => s.Pointer, pointer));

    /// <summary>
    /// Live, focus on the field, the keyboard on a play of drive 7; drive 8 begins. The play the
    /// keyboard pointed at is drive 7's, so it is let go — its row in the log no longer lit — and
    /// the slider reads drive 8's latest play, not the index it had in drive 7.
    /// </summary>
    [Fact]
    public void A_new_live_drive_lets_go_of_the_play_the_keyboard_pointed_at()
    {
        var pointer = new PlayPointer();
        var cut = LiveDrive(pointer, 7, [Play(1, 75, 71, type: "Rush"), Play(2, 71, 66), Play(3, 66, 60)], 60);

        Key(cut, "Home");
        Assert.Equal(1, pointer.Sequence);
        Assert.Equal("1", Now(cut));

        cut.SetParametersAndRender(p => p.Add(s => s.Drive, 8)
            .Add(s => s.DrivePlays, [Play(10, 75, 70, type: "Rush"), Play(11, 70, 62)]).Add(s => s.YardLine, 62));

        Assert.Null(pointer.Sequence);
        Assert.Equal("2", Now(cut));
        Assert.Empty(Pointed(cut));
    }

    /// <summary>
    /// Blur lets go of what the keyboard pointed at, and only that: a play under the mouse, not
    /// the keyboard's, stays pointed when focus leaves the field.
    /// </summary>
    [Fact]
    public void Blur_lets_go_of_the_keyboard_s_play_and_not_the_mouse_s()
    {
        var pointer = new PlayPointer();
        var cut = LiveDrive(pointer, 7, [Play(1, 75, 71, type: "Rush"), Play(2, 71, 60)], 60);

        cut.Find(".fieldgraphic__play[data-sequence='2']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        cut.Find("svg").Blur();
        Assert.Equal(2, pointer.Sequence);

        Key(cut, "ArrowLeft");
        Assert.Equal(1, pointer.Sequence);
        cut.Find("svg").Blur();
        Assert.Null(pointer.Sequence);
    }

    /// <summary>
    /// A live drive that ends leaves the field with no plays: it is an image then, not a slider,
    /// but still a Tab stop, so focus held on it is not dropped to the page. A replay with nothing
    /// drawn is no stop.
    /// </summary>
    [Fact]
    public void A_live_field_stays_a_stop_between_drives()
    {
        var pointer = new PlayPointer();
        var cut = LiveDrive(pointer, 7, [Play(1, 75, 71, type: "Rush")], 71);
        Assert.Equal(("slider", "0"), (cut.Find("svg").GetAttribute("role"), cut.Find("svg").GetAttribute("tabindex")));

        cut.SetParametersAndRender(p => p.Add(s => s.Drive, 8).Add(s => s.DrivePlays, Array.Empty<GamecastPlay>()));

        var svg = cut.Find("svg");
        Assert.Equal(("img", "0"), (svg.GetAttribute("role"), svg.GetAttribute("tabindex")));
        Assert.Null(svg.GetAttribute("aria-valuenow"));

        var replay = Render(p => p.Add(s => s.Replay, true).Add(s => s.HomeBall, false));
        Assert.Null(replay.Find("svg").GetAttribute("tabindex"));
    }

    /// <summary>
    /// A play's handlers are made once and kept: a redraw hands the renderer the same delegates, so
    /// the events keep their ids rather than being registered again each render.
    /// </summary>
    [Fact]
    public void A_redraw_keeps_each_play_s_handlers()
    {
        var pointer = new PlayPointer();
        var cut = ReplayDrive(pointer);
        string? Id(string evt) => cut.Find(".fieldgraphic__play[data-sequence='1']").GetAttribute($"blazor:{evt}");
        var before = (Id("onmouseenter"), Id("onmouseleave"), Id("onclick"));
        Assert.NotNull(before.Item1);

        cut.InvokeAsync(() => pointer.Point(4));
        cut.WaitForAssertion(() => Assert.Equal(new[] { "4" }, Pointed(cut)));

        Assert.Equal(before, (Id("onmouseenter"), Id("onmouseleave"), Id("onclick")));
    }

    /// <summary>
    /// A play under the pointer is lit and said under the field, and the pointer is the window's:
    /// what the field points at the log hears, and a row pointed at in the log lights its path here.
    /// </summary>
    [Fact]
    public void A_play_under_the_pointer_is_lit_said_under_the_field_and_shared()
    {
        var pointer = new PlayPointer();
        var cut = ReplayDrive(pointer);

        var first = cut.Find(".fieldgraphic__play[data-sequence='1']");
        first.TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(1, pointer.Sequence);
        Assert.Equal(new[] { "1" }, Pointed(cut));
        Assert.Equal(GamecastTelemetry.PlayWords(Drive9[0]), cut.Find(".fieldgraphic__words").TextContent);

        cut.Find(".fieldgraphic__play[data-sequence='1']").TriggerEvent("onmouseleave", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Null(pointer.Sequence);
        Assert.Empty(Pointed(cut));

        cut.InvokeAsync(() => pointer.Point(4));
        cut.WaitForAssertion(() => Assert.Equal(new[] { "4" }, Pointed(cut)));

        // A play the field does not draw (the timeout, sequence 3) lights nothing.
        cut.InvokeAsync(() => pointer.Point(3));
        cut.WaitForAssertion(() => Assert.Empty(Pointed(cut)));
    }

    /// <summary>
    /// Pressing a play hands its sequence to the window and brings its row in the log — the
    /// element marked data-seq with it — to the middle of the view; Enter on the field presses the
    /// play the slider is on.
    /// </summary>
    [Fact]
    public void Pressing_a_play_hands_its_sequence_on_and_brings_its_row_into_view()
    {
        var module = JSInterop.SetupModule("./js/reveal.js");
        module.SetupVoid("revealNear", _ => true);
        long? pressed = null;

        var cut = ReplayDrive(onPlay: s => pressed = s);
        cut.Find(".fieldgraphic__play[data-sequence='2']").Click();

        Assert.Equal(2, pressed);
        var call = Assert.Single(module.Invocations, i => i.Identifier == "revealNear");
        Assert.Equal("[data-seq=\"2\"]", call.Arguments[1]);
        Assert.Equal("center", call.Arguments[2]);

        Key(cut, "Enter");
        Assert.Equal(5, pressed);
    }

    // ---- The plays that moved the game -----------------------------------------------------------

    /// <summary>
    /// Drive 9 with the home side's chance on each play: .50, .52, the timeout none, .38, .30. The
    /// long completion (play 4) moved it fourteen points PHI's way, and is named at its end; the
    /// touchdown's eight is under ten and not the drive's biggest, so it is not marked, but the line
    /// under the field, which says the latest play, ends with it, naming the side that gained.
    /// </summary>
    [Fact]
    public void A_big_swing_is_named_at_its_play_s_end_and_a_notable_one_in_the_line_under_the_field()
    {
        double?[] wins = [.50, .52, null, .38, .30];
        var plays = Drive9.Select((p, i) => p with { HomeWinPct = wins[i] }).ToList();
        var cut = Replay(plays: plays);

        var label = Assert.Single(cut.FindAll(".fieldgraphic__swing"));
        Assert.Equal("4", label.GetAttribute("data-sequence"));
        Assert.Equal("PHI +14", label.TextContent.Trim());
        Assert.Contains("fieldgraphic__swing--big", label.ClassName);
        Assert.Equal("true", cut.Find(".fieldgraphic__swings").GetAttribute("aria-hidden"));

        var words = $"{GamecastTelemetry.PlayWords(plays[^1])} · PHI +8 win";
        Assert.Equal(words, cut.Find(".fieldgraphic__words").TextContent);
        Assert.Equal($"Play 4 of 4: {words}", cut.Find("svg").GetAttribute("aria-valuetext"));
    }

    /// <summary>
    /// The window hands in the swings measured over the whole game, so a drive's first play measures
    /// from the drive before; the drive's biggest is marked from five points, and the latest play's
    /// label keeps clear of the result set under its end.
    /// </summary>
    [Fact]
    public void Swings_handed_in_mark_the_drive_s_biggest_from_five_clear_of_the_result()
    {
        var cut = RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Replay, true).Add(s => s.HomeBall, false).Add(s => s.Label, "Field: drive 9, PHI")
            .Add(s => s.DriveStartYardLine, 77).Add(s => s.DriveEndYardLine, 0).Add(s => s.DriveResult, "Touchdown")
            .Add(s => s.DrivePlays, Drive9)
            .Add(s => s.Swings, new Dictionary<long, double> { [Drive9[0].Id] = 3, [Drive9[4].Id] = 7 }));

        var label = Assert.Single(cut.FindAll(".fieldgraphic__swing"));
        Assert.Equal("5", label.GetAttribute("data-sequence"));
        Assert.Equal("WSH +7", label.TextContent.Trim());
        Assert.DoesNotContain("fieldgraphic__swing--big", label.ClassName);

        var result = double.Parse(cut.Find(".fieldgraphic__result").GetAttribute("y")!, System.Globalization.CultureInfo.InvariantCulture);
        var swing = double.Parse(label.QuerySelector("text")!.GetAttribute("y")!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(result > GamecastTelemetry.Middle && swing < GamecastTelemetry.Middle, $"result at {result}, swing at {swing}");
    }

    /// <summary>
    /// CIN @ WSH's last drive (GamecastTelemetryTests.LastDrive): four plays swung ten points or
    /// more, two of them spikes on the ends of the completions before them. The field names the two
    /// completions, the bigger the lead, and nothing on the spikes; the line under the field still
    /// tells the spike's swing when the pointer is on it.
    /// </summary>
    [Fact]
    public void A_last_drive_names_its_completions_once_each_and_not_the_spikes_on_their_ends()
    {
        var pointer = new PlayPointer();
        var cut = RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "CIN").Add(s => s.Sport, "nfl")
            .Add(s => s.Replay, true).Add(s => s.HomeBall, true).Add(s => s.Label, "Field: WSH drive")
            .Add(s => s.DriveStartYardLine, 28).Add(s => s.DriveEndYardLine, 92).Add(s => s.DriveResult, "Field Goal")
            .Add(s => s.DrivePlays, GamecastTelemetryTests.LastDrive).Add(s => s.Pointer, pointer));

        var labels = cut.FindAll(".fieldgraphic__swing");
        Assert.Equal(new[] { "WSH +23", "WSH +52" }, labels.Select(l => l.TextContent.Trim()));
        Assert.Equal(new[] { "2", "4" }, labels.Select(l => l.GetAttribute("data-sequence")));
        Assert.Single(cut.FindAll(".fieldgraphic__swing--lead"));
        Assert.Equal("4", cut.Find(".fieldgraphic__swing--lead").GetAttribute("data-sequence"));

        cut.InvokeAsync(() => pointer.Point(3));
        cut.WaitForAssertion(() => Assert.EndsWith("CIN +13 win", cut.Find(".fieldgraphic__words").TextContent));
    }

    /// <summary>
    /// Previous on the second play reaches the first and disables itself, which would drop focus to
    /// the page: focus goes to the field instead, which answers the same arrows. A step that leaves
    /// the button enabled leaves focus where it is.
    /// </summary>
    [Fact]
    public void A_step_that_disables_its_button_moves_focus_to_the_field()
    {
        var cut = Replay();

        cut.Find("button[title='Previous play']").Click();
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "Blazor._internal.domWrapper.focus");

        Key(cut, "ArrowLeft");
        Assert.Equal("2", Now(cut));
        cut.Find("button[title='Previous play']").Click();

        Assert.Equal("1", Now(cut));
        Assert.True(cut.Find("button[title='Previous play']").HasAttribute("disabled"));
        JSInterop.VerifyFocusAsyncInvoke();

        Key(cut, "End");
        cut.Find("button[title='Previous play']").Click();
        cut.Find("button[title='Next play']").Click();
        Assert.Equal(2, JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"));
    }

    /// <summary>
    /// The pointer is the window's, and every log and field hears it: the field redraws only when
    /// the play pointed at is, or was, one it draws, not for a pointer crossing another drive's rows.
    /// </summary>
    [Fact]
    public void The_field_redraws_for_the_pointer_only_when_it_concerns_a_play_it_draws()
    {
        var pointer = new PlayPointer();
        var cut = ReplayDrive(pointer);
        var renders = cut.RenderCount;

        cut.InvokeAsync(() => pointer.Point(99));
        cut.InvokeAsync(() => pointer.Point(3));   // the timeout: not drawn
        cut.InvokeAsync(() => pointer.Point(null));
        Assert.Equal(renders, cut.RenderCount);

        cut.InvokeAsync(() => pointer.Point(4));
        cut.WaitForAssertion(() => Assert.Equal(new[] { "4" }, Pointed(cut)));
        renders = cut.RenderCount;

        // Leaving its play for another drive's is a redraw, to let it go; further moves elsewhere are not.
        cut.InvokeAsync(() => pointer.Point(99));
        cut.WaitForAssertion(() => Assert.Empty(Pointed(cut)));
        Assert.Equal(renders + 1, cut.RenderCount);
        cut.InvokeAsync(() => pointer.Point(98));
        Assert.Equal(renders + 1, cut.RenderCount);
    }

    [Fact]
    public void The_sheet_holds_the_pointed_play_by_weight_and_fades_the_rest_and_stops_its_fade_under_reduced_motion()
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", "FieldGraphic.razor.css"));

        Assert.Matches(@"\.fieldgraphic__plays--pointing \.fieldgraphic__play:not\(\.fieldgraphic__play--pointed\)\s*\{[^}]*opacity", css);
        Assert.Matches(@"\.fieldgraphic__hit\s*\{[^}]*stroke-opacity:\s*0", css);
        var reduced = css[css.IndexOf("prefers-reduced-motion: reduce", StringComparison.Ordinal)..];
        Assert.Contains(".fieldgraphic__play", reduced);
        Assert.Contains("transition: none", reduced);
    }

    // ---- The catch, and the clubs' end zones ------------------------------------------------------

    /// <summary>
    /// A completed pass with its yards after the catch is drawn in two parts in one play's group:
    /// the throw (a pass) to the catch, a small dot there, and the run after it (a carry's line) to
    /// the end — both the away side's hollow, both drawing in as the latest, the run after the
    /// throw; and the pointer's aim covers the two.
    /// </summary>
    [Fact]
    public void A_pass_with_its_yards_after_the_catch_draws_the_throw_the_catch_and_the_run_after_it()
    {
        var pass = Play(1, 75, 59) with { Text = "J.Hurts pass short right to A.Brown to PHI 41 for 16 yards", Yardage = 16, YardsAfterCatch = 7 };

        var cut = Render(p => p.Add(s => s.Replay, true).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, [pass]).Add(s => s.DriveStartYardLine, 75).Add(s => s.DriveEndYardLine, 59));

        var group = cut.Find(".fieldgraphic__play");
        var throwPath = group.QuerySelector("path.fieldgraphic__arc[data-kind='pass']")!;
        var after = group.QuerySelector("path.fieldgraphic__arc[data-kind='after']")!;
        var catchDot = group.QuerySelector("circle.fieldgraphic__catch")!;

        var arc = Assert.Single(GamecastTelemetry.DriveArcs([pass], homeOffence: false));
        Assert.Equal(arc.Path, throwPath.GetAttribute("d"));
        Assert.Equal(arc.AfterCatch, after.GetAttribute("d"));
        Assert.Equal("44", catchDot.GetAttribute("cx"));
        Assert.Equal($"{arc.Path} {arc.AfterCatch}", group.QuerySelector(".fieldgraphic__hit")!.GetAttribute("d"));

        foreach (var cls in new[] { "fieldgraphic__arc--run", "fieldgraphic__arc--after", "fieldgraphic__arc--hollow", "fieldgraphic__arc--latest", "fieldgraphic__arc--draw" })
            Assert.Contains(cls, after.ClassList);
        Assert.Contains("fieldgraphic__arc--draw", throwPath.ClassList);
        Assert.Equal(2, group.QuerySelectorAll(".fieldgraphic__core").Length);
        Assert.Contains("fieldgraphic__catch--draw", catchDot.ClassList);

        Assert.EndsWith("(9 air, 7 after catch)", cut.Find(".fieldgraphic__words").TextContent);
    }

    /// <summary>A pass without its yards after the catch is drawn whole, as before: one path, no catch.</summary>
    [Fact]
    public void A_pass_without_its_yards_after_the_catch_is_one_path()
    {
        var cut = Render(p => p.Add(s => s.Replay, true).Add(s => s.HomeBall, false)
            .Add(s => s.DrivePlays, [Play(1, 75, 59) with { Yardage = 16 }]).Add(s => s.DriveStartYardLine, 75));

        Assert.Empty(cut.FindAll("[data-kind='after']"));
        Assert.Empty(cut.FindAll(".fieldgraphic__catch"));
    }

    /// <summary>
    /// A club's colour tints its end zone through a custom property built only from six hex digits,
    /// and moves its name to the haloed ink; a value that is not six hex digits leaves that end zone
    /// exactly as it was, with no style at all.
    /// </summary>
    [Fact]
    public void A_clubs_colour_tints_its_end_zone_and_anything_else_leaves_it_plain()
    {
        var cut = Render(p => p.Add(s => s.HomeColor, "5A1414").Add(s => s.AwayColor, "#0080c6\"; fill: red"));

        var home = cut.Find(".fieldgraphic__zone--home");
        var away = cut.Find(".fieldgraphic__zone--away");

        Assert.Contains("fieldgraphic__zone--club", home.ClassList);
        Assert.Equal("--zone-club: #5a1414", home.GetAttribute("style"));
        Assert.DoesNotContain("fieldgraphic__zone--club", away.ClassList);
        Assert.Null(away.GetAttribute("style"));

        var marks = cut.FindAll(".fieldgraphic__mark");
        Assert.Contains("fieldgraphic__mark--club", marks.Single(m => m.TextContent == "WSH").ClassList);
        Assert.DoesNotContain("fieldgraphic__mark--club", marks.Single(m => m.TextContent == "PHI").ClassList);
    }

    [Fact]
    public void With_no_colour_held_the_end_zones_are_their_token()
    {
        var cut = Render();

        Assert.All(cut.FindAll(".fieldgraphic__zone"), z =>
        {
            Assert.Null(z.GetAttribute("style"));
            Assert.DoesNotContain("fieldgraphic__zone--club", z.ClassList);
        });
        Assert.Empty(cut.FindAll(".fieldgraphic__mark--club"));
    }

    /// <summary>
    /// Under a live field the line says the last play, and says that it is the last play: the
    /// title's "Next:" is the snap after it. A replayed drive's line is the step it is on, unlabelled.
    /// </summary>
    [Fact]
    public void A_live_fields_line_is_labelled_the_last_play_and_a_replays_is_not()
    {
        var live = LiveDrive(new PlayPointer(), 7, [Play(1, 75, 71, type: "Rush"), Play(2, 71, 66)], 66);

        Assert.Equal("Last play", live.Find(".fieldgraphic__wordslabel").TextContent);
        Assert.Equal(GamecastTelemetry.PlayWords(Play(2, 71, 66)), live.Find(".fieldgraphic__words").TextContent);

        Assert.Empty(Replay().FindAll(".fieldgraphic__wordslabel"));
    }
}
