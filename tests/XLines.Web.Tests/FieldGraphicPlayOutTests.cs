using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The field playing a play out: the ball flying the play's path once when it lands, the result
/// called on the turf, Replay under a live field, and Play stepping a finished drive by itself —
/// pausing on any step, stopping at the end, and going with the field.
///
/// <para>
/// Every press is awaited (<c>ClickAsync</c>, never <c>Click</c>): bUnit's <c>Click</c> drops the
/// dispatch's task, so when the renderer's dispatcher is held — by the autoplay timer stepping on
/// another thread — the press is only queued when <c>Click</c> returns, and what follows would assert
/// on the render before it. The awaited dispatch ends once the handler has run and the field has
/// rendered.
/// </para>
/// </summary>
public class FieldGraphicPlayOutTests : DeskTestContext
{
    /// <summary>An away play (the away side attacks toward a lower yard line).</summary>
    private static GamecastPlay Play(long sequence, int start, int end, string type = "Rush", int down = 2, int distance = 10,
        int endDown = 3, bool scoring = false, bool turnover = false)
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = type,
            IsScoring = scoring,
            IsTurnover = turnover,
            Start = new GamecastSituation(down, distance, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(endDown, 10, end, null, null, null, FakeGamecastData.AwayId),
        };

    private static readonly GamecastPlay[] Opening = [Play(1, 75, 71)];

    /// <summary>The second play converts third and two: a first down.</summary>
    private static readonly GamecastPlay[] Converted = [Play(1, 75, 71), Play(2, 71, 60, "Pass Reception", down: 3, distance: 2, endDown: 1)];

    private IRenderedComponent<FieldGraphic> Live(IReadOnlyList<GamecastPlay> plays)
        => RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Label, "Field: PHI ball").Add(s => s.HomeBall, false)
            .Add(s => s.YardLine, plays[^1].End!.YardLine).Add(s => s.Distance, 10)
            .Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, plays));

    private static void Land(IRenderedComponent<FieldGraphic> cut, IReadOnlyList<GamecastPlay> plays)
        => cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, plays).Add(s => s.YardLine, plays[^1].End!.YardLine));

    [Fact]
    public void The_first_draw_of_a_live_drive_shows_it_as_it_stands()
    {
        var cut = Live(Converted);

        Assert.Empty(cut.FindAll(".fieldgraphic__flights"));
        Assert.Empty(cut.FindAll(".fieldgraphic__calls"));
        Assert.Empty(cut.FindAll(".fieldgraphic__play--flying"));
        Assert.Null(cut.Find("svg").GetAttribute("style"));
    }

    [Fact]
    public void A_play_landing_on_a_live_drive_flies_its_path_and_is_called()
    {
        var cut = Live(Opening);
        Land(cut, Converted);

        // The flight's times on the field, the latest play flying, its path drawing in behind the ball.
        var flight = GamecastTelemetry.FlightOf(GamecastTelemetry.DriveArcs(Converted, homeOffence: false)[^1]);
        Assert.Contains($"--fly: {GamecastTelemetry.Seconds(flight.Seconds)}", cut.Find("svg").GetAttribute("style"));
        var flying = cut.Find(".fieldgraphic__play--flying");
        Assert.Equal("2", flying.GetAttribute("data-sequence"));
        Assert.Contains("fieldgraphic__arc--draw", flying.QuerySelector(".fieldgraphic__arc")!.ClassName);

        // The ball travels the play's own path.
        var flights = cut.Find(".fieldgraphic__flights");
        Assert.Equal("true", flights.GetAttribute("aria-hidden"));
        var leg = Assert.Single(flights.QuerySelectorAll(".fieldgraphic__flight"));
        Assert.Contains($"offset-path: path('{flying.QuerySelector(".fieldgraphic__arc")!.GetAttribute("d")}')", leg.GetAttribute("style"));
        Assert.Single(leg.QuerySelectorAll(".fieldgraphic__football"));

        // Called once it lands, quietly; its tick and the ball at the next snap wait for it.
        var call = cut.Find(".fieldgraphic__call");
        Assert.Equal("First down", call.TextContent.Trim());
        Assert.Contains("fieldgraphic__call--plain", call.ClassName);
        Assert.Equal("true", cut.Find(".fieldgraphic__calls").GetAttribute("aria-hidden"));
        Assert.Contains("fieldgraphic__late", cut.Find(".fieldgraphic__first").ClassName);
        Assert.Contains("fieldgraphic__late", cut.Find(".fieldgraphic__ball").ClassName);
        Assert.Empty(cut.FindAll(".fieldgraphic__pulse"));
    }

    [Fact]
    public async Task A_flight_runs_once_and_a_redraw_for_the_pointer_keeps_it()
    {
        var pointer = new PlayPointer();
        var cut = RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Label, "Field")
            .Add(s => s.HomeBall, false).Add(s => s.YardLine, 71).Add(s => s.Distance, 10)
            .Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, Opening).Add(s => s.Pointer, pointer));
        Land(cut, Converted);

        // The flight's elements are keyed on what data-flight says: the same key, the same elements, no second run.
        var flight = cut.Find(".fieldgraphic__flights").GetAttribute("data-flight");
        Assert.Equal(flight, cut.Find(".fieldgraphic__play--flying").GetAttribute("data-sequence") + "~1");

        // Pointing at a play, and the feed handing the same plays again, redraw without making the flight anew.
        await cut.InvokeAsync(() => pointer.Point(1));
        Assert.Single(cut.FindAll(".fieldgraphic__play--pointed"));
        await cut.InvokeAsync(() => pointer.Point(null));
        Land(cut, Converted);

        Assert.Equal(flight, cut.Find(".fieldgraphic__flights").GetAttribute("data-flight"));
        Assert.Single(cut.FindAll(".fieldgraphic__calls"));
    }

    [Fact]
    public async Task Replay_under_a_live_field_flies_the_latest_play_again()
    {
        var cut = Live(Converted);
        Assert.Empty(cut.FindAll(".fieldgraphic__flights"));

        var replay = cut.Find("button.gamecastdeck__replay");
        Assert.Equal("Replay the last play", replay.GetAttribute("aria-label"));
        Assert.Contains("Replay", replay.TextContent);
        await replay.ClickAsync(new MouseEventArgs());

        var first = cut.Find(".fieldgraphic__flights");
        Assert.Equal("2", first.GetAttribute("data-sequence"));
        Assert.Equal("First down", cut.Find(".fieldgraphic__call").TextContent.Trim());

        // Again: a new key, so the flight's elements are made anew and run once more.
        var key = first.GetAttribute("data-flight");
        await cut.Find("button.gamecastdeck__replay").ClickAsync(new MouseEventArgs());
        Assert.NotEqual(key, cut.Find(".fieldgraphic__flights").GetAttribute("data-flight"));
        Assert.Single(cut.FindAll(".fieldgraphic__flights"));
    }

    [Fact]
    public void A_touchdown_is_called_in_the_score_s_weight_and_pulses_the_end_zone_it_was_scored_in()
    {
        var cut = Live(Opening);
        Land(cut, [.. Opening, Play(2, 71, 0, "Passing Touchdown", scoring: true)]);

        var call = cut.Find(".fieldgraphic__call");
        Assert.Equal("Touchdown", call.TextContent.Trim());
        Assert.Contains("fieldgraphic__call--score", call.ClassName);

        // The away side attacks rightward: it scores in the home side's end zone, on the right.
        var pulse = cut.Find(".fieldgraphic__pulse");
        Assert.Equal(("home", "110"), (pulse.GetAttribute("data-zone"), pulse.GetAttribute("x")));
    }

    [Fact]
    public void An_interception_is_called_in_the_turnover_s_weight()
    {
        var cut = Live(Opening);
        Land(cut, [.. Opening, Play(2, 71, 80, "Pass Interception Return", turnover: true)]);

        var call = cut.Find(".fieldgraphic__call");
        Assert.Equal("Interception", call.TextContent.Trim());
        Assert.Contains("fieldgraphic__call--turnover", call.ClassName);
    }

    [Fact]
    public void A_catch_flies_the_throw_then_the_run_after_it()
    {
        var cut = Live(Opening);
        Land(cut, [.. Opening, Play(2, 71, 51, "Pass Reception") with { YardsAfterCatch = 8, Text = "pass short right to X" }]);

        var legs = cut.FindAll(".fieldgraphic__flight");
        Assert.Equal(2, legs.Count);
        Assert.Contains("--leg-delay: 0s", legs[0].GetAttribute("style"));
        Assert.DoesNotContain("--leg-delay: 0s", legs[1].GetAttribute("style"));
        Assert.Contains($"offset-path: path('{cut.Find(".fieldgraphic__arc--after").GetAttribute("d")}')", legs[1].GetAttribute("style"));
    }

    // ---- A finished drive: steps fly, and Play steps by itself -----------------------------------

    /// <summary>Game 2049's drive 9, abridged, as the field's own tests have it: four plays drawn, a sack and a touchdown among them.</summary>
    private static readonly GamecastPlay[] Drive9 =
    [
        Play(1, 77, 72, "Pass Reception", down: 1),
        Play(2, 72, 78, "Sack"),
        Play(3, 78, 78, "Timeout"),
        Play(4, 78, 31, "Pass Reception", down: 1),
        Play(5, 31, 0, "Passing Touchdown", scoring: true),
    ];

    private IRenderedComponent<FieldGraphic> Finished()
        => RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Replay, true).Add(s => s.HomeBall, false).Add(s => s.Label, "Field: drive 9, PHI")
            .Add(s => s.DriveStartYardLine, 77).Add(s => s.DriveEndYardLine, 0).Add(s => s.DriveResult, "Touchdown")
            .Add(s => s.DrivePlays, Drive9).Add(s => s.Drive, 9));

    private static string Count(IRenderedFragment cut) => cut.Find(".gamecastdeck__count").TextContent.Trim();

    private static string PlayKey(IRenderedFragment cut) => cut.Find("button.gamecastdeck__autoplay").TextContent.Trim();

    [Fact]
    public async Task A_finished_drive_opens_whole_and_still_and_a_step_flies_the_play_stepped_to()
    {
        var cut = Finished();
        Assert.Empty(cut.FindAll(".fieldgraphic__flights"));
        Assert.Empty(cut.FindAll("button.gamecastdeck__replay"));

        await cut.Find("button[title='Previous play']").ClickAsync(new MouseEventArgs());

        Assert.Equal("Play 3 of 4", Count(cut));
        Assert.Equal("4", cut.Find(".fieldgraphic__flights").GetAttribute("data-sequence"));
        Assert.Empty(cut.FindAll(".fieldgraphic__calls"));

        await cut.Find("button[title='Previous play']").ClickAsync(new MouseEventArgs());
        Assert.Equal("2", cut.Find(".fieldgraphic__flights").GetAttribute("data-sequence"));
        Assert.Equal("Sack", cut.Find(".fieldgraphic__call").TextContent.Trim());
    }

    [Fact]
    public async Task Play_steps_through_the_drive_by_itself_and_stops_at_its_end()
    {
        var cut = Finished();
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;

        var play = cut.Find("button.gamecastdeck__autoplay");
        Assert.Equal(("Play", "Play the drive"), (PlayKey(cut), play.GetAttribute("aria-label")));

        // Shown whole, the drive plays from its first play.
        await play.ClickAsync(new MouseEventArgs());
        Assert.Equal("Play 1 of 4", Count(cut));
        Assert.Equal("Pause", PlayKey(cut));
        Assert.Equal("Pause the drive", cut.Find("button.gamecastdeck__autoplay").GetAttribute("aria-label"));
        Assert.Equal("1", cut.Find(".fieldgraphic__flights").GetAttribute("data-sequence"));
        Assert.Equal(1, waits.Count);

        waits.Release(0);
        cut.WaitForAssertion(() => Assert.Equal("Play 2 of 4", Count(cut)));
        Assert.Equal("Sack", cut.Find(".fieldgraphic__call").TextContent.Trim());

        await waits.WaitFor(2);
        waits.Release(1);
        cut.WaitForAssertion(() => Assert.Equal("Play 3 of 4", Count(cut)));

        await waits.WaitFor(3);
        waits.Release(2);

        // The last play: shown with the drive's end, called, and playing back is over.
        cut.WaitForAssertion(() => Assert.Equal("Play 4 of 4", Count(cut)));
        cut.WaitForAssertion(() => Assert.Equal("Play", PlayKey(cut)));
        Assert.Equal("Touchdown", cut.Find(".fieldgraphic__call").TextContent.Trim());
        Assert.Single(cut.FindAll(".fieldgraphic__end"));
        Assert.Equal(3, waits.Count);
    }

    [Fact]
    public async Task A_manual_step_pauses_a_drive_playing_back()
    {
        var cut = Finished();
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;

        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        waits.Release(0);
        cut.WaitForAssertion(() => Assert.Equal("Play 2 of 4", Count(cut)));
        await waits.WaitFor(2);

        await cut.Find("button[title='Previous play']").ClickAsync(new MouseEventArgs());

        Assert.Equal("Play 1 of 4", Count(cut));
        Assert.Equal("Play", PlayKey(cut));
        Assert.True(waits.Cancelled(1));

        // Play again goes on from where it stands.
        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        Assert.Equal("Play 2 of 4", Count(cut));
        Assert.Equal(3, waits.Count);

        // And Pause stops it where it is.
        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        Assert.Equal("Play 2 of 4", Count(cut));
        Assert.Equal("Play", PlayKey(cut));
        Assert.True(waits.Cancelled(2));
    }

    [Fact]
    public async Task A_drive_playing_back_stops_when_the_field_goes_or_the_drive_changes()
    {
        var cut = Finished();
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;

        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        cut.SetParametersAndRender(p => p.Add(s => s.Drive, 10));
        Assert.True(waits.Cancelled(0));
        Assert.Equal("Play", PlayKey(cut));
        Assert.Equal("Play 4 of 4", Count(cut));

        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        Assert.Equal(2, waits.Count);
        DisposeComponents();
        Assert.True(waits.Cancelled(1));
    }

    [Fact]
    public async Task A_drive_playing_itself_is_not_a_live_region_and_a_pause_makes_the_count_one_again()
    {
        var cut = Finished();
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;

        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        Assert.Empty(cut.FindAll("[aria-live]"));
        Assert.Empty(cut.FindAll("[role='status']"));

        // A step the timer takes is not announced either.
        waits.Release(0);
        cut.WaitForAssertion(() => Assert.Equal("Play 2 of 4", Count(cut)));
        Assert.Empty(cut.FindAll("[aria-live]"));

        // Paused, a step by hand is announced again.
        await cut.Find("button.gamecastdeck__autoplay").ClickAsync(new MouseEventArgs());
        var count = Assert.Single(cut.FindAll("[aria-live]"));
        Assert.Equal(("status", "polite"), (count.GetAttribute("role"), count.GetAttribute("aria-live")));
        Assert.Contains("gamecastdeck__count", count.ClassName);
    }

    [Fact]
    public async Task The_lines_wait_for_a_flight_only_on_the_render_that_sets_it_going()
    {
        var pointer = new PlayPointer();
        var cut = Live(Opening);
        cut.SetParametersAndRender(p => p.Add(s => s.Pointer, pointer));
        Assert.Empty(cut.FindAll(".fieldgraphic__mover--wait"));

        // The play lands: the ball and the lines wait for it.
        Land(cut, Converted);
        Assert.NotNull(cut.Find(".fieldgraphic__flights"));
        var movers = cut.FindAll(".fieldgraphic__mover").Count;
        Assert.True(movers >= 2);
        Assert.Equal(movers, cut.FindAll(".fieldgraphic__mover--wait").Count);

        // A redraw for the pointer, then the line moved with no new play (a penalty marked off):
        // the flight is still the latest, but the lines slide at once.
        await cut.InvokeAsync(() => pointer.Point(1));
        Assert.Empty(cut.FindAll(".fieldgraphic__mover--wait"));
        cut.SetParametersAndRender(p => p.Add(s => s.YardLine, 55));
        Assert.NotNull(cut.Find(".fieldgraphic__flights"));
        Assert.Empty(cut.FindAll(".fieldgraphic__mover--wait"));
        Assert.Equal(movers, cut.FindAll(".fieldgraphic__mover").Count);
    }

    [Fact]
    public void The_sheet_delays_the_lines_only_for_a_flight_and_spends_the_state_inks_on_calls()
    {
        // The field's sheet and its parts': the flight and its call are drawn by FieldPlayOut, the turf by FieldTurf.
        var snippets = Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets");
        var css = string.Concat(new[] { "FieldGraphic", "FieldPlayOut", "FieldTurf", "GamecastDeck" }
            .Select(name => File.ReadAllText(Path.Combine(snippets, name + ".razor.css"))));

        // The delay is the waiting class's, not every mover's.
        Assert.Matches(@"\.fieldgraphic__mover\s*\{\s*transition:\s*transform var\(--dur-slow\) var\(--ease-standard\);\s*\}", css);
        Assert.Matches(@"\.fieldgraphic__mover--wait\s*\{\s*transition-delay:\s*var\(--fly, 0s\);\s*\}", css);

        // The ball is carried along its path, and the calls spend the state inks, never a club's colour.
        Assert.Contains("offset-rotate: auto", css);
        Assert.Matches(@"\.fieldgraphic__call--score text\s*\{[^}]*fill:\s*var\(--state-positive-ink\)", css);
        Assert.Matches(@"\.fieldgraphic__call--turnover text\s*\{[^}]*fill:\s*var\(--state-negative-ink\)", css);
    }
}
