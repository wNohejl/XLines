using Bunit;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The window's card and its field name the same newest play (spec 2026-12-10 §3): a play the
/// field draws is the card's and the field's last play alike; a timeout after it is the card's last
/// play and the field's caption too, with the drawn play said as the one before.
/// </summary>
public sealed partial class GamecastPanelLiveTests
{
    private static GamecastPlay Snap(long sequence, int start, int end, string type = "Rush", string text = "S.Barkley run")
        => FakeGamecastData.Play(sequence, 1, text) with
        {
            Type = type,
            Start = new GamecastSituation(2, 10, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(3, 10, end, null, null, null, FakeGamecastData.AwayId),
        };

    [Fact]
    public void The_card_and_the_field_name_the_same_newest_play_when_the_field_draws_it()
    {
        var plays = new[] { Snap(1, 75, 71), Snap(2, 71, 60, "Pass Reception", "J.Hurts pass to A.Brown") };
        _data.Plays.AddRange(plays);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 2, current: true, plays: 2, yards: 15));
        var cut = Render();

        Assert.Equal("1002", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
        Assert.Equal(GamecastTelemetry.PlayWords(plays[1], null, "WSH", "PHI"), cut.Find(".gamecastdeck__words").TextContent.Trim());
        Assert.Empty(cut.FindAll(".gamecastdeck__before"));
    }

    [Fact]
    public void The_card_and_the_field_name_the_same_newest_play_when_it_is_a_timeout_the_field_does_not_draw()
    {
        var plays = new[]
        {
            Snap(1, 75, 71), Snap(2, 71, 60, "Pass Reception", "J.Hurts pass to A.Brown"),
            Snap(3, 60, 60, "Timeout", "Timeout #1 by PHI at 04:12."),
        };
        _data.Plays.AddRange(plays);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 3, current: true, plays: 2, yards: 15));
        var cut = Render();

        Assert.Equal("1003", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
        Assert.Equal("Timeout · PHI", cut.Find(".gamecastdeck__words").TextContent.Trim());
        Assert.Contains(GamecastTelemetry.PlayWords(plays[1], null, "WSH", "PHI")!, cut.Find(".gamecastdeck__before").TextContent);
        Assert.Single(cut.FindAll(".fieldgraphic__timeout"));
    }
}
