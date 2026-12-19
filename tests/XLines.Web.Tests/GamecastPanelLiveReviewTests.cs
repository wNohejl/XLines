using Bunit;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The live chrome's review cases (2026-12-09): the title's lead held while the scoreboard catches
/// up, a basketball game's head and score mark, and the head's one height.
/// </summary>
public sealed partial class GamecastPanelLiveTests
{
    // ---- LeadScore's steady lead (review finding a) -------------------------------------------

    /// <summary>
    /// Two scores land in the plays a pass apart, and the scoreboard catches the first before the
    /// second. The pass is behind the play, not against it: the title holds the play's score rather
    /// than stepping down to the pass's and up again.
    /// </summary>
    [Fact]
    public void LeadScore_holds_the_play_while_the_header_catches_up_one_score_at_a_time()
    {
        var header = FakeGamecastData.Live() with { HomeScore = 0, AwayScore = 0 };
        var play = FakeGamecastData.Play(9, null, "FG") with { HomeScore = 3, AwayScore = 7 };

        var (score, lead) = GamecastText.LeadScore(header, play, null);
        Assert.Equal((3, 7), score);

        // The pass has the home field goal and not yet the away touchdown: still the play's.
        (score, lead) = GamecastText.LeadScore(header with { HomeScore = 3 }, play, lead);
        Assert.Equal((3, 7), score);
        Assert.True(lead!.Leading);

        // A cached pass at that score again: the play's still.
        (score, lead) = GamecastText.LeadScore(header with { HomeScore = 3, DisplayClock = "1:02" }, play, lead);
        Assert.Equal((3, 7), score);

        // The pass catches up: the header's, at the same score.
        (score, lead) = GamecastText.LeadScore(header with { HomeScore = 3, AwayScore = 7 }, play, lead);
        Assert.Equal((3, 7), score);

        // A pass that contradicts the play (the touchdown taken back) overrules it, and the play,
        // still carrying the touchdown, does not retake the title.
        (score, lead) = GamecastText.LeadScore(header with { HomeScore = 3, AwayScore = 0 }, play, lead);
        Assert.Equal((3, 0), score);
    }

    // ---- Basketball (review finding f) ----------------------------------------------------------

    [Fact]
    public void A_live_nba_game_leads_with_its_newest_play_in_basketballs_words()
    {
        _data.Header = FakeGamecastData.Live("nba");
        _data.Plays.Add(Hoops.Shot(1, Hoops.Away, true, 11, 14, clock: "11:00", away: 2, win: 0.45));
        _data.Plays.Add(Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2, win: 0.52,
            text: "Tobin Reyes makes 26-foot three point jumper"));
        var cut = Render();

        var hero = cut.Find(".gc__ticker-lead");
        Assert.Equal("3PT made · 26 ft", cut.Find(".gc__ticker-headline").TextContent);
        Assert.Contains("Tobin Reyes makes 26-foot three point jumper", cut.Find(".gc__ticker-text").TextContent);
        Assert.Equal("Score", cut.Find(".gc__ticker-lead .gc__ticker-kind").TextContent.Trim());
        Assert.DoesNotContain("Last:", cut.Find(".ptitle").TextContent);
        Assert.NotNull(hero.GetAttribute("data-play"));
    }

    [Fact]
    public void An_nba_basket_newer_than_the_scoreboard_marks_the_title_once()
    {
        _data.Header = FakeGamecastData.Live("nba") with { HomeScore = 3, AwayScore = 2 };
        _data.Plays.Add(Hoops.Shot(1, Hoops.Away, true, 11, 14, clock: "11:00", away: 2, win: 0.45));
        _data.Plays.Add(Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2, win: 0.52));
        var cut = Render();
        Assert.Empty(cut.FindAll(".gc__delta"));

        _data.Plays.Add(Hoops.Shot(3, Hoops.Away, true, 20, 10, points: 3, clock: "9:40", home: 3, away: 5, win: 0.48));
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Equal("+3 PHI", cut.Find(".gc__delta").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Contains("5", Title(cut));
        Assert.Single(cut.FindAll(".gc__scoreline--moved"));
    }

    // ---- The hero keeps one height (review §3.5) ---------------------------------------------

    [Fact]
    public void The_hero_keeps_its_two_lines_whatever_the_play_and_the_title_drops_last()
    {
        _data.Plays.Add(FakeGamecastData.Play(1, null, "Play 1") with { Type = null, Text = "Timeout" });
        var cut = Render();

        // A play with nothing but its sentence: the sentence heads it, said once, on the one line
        // every play's headline takes, so the band is the height it is for every other play.
        Assert.Equal("Timeout", cut.Find(".gc__ticker-headline").TextContent);
        Assert.Empty(cut.FindAll(".gc__ticker-lead .gc__ticker-text"));
        Assert.Single(cut.FindAll(".gc__ticker-lead .gc__ticker-line"));
        Assert.Empty(cut.FindAll(".gc__last"));
    }
}
