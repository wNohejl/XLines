using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The window's replay over the court's shots: those still to come are not drawn, the score each
/// left stands in the count's place, nothing that lands takes the flight, and a change of filter
/// shows the court whole. And the slider's place when focus leaves, and a court with no shot to show.
/// </summary>
public class CourtReplayTests : DeskTestContext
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
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI").Add(c => c.Live, live).Add(c => c.Transport, final ? Transports.Ready : null));

    private static Task ChooseAsync(IRenderedFragment cut, string label)
        => cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == label).ClickAsync(new MouseEventArgs());

    private static void PutUp(IRenderedComponent<CourtGraphic> cut, long sequence, int at, bool playing = true)
        => cut.SetParametersAndRender(p => p.Add(c => c.Chosen, sequence).Add(c => c.Transport, Transports.On(at, $"Shot {at + 1} of 3", playing)));

    private static string?[] Ahead(IRenderedFragment cut)
        => cut.FindAll(".court__shot--ahead").Select(s => s.GetAttribute("data-sequence")).ToArray();

    [Fact]
    public void Each_shot_put_up_flies_with_its_score_and_those_to_come_are_not_drawn()
    {
        var cut = Render(Game(), live: false, final: true);
        PutUp(cut, 1, 0);
        Assert.Equal("1", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal(["2", "3"], Ahead(cut));
        Assert.Equal("PHI 2–0 WSH · shot 1 of 3", cut.Find(".gamecastdeck__running").TextContent);
        // The window's announcer tells it; the deck does not talk over that.
        Assert.Empty(cut.FindAll("[aria-live]"));
        Assert.Empty(cut.FindAll("[role='status']"));

        PutUp(cut, 2, 1);
        Assert.Equal("2", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal(["3"], Ahead(cut));

        // Over, the court is whole.
        cut.SetParametersAndRender(p => p.Add(c => c.Chosen, null).Add(c => c.Transport, Transports.Ready));
        Assert.Empty(Ahead(cut));
        Assert.Empty(cut.FindAll(".gamecastdeck__running"));
    }

    [Fact]
    public async Task Play_asks_the_window_and_the_court_plays_nothing_by_itself()
    {
        var asks = new List<ReplayAsk>();
        var cut = Render(Game(), live: false, final: true);
        cut.SetParametersAndRender(p => p.Add(c => c.OnTransport, asks.Add));

        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Play").ClickAsync(new MouseEventArgs());
        Assert.Equal([new ReplayAsk()], asks);
        Assert.Empty(cut.FindAll(".court__flight"));
    }

    [Fact]
    public void A_live_shot_landing_during_a_replay_does_not_take_the_flight()
    {
        var cut = Render(Game());
        PutUp(cut, 1, 0);
        cut.SetParametersAndRender(p => p.Add(c => c.Plays,
            new List<GamecastPlay>([.. Game(), Hoops.Shot(4, Hoops.Home, made: true, 3, 4, period: 2, clock: "7:00", home: 4, away: 2)])));

        Assert.Equal("1", cut.Find(".court__flight").GetAttribute("data-sequence"));
        Assert.Equal("PHI 2–0 WSH · shot 1 of 3", cut.Find(".gamecastdeck__running").TextContent);
    }

    [Fact]
    public async Task A_change_of_filter_shows_the_court_whole()
    {
        var cut = Render(Game(), live: false, final: true);
        PutUp(cut, 1, 0);
        await ChooseAsync(cut, "Q1");
        Assert.Empty(Ahead(cut));
        Assert.Empty(cut.FindAll(".gamecastdeck__running"));
        Assert.Empty(cut.FindAll(".court__flight"));
    }

    [Fact]
    public async Task Leaving_the_court_keeps_the_shot_a_paused_replay_is_held_on()
    {
        var cut = Render(Game(), live: false, final: true);
        PutUp(cut, 2, 1, playing: false);
        await cut.Find("svg").BlurAsync(new FocusEventArgs());
        Assert.Equal("2", cut.Find("svg").GetAttribute("aria-valuenow"));
        Assert.NotEmpty(cut.FindAll(".gamecastdeck__running"));
    }

    [Fact]
    public async Task Leaving_the_court_when_not_replaying_puts_the_slider_back_on_the_latest()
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
