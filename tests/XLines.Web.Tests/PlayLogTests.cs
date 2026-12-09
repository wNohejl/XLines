using Bunit;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The play log's headline: a football play's row leads its body with the headline, then the down
/// and the sentence; a play with nothing worth heading, and another league's play, draw none; and
/// past the virtualisation threshold the rows are headed the same.
/// </summary>
public class PlayLogTests : DeskTestContext
{
    private static GamecastPlay Pass(long sequence) => FakeGamecastData.Play(sequence, 1,
        "(Shotgun) B.Young pass deep middle to X.Legette to ATL 10 for 55 yards (M.Hughes).") with
    {
        Type = "Pass Reception",
        Yardage = 55,
        Start = new GamecastSituation(1, 10, 35, 65, "1st & 10 at CAR 35", "CAR 35", FakeGamecastData.AwayId),
    };

    private IRenderedComponent<PlayLog> Render(IReadOnlyList<GamecastPlay> plays, string? sport = "nfl", int virtualizeAt = 150)
        => RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, plays.ToList()).Add(l => l.Sport, sport).Add(l => l.VirtualizeAt, virtualizeAt));

    [Fact]
    public void A_football_play_leads_with_its_headline_then_the_down_then_the_sentence()
    {
        var cut = Render([Pass(1)]);

        var body = cut.Find(".gc__play .gc__body");
        Assert.Equal(new[] { "gc__headline", "gc__dd", "gc__text" }, body.Children.Select(c => c.ClassName).ToArray());
        Assert.Equal("55-yard pass", body.Children[0].TextContent);
        Assert.Equal("1st & 10 at CAR 35", body.Children[1].TextContent);
    }

    [Fact]
    public void A_play_with_nothing_worth_heading_draws_no_headline()
    {
        var cut = Render([FakeGamecastData.Play(1, 1, "Something the feed did not type") with { Type = null }]);

        Assert.Empty(cut.FindAll(".gc__headline"));
        Assert.Equal("Something the feed did not type", cut.Find(".gc__text").TextContent);
    }

    [Fact]
    public void A_league_with_no_headline_table_is_not_headed()
    {
        var cut = Render([FakeGamecastData.Play(1, 1, "END PERIOD") with { Type = "End Period" }], sport: "mlb");

        Assert.Empty(cut.FindAll(".gc__headline"));
    }

    private static GamecastPlay Win(long sequence, double? home) => Pass(sequence) with { Id = sequence, HomeWinPct = home };

    private IRenderedComponent<PlayLog> RenderSwings(IReadOnlyList<GamecastPlay> plays, IReadOnlyList<GamecastPlay>? game = null)
        => RenderComponent<PlayLog>(p =>
        {
            p.Add(l => l.Plays, plays.ToList()).Add(l => l.Sport, "nfl").Add(l => l.HomeAbbrev, "WSH").Add(l => l.AwayAbbrev, "CIN");
            if (game is not null)
                p.Add(l => l.Game, game);
        });

    private static string? Swing(IRenderedComponent<PlayLog> cut, long id)
        => cut.Find($".gc__play[data-play='{id}']").QuerySelector(".gc__swing")?.QuerySelector("[aria-hidden='true']")?.TextContent;

    /// <summary>
    /// A play that moved the win probability five points or more says so at the end of its row,
    /// from the side that gained — "WSH +14" — and in words for a reader who cannot see it; a
    /// smaller move, or a play with no probability, says nothing. A play after one with no
    /// probability measures from the latest play before it that has one.
    /// </summary>
    [Fact]
    public void A_play_that_swung_the_win_probability_five_points_says_who_gained()
    {
        var plays = new[] { Win(1, .50), Win(2, .64), Win(3, .61), Win(4, .40), Win(5, null), Win(6, .70), Win(7, .63) };

        var cut = RenderSwings(plays);

        Assert.Null(Swing(cut, 1));
        Assert.Equal("WSH +14", Swing(cut, 2));
        Assert.Null(Swing(cut, 3));
        Assert.Equal("CIN +21", Swing(cut, 4));
        Assert.Null(Swing(cut, 5));
        Assert.Equal("WSH +30", Swing(cut, 6));
        Assert.Equal("CIN +7", Swing(cut, 7));

        Assert.Equal("Win probability: WSH up 14 points", cut.Find(".gc__play[data-play='2'] .gc__swing .sr-only").TextContent);

        // Ten points or more is big: a weight heavier, found by weight and not by a colour.
        Assert.Contains("gc__swing--big", cut.Find(".gc__play[data-play='2'] .gc__swing").ClassName);
        Assert.DoesNotContain("gc__swing--big", cut.Find(".gc__play[data-play='7'] .gc__swing").ClassName);
    }

    /// <summary>The window measures the swings once over the game and hands them in; the log tells what it is handed.</summary>
    [Fact]
    public void Swings_handed_in_are_told_as_they_are()
    {
        var cut = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Win(1, .50), Win(2, .52) }).Add(l => l.Sport, "nfl")
            .Add(l => l.HomeAbbrev, "WSH").Add(l => l.AwayAbbrev, "CIN")
            .Add(l => l.Swings, new Dictionary<long, double> { [1] = -11, [2] = 3 }));

        Assert.Equal("CIN +11", Swing(cut, 1));
        Assert.Null(Swing(cut, 2));
    }

    /// <summary>
    /// The swing is from the play before in the game, whatever order the log is read in (newest
    /// first while the game is on) and whichever plays it holds: a drive's first play measures from
    /// the last play of the drive before it when the window hands the log the whole game.
    /// </summary>
    [Fact]
    public void The_swing_is_from_the_play_before_in_the_game_not_in_the_list()
    {
        var game = new[] { Win(1, .50), Win(2, .52), Win(3, .40), Win(4, .41) };

        var newestFirst = RenderSwings([game[3], game[2]]);
        Assert.Null(Swing(newestFirst, 3));
        Assert.Null(Swing(newestFirst, 4));

        var withGame = RenderSwings([game[3], game[2]], game);
        Assert.Equal("CIN +12", Swing(withGame, 3));
        Assert.Null(Swing(withGame, 4));
    }

    [Fact]
    public void A_virtualised_log_heads_its_rows_the_same()
    {
        var plays = Enumerable.Range(1, 5).Select(i => Pass(i)).ToList();

        var cut = Render(plays, virtualizeAt: 2);

        Assert.NotEmpty(cut.FindAll(".gc__play"));
        Assert.All(cut.FindAll(".gc__play"), row => Assert.Equal("55-yard pass", row.QuerySelector(".gc__headline")!.TextContent));
    }

    /// <summary>
    /// A row and its play's path on the field share one pointer: a row under the pointer points at
    /// its play, and a play pointed at from the field lights its row.
    /// </summary>
    [Fact]
    public void A_row_under_the_pointer_points_at_its_play_and_a_play_pointed_at_elsewhere_lights_its_row()
    {
        var pointer = new PlayPointer();
        var cut = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(1), Pass(2) }).Add(l => l.Sport, "nfl").Add(l => l.Pointer, pointer));

        cut.Find(".gc__play[data-seq='2']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(2, pointer.Sequence);
        Assert.Contains("gc__play--pointed", cut.Find(".gc__play[data-seq='2']").ClassName);

        cut.Find(".gc__play[data-seq='2']").TriggerEvent("onmouseleave", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Null(pointer.Sequence);
        Assert.Empty(cut.FindAll(".gc__play--pointed"));

        cut.InvokeAsync(() => pointer.Point(1));
        cut.WaitForAssertion(() => Assert.Contains("gc__play--pointed", cut.Find(".gc__play[data-seq='1']").ClassName));
    }

    [Fact]
    public void The_play_chosen_on_the_field_is_the_current_row()
    {
        var cut = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(1), Pass(2) }).Add(l => l.Sport, "nfl").Add(l => l.Chosen, 2L));

        var chosen = Assert.Single(cut.FindAll(".gc__play--chosen"));
        Assert.Equal("2", chosen.GetAttribute("data-seq"));
        Assert.Equal("true", chosen.GetAttribute("aria-current"));
        Assert.Null(cut.Find(".gc__play[data-seq='1']").GetAttribute("aria-current"));
    }

    /// <summary>
    /// With every play shown there is a log a drive, all sharing the pointer: only the log whose
    /// rows hold the play pointed at, or held the one it had lit, redraws. A row's own hover does
    /// not redraw its log twice — the point does it once.
    /// </summary>
    [Fact]
    public void A_log_redraws_for_the_pointer_only_when_it_holds_the_play()
    {
        var pointer = new PlayPointer();
        IRenderedComponent<PlayLog> Log(params long[] sequences)
            => RenderComponent<PlayLog>(p => p
                .Add(l => l.Plays, sequences.Select(Pass).ToList()).Add(l => l.Sport, "nfl").Add(l => l.Pointer, pointer));

        var first = Log(1, 2);
        var second = Log(3, 4);
        var (firstRenders, secondRenders) = (first.RenderCount, second.RenderCount);

        first.Find(".gc__play[data-seq='2']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(firstRenders + 1, first.RenderCount);
        Assert.Equal(secondRenders, second.RenderCount);

        // Moving within the first log's rows is the first log's alone; moving to the second's lets
        // the first's row go and lights the second's — one redraw each.
        first.InvokeAsync(() => pointer.Point(1));
        Assert.Equal(firstRenders + 2, first.RenderCount);
        Assert.Equal(secondRenders, second.RenderCount);

        first.InvokeAsync(() => pointer.Point(3));
        Assert.Equal(firstRenders + 3, first.RenderCount);
        Assert.Equal(secondRenders + 1, second.RenderCount);
        Assert.Empty(first.FindAll(".gc__play--pointed"));
        Assert.Contains("gc__play--pointed", second.Find(".gc__play[data-seq='3']").ClassName);

        // A play in neither log, after the second let go of its own: nobody redraws again.
        first.InvokeAsync(() => pointer.Point(99));
        first.InvokeAsync(() => pointer.Point(98));
        Assert.Equal(firstRenders + 3, first.RenderCount);
        Assert.Equal(secondRenders + 2, second.RenderCount);
    }

    /// <summary>A log with no pointer carries no hover handlers, so the mouse crossing it sends nothing to the server.</summary>
    [Fact]
    public void A_log_without_a_pointer_carries_no_hover_handlers()
    {
        var deaf = Render([Pass(1), Pass(2)]);
        Assert.DoesNotContain("onmouseenter", deaf.Markup);
        Assert.DoesNotContain("onmouseleave", deaf.Markup);

        var hearing = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(1) }).Add(l => l.Sport, "nfl").Add(l => l.Pointer, new PlayPointer()));
        Assert.Contains("blazor:onmouseenter", hearing.Markup);
        Assert.Contains("blazor:onmouseleave", hearing.Markup);
    }

    /// <summary>
    /// A row removed under the pointer hears no mouseleave: a log that goes, or whose rows no
    /// longer hold the row it had lit, lets the pointer go of it, and only of its own.
    /// </summary>
    [Fact]
    public void A_log_lets_go_of_the_row_it_lit_when_the_row_goes()
    {
        var pointer = new PlayPointer();
        var cut = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(1), Pass(2) }).Add(l => l.Sport, "nfl").Add(l => l.Pointer, pointer));

        cut.Find(".gc__play[data-seq='2']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(2, pointer.Sequence);

        cut.SetParametersAndRender(p => p.Add(l => l.Plays, new List<GamecastPlay> { Pass(1) }));
        Assert.Null(pointer.Sequence);

        // Gone with the log: its lit row is let go; a play it never held is left pointed.
        cut.Find(".gc__play[data-seq='1']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(1, pointer.Sequence);
        DisposeComponents();
        Assert.Null(pointer.Sequence);

        var other = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(5) }).Add(l => l.Sport, "nfl").Add(l => l.Pointer, pointer));
        other.InvokeAsync(() => pointer.Point(9));
        DisposeComponents();
        Assert.Equal(9, pointer.Sequence);
    }

    /// <summary>
    /// A row's hover handlers are made once and kept: a redraw hands the renderer the same
    /// delegates, so the events keep their ids instead of being registered again each render.
    /// </summary>
    [Fact]
    public void A_redraw_keeps_each_row_s_hover_handlers()
    {
        var pointer = new PlayPointer();
        var cut = RenderComponent<PlayLog>(p => p
            .Add(l => l.Plays, new List<GamecastPlay> { Pass(1), Pass(2) }).Add(l => l.Sport, "nfl").Add(l => l.Pointer, pointer));
        string? Id(string evt) => cut.Find(".gc__play[data-seq='1']").GetAttribute($"blazor:{evt}");
        var before = (Id("onmouseenter"), Id("onmouseleave"));
        Assert.NotNull(before.Item1);

        cut.InvokeAsync(() => pointer.Point(2));
        cut.WaitForAssertion(() => Assert.Contains("gc__play--pointed", cut.Find(".gc__play[data-seq='2']").ClassName));

        Assert.Equal(before, (Id("onmouseenter"), Id("onmouseleave")));
    }

    [Fact]
    public void A_pointer_crossing_from_one_row_to_the_next_keeps_the_next()
    {
        var pointer = new PlayPointer();
        pointer.Point(1);
        pointer.Point(2);
        pointer.Leave(1);

        Assert.Equal(2, pointer.Sequence);
    }
}
