using Bunit;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The players on the last play, under the live field: a row each with the side, the jersey, the
/// name and the position; a name that resolves to a held player is a button to the Player window,
/// one that does not is plain text; the figures that fit the position come from the box score the
/// window holds, and are left out where it holds none. A final, or a play naming nobody, draws
/// nothing. Hand-written lines, in the box score's own keys.
/// </summary>
public class LastPlayPlayersTests : DeskTestContext
{
    private const int Home = FakeGamecastData.HomeId;
    private const int Away = FakeGamecastData.AwayId;

    private static Dictionary<string, string> S(params (string Key, string Value)[] stats)
        => stats.ToDictionary(s => s.Key, s => s.Value);

    private static readonly BoxScoreLine Hurts = new(31, "Jalen Hurts", "QB", false, S(("C/ATT", "14/22"), ("passing.YDS", "168"), ("CAR", "4")));

    private static readonly BoxScoreLine Brown = new(32, "A.J. Brown", "WR", false, S(("receiving.REC", "4"), ("receiving.YDS", "52")));

    private static readonly BoxScoreLine Wagner = new(41, "Bobby Wagner", "LB", true, S(("TOT", "6"), ("SOLO", "4")));

    private static readonly GameBoxScore Box = new(BoardRows.Game(), [Wagner], [Hurts, Brown]);

    private static readonly IReadOnlyList<GamecastAthlete> Catch =
    [
        new("4040715", "J.Hurts", "Jalen Hurts", "1", "QB", Away, 31),
        new("4047646", "A.Brown", "A.J. Brown", "11", "WR", Away, 32),
        new("2977819", "B.Wagner", "Bobby Wagner", "54", "LB", Home, 41),
        new("9999999", "X.Rookie", null, "48", "S", Home, null),
    ];

    private (int PlayerId, string Name)? _opened;

    private IRenderedComponent<LastPlayPlayers> Render(IReadOnlyList<GamecastAthlete>? athletes, bool live = true, GameBoxScore? box = null)
        => RenderComponent<LastPlayPlayers>(p => p
            .Add(s => s.Athletes, athletes).Add(s => s.Live, live).Add(s => s.Box, box ?? Box)
            .Add(s => s.HomeTeamId, Home).Add(s => s.AwayTeamId, Away)
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.OnPlayer, ((int PlayerId, string Name) player) => _opened = player));

    [Fact]
    public void Each_player_is_a_row_with_side_jersey_name_position_and_the_figures_that_fit()
    {
        var cut = Render(Catch);

        var rows = cut.FindAll(".lastplayers__who");
        Assert.Equal(["4040715", "4047646", "2977819", "9999999"], rows.Select(r => r.GetAttribute("data-athlete")));

        var hurts = rows[0];
        Assert.Equal("PHI", hurts.QuerySelector(".sr-only")!.TextContent.Trim());
        Assert.Equal("#1", hurts.QuerySelector(".lastplayers__jersey")!.TextContent);
        Assert.Equal("QB", hurts.QuerySelector(".lastplayers__pos")!.TextContent);
        Assert.Equal("14/22, 168 yds", hurts.QuerySelector(".lastplayers__figs")!.TextContent);

        Assert.Equal("4 rec, 52 yds", rows[1].QuerySelector(".lastplayers__figs")!.TextContent);
        Assert.Equal("WSH", rows[2].QuerySelector(".sr-only")!.TextContent.Trim());
        Assert.Equal("6 tkl", rows[2].QuerySelector(".lastplayers__figs")!.TextContent);
    }

    [Fact]
    public void A_player_held_on_the_desk_opens_the_player_window()
    {
        var cut = Render(Catch);

        cut.FindAll(".lastplayers__who")[1].QuerySelector("button.desklink")!.Click();

        Assert.Equal((32, "A.J. Brown"), _opened);
    }

    [Fact]
    public void A_player_the_desk_does_not_hold_is_plain_text_with_no_figures()
    {
        var rookie = Render(Catch).FindAll(".lastplayers__who")[3];

        Assert.Null(rookie.QuerySelector("button"));
        Assert.Equal("X.Rookie", rookie.QuerySelector(".lastplayers__name--plain")!.TextContent);
        Assert.Null(rookie.QuerySelector(".lastplayers__figs"));
    }

    [Fact]
    public void Without_a_box_score_line_the_figures_are_left_out()
    {
        var cut = Render(Catch, box: new GameBoxScore(BoardRows.Game(), [], []));

        Assert.Equal(4, cut.FindAll(".lastplayers__who").Count);
        Assert.Empty(cut.FindAll(".lastplayers__figs"));
    }

    [Fact]
    public void A_final_or_a_play_naming_nobody_draws_nothing()
    {
        Assert.Empty(Render(Catch, live: false).FindAll(".lastplayers"));
        Assert.Empty(Render([]).FindAll(".lastplayers"));
        Assert.Empty(Render(null).FindAll(".lastplayers"));
    }

    [Theory]
    [InlineData("QB", "14/22, 168 yds")]
    [InlineData("rb", "4 car")]
    [InlineData("K", null)]
    [InlineData(null, null)]
    public void A_players_figures_are_the_ones_their_position_makes_on_a_play(string? position, string? figures)
        => Assert.Equal(figures, GameLeadersModel.FiguresFor(Hurts, position));
}
