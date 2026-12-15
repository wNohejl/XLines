using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The court playing each play out: a shot that lands in a live game flies to its basket and its
/// mark settles, once, and is let go by a change of filter; the latest other play is called over its
/// half; a run of eight is named and a lead change marked; Replay plays the latest out again; and a
/// final's shots are watched back with Play and Pause, a step by hand pausing, a filter stopping,
/// and the timer going with the component.
/// </summary>
public class CourtPlayOutTests : DeskTestContext
{
    /// <summary>WSH (home) and PHI (away) trading baskets through the first quarter, and one shot in the second.</summary>
    private static List<GamecastPlay> Game() =>
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(2, Hoops.Home, made: false, 3, 4, points: 3, clock: "10:30", away: 2),
        Hoops.Shot(3, Hoops.Home, made: true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2),
        Hoops.FreeThrow(4, Hoops.Away, made: true, clock: "9:40", home: 3, away: 3),
        Hoops.Shot(5, Hoops.Home, made: true, 25, 2, clock: "9:00", home: 5, away: 3),
        Hoops.Shot(6, Hoops.Away, made: false, 30, 8, period: 2, clock: "7:30", home: 5, away: 3),
    ];

    private IRenderedComponent<CourtGraphic> Render(IReadOnlyList<GamecastPlay> plays, bool live = true, bool final = false, PlayPointer? pointer = null)
        => RenderComponent<CourtGraphic>(p =>
        {
            p.Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
                .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI").Add(c => c.Live, live).Add(c => c.Final, final);
            if (pointer is not null)
                p.Add(c => c.Pointer, pointer);
        });

    private static List<GamecastPlay> With(List<GamecastPlay> plays, params GamecastPlay[] more) => [.. plays, .. more];

    private static AngleSharp.Dom.IElement Key(IRenderedFragment cut, string label)
        => cut.FindAll("button").Single(b => b.TextContent.Trim() == label);

    private static Task ChooseAsync(IRenderedFragment cut, string label)
        => cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == label).ClickAsync(new MouseEventArgs());

    private static Task PressAsync(IRenderedFragment cut, string label) => Key(cut, label).ClickAsync(new MouseEventArgs());

    [Fact]
    public void A_shot_that_lands_in_a_live_game_flies_to_its_basket_and_its_mark_settles()
    {
        var plays = Game();
        var cut = Render(plays);

        // What was read first is history: nothing is played out.
        Assert.Empty(cut.FindAll(".court__flight"));

        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays,
            Hoops.Shot(7, Hoops.Home, made: true, 25, 24, points: 3, period: 2, clock: "7:00", home: 8, away: 3))));

        var flight = cut.Find(".court__flight");
        Assert.Equal("7", flight.GetAttribute("data-sequence"));
        Assert.Contains("court__flight--made", flight.ClassName);
        Assert.Contains("court__flight--home", flight.ClassName);
        Assert.Equal("true", flight.GetAttribute("aria-hidden"));
        Assert.Contains("--hang: 1420ms", flight.GetAttribute("style"));
        Assert.Equal("+3", cut.Find(".court__points").TextContent);

        var mark = cut.Find(".court__shot[data-sequence='7']");
        Assert.Contains("court__shot--landing", mark.ClassName);
        Assert.Contains("--land: 1420ms", mark.GetAttribute("style"));
        Assert.Contains("court__pulse--waiting", cut.Find(".court__pulse").ClassName);
    }

    [Fact]
    public void A_game_that_is_not_on_plays_nothing_out()
    {
        var plays = Game();
        var cut = Render(plays, live: false);

        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays, Hoops.Shot(7, Hoops.Home, true, 25, 10, period: 2, home: 7, away: 3))));

        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.Empty(cut.FindAll(".court__call"));
    }

    [Fact]
    public async Task The_pointer_leaves_a_flight_be_and_a_change_of_filter_lets_it_go()
    {
        var plays = Game();
        var pointer = new PlayPointer();
        var cut = Render(plays, pointer: pointer);
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays, Hoops.Shot(7, Hoops.Home, true, 25, 10, period: 2, home: 7, away: 3))));

        await cut.Find(".court__shot[data-sequence='3']").TriggerEventAsync("onmouseenter", new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".court__shot--pointed")));
        Assert.Equal("7", cut.Find(".court__flight").GetAttribute("data-sequence"));

        await ChooseAsync(cut, "Q2");
        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.Empty(cut.FindAll(".court__shot--landing"));
    }

    [Fact]
    public void A_miss_and_its_rebound_landing_together_fly_and_then_call_the_rebound()
    {
        var plays = Game();
        var cut = Render(plays);

        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays,
            Hoops.Shot(7, Hoops.Home, made: false, 25, 10, period: 2, home: 5, away: 3),
            Hoops.Play(8, "Defensive Rebound", "Kit Arden defensive rebound", Hoops.Away, period: 2, home: 5, away: 3))));

        Assert.Contains("court__flight--missed", cut.Find(".court__flight").ClassName);
        Assert.Empty(cut.FindAll(".court__points"));

        var call = cut.Find(".court__call");
        Assert.Equal("PHI defensive rebound", call.TextContent);
        Assert.Contains("court__call--away", call.ClassName);
        Assert.Equal("8", call.GetAttribute("data-sequence"));
        Assert.Equal("true", call.GetAttribute("aria-hidden"));

        // It waits for the miss to reach the rim, and sits over the half WSH attacks.
        Assert.Contains("--delay: 1000ms", call.GetAttribute("style"));
        Assert.Contains("left: 72.6", call.GetAttribute("style"));
    }

    [Fact]
    public void A_free_throw_is_shot_from_the_line_and_settles_no_mark()
    {
        var plays = Game();
        var cut = Render(plays);

        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays, Hoops.FreeThrow(7, Hoops.Home, made: true, period: 2, home: 6, away: 3))));

        Assert.Equal("7", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal("+1", cut.Find(".court__points").TextContent);
        Assert.Empty(cut.FindAll(".court__shot--landing"));
        Assert.Empty(cut.FindAll(".court__call"));
    }

    [Fact]
    public void A_run_of_eight_is_named_and_a_lead_change_is_marked_as_it_lands()
    {
        // PHI leads 2–0, then WSH scores 2, 2, 2 and 2: a lead change on the second basket.
        List<GamecastPlay> plays = [Hoops.Shot(1, Hoops.Away, true, 25, 5, away: 2), Hoops.Shot(2, Hoops.Home, true, 25, 5, home: 2, away: 2)];
        var cut = Render(plays);
        Assert.Empty(cut.FindAll(".court__moments"));

        plays = With(plays, Hoops.Shot(3, Hoops.Home, true, 25, 5, home: 4, away: 2));
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, plays));
        Assert.Equal("Lead change · WSH by 2", cut.Find(".court__turn").TextContent);
        Assert.Empty(cut.FindAll(".court__run"));

        plays = With(plays, Hoops.Shot(4, Hoops.Home, true, 25, 5, home: 6, away: 2), Hoops.Shot(5, Hoops.Home, true, 25, 5, home: 8, away: 2));
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, plays));
        Assert.Equal("WSH 8–0 run", cut.Find(".court__run").TextContent);
        Assert.Contains("court__run--home", cut.Find(".court__run").ClassName);
        Assert.Empty(cut.FindAll(".court__turn"));

        // A final's runs are the game flow's to tell.
        Assert.Empty(Render(plays, live: false, final: true).FindAll(".court__run"));
    }

    [Fact]
    public async Task Replay_plays_the_latest_play_out_again()
    {
        var cut = Render(Game());
        Assert.Empty(cut.FindAll(".court__flight"));

        await PressAsync(cut, "Replay");
        Assert.Equal("6", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Contains("court__shot--landing", cut.Find(".court__shot[data-sequence='6']").ClassName);
        var take = cut.Find(".court__shot[data-sequence='6'] .court__mark").GetAttribute("data-take");
        Assert.NotNull(take);

        // Again: the settling mark's circle is keyed on the take, so it is a new element and its
        // one animation runs again, as the flight's does; the other marks are not taking part.
        await PressAsync(cut, "Replay");
        Assert.NotEqual(take, cut.Find(".court__shot[data-sequence='6'] .court__mark").GetAttribute("data-take"));
        Assert.Null(cut.Find(".court__shot[data-sequence='5'] .court__mark").GetAttribute("data-take"));

        // A game that is over has no Replay; it is watched back instead.
        var final = Render(Game(), live: false, final: true);
        Assert.DoesNotContain(final.FindAll("button"), b => b.TextContent.Trim() == "Replay");
    }

    /// <summary>
    /// A final rendered for watching back, its timer on a wait the test lets go of: nothing here
    /// sleeps on real time. Every press is awaited (<c>ClickAsync</c>, never <c>Click</c>): bUnit's
    /// <c>Click</c> drops the dispatch's task, so while the timer holds the renderer's dispatcher on
    /// another thread a press is only queued when it returns; the awaited one ends with the handler
    /// run and the court rendered, so what it does is asserted at once. A step the timer takes
    /// lands on the dispatcher from another thread, so that render is waited for, and the wait the
    /// runner asks for after it with <see cref="AutoplayWaits.WaitFor"/>.
    /// </summary>
    private (IRenderedComponent<CourtGraphic> Cut, AutoplayWaits Waits) Watching()
    {
        var cut = Render(Game(), live: false, final: true);
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;
        return (cut, waits);
    }

    private static string[] Ahead(IRenderedFragment cut)
        => cut.FindAll(".court__shot--ahead").Select(s => s.GetAttribute("data-sequence")!).ToArray();

    [Fact]
    public async Task A_final_s_shots_are_watched_back_one_at_a_time_with_the_score_beside_the_key()
    {
        var (cut, waits) = Watching();

        await PressAsync(cut, "Play");
        Assert.Equal("1", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal(new[] { "2", "3", "5", "6" }, Ahead(cut));
        Assert.Equal("PHI 2–0 WSH · shot 1 of 5", cut.Find(".gamecastdeck__running").TextContent);
        Assert.Equal("1", cut.Find("svg").GetAttribute("aria-valuenow"));
        Assert.Empty(cut.FindAll(".court__swing"));
        Assert.NotNull(Key(cut, "Pause"));

        // The shot is waited on for its flight and a settle.
        Assert.Equal(1, waits.Count);
        Assert.Equal(CourtFlight.Pace(CourtFlight.For(Game()[0], Hoops.Home, Hoops.Away)!.HangMs), waits.Delay(0));

        // Let go, the timer steps on.
        waits.Release(0);
        cut.WaitForAssertion(() => Assert.Equal("2", cut.Find(".court__flight").GetAttribute("data-sequence")));
        Assert.Equal("PHI 2–0 WSH · shot 2 of 5", cut.Find(".gamecastdeck__running").TextContent);
        await waits.WaitFor(2);

        // Pause holds on the shot, and cancels the wait under way.
        await PressAsync(cut, "Pause");
        Assert.NotNull(Key(cut, "Play"));
        Assert.True(waits.Cancelled(1));
        Assert.Equal(new[] { "3", "5", "6" }, Ahead(cut));

        // Play goes on from the next shot.
        await PressAsync(cut, "Play");
        Assert.Equal("3", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal(3, waits.Count);
    }

    [Fact]
    public async Task Watching_back_stops_past_the_last_shot_with_the_court_whole()
    {
        var (cut, waits) = Watching();
        await PressAsync(cut, "Play");

        for (var i = 0; i < 5; i++)
        {
            await waits.WaitFor(i + 1);
            waits.Release(i);
        }

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gamecastdeck__running")));
        Assert.Empty(Ahead(cut));
        Assert.NotNull(Key(cut, "Play"));
        Assert.Equal("5", cut.Find("svg").GetAttribute("aria-valuenow"));
        Assert.Equal(5, waits.Count);
    }

    [Fact]
    public async Task A_step_by_hand_pauses_and_a_change_of_filter_stops_with_the_court_whole()
    {
        var (cut, waits) = Watching();
        await PressAsync(cut, "Play");

        await cut.Find("svg").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.NotNull(Key(cut, "Play"));
        Assert.True(waits.Cancelled(0));
        Assert.Equal("PHI 2–0 WSH · shot 2 of 5", cut.Find(".gamecastdeck__running").TextContent);
        Assert.Equal(new[] { "3", "5", "6" }, cut.FindAll(".court__shot--ahead").Select(s => s.GetAttribute("data-sequence")).ToArray());

        await ChooseAsync(cut, "Q1");
        Assert.Empty(cut.FindAll(".court__shot--ahead"));
        Assert.Empty(cut.FindAll(".gamecastdeck__running"));
        Assert.Empty(cut.FindAll(".court__flight"));
    }

    [Fact]
    public async Task A_live_game_is_watched_back_a_quarter_at_a_time_once_that_quarter_is_over()
    {
        var cut = Render(Game());
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Play");

        await ChooseAsync(cut, "Q1");
        Assert.NotNull(Key(cut, "Play"));

        await ChooseAsync(cut, "Q2");
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Play");
    }

    [Fact]
    public async Task The_timer_goes_with_the_component()
    {
        var (cut, waits) = Watching();
        await PressAsync(cut, "Play");
        Assert.False(waits.Cancelled(0));

        DisposeComponents();
        Assert.True(waits.Cancelled(0));
        Assert.Equal(1, waits.Count);
    }

    [Fact]
    public async Task A_play_outside_the_period_shown_neither_flies_nor_is_called_on_the_court()
    {
        var plays = Game();
        var cut = Render(plays);
        await ChooseAsync(cut, "Q1");

        // Q3 under way while Q1 is shown: a shot and the rebound off it land.
        plays = With(plays,
            Hoops.Shot(7, Hoops.Home, made: false, 25, 10, period: 3, home: 5, away: 3),
            Hoops.Play(8, "Defensive Rebound", "Kit Arden defensive rebound", Hoops.Away, period: 3, home: 5, away: 3));
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, plays));

        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.Empty(cut.FindAll(".court__call"));
        Assert.Empty(cut.FindAll(".court__shot--landing"));

        // Replay plays out the latest the court shows, not the Q3 play.
        await PressAsync(cut, "Replay");
        Assert.Equal("5", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Empty(cut.FindAll(".court__call"));

        // The whole game shown, the next Q3 shot flies as it lands.
        await ChooseAsync(cut, "All");
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays, Hoops.Shot(9, Hoops.Away, made: true, 25, 10, period: 3, home: 5, away: 5))));
        Assert.Equal("9", cut.Find(".court__flight").GetAttribute("data-sequence"));
    }

    [Fact]
    public async Task A_shot_the_outcome_filter_hides_does_not_fly()
    {
        var plays = Game();
        var cut = Render(plays);
        await ChooseAsync(cut, "Made");

        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays, Hoops.Shot(7, Hoops.Home, made: false, 25, 10, period: 2, home: 5, away: 3))));
        Assert.Empty(cut.FindAll(".court__flight"));

        // A blocked shot is a miss: with "Made" shown it is neither flown nor called, as Replay agrees.
        plays = With(plays, Hoops.Shot(7, Hoops.Home, made: false, 25, 10, period: 2, home: 5, away: 3),
            Hoops.Shot(8, Hoops.Away, made: false, 25, 3, period: 2, text: "Ivo Marsh blocks Kit Arden 's 2-foot layup", home: 5, away: 3));
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, plays));
        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.Empty(cut.FindAll(".court__call"));

        await PressAsync(cut, "Replay");
        Assert.Equal("5", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Empty(cut.FindAll(".court__call"));

        // Shown again with every shot, the block is called as it lands. ("All" is the period's
        // label too: the outcome's is pressed by its title.)
        await cut.Find(".gate__opt[title='Every shot']").ClickAsync(new MouseEventArgs());
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, With(plays,
            Hoops.Shot(9, Hoops.Home, made: false, 25, 3, period: 2, text: "Kit Arden blocks Ivo Marsh 's 2-foot layup", home: 5, away: 3))));
        Assert.Equal("PHI block", cut.Find(".court__call").TextContent);
    }

    [Fact]
    public void The_key_says_the_flights_are_a_drawing_where_shots_are_played_out()
    {
        Assert.Contains("Flights are illustrative; free throws are drawn from the line", Render(Game()).Find(".court__key").TextContent);
        Assert.Contains("illustrative", Render(Game(), live: false, final: true).Find(".court__key").TextContent);

        // A game that plays nothing out keeps the key to the marks.
        Assert.DoesNotContain("illustrative", Render(Game(), live: false).Find(".court__key").TextContent);
    }

    [Fact]
    public async Task Watching_back_adds_no_live_region()
    {
        var (cut, waits) = Watching();
        await PressAsync(cut, "Play");
        waits.Release(0);
        cut.WaitForAssertion(() => Assert.Equal("PHI 2–0 WSH · shot 2 of 5", cut.Find(".gamecastdeck__running").TextContent));

        Assert.Empty(cut.FindAll("[aria-live]"));
        Assert.Empty(cut.FindAll("[role='status']"));
    }
}
