using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Data.Gamecast;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Tests;

/// <summary>
/// The Replays window: the games held for review, why each is kept, and the ways into the Gamecast's
/// replay of one.
/// </summary>
public class ReplaysPanelTests : DeskTestContext
{
    private sealed class Visitor : IDeskAccess
    {
        public bool CanOperate => false;
    }

    /// <summary>The list in memory: a save and a letting go change it, and each read says who asked.</summary>
    private sealed class ReplayShelf : IReplays
    {
        public List<ReplayGame> Games { get; set; } = [];

        public Exception? ReadFails { get; set; }

        public Exception? WriteFails { get; set; }

        /// <summary>Holds each read until it is let go, for one that is overtaken.</summary>
        public Task? Gate { get; set; }

        public List<bool> Reads { get; } = [];

        public List<string> Writes { get; } = [];

        public async Task<IReadOnlyList<ReplayGame>> ListAsync(bool withWagers, CancellationToken ct = default)
        {
            Reads.Add(withWagers);
            IReadOnlyList<ReplayGame> read = [.. Games.Where(g => g.Held)];

            if (Gate is { } gate)
                await gate;

            return ReadFails is null ? read : throw ReadFails;
        }

        public Task<ReplayGame?> GameAsync(int gameId, bool withWagers, CancellationToken ct = default)
            => Task.FromResult(Games.Find(g => g.Game.Id == gameId));

        public Task<bool> SaveAsync(int gameId, CancellationToken ct = default)
        {
            Writes.Add($"save {gameId}");
            if (WriteFails is not null)
                throw WriteFails;

            Change(gameId, g => g with { SavedAt = At(21, 15), HeldUntil = null });
            return Task.FromResult(Games.Exists(g => g.Game.Id == gameId));
        }

        public Task UnsaveAsync(int gameId, CancellationToken ct = default)
        {
            Writes.Add($"let go {gameId}");
            if (WriteFails is not null)
                throw WriteFails;

            Change(gameId, g => g with { SavedAt = null, HeldUntil = g.Wagers > 0 ? At(27, 20) : null });
            return Task.CompletedTask;
        }

        private void Change(int gameId, Func<ReplayGame, ReplayGame> change)
            => Games = [.. Games.Select(g => g.Game.Id == gameId ? change(g) : g)];
    }

    /// <summary>The panel without its settle, so a notice is a reload at once.</summary>
    private sealed class Bench : ReplaysPanel
    {
        protected override TimeSpan RefreshSettle => TimeSpan.Zero;
    }

    private static DateTimeOffset At(int day, int hour) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);

    private static Game Played(int id, string sport, string sportName, (string Abbrev, string Name) away, int? awayScore,
        (string Abbrev, string Name) home, int? homeScore, GameStatus status = GameStatus.Final) => new()
        {
            Id = id,
            StartsAt = At(20, 17),
            Status = status,
            Sport = new Sport { Id = id, Key = sport, Name = sportName },
            AwayTeam = new Team { Id = id * 10, Abbrev = away.Abbrev, Name = away.Name },
            HomeTeam = new Team { Id = id * 10 + 1, Abbrev = home.Abbrev, Name = home.Name },
            AwayScore = awayScore,
            HomeScore = homeScore,
        };

    private static ReplayGame Saved(GameStatus status = GameStatus.Final, int plays = 1204, int wagers = 0)
        => new(Played(7, "nfl", "NFL", ("PHI", "Philadelphia Eagles"), 24, ("WSH", "Washington Commanders"), 10, status),
            plays, At(21, 15), wagers, null);

    private static ReplayGame Wagered()
        => new(Played(8, "nba", "NBA", ("NYK", "New York Knicks"), 99, ("BOS", "Boston Celtics"), 101), 1204, null, 2, At(30, 20));

    private readonly ReplayShelf _replays = new() { Games = [Saved(), Wagered()] };

    public ReplaysPanelTests() => Services.AddSingleton<IReplays>(_replays);

    private WindowManager Desk => Services.GetRequiredService<WindowManager>();

    private DeskToasts Toasts => Services.GetRequiredService<DeskToasts>();

    private WindowInstance? _window;

    private IRenderedComponent<Bench> Open(params ReplayGame[] games)
    {
        if (games.Length > 0)
            _replays.Games = [.. games];

        _window = Desk.Open(WindowCatalog.Find(WindowCatalog.Replays)!);
        return RenderComponent<Bench>(p => p.AddCascadingValue("WindowId", _window.Id));
    }

    private static IReadOnlyList<IElement> Rows(IRenderedFragment cut) => [.. cut.FindAll("tbody tr.mud-table-row")];

    private static IElement Key(IRenderedFragment cut, string name) => cut.Find($"button[aria-label='{name}']");

    private static IElement Worded(IRenderedFragment cut, string words)
        => cut.FindAll("button").Single(b => b.TextContent.Trim() == words);

    private static string Words(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private WindowInstance Gamecast => Assert.Single(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);

    private GamecastCue Cue => Services.GetRequiredService<GamecastCue>();

    private static readonly Dictionary<string, object> OnGame7 = new() { ["GameId"] = 7 };

    /// <summary>One Gamecast, on the game alone, and the replay asked for it.</summary>
    private void Asked(bool unspoiled)
    {
        Assert.Equal(OnGame7, Gamecast.Parameters);
        Assert.Equal(new GamecastCue.Request(7, unspoiled), Cue.Take(7));
    }

    // ---- The catalogue -------------------------------------------------------------------------

    [Fact]
    public void It_is_an_analytics_window_after_performance_and_open_to_a_visitor()
    {
        var keys = WindowCatalog.All.Select(d => d.Key).ToList();
        var definition = WindowCatalog.Find(WindowCatalog.Replays)!;

        Assert.Equal(keys.IndexOf(WindowCatalog.Performance) + 1, keys.IndexOf(WindowCatalog.Replays));
        Assert.Equal(("Replays", "Analytics", DeskIcons.Replay), (definition.Title, definition.Group, definition.Icon));
        Assert.False(definition.OperatorOnly);
        Assert.False(definition.RequiresSubject);
    }

    [Fact]
    public void The_replay_workspace_is_the_list_and_the_journal_and_a_visitors_is_the_list()
    {
        var workspace = Assert.Single(WindowCatalog.Workspaces, w => w.Name == "Replay");
        Assert.Equal([WindowCatalog.Replays, WindowCatalog.Journal], workspace.WindowKeys);

        var visitor = new WindowManager(new AppWindowCatalog(), new Visitor());
        Assert.Equal([WindowCatalog.Replays], Assert.Single(visitor.Catalog.Workspaces, w => w.Name == "Replay").WindowKeys);
    }

    // ---- The list ------------------------------------------------------------------------------

    [Fact]
    public void Each_game_is_listed_with_its_score_its_plays_its_wagers_and_why_it_is_kept()
    {
        var cut = Open();
        var rows = Rows(cut);

        Assert.Equal(2, rows.Count);
        Assert.Equal(["24", "10"], rows[0].QuerySelectorAll(".replays__score").Select(s => s.TextContent.Trim()));
        Assert.Equal("Commanders10", Words(Assert.Single(rows[0].QuerySelectorAll(".replays__side--lost"))));
        Assert.Contains("Dec 20 12:00 ET", rows[0].TextContent);
        Assert.Contains("1,204", rows[0].TextContent);
        Assert.Equal("Saved", rows[0].QuerySelector(".tag")!.TextContent.Trim());
        Assert.Contains("Wager · until Wed, Dec 30", rows[1].TextContent);
        Assert.Equal("NBA · 1,204 plays · 2 wagers", Words(rows[1].QuerySelector(".replays__more--extra")!));
        Assert.Equal((PulseState.Healthy, "2 games"), (_window!.Pulse, _window.StatusText));
        Assert.Equal([true], _replays.Reads);
    }

    [Fact]
    public void What_the_card_says_stands_inside_it()
    {
        var card = Open().Find(".wsection > .wgroup");

        Assert.Contains("stays for 7 days from its start", card.QuerySelector(".wgroup__tail")!.TextContent);
        Assert.NotNull(card.QuerySelector("button[aria-label='Replay PHI at WSH']"));
    }

    [Theory]
    [InlineData("nfl", "NFL", GameStatus.Final, "No replay: no plays are held for this game")]
    [InlineData("nfl", "NFL", GameStatus.Scheduled, "No replay yet: the game has not started")]
    [InlineData("mlb", "MLB", GameStatus.Final, "No replay: the Gamecast does not draw MLB games")]
    public async Task A_game_that_cannot_be_replayed_says_why_and_opens_nothing(string sport, string name, GameStatus status, string why)
    {
        var game = Played(7, sport, name, ("PHI", "Philadelphia Phillies"), 4, ("WSH", "Washington Nationals"), 1, status);
        var cut = Open(new ReplayGame(game, sport == "mlb" ? 300 : 0, At(21, 15), 0, null));

        Assert.Equal(why, cut.Find(".replays__why").TextContent.Trim());
        Assert.Empty(cut.FindAll(".desklink"));
        Assert.Contains("replays__still", Rows(cut)[0].ClassName);

        await Rows(cut)[0].ClickAsync(new());
        Assert.DoesNotContain(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);

        // It can still be let go of.
        Assert.NotNull(Key(cut, "Remove PHI at WSH from your saved games"));
    }

    [Fact]
    public void A_fight_is_named_as_it_is_billed_the_home_corner_first()
    {
        var fight = Played(7, "ufc", "UFC", ("ASP", "Tom Aspinall"), null, ("JON", "Jon Jones"), null);
        var cut = Open(new ReplayGame(fight, 0, At(21, 15), 0, null));

        Assert.Matches("Jones.*vs.*Aspinall", Words(cut.Find(".replays__sides")));
        Assert.NotNull(Key(cut, "Remove JON vs ASP from your saved games"));
    }

    // ---- Filters -------------------------------------------------------------------------------

    [Fact]
    public async Task It_narrows_by_why_a_game_is_kept_and_by_league()
    {
        var cut = Open();

        await Worded(cut, "Wagered").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Knicks", Assert.Single(Rows(cut)).TextContent));
        Assert.Contains("1 of 2 games", cut.Markup);

        await Worded(cut, "NFL").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("No game here matches these filters.", cut.Markup));

        await Worded(cut, "Show every game").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(2, Rows(cut).Count));

        await Worded(cut, "Saved").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Eagles", Assert.Single(Rows(cut)).TextContent));
    }

    [Fact]
    public void One_league_alone_is_no_choice()
        => Assert.DoesNotContain(Open(Saved()).FindAll("button"), b => b.TextContent.Trim() == "NFL");

    [Fact]
    public void With_scores_hidden_no_result_is_on_the_list_and_every_way_in_is_unspoiled()
    {
        var cut = Open();
        cut.Find("input[type=checkbox]").Change(true);

        Assert.Empty(cut.FindAll(".replays__score"));
        Assert.Empty(cut.FindAll(".replays__side--lost"));
        Assert.Contains("nothing later", Key(cut, "Replay PHI at WSH").GetAttribute("title"));

        foreach (var press in new Action[] { () => Key(cut, "Replay PHI at WSH").Click(), () => Rows(cut)[0].Click(), () => cut.Find(".replays__link").Click() })
        {
            press();
            Asked(unspoiled: true);
            Desk.Close(Gamecast.Id);
        }
    }

    // ---- Opening -------------------------------------------------------------------------------

    [Fact]
    public async Task A_final_opens_the_gamecast_to_replay_beside_the_list_from_the_row_its_name_and_its_key()
    {
        var cut = Open();

        foreach (var press in new Action[] { () => Rows(cut)[0].Click(), () => cut.Find(".replays__link").Click(), () => Key(cut, "Replay PHI at WSH").Click() })
        {
            press();
            Asked(unspoiled: false);
            Assert.Equal("Gamecast · Philadelphia Eagles at Washington Commanders", Gamecast.Title);
            Assert.NotEqual(_window!.ColumnId, Gamecast.ColumnId);
            Desk.Close(Gamecast.Id);
        }

        await Key(cut, "Watch unspoiled: PHI at WSH").ClickAsync(new());
        Asked(unspoiled: true);
    }

    [Fact]
    public async Task A_live_game_is_followed_with_nothing_to_spoil()
    {
        var cut = Open(Saved(GameStatus.Live));

        Assert.NotEmpty(cut.FindAll(".tag--live"));
        Assert.DoesNotContain("Watch unspoiled", cut.Markup);

        cut.Find("input[type=checkbox]").Change(true);
        await Key(cut, "Follow PHI at WSH").ClickAsync(new());
        Assert.Equal(OnGame7, Gamecast.Parameters);
        Assert.Null(Cue.Waiting(7));
    }

    /// <summary>A window is one per game: the Gamecast already on it is brought forward, and hears the cue.</summary>
    [Fact]
    public async Task A_gamecast_already_on_the_game_is_asked_to_replay_in_that_window()
    {
        var cut = Open();
        Desk.OpenGamecast(7, "Philadelphia Eagles at Washington Commanders");
        var gamecast = Gamecast;
        var asked = new List<int>();
        Cue.Asked += asked.Add;

        await Key(cut, "Replay PHI at WSH").ClickAsync(new());
        await Key(cut, "Replay PHI at WSH").ClickAsync(new());

        Assert.Same(gamecast, Gamecast);
        Assert.Equal(OnGame7, gamecast.Parameters);
        Assert.Equal([7, 7], asked);
    }

    [Fact]
    public async Task A_full_desk_that_opens_no_gamecast_leaves_no_cue_waiting()
    {
        var cut = Open();
        for (var id = 100; Desk.Windows.Count < DeskSettings.MaxOpenWindows; id++)
            Desk.Open(WindowCatalog.Find(WindowCatalog.Game)!, new Dictionary<string, object> { ["GameId"] = id });

        await Key(cut, "Replay PHI at WSH").ClickAsync(new());

        Assert.DoesNotContain(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Null(Cue.Waiting(7));
    }

    // ---- Saving and letting go -------------------------------------------------------------------

    [Fact]
    public async Task A_saved_game_is_let_go_only_once_asked_again_and_a_wager_may_keep_it()
    {
        var cut = Open(Saved(wagers: 1));
        const string remove = "Remove PHI at WSH from your saved games";

        await Key(cut, remove).ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Remove PHI at WSH from your saved games?", Words(cut.Find(".confirm"))));
        await Worded(cut, "Cancel").ClickAsync(new());
        Assert.Empty(_replays.Writes);

        await Key(cut, remove).ClickAsync(new());
        await Worded(cut, "Remove").ClickAsync(new());

        Assert.Equal(["let go 7"], _replays.Writes);
        Assert.Contains("Wager · until Sun, Dec 27", Rows(cut)[0].TextContent);
        Assert.Equal("PHI at WSH is no longer saved. Your wager keeps it until Sun, Dec 27.", Toasts.Last!.Message);

        // The answer is the game's own standing: the list is read again for the notice, not for this.
        Assert.Single(_replays.Reads);
        Assert.DoesNotContain(Desk.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
    }

    [Fact]
    public async Task A_game_nothing_holds_leaves_the_list()
    {
        var cut = Open(Saved());

        await Key(cut, "Remove PHI at WSH from your saved games").ClickAsync(new());
        await Worded(cut, "Remove").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Nothing saved.", cut.Markup));
        Assert.Equal((PulseState.Idle, "nothing saved"), (_window!.Pulse, _window.StatusText));
    }

    [Fact]
    public async Task A_game_a_wager_holds_can_be_saved_and_a_save_that_failed_says_so()
    {
        var cut = Open(Wagered());

        _replays.WriteFails = new InvalidOperationException("No answer.");
        await Key(cut, "Save NYK at BOS").ClickAsync(new());
        Assert.Equal("NYK at BOS was not saved. Try again.", Toasts.Last!.Message);

        _replays.WriteFails = null;
        await Key(cut, "Save NYK at BOS").ClickAsync(new());
        Assert.Equal("NYK at BOS is saved.", Toasts.Last!.Message);
        Assert.NotNull(Key(cut, "Remove NYK at BOS from your saved games"));
    }

    [Fact]
    public async Task A_read_that_began_before_a_write_does_not_undo_it()
    {
        var cut = Open(Wagered());
        var gate = new TaskCompletionSource();
        _replays.Gate = gate.Task;
        Signal(DataTopics.Journal);
        cut.WaitForAssertion(() => Assert.Equal(2, _replays.Reads.Count));

        await Key(cut, "Save NYK at BOS").ClickAsync(new());
        _replays.Gate = null;
        await cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => Assert.Equal(3, _replays.Reads.Count));
        Assert.NotNull(Key(cut, "Remove NYK at BOS from your saved games"));
    }

    // ---- A visitor -----------------------------------------------------------------------------

    [Fact]
    public void A_visitor_is_offered_the_replays_and_no_writing_key_and_told_of_no_wager()
    {
        Services.AddSingleton<IDeskAccess>(new Visitor());
        var cut = Open(Saved());

        Assert.Equal([false], _replays.Reads);
        Assert.NotNull(Key(cut, "Replay PHI at WSH"));
        Assert.Empty(cut.FindAll("button[aria-label^='Save'], button[aria-label^='Remove']"));
        Assert.DoesNotContain("wager", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("A saved game stays here until it is removed.", cut.Markup);
    }

    [Fact]
    public void A_visitors_empty_list_says_nothing_of_wagers()
    {
        Services.AddSingleton<IDeskAccess>(new Visitor());
        _replays.Games = [];

        Assert.Equal("Nothing saved. Games saved for replay are listed here.", Words(Open().Find(".empty")));
    }

    // ---- Empty, loading, failed, refreshed -----------------------------------------------------

    [Fact]
    public void An_empty_list_says_how_it_is_filled()
    {
        _replays.Games = [];
        var cut = Open();

        Assert.Equal("Nothing saved. Save a game from its Gamecast window; games you have a wager on stay here for 7 days.",
            Words(cut.Find(".empty")));
        Assert.Equal((PulseState.Idle, "nothing saved"), (_window!.Pulse, _window.StatusText));
    }

    [Fact]
    public async Task Placeholders_hold_the_list_until_it_is_read()
    {
        var gate = new TaskCompletionSource();
        _replays.Gate = gate.Task;
        var cut = Open();

        // Said once, in words inside the one status (DeskGrid), not as a label on it.
        Assert.Equal("Fetching the saved games", cut.Find("[role=status][aria-busy=true]").TextContent.Trim());
        Assert.DoesNotContain("Nothing saved", cut.Markup);

        await cut.InvokeAsync(gate.SetResult);
        cut.WaitForAssertion(() => Assert.Equal(2, Rows(cut).Count));
    }

    [Fact]
    public async Task A_failed_read_is_said_and_offered_again()
    {
        _replays.ReadFails = new InvalidOperationException("No answer.");
        var cut = Open();

        Assert.Contains("The saved games did not load.", cut.Markup);
        Assert.DoesNotContain("No answer.", cut.Markup);
        Assert.Equal((PulseState.Critical, "load failed"), (_window!.Pulse, _window.StatusText));

        _replays.ReadFails = null;
        await Worded(cut, "Try again").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(2, Rows(cut).Count));
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_rows_and_one_games_own_answer_does_not_hide_it()
    {
        var cut = Open();
        _replays.ReadFails = new InvalidOperationException("No answer.");
        Signal(DataTopics.Games, "99");
        cut.WaitForAssertion(() => Assert.Contains("The saved games did not load.", cut.Markup));
        Assert.Equal(2, Rows(cut).Count);

        await Key(cut, "Save NYK at BOS").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotNull(Key(cut, "Remove NYK at BOS from your saved games")));
        Assert.Contains("The saved games did not load.", cut.Markup);
        Assert.Equal("load failed", _window!.StatusText);
    }

    [Fact]
    public void It_hears_any_game_start_and_plays_filled_in_for_one_it_lists_alone()
    {
        _replays.Games = [];
        var cut = Open();

        _replays.Games = [Saved(plays: 0)];
        Signal(DataTopics.Games, "7");
        cut.WaitForAssertion(() => Assert.Contains("no plays are held", cut.Markup));

        // Another game's plays are not heard; the notice after it is, and is the only one read for.
        var reads = _replays.Reads.Count;
        Signal(DataTopics.Plays, "90");
        Thread.Sleep(200);
        Assert.Equal(reads, _replays.Reads.Count);

        _replays.Games = [Saved()];
        Signal(DataTopics.Plays, "7");
        cut.WaitForAssertion(() => Assert.DoesNotContain("no plays are held", cut.Markup));
    }
}
