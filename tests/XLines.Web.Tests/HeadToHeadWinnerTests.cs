using Bunit;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>A meeting's winner is the heavier name and figure; the result column is for the upcoming home club.</summary>
public class HeadToHeadWinnerTests : WagerTestContext
{
    private static HeadToHeadRow Meeting(int home, int away, bool? subjectWon) => new(
        GameId: 5, StartsAt: DateTimeOffset.UtcNow.AddDays(-30), HomeTeam: "Seattle Seahawks", AwayTeam: "San Francisco 49ers",
        HomeScore: home, AwayScore: away, Status: GameStatus.Final, SubjectWasHome: false, SubjectWon: subjectWon,
        ClosingSpread: null, AtsResult: null, ClosingTotal: null, TotalResult: null, SportKey: "nfl");

    [Fact]
    public void The_winner_is_marked_and_the_result_column_is_headed_by_the_club()
    {
        var cut = RenderComponent<HeadToHeadSnippet>(p => p
            .Add(s => s.GameId, 7)
            .Add(s => s.Rows, [Meeting(home: 20, away: 27, subjectWon: false)])
            .Add(s => s.SubjectName, "Seahawks"));

        Assert.Equal("49ers", cut.Find("td.trunc .h2h__won").TextContent.Trim().Replace("San Francisco ", ""));
        Assert.Contains("Seattle", cut.Find("td.trunc .h2h__lost").TextContent);
        Assert.Contains(cut.FindAll("th"), th => th.TextContent.Trim() == "Seahawks");
        Assert.Equal("L", cut.Find("td .tag--result").TextContent.Trim());
        Assert.Contains("27–20", cut.FindAll("tbody td")[2].TextContent);
    }

    private static HeadToHeadRow Fight(int? home, int? away, bool? subjectWon) => new(
        GameId: 6, StartsAt: DateTimeOffset.UtcNow.AddDays(-300), HomeTeam: "Alex Pereira", AwayTeam: "Jiri Prochazka",
        HomeScore: home, AwayScore: away, Status: GameStatus.Final, SubjectWasHome: true, SubjectWon: subjectWon,
        ClosingSpread: null, AtsResult: null, ClosingTotal: null, TotalResult: null, SportKey: "ufc");

    /// <summary>A win is stored as 1–0, which is no score of a fight: the winner is named, and there is no spread.</summary>
    [Fact]
    public void A_previous_fight_names_its_winner_and_has_no_spread()
    {
        var cut = RenderComponent<HeadToHeadSnippet>(p => p
            .Add(s => s.GameId, 7)
            .Add(s => s.Rows, [Fight(1, 0, true)]));

        Assert.Contains("Alex Pereira vs", cut.Find("td.trunc").TextContent);
        Assert.Contains("Alex Pereira", cut.FindAll("tbody td")[2].TextContent);
        Assert.DoesNotContain(cut.FindAll("th"), th => th.TextContent.Trim() is "Spread" or "ATS" or "Score");
        Assert.Equal(cut.FindAll("thead th").Count, cut.FindAll("tbody td").Count);
    }

    /// <summary>A no contest holds no score and no winner; its link still opens the fight.</summary>
    [Fact]
    public void A_fight_with_no_winner_still_opens()
    {
        var cut = RenderComponent<HeadToHeadSnippet>(p => p
            .Add(s => s.GameId, 7)
            .Add(s => s.Rows, [Fight(null, null, null)]));

        Assert.Contains("Open", cut.FindAll("tbody td")[2].TextContent);
    }

    [Fact]
    public void No_previous_fight_is_said_of_two_fighters()
    {
        var cut = RenderComponent<HeadToHeadSnippet>(p => p
            .Add(s => s.GameId, 7)
            .Add(s => s.Rows, [])
            .Add(s => s.IsFight, true));

        Assert.Contains("No previous fight between these two on record.", cut.Markup);
    }
}
