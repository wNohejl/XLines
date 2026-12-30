using System.Text.RegularExpressions;
using XLines.Core.Entities;
using XLines.Desk.Windowing;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// Finding the Gamecast (architecture review 2026-12-09 §2.5, §5): one rule for when a game offers
/// it, used everywhere a game is named and by the palette, and a Gamecast opened from a window goes
/// beside that window rather than over it as a tab.
/// </summary>
public class GamecastOfferTests : DeskTestContext
{
    private WindowManager Desk => Services.GetRequiredService<WindowManager>();

    private static Game Game(string sport, GameStatus status) => new()
    {
        Id = 41,
        Sport = new Sport { Key = sport, Name = sport.ToUpperInvariant() },
        HomeTeam = new Team { Name = "Seattle Seahawks", Abbrev = "SEA" },
        AwayTeam = new Team { Name = "Dallas Cowboys", Abbrev = "DAL" },
        StartsAt = DateTimeOffset.UtcNow.AddHours(-2),
        Status = status
    };

    // ---- The rule ----------------------------------------------------------------------------

    [Theory]
    [InlineData("nfl", GameStatus.Live, true)]
    [InlineData("nfl", GameStatus.Final, true)]
    [InlineData("nba", GameStatus.Live, true)]
    [InlineData("nba", GameStatus.Final, true)]
    [InlineData("nfl", GameStatus.Scheduled, false)]
    [InlineData("nba", GameStatus.Postponed, false)]
    [InlineData("mlb", GameStatus.Live, false)]
    [InlineData("ufc", GameStatus.Final, false)]
    [InlineData(null, GameStatus.Live, false)]
    public void A_game_offers_its_gamecast_once_an_nfl_or_nba_game_has_started(string? sport, GameStatus status, bool offered)
    {
        Assert.Equal(offered, GamecastOffer.Offered(sport, status));

        if (sport is not null)
            Assert.Equal(offered, GamecastOffer.Offered(Game(sport, status)));
    }

    /// <summary>
    /// Every place that names a game asks the one rule: the Board's row, the Game window, the Team
    /// window's game log, the Journal and the wager window — none decides on a status of its own.
    /// </summary>
    [Theory]
    [InlineData("BoardPanel.Rows.cs")]
    [InlineData("GamePanel.razor")]
    [InlineData("TeamPanel.razor")]
    [InlineData("JournalPanel.razor")]
    [InlineData("BoardWager.razor")]
    public void Every_window_naming_a_game_offers_the_gamecast_by_the_one_rule(string file)
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Panels", file));

        Assert.Contains("GamecastOffer.Offered(", source);
        Assert.DoesNotContain("GamecastPanel.Offered(", source);

        // Opened from a window, it opens beside that window.
        Assert.Matches(new Regex(@"OpenGamecast\([^;]*WindowId\)"), source);
    }

    // ---- The palette -------------------------------------------------------------------------

    [Fact]
    public void The_palette_offers_the_gamecast_after_a_live_or_final_nfl_or_nba_game()
    {
        var results = AppDeskSearch.GameResults(Game("nfl", GameStatus.Final), Desk).ToList();

        Assert.Equal(2, results.Count);
        Assert.Equal("Dallas Cowboys at Seattle Seahawks", results[0].Title);
        Assert.Equal("Gamecast · Dallas Cowboys at Seattle Seahawks", results[1].Title);
        Assert.All(results, r => Assert.Equal("Games", r.Group));

        // Chosen, it opens the Gamecast on that game.
        results[1].Open();
        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(41, gamecast.Parameters["GameId"]);
        Assert.Equal("Gamecast · Dallas Cowboys at Seattle Seahawks", gamecast.Title);
    }

    [Theory]
    [InlineData("nfl", GameStatus.Scheduled)]
    [InlineData("mlb", GameStatus.Live)]
    public void The_palette_offers_only_the_game_where_there_is_no_gamecast(string sport, GameStatus status)
        => Assert.Single(AppDeskSearch.GameResults(Game(sport, status), Desk));

    // ---- Beside, not over --------------------------------------------------------------------

    private WindowInstance OpenWindow(string key, int gameId)
        => Desk.Open(Desk.Catalog.Find(key)!, new Dictionary<string, object> { ["GameId"] = gameId });

    [Fact]
    public void Opened_from_the_game_window_on_a_full_desk_the_gamecast_goes_beside_it()
    {
        Desk.Settings.MaxConcurrentWindows = 2;
        Desk.Settings.PrimaryWindowKey = null;
        var board = Desk.Open(Desk.Catalog.Find(WindowCatalog.Board)!);
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.Focus(game.Id);
        Assert.True(Desk.AtCapacity);

        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);

        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);

        // With no primary window: in the other column, in front; the Game window still showing in its own.
        Assert.Equal(board.ColumnId, gamecast.ColumnId);
        Assert.NotEqual(game.ColumnId, gamecast.ColumnId);
        Assert.True(Desk.IsShowing(game));
        Assert.True(Desk.IsShowing(gamecast));
    }

    [Fact]
    public void The_primary_window_in_view_is_never_covered_the_gamecast_is_a_tab_over_the_window_it_came_from()
    {
        // Owner, 2026-12-20: the Board, a game chosen from it, Gamecast pressed on the game — and the Board was covered.
        Desk.Settings.MaxConcurrentWindows = 2;
        Desk.Settings.PrimaryWindowKey = WindowCatalog.Board;
        var board = Desk.Open(Desk.Catalog.Find(WindowCatalog.Board)!);
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.Focus(game.Id);

        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);

        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(game.ColumnId, gamecast.ColumnId);
        Assert.True(Desk.IsShowing(board));
        Assert.True(Desk.IsShowing(gamecast));

        // Pressed again from the game: it stays where it is, and the Board stays in view.
        Desk.Focus(game.Id);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);
        Assert.Equal(game.ColumnId, gamecast.ColumnId);
        Assert.True(Desk.IsShowing(board));
        Assert.True(Desk.IsShowing(gamecast));
    }

    [Fact]
    public void With_a_third_column_the_gamecast_goes_to_it_and_both_the_primary_window_and_the_game_stay_in_view()
    {
        Desk.Settings.MaxConcurrentWindows = 3;
        Desk.Settings.PrimaryWindowKey = WindowCatalog.Board;
        var board = Desk.Open(Desk.Catalog.Find(WindowCatalog.Board)!);
        var journal = Desk.Open(Desk.Catalog.Find(WindowCatalog.Journal)!);
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.Focus(game.Id);
        Assert.True(Desk.AtCapacity);

        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);

        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(journal.ColumnId, gamecast.ColumnId);
        Assert.True(Desk.IsShowing(board));
        Assert.True(Desk.IsShowing(game));
    }

    [Fact]
    public void A_gamecast_already_a_tab_behind_the_game_window_moves_beside_it()
    {
        Desk.Settings.MaxConcurrentWindows = 2;
        Desk.Settings.PrimaryWindowKey = null;
        Desk.Open(Desk.Catalog.Find(WindowCatalog.Board)!);
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.Focus(game.Id);

        // Opened the old way: a tab in the Game window's column, which it hid.
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks");
        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(game.ColumnId, gamecast.ColumnId);
        Assert.False(Desk.IsShowing(game));

        Desk.Focus(game.Id);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);

        Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.NotEqual(game.ColumnId, gamecast.ColumnId);
        Assert.True(Desk.IsShowing(game));
        Assert.True(Desk.IsShowing(gamecast));
    }

    [Fact]
    public void With_a_column_free_the_gamecast_takes_it_and_on_a_desk_of_one_column_it_is_a_tab()
    {
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);
        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.NotEqual(game.ColumnId, gamecast.ColumnId);

        Desk.CloseAll();
        Desk.Settings.MaxConcurrentWindows = 1;
        game = OpenWindow(WindowCatalog.Game, 41);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);
        gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(game.ColumnId, gamecast.ColumnId);
    }

    [Fact]
    public void Pressed_on_another_games_window_the_gamecast_on_the_desk_turns_to_that_game_and_no_window_is_added()
    {
        // Owner, 2026-12-20: Gamecast pressed on a second Game window added a tab over the first Gamecast.
        var first = OpenWindow(WindowCatalog.Game, 41);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", first.Id);
        var gamecast = Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);

        var second = OpenWindow(WindowCatalog.Game, 42);
        var windows = Desk.Windows.Count;
        Desk.OpenGamecast(42, "Miami Dolphins at Green Bay Packers", second.Id);

        Assert.Equal(windows, Desk.Windows.Count);
        Assert.Same(gamecast, Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast));
        Assert.Equal(42, gamecast.Parameters["GameId"]);
        Assert.Equal("Gamecast · Miami Dolphins at Green Bay Packers", gamecast.TitleOverride);
        Assert.True(Desk.IsShowing(gamecast));

        // Its own Back key returns to the game it showed.
        Assert.True(Desk.PageBack(gamecast.Id));
        Assert.Equal(41, gamecast.Parameters["GameId"]);
    }

    [Fact]
    public void Asked_for_with_no_window_named_a_second_game_has_a_gamecast_of_its_own_and_a_game_already_shown_is_brought_forward()
    {
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks");
        Desk.OpenGamecast(42, "Miami Dolphins at Green Bay Packers");
        Assert.Equal(2, Desk.Windows.Count(w => w.Definition.Key == WindowCatalog.Gamecast));

        // A game one of them already shows is that window, from a window or not: neither is turned.
        var game = OpenWindow(WindowCatalog.Game, 41);
        Desk.OpenGamecast(41, "Dallas Cowboys at Seattle Seahawks", game.Id);
        Assert.Equal(new[] { 41, 42 }, Desk.Windows.Where(w => w.Definition.Key == WindowCatalog.Gamecast).Select(w => (int)w.Parameters["GameId"]).Order());
    }
}
