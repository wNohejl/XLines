using Bunit;
using XLines.Data.CrossReference;
using XLines.Desk.Primitives;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// A box score is read by view and leaders first: an NFL game a group at a time, an MLB game its
/// batters or its pitchers, an NBA game whole with points among its columns; each side its top five
/// in the view until "Show all".
/// </summary>
public class BoxScoreTests : DeskTestContext
{
    private static BoxScoreLine Line(int id, string name, string? pos, bool home, params (string Key, string Value)[] stats)
        => new(id, name, pos, home, stats.ToDictionary(s => s.Key, s => s.Value));

    private static readonly BoxScoreLine[] Rams =
    [
        Line(1, "Matthew Stafford", "QB", false, ("C/ATT", "21/33"), ("passing.YDS", "245"), ("passing.TD", "1"), ("rushing.YDS", "4"), ("CAR", "2")),
        Line(2, "Kyren Williams", "RB", false, ("CAR", "18"), ("rushing.YDS", "92"), ("REC", "3"), ("receiving.YDS", "21")),
        Line(3, "Puka Nacua", "WR", false, ("REC", "9"), ("receiving.YDS", "131"), ("TGTS", "12")),
        Line(4, "Davante Adams", "WR", false, ("REC", "4"), ("receiving.YDS", "9")),
        Line(5, "Tutu Atwell", "WR", false, ("REC", "2"), ("receiving.YDS", "44")),
        Line(6, "Colby Parkinson", "TE", false, ("REC", "1"), ("receiving.YDS", "12")),
        Line(7, "Tyler Higbee", "TE", false, ("REC", "1"), ("receiving.YDS", "6")),
        Line(8, "Jared Verse", "LB", false, ("TOT", "6"), ("SOLO", "4")),
    ];

    private static readonly BoxScoreLine[] Niners =
    [
        Line(11, "Brock Purdy", "QB", true, ("C/ATT", "24/30"), ("passing.YDS", "288")),
        Line(12, "Christian McCaffrey", "RB", true, ("CAR", "20"), ("rushing.YDS", "110")),
    ];

    [Fact]
    public void An_nfl_box_score_is_read_a_group_at_a_time_in_espns_order()
    {
        var views = BoxScoreViews.For("nfl", [.. Rams, .. Niners]);

        Assert.Equal(["passing", "rushing", "receiving", "defensive"], views.Select(v => v.Key));

        var passing = views[0];
        Assert.Equal(["Matthew Stafford"], passing.Lines(Rams).Select(l => l.Name));
        Assert.Equal(["C/ATT", "passing.YDS", "passing.TD"], passing.ColumnsIn(passing.Lines(Rams)));
    }

    [Fact]
    public void A_view_ranks_its_players_by_its_headline_number_not_as_strings()
    {
        var receiving = BoxScoreViews.For("nfl", Rams).Single(v => v.Key == "receiving");

        // 9 yards is the fewest, not the most, as a string comparison would have it.
        Assert.Equal(
            ["Puka Nacua", "Tutu Atwell", "Kyren Williams", "Colby Parkinson", "Davante Adams", "Tyler Higbee"],
            receiving.Lines(Rams).Select(l => l.Name));
    }

    [Fact]
    public void An_mlb_box_score_is_its_batters_and_its_pitchers_with_a_two_way_players_own_numbers()
    {
        BoxScoreLine[] side =
        [
            Line(1, "Mookie Betts", "SS", true, ("AB", "4"), ("H", "2"), ("RBI", "1")),
            Line(2, "Yoshinobu Yamamoto", "SP", true, ("IP", "6.2"), ("H", "4"), ("ER", "1")),
            Line(3, "Shohei Ohtani", "DH", true, ("AB", "3"), ("g0.H", "1"), ("IP", "5.0"), ("g1.H", "6")),
        ];

        var views = BoxScoreViews.For("mlb", side);
        Assert.Equal(["batting", "pitching"], views.Select(v => v.Key));

        var batting = views[0];
        var pitching = views[1];
        Assert.Equal(["AB", "H", "RBI"], batting.Columns);
        Assert.Equal(["IP", "H", "ER"], pitching.Columns);

        var ohtani = side[2];
        Assert.Equal("1", batting.Read(ohtani, "H"));
        Assert.Equal("6", pitching.Read(ohtani, "H"));
        Assert.Equal(["Yamamoto", "Ohtani"], pitching.Lines(side).Select(l => l.Name.Split(' ')[1]));
    }

    [Fact]
    public void An_nba_box_score_keeps_points_among_its_columns_and_leads_with_them()
    {
        BoxScoreLine[] side =
        [
            Line(1, "Bench Guard", "G", true, ("MIN", "12"), ("PTS", "4"), ("+/-", "-3"), ("3PT", "0-2"), ("AST", "1"), ("BLK", "0"), ("DREB", "1"), ("FG", "2-5"), ("FT", "0-0")),
            Line(2, "Star Forward", "F", true, ("MIN", "36"), ("PTS", "31"), ("+/-", "+9"), ("3PT", "3-7"), ("AST", "6"), ("BLK", "1"), ("DREB", "7"), ("FG", "11-20"), ("FT", "6-7")),
        ];

        var view = Assert.Single(BoxScoreViews.For("nba", side));
        Assert.Equal(["MIN", "PTS", "FG", "3PT", "FT", "AST", "BLK", "DREB", "+/-"], view.Columns);
        Assert.Equal("Star Forward", view.Lines(side)[0].Name);
    }

    [Theory]
    [InlineData("23/35", 23d)]
    [InlineData("6.2", 6.2)]
    [InlineData("+9", 9d)]
    [InlineData("-3", -3d)]
    [InlineData("--", null)]
    [InlineData("", null)]
    public void A_cell_orders_by_its_leading_figure(string value, double? expected)
        => Assert.Equal(expected, BoxScoreViews.Number(value));

    [Fact]
    public async Task Each_side_shows_its_leaders_until_show_all_and_the_view_filters_both()
    {
        var cut = RenderComponent<BoxScore>(p => p
            .Add(b => b.Away, Rams)
            .Add(b => b.Home, Niners)
            .Add(b => b.AwayName, "Los Angeles Rams")
            .Add(b => b.HomeName, "San Francisco 49ers")
            .Add(b => b.Sport, "nfl"));

        // Four groups: a gate, opened on passing.
        Assert.Single(cut.FindComponents<DeskSwitch<string>>());
        Assert.Equal(2, cut.FindComponents<BoxScoreSide>().Count);
        Assert.Contains("Matthew Stafford", cut.Markup);
        Assert.DoesNotContain("Puka Nacua", cut.Markup);

        var gate = cut.FindComponent<DeskSwitch<string>>().Instance;
        await cut.InvokeAsync(() => gate.ValueChanged.InvokeAsync("receiving"));

        Assert.Contains("Puka Nacua", cut.Markup);
        Assert.DoesNotContain("Tyler Higbee", cut.Markup);
        Assert.Contains("Top 5 of 6", cut.Markup);
        Assert.Contains("No receiving lines for San Francisco 49ers.", cut.Markup);

        cut.Find(".boxscore__more").Click();

        Assert.Contains("Tyler Higbee", cut.Markup);
        Assert.Contains("6 players", cut.Markup);
    }
}
