using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Desk;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast's game shapes: each league's nouns, flags and play words as the window drew them
/// before they were one table, what a league the Gamecast does not cover is given (football's, as
/// every branch gave it), and the league tests the other windows call answering as they did.
/// </summary>
public class GamecastSportsTests
{
    [Fact]
    public void Nfl_is_football_in_drives_on_a_field()
    {
        var shape = GamecastSports.ShapeOf("nfl");

        Assert.Same(GamecastShape.Football, shape);
        Assert.Equal(GamecastKind.Football, shape.Kind);
        Assert.Equal("Field", shape.ViewTitle);
        Assert.Equal("gc__fieldcard", shape.ViewClass);
        Assert.Equal("Drive chart", shape.FlowLabel);
        Assert.Equal("Drives", shape.LogTitle);
        Assert.Equal("Open every drive, so the whole game reads top to bottom", shape.EveryPlayTitle);
        Assert.Equal("kicks off", shape.StartsWord);
        Assert.Equal("Put the drive in progress back on the field", shape.BackToLiveTitle);
        Assert.True(shape.SituationIsNext);
        Assert.True(shape.HasScoring);
        Assert.True(shape.HasDrives);
        Assert.Equal(DeskIcons.SportsFootball, shape.Icon);
    }

    [Fact]
    public void Nba_is_basketball_with_a_shot_chart_and_no_drives()
    {
        var shape = GamecastSports.ShapeOf("nba");

        Assert.Same(GamecastShape.Basketball, shape);
        Assert.Equal(GamecastKind.Basketball, shape.Kind);
        Assert.Equal("Shot chart", shape.ViewTitle);
        Assert.Equal("gc__courtcard", shape.ViewClass);
        Assert.Equal("Game flow", shape.FlowLabel);
        Assert.Equal("Quarters", shape.LogTitle);
        Assert.Equal("Open every quarter, so the whole game reads top to bottom", shape.EveryPlayTitle);
        Assert.Equal("tips off", shape.StartsWord);
        Assert.Equal("Follow the game on the court again", shape.BackToLiveTitle);
        Assert.False(shape.SituationIsNext);
        Assert.False(shape.HasScoring);
        Assert.False(shape.HasDrives);
        Assert.Equal(DeskIcons.Scoreboard, shape.Icon);
    }

    [Fact]
    public void Each_shape_heads_and_announces_a_play_in_its_own_league_words()
    {
        var play = FakeGamecastData.Play(1, 1, "Jalen Hurts pass short right to A.J. Brown for 12 yards") with { Type = "Pass Reception", Yardage = 12 };

        Assert.Equal(PlayHeadline.For(play), GamecastShape.Football.Headline(play));
        Assert.Equal(CourtHeadline.For(play), GamecastShape.Basketball.Headline(play));

        var game = new Game();
        Assert.Equal(GamecastPanel.Announcement(play, game), GamecastShape.Football.Announcement(play, game));
        Assert.Equal(GamecastPanel.CourtAnnouncement(play, game), GamecastShape.Basketball.Announcement(play, game));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mlb")]
    [InlineData("ufc")]
    [InlineData("ncaaf")]
    public void A_league_not_basketball_gets_footballs_shape(string? sport)
        => Assert.Same(GamecastShape.Football, GamecastSports.ShapeOf(sport));

    [Theory]
    [InlineData("nfl", true, false, true)]
    [InlineData("ncaaf", true, false, false)]
    [InlineData("nba", false, true, true)]
    [InlineData("mlb", false, false, false)]
    [InlineData(null, false, false, false)]
    public void The_league_tests_answer_as_before(string? sport, bool football, bool basketball, bool covered)
    {
        Assert.Equal(football, GamecastSports.IsFootball(sport));
        Assert.Equal(basketball, GamecastSports.IsBasketball(sport));
        Assert.Equal(covered, GamecastSports.Covers(sport));
    }

    [Theory]
    [InlineData("nfl")]
    [InlineData("ncaaf")]
    [InlineData("mlb")]
    [InlineData(null)]
    public void Every_league_but_basketball_shows_the_football(string? sport)
        => Assert.Equal(DeskIcons.SportsFootball, GamecastSports.Icon(sport));

    [Fact]
    public void Basketball_shows_the_scoreboard()
        => Assert.Equal(DeskIcons.Scoreboard, GamecastSports.Icon("nba"));

    [Fact]
    public void The_covers_sentence_is_unchanged()
        => Assert.Equal("The gamecast covers NFL and NBA games.", GamecastSports.CoversSentence);
}
