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
    }
}
