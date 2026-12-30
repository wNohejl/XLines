using Bunit;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The court's cursor and its transport, the field's own keys by the court's nouns (PlaySteps):
/// Previous and Next walk the shots shown and pin the one reached, telling the window; the outer
/// keys move the period a quarter at a time; a play the window chose is pinned, the filters opening
/// to it; nothing that lands is played out over a pinned shot; and Next past the newest shot of a
/// live game, or a change of filter, lets it go.
/// </summary>
public class CourtCursorTests : DeskTestContext
{
    private static List<GamecastPlay> Game() =>
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(2, Hoops.Home, made: false, 3, 4, points: 3, clock: "10:30", away: 2),
        Hoops.Shot(3, Hoops.Home, made: true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2),
        Hoops.Shot(6, Hoops.Away, made: false, 30, 8, period: 2, clock: "7:30", home: 3, away: 2),
    ];

    private readonly List<long> _cursor = [];
    private int _live;

    private IRenderedComponent<CourtGraphic> Render(IReadOnlyList<GamecastPlay> plays, bool live = false, long? chosen = null)
        => RenderComponent<CourtGraphic>(p => p
            .Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI")
            .Add(c => c.Live, live).Add(c => c.Transport, live ? null : Transports.Ready).Add(c => c.Chosen, chosen)
            .Add(c => c.OnCursor, (long s) => _cursor.Add(s))
            .Add(c => c.OnLive, () => _live++));

    private static AngleSharp.Dom.IElement Key(IRenderedFragment cut, string title) => cut.Find($"button[title='{title}']");

    private static string Count(IRenderedFragment cut) => cut.Find(".gamecastdeck__count").TextContent.Trim();

    [Fact]
    public void The_court_has_the_field_s_transport_by_its_own_nouns()
    {
        var cut = Render(Game());

        Assert.Single(cut.FindComponents<PlaySteps>());
        Assert.Equal("Move through the shots", cut.Find(".playsteps").GetAttribute("aria-label"));
        // Play is the transport's last key (GamecastDeck), as under the field: a final's shots can be watched back.
        Assert.Equal(new[] { "Prev quarter", "Next quarter", "Play" },
            cut.FindAll(".playsteps button").Select(b => b.TextContent.Trim()).Where(t => t.Length > 0).ToArray());

        // Following the newest: nothing after it, a shot before it, and the whole game is the last period.
        Assert.Equal("Shot 4 of 4", Count(cut));
        Assert.False(Key(cut, "Previous shot").HasAttribute("disabled"));
        Assert.True(Key(cut, "Next shot").HasAttribute("disabled"));
        Assert.True(Key(cut, "Show the quarter after this one").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll(".court__pin"));
    }

    [Fact]
    public void Previous_and_next_pin_the_shot_reached_and_tell_the_window()
    {
        var cut = Render(Game());

        Key(cut, "Previous shot").Click();

        Assert.Equal("Shot 3 of 4", Count(cut));
        Assert.Equal("3", cut.Find(".court__pin").GetAttribute("data-sequence"));
        Assert.Equal(new long[] { 3 }, _cursor);

        Key(cut, "Previous shot").Click();
        Key(cut, "Previous shot").Click();
        Assert.Equal("Shot 1 of 4", Count(cut));
        Assert.True(Key(cut, "Previous shot").HasAttribute("disabled"));

        Key(cut, "Next shot").Click();
        Assert.Equal(new long[] { 3, 2, 1, 2 }, _cursor);
        Assert.Equal("2", cut.Find(".court__pin").GetAttribute("data-sequence"));
    }

    [Fact]
    public void The_outer_keys_move_the_period_a_quarter_at_a_time()
    {
        var cut = Render(Game());

        // From the whole game, the quarter before is the last one.
        Key(cut, "Show the quarter before this one").Click();
        Assert.Empty(cut.FindAll(".court__shot"));
        Assert.Empty(cut.FindAll(".gamecastdeck__count"));

        Key(cut, "Show the quarter before this one").Click();
        Key(cut, "Show the quarter before this one").Click();
        Assert.Equal(new[] { "6" }, cut.FindAll(".court__shot").Select(s => s.GetAttribute("data-sequence")).ToArray());

        Key(cut, "Show the quarter before this one").Click();
        Assert.Equal(new[] { "1", "2", "3" }, cut.FindAll(".court__shot").Select(s => s.GetAttribute("data-sequence")).ToArray());
        Assert.True(Key(cut, "Show the quarter before this one").HasAttribute("disabled"));
    }

    [Fact]
    public void A_play_the_window_chose_is_pinned_and_the_filters_open_to_it()
    {
        var cut = Render(Game(), live: true);
        cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == "Q2").Click();
        Assert.Single(cut.FindAll(".court__shot"));

        cut.SetParametersAndRender(p => p.Add(c => c.Chosen, 2L));

        Assert.Equal(4, cut.FindAll(".court__shot").Count);
        Assert.Equal("2", cut.Find(".court__pin").GetAttribute("data-sequence"));
        Assert.Equal("Shot 2 of 4", Count(cut));

        // Pinned, the latest shot's ring gives way to the pin's.
        Assert.Empty(cut.FindAll(".court__pulse"));

        // The window lets go: the court follows the game again.
        cut.SetParametersAndRender(p => p.Add(c => c.Chosen, (long?)null));
        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.Single(cut.FindAll(".court__pulse"));
    }

    [Fact]
    public void Nothing_that_lands_is_played_out_over_a_pinned_shot()
    {
        var plays = Game();
        var cut = Render(plays, live: true, chosen: 2);

        var more = plays.Append(Hoops.Shot(7, Hoops.Home, made: true, 20, 10, period: 2, clock: "7:00", home: 5, away: 2)).ToList();
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, more));

        Assert.Empty(cut.FindComponents<CourtShotFlight>());
        Assert.Equal("2", cut.Find(".court__pin").GetAttribute("data-sequence"));
        Assert.Equal("Shot 2 of 5", Count(cut));
    }

    [Fact]
    public void Next_past_the_newest_shot_of_a_live_game_is_back_to_live()
    {
        var cut = Render(Game(), live: true);

        Key(cut, "Previous shot").Click();
        Key(cut, "Next shot").Click();
        Assert.Equal("6", cut.Find(".court__pin").GetAttribute("data-sequence"));
        Assert.Equal(0, _live);

        Key(cut, "Next shot: back to live").Click();

        Assert.Equal(1, _live);
        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.True(Key(cut, "Next shot").HasAttribute("disabled"));
    }

    [Fact]
    public void A_change_of_filter_lets_the_pinned_shot_go()
    {
        var cut = Render(Game(), live: true);
        Key(cut, "Previous shot").Click();
        Assert.Single(cut.FindAll(".court__pin"));

        cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == "Made").Click();

        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.Equal(1, _live);
    }

    [Fact]
    public void The_pin_stays_on_its_shot_when_a_correction_puts_one_before_it_and_lets_go_when_its_shot_is_gone()
    {
        var plays = Game();
        var cut = Render(plays, live: true, chosen: 3);
        Assert.Equal("Shot 3 of 4", Count(cut));

        // A shot ESPN placed late, before the pinned one: the ring stays on shot 3, now the fourth shown.
        var corrected = new List<GamecastPlay> { plays[0], Hoops.Shot(2, Hoops.Away, made: true, 12, 12, clock: "10:45", away: 4), plays[1] with { Sequence = 25 }, plays[2], plays[3] };
        corrected = corrected.OrderBy(p => p.Sequence).ToList();
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, corrected));
        Assert.Equal("3", cut.Find(".court__pin").GetAttribute("data-sequence"));

        // The pinned shot taken away: the court lets go and tells the window.
        cut.SetParametersAndRender(p => p.Add(c => c.Plays, corrected.Where(s => s.Sequence != 3).ToList()));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".court__pin")));
        Assert.Equal(1, _live);
    }

    [Fact]
    public void A_final_s_change_of_filter_lets_the_pin_go_without_telling_the_window_to_go_live()
    {
        var cut = Render(Game());
        Key(cut, "Previous shot").Click();

        cut.FindAll(".gate__opt").First(o => o.TextContent.Trim() == "Made").Click();

        Assert.Empty(cut.FindAll(".court__pin"));
        Assert.Equal(0, _live);
    }
}
