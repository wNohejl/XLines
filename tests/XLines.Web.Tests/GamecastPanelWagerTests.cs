using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Desk.Primitives;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// Placing a wager inside the Gamecast (owner, 14 Dec): the scoreboard's Place wager key turns the
/// side card to the one wager form, embedded, rather than opening the wager window; the form is in
/// the side card's switch as a reading; once opened it is kept behind another reading, so a bet
/// half made is still there; and a play pressed on the graphic does not take the form away.
/// </summary>
public partial class GamecastPanelTests
{
    private readonly FakeWagerData _wagers = new();

    /// <summary>The module that brings the form into view after the key is pressed; its services are the constructor's.</summary>
    private void WithWagers() => JSInterop.SetupModule(DriveChart.RevealModule).Mode = JSRuntimeMode.Loose;

    private static void PlaceWager(IRenderedFragment cut) => cut.Find(".gc__boardkeys [data-wager-key]").Click();

    [Fact]
    public void Place_wager_turns_the_side_card_to_the_wager_form_and_opens_no_window()
    {
        WithWagers();
        NbaGame();
        var cut = Render();
        var windows = Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>().Windows.Count;
        Assert.Empty(cut.FindComponents<BoardWager>());

        PlaceWager(cut);

        cut.WaitForAssertion(() => Assert.Equal("wager", Reading(cut)));
        var form = cut.FindComponent<BoardWager>();
        Assert.True(form.Instance.Embedded);
        Assert.Equal(BoardRows.GameId, form.Instance.GameId);
        Assert.Equal(windows, Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>().Windows.Count);

        // The one form, on step 1 with every side offered, and no second title: the scoreboard names the game.
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gc__wagercard .wstep")));
        Assert.Empty(cut.FindAll(".gc__wagercard .ptitle"));

        // The gamecast stays beside it.
        Assert.Single(cut.FindComponents<CourtGraphic>());
    }

    [Fact]
    public void The_wager_form_is_a_reading_of_the_side_card_and_is_kept_behind_another()
    {
        WithWagers();
        NbaGame();
        var cut = Render();
        Assert.Contains(WagerKey.PlaceLabel, Offered(cut));

        Read(cut, WagerKey.PlaceLabel);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".gc__wagercard .wstep")));
        var form = cut.FindComponent<BoardWager>().Instance;

        // Another reading: the form is put away, not thrown away.
        Read(cut, "Play by play");
        Assert.Equal("plays", Reading(cut));
        Assert.True(cut.Find(".gc__wagercard").HasAttribute("hidden"));
        Assert.Same(form, cut.FindComponent<BoardWager>().Instance);

        PlaceWager(cut);
        cut.WaitForAssertion(() => Assert.False(cut.Find(".gc__wagercard").HasAttribute("hidden")));
        Assert.Same(form, cut.FindComponent<BoardWager>().Instance);
    }

    [Fact]
    public void A_play_pressed_on_the_court_does_not_take_the_wager_form_away()
    {
        WithWagers();
        NbaGame();
        var cut = Render();
        PlaceWager(cut);
        cut.WaitForAssertion(() => Assert.Equal("wager", Reading(cut)));

        cut.Find(".court__shot[data-sequence='2']").Click();

        cut.WaitForAssertion(() => Assert.Equal("2", cut.Find(".court__pin").GetAttribute("data-sequence")));
        Assert.Equal("wager", Reading(cut));
    }

    [Fact]
    public void A_game_the_gamecast_does_not_cover_still_opens_the_wager_window()
    {
        _data.Header = FakeGamecastData.Live("mlb");
        var cut = Render();
        var manager = Services.GetRequiredService<XLines.Desk.Windowing.WindowManager>();
        var before = manager.Windows.Count;

        PlaceWager(cut);

        Assert.Equal(before + 1, manager.Windows.Count);
        Assert.Empty(cut.FindComponents<BoardWager>());
    }
}
