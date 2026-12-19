using XLines.Data.CrossReference;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Player window is a career view filtered by year. Source scans, as the other subject-window
/// tests are: the window reads through concrete EF services, and what is pinned is the shape.
/// </summary>
public class PlayerCareerTests
{
    /// <summary>The window and the data service it reads its season and log through.</summary>
    private static string Source() => File.ReadAllText(Path.Combine(
        Repo.Root(), "src", "XLines.Web", "Components", "Panels", "PlayerPanel.razor"))
        + File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Services", "PlayerData.cs"));

    [Fact]
    public void Career_leads_the_season_options_and_is_the_default()
    {
        var source = Source();

        Assert.Contains("new DeskSwitchOption<int>(CareerValue, \"Career\"), .. SeasonOptions(", source);
        // No season asked, or one the player never played, is Career (null), not the newest year.
        Assert.Contains("seasonYear = asked is { } year && seasons.Contains(year) ? year : null;", source);
        Assert.Contains("private bool Career => _seasonYear is null;", source);
        Assert.DoesNotContain("PickSeason(", source);
    }

    [Fact]
    public void Choosing_a_year_filters_and_choosing_Career_clears_it()
    {
        var source = Source();

        Assert.Contains("_seasonYear = year == CareerValue ? null : year;", source);
        Assert.Contains("PlayerGameLogAsync(playerId, maxGames, seasonYear, ct)", source);
    }

    [Fact]
    public void Career_mode_has_a_season_table_whose_rows_press_through_to_the_year()
    {
        var source = Source();

        Assert.Contains("<FormGroup Title=\"Career by season\" Key=\"career\" Enlargeable=\"true\" Span=\"DeskCardSpan.Row\"", source);
        Assert.Contains("OnClick=\"() => SetSeasonAsync(year)\"", source);
        Assert.Contains("across {_seasons.Count}", source);
    }

    [Fact]
    public void A_player_game_row_carries_its_season()
    {
        var row = new PlayerGameRow(1, DateTimeOffset.UnixEpoch, "A", "B", true, 1, 0,
            XLines.Core.Entities.GameStatus.Final, new Dictionary<string, string>(), SeasonYear: 2025);

        Assert.Equal(2025, row.SeasonYear);
        Assert.Null(new PlayerGameRow(1, DateTimeOffset.UnixEpoch, "A", "B", true, 1, 0,
            XLines.Core.Entities.GameStatus.Final, new Dictionary<string, string>()).SeasonYear);
    }
}
