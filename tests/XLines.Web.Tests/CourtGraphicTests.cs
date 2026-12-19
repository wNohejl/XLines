using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The shot chart: the court always, the away side's shots at the left basket and the home side's
/// at the right, a made shot filled and a miss a ring; the period and outcome filters; the shot in
/// words and each side's shooting under it; the big swings named, at most three; the latest shot
/// ringed while live; and the marks answering the pointer, a press and the keyboard as the field's
/// plays do. An empty state when nothing is placed.
/// </summary>
public class CourtGraphicTests : DeskTestContext
{
    /// <summary>Five placed shots — WSH (home) two made and one missed, PHI (away) one made, one missed in Q2 — and a free throw.</summary>
    private static List<GamecastPlay> Game() =>
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(2, Hoops.Home, made: false, 3, 4, points: 3, clock: "10:30", away: 2),
        Hoops.Shot(3, Hoops.Home, made: true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2,
            text: "Tobin Reyes makes 26-foot three point jumper"),
        Hoops.FreeThrow(4, Hoops.Away, made: true, clock: "9:40", home: 3, away: 3),
        Hoops.Shot(5, Hoops.Home, made: true, 25, 2, clock: "9:00", home: 5, away: 3, type: "Driving Layup Shot",
            text: "Ivo Marsh makes driving layup"),
        Hoops.Shot(6, Hoops.Away, made: false, 30, 8, period: 2, clock: "7:30", home: 5, away: 3),
    ];

    private IRenderedComponent<CourtGraphic> Render(IReadOnlyList<GamecastPlay> plays, Action<ComponentParameterCollectionBuilder<CourtGraphic>>? more = null)
        => RenderComponent<CourtGraphic>(p =>
        {
            p.Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
                .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI");
            more?.Invoke(p);
        });

    [Fact]
    public void The_home_club_s_crest_is_at_centre_court_under_the_lines()
    {
        // With shots to draw: a game with none placed draws no court at all, only its empty state.
        var cut = Render(Game());

        var crests = cut.FindAll("image.court__crest");
        Assert.Equal(2, crests.Count);
        Assert.Contains("/nba/500-dark/wsh.png", crests[0].GetAttribute("href"));

        // A club the desk holds no crest for draws none.
        var unknown = RenderComponent<CourtGraphic>(p => p
            .Add(c => c.Plays, Game()).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "XYZ").Add(c => c.AwayAbbrev, "PHI"));
        Assert.Empty(unknown.FindAll(".court__crest"));
    }

    private static string?[] Marks(IRenderedFragment cut) => cut.FindAll(".court__shot").Select(s => s.GetAttribute("data-sequence")).ToArray();

    private static void Choose(IRenderedFragment cut, string label)
        => cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == label).Click();

    [Fact]
    public void Every_placed_field_goal_is_a_mark_a_made_one_filled_and_a_miss_a_ring_at_its_side_s_basket()
    {
        var cut = Render(Game());

        Assert.Equal(new[] { "1", "2", "3", "5", "6" }, Marks(cut));
        Assert.Equal("0 0 104 52", cut.Find("svg").GetAttribute("viewBox"));

        // Shape carries made or missed; the side carries its ink and its basket.
        var made = cut.FindAll(".court__shot--made").Select(s => s.GetAttribute("data-sequence")).ToArray();
        Assert.Equal(new[] { "1", "3", "5" }, made);
        Assert.Equal(new[] { "2", "6" }, cut.FindAll(".court__shot--missed").Select(s => s.GetAttribute("data-sequence")).ToArray());
        Assert.Equal(new[] { "1", "6" }, cut.FindAll(".court__shot--away").Select(s => s.GetAttribute("data-sequence")).ToArray());
        Assert.All(cut.FindAll(".court__shot--home .court__mark"), m => Assert.True(double.Parse(m.GetAttribute("cx")!, System.Globalization.CultureInfo.InvariantCulture) > 52));
        Assert.All(cut.FindAll(".court__shot--away .court__mark"), m => Assert.True(double.Parse(m.GetAttribute("cx")!, System.Globalization.CultureInfo.InvariantCulture) < 52));

        // Each side named behind the baseline it shoots at, and the court's markings drawn.
        Assert.Equal(new[] { "PHI", "WSH" }, cut.FindAll(".court__name").Select(n => n.TextContent).ToArray());
        Assert.Equal(2, cut.FindAll(".court__hoop").Count);
        Assert.Equal(2, cut.FindAll(".court__line--three").Count);
    }

    [Fact]
    public void The_filters_keep_a_period_and_an_outcome_and_the_totals_follow_the_period()
    {
        var cut = Render(Game());

        Assert.Equal(new[] { "All", "Q1", "Q2", "Q3", "Q4" },
            cut.FindAll("[aria-label='Period shown'] .gate__opt").Select(o => o.TextContent.Trim()).ToArray());

        Choose(cut, "Made");
        Assert.Equal(new[] { "1", "3", "5" }, Marks(cut));

        Choose(cut, "Missed");
        Assert.Equal(new[] { "2", "6" }, Marks(cut));

        Choose(cut, "Q2");
        Assert.Equal(new[] { "6" }, Marks(cut));
        Assert.Equal(new[] { "FG 0–1 · 3PT 0–0", "FG 0–0 · 3PT 0–0" },
            cut.FindAll(".court__total dd").Select(d => d.TextContent).ToArray());

        Choose(cut, "Made");
        Assert.Empty(Marks(cut));
        Assert.Equal("img", cut.Find("svg").GetAttribute("role"));
        Assert.Contains("No shots match what is shown.", cut.Find(".gamecastdeck__words").TextContent);
    }

    [Fact]
    public void Under_the_court_are_the_latest_shot_in_words_each_side_s_shooting_and_a_one_line_key()
    {
        var cut = Render(Game());

        Assert.Equal("Q2 7:30 · Kit Arden · Jumper missed · 12 ft · PHI 3–5 WSH", cut.Find(".gamecastdeck__words").TextContent);
        Assert.Equal(new[] { "PHI", "WSH" }, cut.FindAll(".court__total dt").Select(d => d.TextContent).ToArray());
        Assert.Equal(new[] { "FG 1–2 · 3PT 0–0 · FT 1–1", "FG 2–3 · 3PT 1–2" },
            cut.FindAll(".court__total dd").Select(d => d.TextContent).ToArray());
        Assert.Equal("Made Missed", cut.Find(".court__key").TextContent.Trim());
    }

    [Fact]
    public void The_court_is_named_for_a_reader_who_cannot_see_it()
    {
        var cut = Render(Game());

        var svg = cut.Find("svg");
        Assert.Equal("Shot chart: PHI shooting at the left basket, WSH at the right; 5 shots shown, 3 made", svg.GetAttribute("aria-label"));
        Assert.Equal("slider", svg.GetAttribute("role"));
        Assert.Equal("0", svg.GetAttribute("tabindex"));
        Assert.Equal("5", svg.GetAttribute("aria-valuemax"));
        Assert.Equal("5", svg.GetAttribute("aria-valuenow"));
        Assert.StartsWith("Shot 5 of 5: Q2 7:30", svg.GetAttribute("aria-valuetext"));
        Assert.Equal("Period shown", cut.FindAll("[role='radiogroup']")[0].GetAttribute("aria-label"));
        Assert.Equal("Shots shown", cut.FindAll("[role='radiogroup']")[1].GetAttribute("aria-label"));
    }

    [Fact]
    public void A_mark_under_the_pointer_points_its_play_and_a_play_pointed_in_the_log_lights_its_mark()
    {
        var pointer = new PlayPointer();
        var cut = Render(Game(), p => p.Add(c => c.Pointer, pointer));

        cut.Find(".court__shot[data-sequence='3']").TriggerEvent("onmouseenter", new MouseEventArgs());
        Assert.Equal(3, pointer.Sequence);
        cut.WaitForAssertion(() => Assert.Equal("3", cut.Find(".court__shot--pointed").GetAttribute("data-sequence")));
        Assert.Single(cut.FindAll(".court__shots--pointing"));
        Assert.Contains("Tobin Reyes · 3PT made · 26 ft", cut.Find(".gamecastdeck__words").TextContent);

        cut.Find(".court__shot[data-sequence='3']").TriggerEvent("onmouseleave", new MouseEventArgs());
        Assert.Null(pointer.Sequence);

        cut.InvokeAsync(() => pointer.Point(5));
        cut.WaitForAssertion(() => Assert.Equal("5", cut.Find(".court__shot--pointed").GetAttribute("data-sequence")));

        // A play that is no mark here — the free throw — lights nothing.
        cut.InvokeAsync(() => pointer.Point(4));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".court__shot--pointed")));
    }

    [Fact]
    public void Pressing_a_mark_hands_its_play_to_the_window()
    {
        long? pressed = null;
        var cut = Render(Game(), p => p.Add(c => c.OnPlay, (long s) => pressed = s));

        cut.Find(".court__shot[data-sequence='2']").Click();

        Assert.Equal(2, pressed);
    }

    [Fact]
    public void The_keyboard_steps_through_the_shots_shown_in_order_and_presses_one()
    {
        var pointer = new PlayPointer();
        long? pressed = null;
        var cut = Render(Game(), p => p.Add(c => c.Pointer, pointer).Add(c => c.OnPlay, (long s) => pressed = s));

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal(5, pointer.Sequence);
        Assert.Equal("4", cut.Find("svg").GetAttribute("aria-valuenow"));

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "Home" });
        Assert.Equal(1, pointer.Sequence);

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal(2, pointer.Sequence);

        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = " " });
        Assert.Equal(2, pressed);

        // Tab is never the slider's: it passes, and nothing moves.
        cut.Find("svg").KeyDown(new KeyboardEventArgs { Key = "Tab" });
        Assert.Equal(2, pointer.Sequence);

        cut.Find("svg").Blur();
        Assert.Null(pointer.Sequence);
        Assert.Equal("5", cut.Find("svg").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void No_swing_is_written_on_the_court_however_big()
    {
        var plays = new List<GamecastPlay>();
        var swings = new Dictionary<long, double>();
        var spots = new (int X, int Y)[] { (3, 4), (47, 4), (25, 20), (10, 25), (40, 25) };
        for (var i = 0; i < spots.Length; i++)
        {
            var shot = Hoops.Shot(i + 1, Hoops.Home, made: true, spots[i].X, spots[i].Y, home: 2 * (i + 1));
            plays.Add(shot);
            swings[shot.Id] = 11 + i;
        }

        var cut = Render(plays, p => p.Add(c => c.Swings, swings));

        // The court carries the shots alone; the line under it tells the swing of the one it names.
        Assert.Empty(cut.FindAll(".court__swing, .court__swings"));
    }

    [Fact]
    public void While_the_game_is_on_the_latest_shot_is_ringed()
    {
        Assert.Empty(Render(Game()).FindAll(".court__pulse"));

        var live = Render(Game(), p => p.Add(c => c.Live, true));
        Assert.Equal("6", live.Find(".court__pulse").GetAttribute("data-sequence"));
    }

    [Fact]
    public void A_club_s_lane_takes_a_little_of_its_colour_and_a_colour_not_held_leaves_it_be()
    {
        var cut = Render(Game(), p => p.Add(c => c.HomeColor, "5A2D81").Add(c => c.AwayColor, "not-a-colour"));

        var home = cut.Find(".court__lane[data-side='home']");
        Assert.Contains("court__lane--club", home.ClassName);
        Assert.Equal("--zone-club: #5a2d81", home.GetAttribute("style"));
        Assert.DoesNotContain("court__lane--club", cut.Find(".court__lane[data-side='away']").ClassName);
    }

    [Fact]
    public void A_game_with_plays_but_no_placed_shot_says_so_and_draws_no_court()
    {
        var cut = Render([Hoops.FreeThrow(1, Hoops.Home, true), Hoops.Shot(2, Hoops.Away, true, null, null)]);

        Assert.Empty(cut.FindAll("svg"));
        Assert.Contains("No shot in this game has a place on the court.", cut.Markup);

        var live = Render([], p => p.Add(c => c.Live, true));
        Assert.Contains("Shots appear on the court once the first is placed.", live.Markup);
    }

    [Fact]
    public void New_plays_are_placed_again_and_the_same_plays_are_not()
    {
        var plays = Game();
        var cut = Render(plays);
        Assert.Equal(5, cut.FindAll(".court__shot").Count);

        var more = plays.Append(Hoops.Shot(7, Hoops.Home, true, 20, 10, period: 2, clock: "7:00", home: 7, away: 3)).ToList();
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, more));

        Assert.Equal(new[] { "1", "2", "3", "5", "6", "7" }, Marks(cut));
    }
}
