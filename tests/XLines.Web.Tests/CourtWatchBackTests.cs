using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// Watching the court back while the game is on, and what may and may not end it: any period that
/// is over can be watched, an overtime as well as a quarter; a shot landing meanwhile does not take
/// the flight away; a correction to the shots being watched stops it; a step that breaks stops it
/// and offers Play again; leaving the court keeps the shot it is held on; and a court with no shot
/// to show is no Tab stop.
/// </summary>
public class CourtWatchBackTests : DeskTestContext
{
    /// <summary>Two shots in the first quarter, one in the second, under way.</summary>
    private static List<GamecastPlay> Game() =>
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(2, Hoops.Home, made: true, 25, 26, clock: "10:00", home: 2, away: 2),
        Hoops.Shot(3, Hoops.Away, made: false, 30, 8, period: 2, clock: "7:30", home: 2, away: 2),
    ];

    private IRenderedComponent<CourtGraphic> Render(IReadOnlyList<GamecastPlay> plays, bool live = true, bool final = false)
        => RenderComponent<CourtGraphic>(p => p
            .Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI").Add(c => c.Live, live).Add(c => c.Final, final));

    private static bool Offered(IRenderedFragment cut, string label)
        => cut.FindAll("button").Any(b => b.TextContent.Trim() == label);

    private static Task PressAsync(IRenderedFragment cut, string label)
        => cut.FindAll("button").Single(b => b.TextContent.Trim() == label).ClickAsync(new MouseEventArgs());

    private static Task ChooseAsync(IRenderedFragment cut, string label)
        => cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == label).ClickAsync(new MouseEventArgs());

    private (IRenderedComponent<CourtGraphic> Cut, AutoplayWaits Waits) WatchingQ1(List<GamecastPlay> plays)
    {
        var cut = Render(plays);
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;
        return (cut, waits);
    }

    [Fact]
    public async Task An_overtime_that_is_over_can_be_watched_back_and_the_one_under_way_cannot()
    {
        List<GamecastPlay> plays =
        [
            .. Game(),
            Hoops.Shot(4, Hoops.Home, made: true, 25, 26, period: 4, clock: "0:01", home: 4, away: 2),
            Hoops.Shot(5, Hoops.Away, made: true, 11, 14, period: 5, clock: "4:00", home: 4, away: 4),
            Hoops.Shot(6, Hoops.Home, made: false, 25, 26, period: 6, clock: "4:00", home: 4, away: 4),
        ];
        var cut = Render(plays);

        await ChooseAsync(cut, "Q4");
        Assert.True(Offered(cut, "Play"));

        // "OT" holds both overtimes; the first is over and is watched, the second waits after it.
        await ChooseAsync(cut, "OT");
        Assert.True(Offered(cut, "Play"));
        cut.Instance.AutoplayWait = new AutoplayWaits().Wait;
        await PressAsync(cut, "Play");
        Assert.Equal("5", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.EndsWith("shot 1 of 1", cut.Find(".gamecastdeck__running").TextContent);
        Assert.Equal(new[] { "6" }, cut.FindAll(".court__shot--ahead").Select(s => s.GetAttribute("data-sequence")).ToArray());
    }

    [Fact]
    public async Task A_live_shot_landing_during_a_quarter_s_watch_back_does_not_take_the_flight()
    {
        var (cut, waits) = WatchingQ1(Game());
        await ChooseAsync(cut, "Q1");
        await PressAsync(cut, "Play");
        Assert.Equal("1", cut.Find(".court__flight").GetAttribute("data-sequence"));

        cut.SetParametersAndRender(p => p.Add(c => c.Plays,
            new List<GamecastPlay>([.. Game(), Hoops.Shot(4, Hoops.Home, made: true, 3, 4, period: 2, clock: "7:00", home: 4, away: 2)])));

        Assert.Equal("1", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal("PHI 2–0 WSH · shot 1 of 2", cut.Find(".gamecastdeck__running").TextContent);
        Assert.False(waits.Cancelled(0));
    }

    [Fact]
    public async Task A_correction_to_a_shot_being_watched_stops_the_watch()
    {
        var (cut, waits) = WatchingQ1(Game());
        await ChooseAsync(cut, "Q1");
        await PressAsync(cut, "Play");

        // The second shot of the quarter, moved: the shots being watched are not the ones started.
        var corrected = Game();
        corrected[1] = corrected[1] with { CoordX = 20, CoordY = 20 };
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, corrected));

        Assert.Empty(cut.FindAll(".gamecastdeck__running"));
        Assert.Empty(cut.FindAll(".court__flight"));
        Assert.True(Offered(cut, "Play"));
        Assert.True(waits.Cancelled(0));
    }

    [Fact]
    public async Task A_step_that_breaks_stops_the_watch_and_offers_Play_again()
    {
        var cut = Render(Game(), live: false, final: true);
        cut.Instance.AutoplayWait = (_, _) => Task.FromException(new InvalidOperationException("the timer broke"));

        await PressAsync(cut, "Play");

        cut.WaitForAssertion(() => Assert.True(Offered(cut, "Play")));
        Assert.Empty(cut.FindAll(".gamecastdeck__running"));
        Assert.Empty(cut.FindAll(".court__shot--ahead"));
        Assert.Equal("3", cut.Find("svg").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task Leaving_the_court_keeps_the_shot_a_paused_watch_is_held_on()
    {
        var cut = Render(Game(), live: false, final: true);
        cut.Instance.AutoplayWait = new AutoplayWaits().Wait;
        await PressAsync(cut, "Play");
        await cut.Find("svg").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("2", cut.Find("svg").GetAttribute("aria-valuenow"));

        await cut.Find("svg").BlurAsync(new FocusEventArgs());
        Assert.Equal("2", cut.Find("svg").GetAttribute("aria-valuenow"));
        Assert.NotEmpty(cut.FindAll(".gamecastdeck__running"));
    }

    [Fact]
    public async Task Leaving_the_court_when_not_watching_puts_the_slider_back_on_the_latest()
    {
        var cut = Render(Game(), live: false, final: true);
        await cut.Find("svg").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal("2", cut.Find("svg").GetAttribute("aria-valuenow"));

        await cut.Find("svg").BlurAsync(new FocusEventArgs());
        Assert.Equal("3", cut.Find("svg").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task A_court_with_no_shot_to_show_is_no_Tab_stop()
    {
        var cut = Render(Game(), live: false, final: true);
        Assert.Equal("0", cut.Find("svg").GetAttribute("tabindex"));

        await ChooseAsync(cut, "Q2");
        await ChooseAsync(cut, "Made");

        var svg = cut.Find("svg");
        Assert.Null(svg.GetAttribute("tabindex"));
        Assert.Equal("img", svg.GetAttribute("role"));
    }

    /// <summary>
    /// The latest shot's ring is keyed on its shot and the take, so a new shot's ring, or a replay's,
    /// is a new element and breathes again; the markup cannot show a key, so the source is read.
    /// </summary>
    [Fact]
    public void The_ring_is_keyed_on_its_shot_and_the_take()
    {
        var razor = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", "CourtGraphic.razor"));
        var pulse = Regex.Match(razor, @"<circle\s+@key=""@\(\$""pulse-(?<key>[^""]*)""\)""\s+class=""court__pulse");

        Assert.True(pulse.Success);
        Assert.Contains("latest.Sequence", pulse.Groups["key"].Value);
        Assert.Contains("_take", pulse.Groups["key"].Value);
    }
}
