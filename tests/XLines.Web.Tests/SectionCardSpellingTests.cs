using XLines.Core.Entities;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// Every section card on the desk is the Desk's FormGroup, so every one folds and enlarges the same
/// way (ADR 0032, addendum 2026-12-10). The sections XLines used to spell by hand — Ops' stats
/// source, scanning, feeds and drill, History's run, the slip's wagers, the tale of the tape's groups
/// — drew a bar with no disclosure in it; OneWayConventionTests keeps a hand-spelled bar from
/// coming back.
/// </summary>
public class SectionCardSpellingTests
{
    [Theory]
    [InlineData("OpsStatsSource", "Key=\"stats-source\"")]
    [InlineData("OpsPanel", "Key=\"scanning\"")]
    [InlineData("OpsPanel", "Key=\"odds-feeds\"")]
    [InlineData("OpsPanel", "Key=\"drill\"")]
    [InlineData("HistoryPanel", "Key=\"run\"")]
    [InlineData("SlipPanel", "Key=\"wagers\"")]
    public void A_section_that_was_spelled_by_hand_is_a_keyed_card_now(string panel, string key)
        => Assert.Contains(key, PanelSource.Of(panel));

    [Fact]
    public void The_folded_score_says_the_score_away_then_home()
    {
        var game = new Game
        {
            AwayTeam = new Team { Abbrev = "BUF" },
            HomeTeam = new Team { Abbrev = "KC" },
            AwayScore = 17,
            HomeScore = 24,
        };

        Assert.Equal("BUF 17 · KC 24", GamePanel.ScoreSummary(game));
        Assert.Equal(string.Empty, GamePanel.ScoreSummary(new Game()));
    }
}
