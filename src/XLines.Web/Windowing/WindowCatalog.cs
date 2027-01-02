using XLines.Desk;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;

namespace XLines.Web.Windowing;

/// <summary>
/// Every window the desk can open, and the named workspaces that arrange them.
///
/// A new window is one entry here — the header, taskbar and host all read this list, so
/// nothing else needs touching. That is the "every sub-page becomes a window" property:
/// panels are ordinary components and know nothing about being windowed.
/// </summary>
public static class WindowCatalog
{
    public const string Odds = "odds";
    public const string Players = "players";
    public const string Teams = "teams";
    public const string Journal = "journal";
    public const string Performance = "performance";

    /// <summary>The games held to watch back in the Gamecast (ADR 0036).</summary>
    public const string Replays = "replays";
    public const string Ops = "ops";
    public const string Incidents = "incidents";
    public const string Runs = "runs";
    public const string Desk = "desk";
    public const string Parts = "parts";
    public const string History = "history";
    /// <summary>
    /// The one games surface.
    ///
    /// <para>
    /// There used to be two: a "Slate" (key <c>dashboard</c>) that could pull data but only
    /// listed fixtures, and this board, which showed the market and had no way to refresh it.
    /// The board absorbed the slate rather than the other way round, because everything the
    /// slate carried was additive — a pull menu, a metric strip, a score column, a league
    /// filter — while the board's row actions, follow-up launcher and price rails are the parts
    /// with real machinery behind them.
    /// </para>
    ///
    /// <para>
    /// The retired key is simply absent from <see cref="All"/>, and <see cref="Find"/> returns
    /// null for it, so a desk saved with the Slate open reopens without it rather than failing.
    /// </para>
    /// </summary>
    public const string Board = "board";

    // The board's three follow-ups. Each takes a GameId, so several can be open against
    // different games at once — which is the workflow the board exists to serve.
    public const string Bets = "bets";
    public const string Wager = "wager";
    public const string Form = "form";

    /// <summary>The desk session's slip: wagers banked from any Place wager window, logged together.</summary>
    public const string Slip = "slip";

    // What clicking a game, a team or a player resolves to, from anywhere on the desk.
    public const string Game = "game";
    public const string Team = "team";
    public const string Player = "player";
    public const string HeadToHead = "h2h";

    /// <summary>One game play by play while it is on (spec 2026-10-24 §6.1): the NFL and the NBA.</summary>
    public const string Gamecast = "gamecast";

    public static readonly IReadOnlyList<WindowDefinition> All =
    [
        new()
        {
            Key = Board,
            Title = "Board",
            Icon = DeskIcons.Leaderboard,
            Group = "Data",
            ComponentType = typeof(BoardPanel),
            Description = "Every game, its score, the best price on each market — and the pull that refreshes them.",
            // The widest thing on the desk: three markets, two sides each, plus the rails, and
            // now a score column beside them.
            DefaultWeight = 1.9,
            MinWidth = 680
        },
        new()
        {
            Key = Bets,
            RequiresSubject = true,
            ReachedBy = "Open a row on the Board and press Every book.",
            Title = "Every book",
            Icon = DeskIcons.ViewList,
            Group = "Data",
            ComponentType = typeof(BoardAllBets),
            Description = "Every book's number on every market for one game.",
            DefaultWeight = 1.1,
            MinWidth = 420
        },
        new()
        {
            Key = Wager,
            OperatorOnly = true,
            RequiresSubject = true,
            ReachedBy = "Press Place wager on the Board's toolbar, or on an open row.",
            Title = "Place wager",
            Icon = DeskIcons.Bolt,
            Group = "Data",
            ComponentType = typeof(BoardWager),
            Description = "Log a bet against the best price on the board.",
            // A form, not a table — it reads fine narrow.
            DefaultWeight = 0.8,
            MinWidth = 340
        },
        new()
        {
            Key = Slip,
            OperatorOnly = true,
            Title = "Slip",
            Icon = DeskIcons.Receipt,
            Group = "Data",
            ComponentType = typeof(SlipPanel),
            Description = "Wagers banked this session, logged as straight bets or one parlay.",
            // One slip per desk session; a second window onto it would be the same list twice.
            Singleton = true,
            DefaultWeight = 0.9,
            MinWidth = 380
        },
        new()
        {
            Key = Form,
            RequiresSubject = true,
            ReachedBy = "Open a row on the Board and press Form.",
            Title = "Recent form",
            Icon = DeskIcons.QueryStats,
            Group = "Data",
            ComponentType = typeof(BoardForm),
            Description = "Both rosters' recent form, read from the stats history.",
            DefaultWeight = 1.3,
            MinWidth = 460
        },
        new()
        {
            Key = Game,
            RequiresSubject = true,
            ReachedBy = "Follow a matchup from the Board.",
            Title = "Game",
            Icon = DeskIcons.SportsScore,
            Group = "Data",
            ComponentType = typeof(GamePanel),
            Description = "Lines, team data and players for one game — live score and top bets first while it's being played.",
            // The widest single-game view: lines plus two rosters worth reading, not scanning.
            DefaultWeight = 1.6,
            MinWidth = 560,
            // Comparing two games — or a game against the one that follows it — is normal.
            Singleton = false
        },
        new()
        {
            Key = Gamecast,
            RequiresSubject = true,
            ReachedBy = "Press Gamecast wherever a started NFL or NBA game is named, or find the game in search.",
            Title = "Gamecast",
            Icon = DeskIcons.SportsFootball,
            Group = "Data",
            ComponentType = typeof(GamecastPanel),
            Description = "One NFL or NBA game play by play: the field or the court, the drives, the win probability and the scoring.",
            // A drive log and a chart read at a little under the Game window's width.
            DefaultWeight = 1.4,
            MinWidth = 480,
            // Two games at once on a Sunday is the normal case.
            Singleton = false
        },
        new()
        {
            Key = Team,
            RequiresSubject = true,
            ReachedBy = "Follow a team name from any game or roster.",
            Title = "Team",
            Icon = DeskIcons.Shield,
            Group = "Data",
            ComponentType = typeof(TeamPanel),
            Description = "A team's recent record and roster form.",
            DefaultWeight = 1.0,
            MinWidth = 380,
            Singleton = false
        },
        new()
        {
            Key = Player,
            RequiresSubject = true,
            ReachedBy = "Follow a player name from a roster or box score.",
            Title = "Player",
            Icon = DeskIcons.Person,
            Group = "Data",
            ComponentType = typeof(PlayerPanel),
            Description = "One player's game log — the lines a roster average was computed from.",
            // A log with derived stat columns; it needs real width to avoid wrapping numbers.
            DefaultWeight = 1.2,
            MinWidth = 440,
            // Comparing two players is the normal reason to open one.
            Singleton = false
        },
        new()
        {
            Key = HeadToHead,
            RequiresSubject = true,
            ReachedBy = "Press H2H on a row, or Head to head on a game.",
            Title = "Head to head",
            Icon = DeskIcons.CompareArrows,
            Group = "Data",
            ComponentType = typeof(HeadToHeadPanel),
            Description = "Every previous meeting between two sides, and how the market called them.",
            DefaultWeight = 1.3,
            MinWidth = 500,
            Singleton = false
        },
        new()
        {
            Key = Odds,
            Title = "Line movement",
            Icon = DeskIcons.ShowChart,
            Group = "Data",
            ComponentType = typeof(OddsPanel),
            Description = "How a game's price moved, per book.",
            DefaultWeight = 1.2,
            MinWidth = 380,
            // Not a singleton: comparing two games side by side is the point.
            Singleton = false
        },
        new()
        {
            Key = Players,
            Title = "Players",
            Icon = DeskIcons.Groups,
            Group = "Data",
            ComponentType = typeof(PlayersPanel),
            Description = "Rosters and per-game statistics.",
            DefaultWeight = 1.1,
            MinWidth = 360
        },
        new()
        {
            Key = Teams,
            Title = "Teams",
            Icon = DeskIcons.Shield,
            Group = "Data",
            ComponentType = typeof(TeamsPanel),
            Description = "Standings by conference and division; a club opens its own window.",
            DefaultWeight = 1.3,
            MinWidth = 420
        },
        new()
        {
            Key = Journal,
            OperatorOnly = true,
            Title = "Journal",
            Icon = DeskIcons.MenuBook,
            Group = "Analytics",
            ComponentType = typeof(JournalPanel),
            Description = "Entries you logged, and how they settled.",
            DefaultWeight = 1.4,
            MinWidth = 460
        },
        new()
        {
            Key = Performance,
            OperatorOnly = true,
            Title = "Performance",
            Icon = DeskIcons.QueryStats,
            Group = "Analytics",
            ComponentType = typeof(PerformancePanel),
            Description = "ROI, bankroll, and closing-line value.",
            DefaultWeight = 1.1,
            MinWidth = 360
        },
        new()
        {
            Key = Replays,
            Title = "Replays",
            Icon = DeskIcons.Replay,
            Group = "Analytics",
            ComponentType = typeof(ReplaysPanel),
            Description = "Games you saved or have a wager on, to replay in the Gamecast.",
            DefaultWeight = 1.3,
            MinWidth = 460
        },
        new()
        {
            Key = Ops,
            Title = "Ops",
            Icon = DeskIcons.MonitorHeart,
            Group = "Operations",
            ComponentType = typeof(OpsPanel),
            Description = "Source health, SLOs, and open alerts.",
            DefaultWeight = 1.3,
            MinWidth = 420
        },
        new()
        {
            Key = Incidents,
            Title = "Incidents",
            Icon = DeskIcons.ReportProblem,
            Group = "Operations",
            ComponentType = typeof(IncidentsPanel),
            Description = "Events and their root-cause analyses.",
            DefaultWeight = 1.2,
            MinWidth = 400
        },
        new()
        {
            Key = Runs,
            Title = "Runs",
            Icon = DeskIcons.History,
            Group = "Operations",
            ComponentType = typeof(RunsPanel),
            Description = "Every ingestion run, successful or not.",
            DefaultWeight = 1.3,
            MinWidth = 440
        },
        new()
        {
            Key = History,
            Title = "History",
            // Runs already owns the History glyph; this one reaches backwards rather than
            // listing what happened, and two windows wearing the same icon on one taskbar is
            // a chip you cannot identify at a glance.
            Icon = DeskIcons.Restore,
            Group = "Operations",
            ComponentType = typeof(HistoryPanel),
            Description = "Backfill past days from free sources, and what is already held.",
            DefaultWeight = 1.1,
            MinWidth = 380
        },
        new()
        {
            Key = Desk,
            Title = "Window manager",
            Icon = DeskIcons.Tune,
            Group = "System",
            ComponentType = typeof(WindowManagerPanel),
            Description = "Column limit, primary window, appearance and scale.",
            // A settings pane reads fine narrow.
            DefaultWeight = 0.8,
            MinWidth = 320
        },
        new()
        {
            Key = Parts,
            Title = "Parts bin",
            Icon = DeskIcons.Widgets,
            Group = "System",
            ComponentType = typeof(PartsPanel),
            Description = "Every reusable control, live and side by side.",
            // Opened next to the panel being built, so it needs a real column rather than
            // a strip — the controls have to be judged at the width they will ship at.
            DefaultWeight = 1.0,
            MinWidth = 380
        }
    ];

    public static WindowDefinition? Find(string key)
        => All.FirstOrDefault(d => d.Key == key);

    /// <summary>
    /// Named sets of windows, in row order. These are the "workflows" — a shape of desk for
    /// a task. Widths come from the horizontal layout, so a workspace works on any screen.
    /// </summary>
    /// <remarks>
    /// Line watch leads: it is the workspace the empty desk features, because watching prices is
    /// the desk's daily work and the others are its before and after.
    /// </remarks>
    public static readonly IReadOnlyList<Workspace> Workspaces =
    [
        // The Board leads, wide, because it is where a game is chosen; Line movement beside it is
        // what a press on the Board shows (LineWatch, ADR 0029). The Journal is a tab behind Line
        // movement rather than a third column: at the default column limit a third column squeezed
        // the Board below the width its six market cells need, and the Journal is consulted — what
        // is open on this game, what was taken at what number — not watched. One tab away, with
        // its pending entries first, it is there when a moving line makes an open bet matter.
        new(
            "Line watch",
            "The board beside where every book stands on the game you press, with your open bets a tab away.",
            [Board, Odds, Journal],
            Columns: [0, 1, 1],
            Icon: DeskIcons.ShowChart,
            Tag: LineWatch.Tag),
        new(
            "Morning triage",
            "Health first, then what broke, then the runs behind it.",
            [Ops, Incidents, Runs],
            Icon: DeskIcons.MonitorHeart),
        new(
            "Review",
            "Settled entries against the numbers they produced.",
            [Journal, Performance],
            Icon: DeskIcons.MenuBook),
        new(
            "Replay",
            "Saved games and the ones you bet, replayed play by play.",
            [Replays, Journal],
            Icon: DeskIcons.Replay),
        new(
            "Bet a game",
            "The board to find it, the journal to log it, the numbers it adds to.",
            [Board, Journal, Performance],
            Icon: DeskIcons.Bolt)
    ];
}

/// <summary>
/// The catalogue as the desk reads it. The static class above is the application's own
/// vocabulary — its keys are referenced by name all over the panels — and this is the one
/// place it is handed to the desk, which knows nothing of those names.
/// </summary>
public sealed class AppWindowCatalog : IWindowCatalog
{
    public IReadOnlyList<WindowDefinition> All => WindowCatalog.All;

    public IReadOnlyList<Workspace> Workspaces => WindowCatalog.Workspaces;

    public string DefaultPrimary => WindowCatalog.Ops;

    public WindowDefinition? Find(string key) => WindowCatalog.Find(key);
}
