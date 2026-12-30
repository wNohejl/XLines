using Bunit;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Data.Gamecast;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Replays window (ADR 0036): the games held to watch back, why each is, the key that opens its
/// Gamecast at the first play, and saving and letting go, which are the operator's alone (ADR 0018).
/// </summary>
public class ReplaysPanelTests : DeskTestContext
{
    private sealed class Visitor : IDeskAccess
    {
        public bool CanOperate => false;
    }

    public sealed class Bench : ReplaysPanel
    {
        protected override TimeSpan RefreshSettle => TimeSpan.Zero;
    }

    private readonly FakeReplays _replays = new();

    public ReplaysPanelTests() => Services.AddSingleton<IReplays>(_replays);

    private WindowManager Desk => Services.GetRequiredService<WindowManager>();

    private static ReplayGame Held(int id, string sport = "nfl", GameStatus status = GameStatus.Final, int plays = 160,
        bool saved = true, int wagers = 0)
        => new(new Game
        {
            Id = id,
            Sport = new Sport { Key = sport, Name = sport.ToUpperInvariant() },
            HomeTeam = new Team { Name = $"Home {id}", Abbrev = "HOM" },
            AwayTeam = new Team { Name = $"Away {id}", Abbrev = "AWY" },
            StartsAt = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero),
            Status = status,
            HomeScore = 27,
            AwayScore = 13
        }, plays, saved ? DateTimeOffset.UnixEpoch : null, wagers,
            saved ? null : new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero));

    private IRenderedComponent<Bench> Render(params ReplayGame[] games)
    {
        _replays.Games.AddRange(games);
        var cut = RenderComponent<Bench>();
        cut.WaitForAssertion(() => Assert.True(cut.FindAll("tbody tr").Count > 0 || cut.FindAll(".empty").Count > 0));
        return cut;
    }

    private static AngleSharp.Dom.IElement Key(IRenderedFragment cut, string label)
        => cut.FindAll("button").Single(b => b.GetAttribute("aria-label") == label);

    [Fact]
    public void Analytics_holds_the_window_and_a_workspace_opens_it()
    {
        var window = WindowCatalog.Find(WindowCatalog.Replays)!;

        Assert.Equal(("Analytics", "Replays", false), (window.Group, window.Title, window.OperatorOnly));
        Assert.Contains(WindowCatalog.Workspaces, w => w.WindowKeys.Contains(WindowCatalog.Replays));
    }

    [Fact]
    public void A_saved_game_and_one_held_by_a_wager_each_say_why_they_are_kept()
    {
        var cut = Render(Held(1), Held(2, saved: false, wagers: 1));

        Assert.Contains("Saved", cut.Markup);
        Assert.Contains("Wager · until Dec 27", cut.Markup);
        Assert.True(_replays.WithWagers);
    }

    [Fact]
    public void Replay_opens_the_games_gamecast_and_asks_for_its_first_play()
    {
        var cut = Render(Held(7));

        Key(cut, "Replay Away 7 at Home 7").Click();

        var gamecast = Assert.Single(Desk.Windows);
        Assert.Equal((WindowCatalog.Gamecast, (object)7), (gamecast.Definition.Key, gamecast.Parameters["GameId"]));
        Assert.True(Services.GetRequiredService<GamecastCue>().Take(7));
    }

    [Fact]
    public void A_live_game_is_followed_and_not_taken_back_to_its_first_play()
    {
        var cut = Render(Held(7, status: GameStatus.Live));

        Key(cut, "Follow Away 7 at Home 7").Click();

        Assert.Single(Desk.Windows);
        Assert.False(Services.GetRequiredService<GamecastCue>().Take(7));
    }

    [Theory]
    [InlineData("mlb", 300, "the Gamecast does not draw MLB games")]
    [InlineData("nfl", 0, "no plays are held for this game")]
    public void A_game_with_nothing_to_replay_stays_and_says_why(string sport, int plays, string why)
    {
        var cut = Render(Held(3, sport, plays: plays));

        Assert.Contains(why, cut.Find(".replays__why").TextContent);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Replay");
    }

    [Fact]
    public void Hide_scores_takes_every_score_off_the_list()
    {
        var cut = Render(Held(1));
        Assert.Equal(["13", "27"], cut.FindAll(".replays__score").Select(s => s.TextContent));

        cut.Find("input[type=checkbox], [role=switch]").Change(true);

        Assert.Empty(cut.FindAll(".replays__score"));
        Assert.Empty(cut.FindAll(".board__team--loser"));
    }

    [Fact]
    public void Removing_a_save_lets_it_go_and_undo_saves_it_again()
    {
        var cut = Render(Held(1), Held(2));

        Key(cut, "Remove Away 1 at Home 1 from your saved games").Click();
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("tbody tr")));
        Assert.Equal([1], _replays.Removals);

        var toast = Services.GetRequiredService<DeskToasts>().Last!;
        Assert.Equal("Undo", toast.ActionLabel);
        cut.InvokeAsync(() => toast.Action!());

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("tbody tr").Count));
        Assert.Equal([1], _replays.Saves);
    }

    [Fact]
    public void A_game_held_by_a_wager_can_be_saved_past_its_date()
    {
        var cut = Render(Held(5, saved: false, wagers: 1));

        Key(cut, "Save Away 5 at Home 5").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".replays__remove")));
        Assert.Equal([5], _replays.Saves);
    }

    [Fact]
    public void A_save_made_elsewhere_arrives_on_the_journal_notice()
    {
        var cut = Render();
        Assert.Contains("Save a game from its Gamecast window", cut.Find(".empty").TextContent);

        _replays.Games.Add(Held(9));
        Signal(DataTopics.Journal);

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("tbody tr")));
    }

    [Fact]
    public void A_visitor_is_told_of_no_wager_and_drawn_no_key_that_writes()
    {
        Services.AddSingleton<IDeskAccess>(new Visitor());
        var cut = Render(Held(1));

        Assert.False(_replays.WithWagers);
        Assert.Empty(cut.FindAll(".replays__remove, .replays__save"));
        Assert.DoesNotContain("Wager", cut.Markup);
        Assert.NotNull(Key(cut, "Replay Away 1 at Home 1"));
    }

    [Fact]
    public void A_failed_read_says_so_and_offers_it_again()
    {
        _replays.Error = new InvalidOperationException("down");
        var cut = RenderComponent<Bench>();

        cut.WaitForAssertion(() => Assert.Contains("The saved games did not load.", cut.Markup));
    }
}
